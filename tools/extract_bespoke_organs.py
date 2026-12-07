"""Extract bespoke per-species botanical organ kits and socket blueprints directly from
tools/build_all_species_blender.py without genericizing any species geometry.

Run via Blender 5.2:
  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" --background --python tools/extract_bespoke_organs.py
  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" --background --python tools/extract_bespoke_organs.py -- --only gnarl_loom_drupebrush
"""

from __future__ import annotations

import json
import math
import os
import sys
import time
from dataclasses import dataclass, field
from pathlib import Path

import bpy
from mathutils import Vector

ROOT = Path(__file__).resolve().parent.parent
TOOLS_DIR = ROOT / "tools"
SPECIES_ASSETS_DIR = ROOT / "src" / "RenderClient" / "assets" / "species"
SPECIES_DATA_DIR = ROOT / "data" / "species"
MANIFEST_PATH = ROOT / "data" / "organ_kit_manifest.json"

if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

import build_all_species_blender as B  # noqa: E402

GROUND_MAT_SPECIES = {
    "wire_stitch_runner", "silt_cress_creeper", "calcifying_drip_moss",
    "turgor_bladder_lichen", "bristle_mat_turf", "dew_lens_puddle_violet",
    "pebble_toe_succulent", "glass_bead_mist_lichen", "cleft_ear_herb",
    "litter_tongue_sedge", "spore_quill_lawn_rush", "pebble_clasp_river_pod",
    "bubble_comb_creek_moss", "rust_comb_bark_moss", "siphon_bulb_air_vine",
    "jade_shamrock_sorrel_mat", "creeping_garnet_cotoneaster", "peacock_scale_spikemoss",
    "copper_rim_pennywort_mat", "frost_vein_deadnettle_patch", "black_wire_maidenhair_patch",
    "sunstone_thyme_cushion", "velvet_lobelia_trail_mat", "silver_awn_meadow_sward",
    "ruby_bead_stonecrop_mat", "fen_pearl_cranberry_weave", "emerald_velvet_bolster_moss",
    "coin_pelt_floating_mat", "lantern_bladder_wort", "fork_cup_cooksonia",
}

SLOT_PREFIXES = (
    "crown.glb", "stem_", "branch_", "leaf_", "organ_",
    "flowering_branch_", "fruiting_branch_", "fruiting_body_", "mat_tuft_",
)


@dataclass
class RawPart:
    kind: str
    pivot: Vector
    tip: Vector
    max_radius: float
    face_indices: list[int] = field(default_factory=list)


def b2g(v: Vector) -> list[float]:
    """Blender Z-up (x, y, z) -> Godot Y-up (x, z, -y)."""
    return [round(float(v.x), 5), round(float(v.z), 5), round(float(-v.y), 5)]


def dist_pt(a: Vector, b: Vector) -> float:
    return (a - b).length


def split_connected_faces(b: B.MeshBuilder, face_range: range) -> list[list[int]]:
    """Split raw un-wrapped faces into connected-component face lists."""
    faces = [fi for fi in face_range if fi < len(b.faces)]
    if not faces:
        return []
    vert_to_faces: dict[int, list[int]] = {}
    for fi in faces:
        for vid in b.faces[fi]:
            vert_to_faces.setdefault(vid, []).append(fi)
    visited: set[int] = set()
    components: list[list[int]] = []
    for fi in faces:
        if fi in visited:
            continue
        stack = [fi]
        comp: list[int] = []
        visited.add(fi)
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for vid in b.faces[cur]:
                for nb in vert_to_faces.get(vid, ()):
                    if nb not in visited:
                        visited.add(nb)
                        stack.append(nb)
        components.append(comp)
    return components


def classify_raw_component(b: B.MeshBuilder, face_indices: list[int], is_fungus: bool, is_ground_mat: bool) -> RawPart:
    vids = {vid for fi in face_indices for vid in b.faces[fi]}
    pts = [b.verts[vid] for vid in vids]
    uv2_xs = [b.uv2[vid][0] for vid in vids]
    dom_uv2 = sum(uv2_xs) / max(1, len(uv2_xs))
    min_pt = min(pts, key=lambda p: p.z)
    max_pt = max(pts, key=lambda p: p.z)
    avg_pt = sum(pts, Vector((0, 0, 0))) / max(1, len(pts))
    cx = sum(p.x for p in pts) / max(1, len(pts))
    cy = sum(p.y for p in pts) / max(1, len(pts))
    pivot = Vector((cx, cy, min_pt.z)) if min_pt.z <= 0.04 else Vector((min_pt.x, min_pt.y, min_pt.z))

    if is_fungus:
        kind = "FruitingBody"
    elif is_ground_mat:
        kind = "MatTuft"
    elif dom_uv2 >= 2.5:
        kind = "FloweringBranch"
    elif dom_uv2 >= 1.5:
        kind = "FruitingBranch"
    elif dom_uv2 >= 0.5:
        kind = "Stem" if min_pt.z <= 0.045 else "Branch"
    else:
        kind = "Leaf"
        # Rooted rosette blades/fronds pivot near the crown/origin side closest to (0,0,z)
        pivot = min(pts, key=lambda p: p.x * p.x + p.y * p.y + (p.z * 0.25) ** 2)
    return RawPart(kind=kind, pivot=pivot, tip=max_pt, max_radius=0.01, face_indices=face_indices)


def flush_uncaptured(b: B.MeshBuilder, is_fungus: bool, is_ground_mat: bool) -> None:
    if len(b.faces) <= b._captured_face_count:
        return
    comps = split_connected_faces(b, range(b._captured_face_count, len(b.faces)))
    for comp in comps:
        b._raw_parts.append(classify_raw_component(b, comp, is_fungus, is_ground_mat))
    b._captured_face_count = len(b.faces)


def install_instrumentation():
    orig_init = B.MeshBuilder.__init__

    def patched_init(self, name: str, *, botanical: bool = False):
        orig_init(self, name, botanical=botanical)
        self._raw_parts: list[RawPart] = []
        self._part_depth = 0
        self._captured_face_count = 0
        self._is_fungus = False
        self._is_ground_mat = False

    B.MeshBuilder.__init__ = patched_init

    def wrap_method(method_name: str, classifier):
        orig = getattr(B.MeshBuilder, method_name)

        def wrapper(self, *args, **kwargs):
            if self._part_depth == 0:
                flush_uncaptured(self, self._is_fungus, self._is_ground_mat)
                f0 = len(self.faces)
            self._part_depth += 1
            try:
                res = orig(self, *args, **kwargs)
            finally:
                self._part_depth -= 1
            if self._part_depth == 0:
                f1 = len(self.faces)
                if f1 > f0:
                    part = classifier(self, args, kwargs, list(range(f0, f1)))
                    if part is not None:
                        self._raw_parts.append(part)
                    self._captured_face_count = f1
            return res

        setattr(B.MeshBuilder, method_name, wrapper)

    def _cls_crown(b, args, kwargs, faces):
        c = args[0] if args else kwargs.get("center", Vector((0, 0, 0)))
        return RawPart("RootCrown", Vector((c.x, c.y, 0.0)), Vector((c.x, c.y, 0.04)), 0.04, faces)

    def _cls_tube(b, args, kwargs, faces):
        pts = args[0] if len(args) > 0 else kwargs["pts"]
        rads = args[1] if len(args) > 1 else kwargs["radii"]
        max_r = max(rads) if rads else 0.01
        uv2_x = kwargs.get("uv2_x", 0.0)
        min_z = min(p.z for p in pts)
        p0 = Vector(pts[0])
        p1 = Vector(pts[-1])
        if max_r < 0.0042 and uv2_x <= 1.5 and not b._is_ground_mat:
            return RawPart("PetioleCandidate", p0, p1, max_r, faces)
        if b._is_fungus and uv2_x >= 1.5:
            return RawPart("FruitingBody", Vector((p0.x, p0.y, max(0.0, p0.z))), p1, max_r, faces)
        if uv2_x >= 2.5:
            return RawPart("FloweringBranch", p0, p1, max_r, faces)
        if uv2_x >= 1.5:
            return RawPart("FruitingBranch", p0, p1, max_r, faces)
        if min_z <= 0.045:
            piv = Vector((p0.x, p0.y, min(p0.z, 0.015)))
            return RawPart("Stem", piv, p1, max_r, faces)
        return RawPart("Branch", p0, p1, max_r, faces)

    def _cls_card(b, args, kwargs, faces):
        base = args[0] if len(args) > 0 else kwargs["base"]
        dir_v = args[1] if len(args) > 1 else kwargs.get("direction", kwargs.get("dir_v", Vector((1, 0, 0))))
        length = args[3] if len(args) > 3 else kwargs.get("length", 0.1)
        uv2_x = kwargs.get("uv2_x", 0.0)
        p0 = Vector(base)
        p1 = p0 + Vector(dir_v).normalized() * float(length)
        if uv2_x >= 2.5:
            kind = "FloweringBranch"
        elif uv2_x >= 1.5:
            kind = "FruitingBranch"
        else:
            kind = "Leaf"
        return RawPart(kind, p0, p1, 0.01, faces)

    def _cls_sculpted(b, args, kwargs, faces):
        c = Vector(args[0] if len(args) > 0 else kwargs["center"])
        rx = float(args[1] if len(args) > 1 else kwargs["rx"])
        uv2_x = kwargs.get("uv2_x", 2.0)
        if b._is_fungus:
            kind = "FruitingBody"
        elif uv2_x >= 2.5:
            kind = "FloweringBranch"
        elif uv2_x >= 1.5:
            kind = "FruitingBranch"
        elif uv2_x >= 0.5:
            kind = "RootCrown" if c.z <= 0.05 else "Branch"
        else:
            kind = "MatTuft" if b._is_ground_mat else "Leaf"
        return RawPart(kind, c, c, rx, faces)

    def _cls_simple(kind: str):
        def _fn(b, args, kwargs, faces):
            c = Vector(args[0] if len(args) > 0 else kwargs.get("base", kwargs.get("center", Vector((0, 0, 0)))))
            if kind in ("FruitingBody", "MatTuft") and c.z <= 0.05:
                c = Vector((c.x, c.y, 0.0))
            return RawPart(kind, c, c, 0.02, faces)
        return _fn

    wrap_method("add_root_crown", _cls_crown)
    wrap_method("add_volva_cup", _cls_crown)
    wrap_method("add_armored_caudex", _cls_crown)
    wrap_method("add_rhizome_and_fiddlehead", _cls_crown)
    wrap_method("add_tube", _cls_tube)
    wrap_method("add_textured_card", _cls_card)
    wrap_method("add_sculpted_organ", _cls_sculpted)
    wrap_method("add_calyx_and_pod", _cls_simple("FruitingBranch"))
    wrap_method("add_pedicel_organ", _cls_simple("FruitingBranch"))
    wrap_method("add_cratered_gall", _cls_simple("FruitingBranch"))
    wrap_method("add_bell_corolla", _cls_simple("FloweringBranch"))
    wrap_method("add_open_blossom", _cls_simple("FloweringBranch"))
    wrap_method("add_floral_plume", _cls_simple("FloweringBranch"))
    wrap_method("add_scaly_spikelet", _cls_simple("FloweringBranch"))
    wrap_method("add_fungal_cap_and_gills", _cls_simple("FruitingBody"))
    wrap_method("add_reticulated_veil", _cls_simple("FruitingBody"))
    wrap_method("add_woody_bracket_conk", _cls_simple("FruitingBody"))
    def _cls_cushion(b, args, kwargs, faces):
        c = Vector(args[0] if len(args) > 0 else kwargs.get("base", kwargs.get("center", Vector((0, 0, 0)))))
        if c.z > 0.06 and not b._is_ground_mat and not b._is_fungus:
            return RawPart("Leaf", c, c, 0.02, faces)
        if c.z <= 0.05:
            c = Vector((c.x, c.y, 0.0))
        return RawPart("MatTuft", c, c, 0.02, faces)

    wrap_method("add_ruffled_cushion", _cls_cushion)

    for helper_name, hkind in (
        ("_add_terminal_cluster", "Leaf"),
        ("_add_dusty_hairy_flower_with_drupes", "FloweringBranch"),
        ("_add_prototaxite_column", "FruitingBody"),
        ("_add_cooksonia_fork_tuft", "MatTuft"),
        ("_add_asteroxylon_arm", "Stem"),
        ("_add_wattieza_trunk", "Stem"),
        ("_add_wattieza_whisk", "Leaf"),
        ("_add_sigillaria_trunk", "Stem"),
        ("_add_sigillaria_needle_tuft", "Leaf"),
        ("_add_sigillaria_cone", "FruitingBranch"),
        ("_add_pleuromeia_column", "Stem"),
        ("_add_pleuromeia_collar", "Leaf"),
        ("_add_pleuromeia_strobilus", "FruitingBranch"),
        ("_add_cycadeoidea_barrel", "Stem"),
        ("_add_cycadeoidea_frond", "Leaf"),
        ("_add_cycadeoidea_flower_cone", "FloweringBranch"),
        ("_add_charnia_frond", "FruitingBody"),
        ("_add_dickinsonia_disc", "MatTuft"),
    ):
        orig_h = getattr(B, helper_name)

        def make_h(orig_fn, kname):
            def hwrap(b, *args, **kwargs):
                if b._part_depth == 0:
                    flush_uncaptured(b, b._is_fungus, b._is_ground_mat)
                    f0 = len(b.faces)
                b._part_depth += 1
                try:
                    res = orig_fn(b, *args, **kwargs)
                finally:
                    b._part_depth -= 1
                if b._part_depth == 0:
                    f1 = len(b.faces)
                    if f1 > f0:
                        origin = Vector(args[0] if args else (kwargs.get("base_pos") or kwargs["anchor"]))
                        b._raw_parts.append(RawPart(kname, origin, origin, 0.02, list(range(f0, f1))))
                        b._captured_face_count = f1
                return res
            return hwrap

        setattr(B, helper_name, make_h(orig_h, hkind))


def fuse_petioles(parts: list[RawPart]) -> list[RawPart]:
    targets = [p for p in parts if p.kind in ("Leaf", "FloweringBranch", "FruitingBranch", "FruitingBody")]
    kept: list[RawPart] = []
    for p in parts:
        if p.kind != "PetioleCandidate":
            kept.append(p)
            continue
        best = None
        best_d = 0.075
        for t in targets:
            d = min(dist_pt(p.tip, t.pivot), dist_pt(p.pivot, t.pivot))
            if d < best_d:
                best_d = d
                best = t
        if best is not None:
            best.face_indices.extend(p.face_indices)
            best.pivot = p.pivot
        else:
            p.kind = "Stem" if p.pivot.z <= 0.045 else "Branch"
            kept.append(p)
    return kept


def cluster_ground_mat(parts: list[RawPart], b: B.MeshBuilder) -> list[RawPart]:
    """Group prostrate ground-conforming mats/runners so stem + leaves + berries conform together."""
    crowns = [p for p in parts if p.kind == "RootCrown"]
    others = [p for p in parts if p.kind != "RootCrown"]
    if not others:
        return crowns
    # If there are Stem arms, anchor each non-stem part to its nearest Stem arm as one MatTuft
    stems = [p for p in others if p.kind == "Stem"]
    if len(stems) >= 2:
        groups: list[RawPart] = [
            RawPart("MatTuft", Vector((s.pivot.x, s.pivot.y, 0.0)), s.tip, s.max_radius, list(s.face_indices))
            for s in stems
        ]
        stem_pts = []
        for s in stems:
            vids = {vid for fi in s.face_indices for vid in b.faces[fi]}
            stem_pts.append([b.verts[vid] for vid in vids])
        for p in others:
            if p.kind == "Stem":
                continue
            best_i = 0
            best_d = 1e9
            for gi, pts in enumerate(stem_pts):
                for v in pts[::max(1, len(pts) // 8)]:
                    d = (v - p.pivot).length
                    if d < best_d:
                        best_d = d
                        best_i = gi
            groups[best_i].face_indices.extend(p.face_indices)
        return crowns + groups
    # Otherwise cluster spatially into up to 8 tufts
    if len(others) <= 8:
        for p in others:
            p.kind = "MatTuft"
            p.pivot = Vector((p.pivot.x, p.pivot.y, 0.0))
        return crowns + others
    k_target = 6
    seeds = [others[int(i * len(others) / k_target)].pivot for i in range(k_target)]
    clusters = [RawPart("MatTuft", Vector((s.x, s.y, 0.0)), s, 0.02, []) for s in seeds]
    for p in others:
        bi = min(range(k_target), key=lambda i: (p.pivot - clusters[i].pivot).length)
        clusters[bi].face_indices.extend(p.face_indices)
    return crowns + [c for c in clusters if c.face_indices]


def cluster_leaves_if_dense(parts: list[RawPart]) -> list[RawPart]:
    leaves = [p for p in parts if p.kind == "Leaf"]
    if len(leaves) <= 18:
        return parts
    non_leaves = [p for p in parts if p.kind != "Leaf"]
    scaffolds = [p for p in non_leaves if p.kind in ("Stem", "Branch", "RootCrown")]
    # Greedy spatial clustering (radius 0.14 m) preserving pivot at the cluster's stem-side leaf
    clusters: list[RawPart] = []
    for lf in leaves:
        best_c = None
        best_d = 0.14
        for cl in clusters:
            d = (cl.pivot - lf.pivot).length
            if d < best_d:
                best_d = d
                best_c = cl
        if best_c is not None:
            best_c.face_indices.extend(lf.face_indices)
        else:
            clusters.append(RawPart("Leaf", lf.pivot, lf.tip, lf.max_radius, list(lf.face_indices)))
    # If still > 18, merge closest pairs
    while len(clusters) > 18:
        best_pair = (0, 1)
        best_d = 1e9
        for i in range(len(clusters)):
            for j in range(i + 1, len(clusters)):
                d = (clusters[i].pivot - clusters[j].pivot).length
                if d < best_d:
                    best_d = d
                    best_pair = (i, j)
        i, j = best_pair
        clusters[i].face_indices.extend(clusters[j].face_indices)
        clusters.pop(j)
    return non_leaves + clusters


def part_verts(b: B.MeshBuilder, p: RawPart) -> list[Vector]:
    vids = {vid for fi in p.face_indices for vid in b.faces[fi]}
    return [b.verts[vid] for vid in vids]


def min_dist_to_verts(pt: Vector, verts: list[Vector]) -> float:
    if not verts:
        return 1e9
    step = max(1, len(verts) // 24)
    return min((pt - v).length for v in verts[::step])


def export_sub_mesh(b: B.MeshBuilder, part: RawPart, out_path: Path, name: str) -> tuple[list[float], float]:
    sub = B.MeshBuilder(name, botanical=True)
    vmap: dict[int, int] = {}
    piv = part.pivot
    local_pts: list[Vector] = []
    for fi in part.face_indices:
        old_f = b.faces[fi]
        new_f = []
        for vid in old_f:
            if vid not in vmap:
                lp = b.verts[vid] - piv
                local_pts.append(lp)
                vmap[vid] = sub._push_v(lp, b.uv1[vid], b.uv2[vid], b.col[vid])
            new_f.append(vmap[vid])
        new_fi = len(sub.faces)
        sub.faces.append(tuple(new_f))
        if fi in b.uv_seams:
            sub.uv_seams[new_fi] = b.uv_seams[fi]
    sub.finish_and_export(out_path)
    if not local_pts:
        return [0.0, 0.0, 0.0], 0.02
    c = sum(local_pts, Vector((0, 0, 0))) / len(local_pts)
    rad = max(0.015, max((p - c).length for p in local_pts))
    return b2g(c), round(float(rad), 5)


def process_species(fn, manifest: dict) -> tuple[str, int]:
    sid = fn.__name__.removeprefix("build_")
    sp_json_path = SPECIES_DATA_DIR / f"flora_{sid}.json"
    sp_data = json.loads(sp_json_path.read_text(encoding="utf-8"))
    is_fungus = sp_data.get("archetype") == "fungus"
    is_ground_mat = sid in GROUND_MAT_SPECIES or sp_data.get("habit") == "SurfaceColony"

    captured_b: B.MeshBuilder | None = None
    orig_export = B._export_flora

    def capture_export(b: B.MeshBuilder, s_id: str, st: int, var: int):
        nonlocal captured_b
        flush_uncaptured(b, b._is_fungus, b._is_ground_mat)
        captured_b = b

    B._export_flora = capture_export
    orig_init = B.MeshBuilder.__init__

    def flagged_init(self, name: str, *, botanical: bool = False):
        orig_init(self, name, botanical=botanical)
        self._is_fungus = is_fungus
        self._is_ground_mat = is_ground_mat

    B.MeshBuilder.__init__ = flagged_init
    try:
        fn(2, 0)
    finally:
        B.MeshBuilder.__init__ = orig_init
        B._export_flora = orig_export

    b = captured_b
    assert b is not None, f"Builder {sid} did not call _export_flora"

    parts = fuse_petioles(b._raw_parts)
    if is_ground_mat:
        parts = cluster_ground_mat(parts, b)
    else:
        parts = cluster_leaves_if_dense(parts)

    # Topological order: RootCrown -> Stem -> MatTuft -> FruitingBody -> Branch -> Leaf -> FloweringBranch -> FruitingBranch
    order_rank = {
        "RootCrown": 0, "Stem": 1, "MatTuft": 2, "FruitingBody": 3,
        "Branch": 4, "Leaf": 5, "FloweringBranch": 6, "FruitingBranch": 7,
    }
    parts.sort(key=lambda p: order_rank.get(p.kind, 9))

    sp_dir = SPECIES_ASSETS_DIR / sid
    sp_dir.mkdir(parents=True, exist_ok=True)
    for f in sp_dir.iterdir():
        if f.is_file() and (f.name.startswith(SLOT_PREFIXES) or f.name.endswith(".glb.import") and f.name.startswith(SLOT_PREFIXES)):
            try:
                f.unlink()
            except OSError:
                pass

    # Pre-cache vertex clouds for parent matching
    vclouds = [part_verts(b, p) for p in parts]
    slot_counters: dict[str, int] = {}
    blueprint_parts: list[dict] = []

    crown_indices = [i for i, p in enumerate(parts) if p.kind == "RootCrown"]
    stem_indices = [i for i, p in enumerate(parts) if p.kind == "Stem"]
    branch_indices = [i for i, p in enumerate(parts) if p.kind == "Branch"]
    mat_indices = [i for i, p in enumerate(parts) if p.kind == "MatTuft"]
    fbody_indices = [i for i, p in enumerate(parts) if p.kind == "FruitingBody"]
    leaf_indices = [i for i, p in enumerate(parts) if p.kind == "Leaf"]

    juvenile_stem_cut = max(2, math.ceil(len(stem_indices) * 0.65)) if stem_indices else 0
    juvenile_mat_cut = max(2, math.ceil(len(mat_indices) * 0.65)) if mat_indices else 0
    juvenile_fbody_cut = max(1, math.ceil(len(fbody_indices) * 0.60)) if fbody_indices else 0

    parent_of: list[int] = [-1] * len(parts)
    for i, p in enumerate(parts):
        if p.kind == "RootCrown":
            parent_of[i] = -1
        elif p.kind == "FruitingBody" and p.pivot.z > 0.06 and stem_indices:
            parent_of[i] = min(stem_indices, key=lambda ci: min_dist_to_verts(p.pivot, vclouds[ci]))
        elif p.kind in ("Stem", "MatTuft", "FruitingBody"):
            if crown_indices and p.pivot.length < 0.08:
                parent_of[i] = crown_indices[0]
            else:
                parent_of[i] = -1
        elif p.kind == "Branch":
            cands = stem_indices or crown_indices
            if cands:
                parent_of[i] = min(cands, key=lambda ci: min_dist_to_verts(p.pivot, vclouds[ci]))
        else:
            cands = branch_indices + stem_indices + crown_indices
            if cands:
                parent_of[i] = min(cands, key=lambda ci: min_dist_to_verts(p.pivot, vclouds[ci]))

    for i, p in enumerate(parts):
        slot_base = {
            "RootCrown": "crown",
            "Stem": "stem",
            "Branch": "branch",
            "Leaf": "leaf",
            "FloweringBranch": "flowering_branch",
            "FruitingBranch": "fruiting_branch",
            "FruitingBody": "fruiting_body",
            "MatTuft": "mat_tuft",
        }[p.kind]
        if slot_base == "crown":
            slot = "crown" if slot_counters.get("crown", 0) == 0 else f"crown_{slot_counters['crown']}"
            slot_counters["crown"] = slot_counters.get("crown", 0) + 1
        else:
            idx = slot_counters.get(slot_base, 0)
            slot = f"{slot_base}_{idx}"
            slot_counters[slot_base] = idx + 1

        center_off_m, rad_m = export_sub_mesh(b, p, sp_dir / f"{slot}.glb", f"{sid}_{slot}")
        par_idx = parent_of[i]
        local_piv = (p.pivot - parts[par_idx].pivot) if par_idx >= 0 else p.pivot

        is_juv = False
        min_mat = 0.0
        if p.kind == "RootCrown":
            is_juv, min_mat = True, 0.0
        elif p.kind == "Stem":
            rank = stem_indices.index(i)
            is_juv = rank < juvenile_stem_cut
            min_mat = 0.0 if is_juv else 0.18
        elif p.kind == "MatTuft":
            rank = mat_indices.index(i)
            is_juv = rank < juvenile_mat_cut
            min_mat = 0.0 if is_juv else 0.15 + 0.30 * ((rank - juvenile_mat_cut) / max(1, len(mat_indices) - juvenile_mat_cut))
        elif p.kind == "FruitingBody":
            rank = fbody_indices.index(i)
            is_juv = rank < juvenile_fbody_cut
            min_mat = 0.0 if is_juv else 0.25
        elif p.kind == "Branch":
            is_juv, min_mat = False, 0.22 + 0.18 * (branch_indices.index(i) / max(1, len(branch_indices)))
        elif p.kind == "Leaf":
            par_kind = parts[par_idx].kind if par_idx >= 0 else "RootCrown"
            if par_kind == "RootCrown":
                rank = leaf_indices.index(i)
                is_juv = rank < max(4, math.ceil(len(leaf_indices) * 0.65))
                min_mat = 0.0 if is_juv else 0.20 + 0.25 * ((rank - math.ceil(len(leaf_indices) * 0.65)) / max(1, len(leaf_indices)))
            elif par_kind == "Stem" and par_idx in stem_indices[:juvenile_stem_cut]:
                is_juv, min_mat = True, 0.0
            else:
                is_juv, min_mat = False, 0.30
        elif p.kind == "FloweringBranch":
            is_juv, min_mat = False, 0.45
        elif p.kind == "FruitingBranch":
            is_juv, min_mat = False, 0.60

        blueprint_parts.append({
            "slot": slot,
            "kind": p.kind,
            "parent_idx": par_idx,
            "local_pos_m": b2g(local_piv),
            "center_offset_m": center_off_m,
            "radius_m": rad_m,
            "min_maturity": round(min_mat, 3),
            "is_juvenile": is_juv,
        })

    # Update manifest entry while preserving species-level optical & growth properties
    entry = manifest.get(sid, {"species_id": sid})
    all_pts = b.verts
    if all_pts:
        max_r_xy = max(math.hypot(v.x, v.y) for v in all_pts)
        max_z = max(v.z for v in all_pts)
        entry["canopy_radius_m"] = round(max(0.08, max_r_xy), 4)
        entry["target_height_m"] = round(max(0.06, max_z), 4)
    entry["use_alpha_scissor"] = (SPECIES_ASSETS_DIR / sid / "albedo_alpha.png").exists()
    entry["emit_stems"] = False  # Bespoke stem/branch organs replace generic StemMeshBuilder
    entry["blueprint_parts"] = blueprint_parts
    manifest[sid] = entry
    return sid, len(blueprint_parts)


def main():
    args = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else sys.argv[1:]
    only_ids: set[str] | None = None
    for i, a in enumerate(args):
        if a == "--only" and i + 1 < len(args):
            only_ids = {s.strip() for s in args[i + 1].split(",") if s.strip()}
        elif a.startswith("--only="):
            only_ids = {s.strip() for s in a.split("=", 1)[1].split(",") if s.strip()}

    manifest = json.loads(MANIFEST_PATH.read_text(encoding="utf-8")) if MANIFEST_PATH.exists() else {}
    install_instrumentation()

    total_parts = 0
    built = 0
    for fn in B.FLORA_BUILDERS:
        sid = fn.__name__.removeprefix("build_")
        if only_ids is not None and sid not in only_ids:
            continue
        _, n_parts = process_species(fn, manifest)
        total_parts += n_parts
        built += 1
        print(f"[Extract] {sid:34s} -> {n_parts:2d} bespoke organs")

    tmp = MANIFEST_PATH.with_suffix(".json.tmp")
    tmp.write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    os.replace(str(tmp), str(MANIFEST_PATH))
    print(f"Extracted {total_parts} bespoke organs across {built} species -> {MANIFEST_PATH}")


if __name__ == "__main__":
    main()
