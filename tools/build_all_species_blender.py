"""
Unified Blender 5.2 botanical & utility-fauna asset builder for Vivarium Mk 2.

Builds:
  - All 38 active Flora species: stage1.glb + 3 mature topological variants
    (stage2_v0.glb, stage2_v1.glb, stage2_v2.glb) and stage2.glb (v0 alias).
  - All 7 Utility Fauna species: model.glb with segmented anatomy, coxal leg sockets,
    clean seam-hidden UVs, and baked joint/crease AO.
  - Organic faceted river pebble prop: src/RenderClient/assets/models/props/creek_pebble.glb.

Every exported GLB embeds a linear FLOAT_COLOR vertex attribute `COLOR_0` ("Col"):
  R = Structural Joint & Crevice AO (0.22 at forks/calyx/crevices -> 1.0 exposed)
  G = Anatomical Sub-Part Tag (0.0 leaf, 0.30 petiole/culm, 0.55 woody bark/stipe,
      0.75 nodal collar/calyx/sheath/volva/rhizome, 1.0 specialized organ)
  B = Wart / Knot / Blemish Propensity Mask (0.0..1.0)
  A = Per-Sub-Organ Deterministic ID (0.0..1.0)
"""

from __future__ import annotations

import math
import os
import random
import shutil
import time
from pathlib import Path
import bpy
from mathutils import Vector

ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "src" / "RenderClient" / "assets" / "species"
PROPS_DIR = ROOT / "src" / "RenderClient" / "assets" / "models" / "props"


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def export_glb(obj, filepath: Path):
    filepath.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    tmp_path = filepath.parent / f".tmp_{filepath.name}"
    for attempt in range(4):
        try:
            bpy.ops.export_scene.gltf(
                filepath=str(tmp_path),
                use_selection=True,
                export_format="GLB",
                export_texcoords=True,
                export_normals=True,
                export_materials="NONE",
                export_vertex_color="ACTIVE",
                export_active_vertex_color_when_no_material=True,
                export_yup=True,
            )
            os.replace(str(tmp_path), str(filepath))
            return
        except Exception:
            if attempt == 3:
                raise
            time.sleep(0.15)


def _catmull_rom(
    pts: list[Vector], radii: list[float], subs_per_seg: int = 3
) -> tuple[list[Vector], list[float]]:
    if len(pts) < 3 or subs_per_seg <= 1:
        return list(pts), list(radii)
    out_p: list[Vector] = []
    out_r: list[float] = []
    n = len(pts)
    for i in range(n - 1):
        p0 = pts[max(0, i - 1)]
        p1 = pts[i]
        p2 = pts[i + 1]
        p3 = pts[min(n - 1, i + 2)]
        r1 = radii[i]
        r2 = radii[i + 1]
        steps = subs_per_seg if i < n - 2 else subs_per_seg + 1
        for s in range(steps):
            t = s / subs_per_seg
            t2 = t * t
            t3 = t2 * t
            pos = 0.5 * (
                (2.0 * p1)
                + (-p0 + p2) * t
                + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t2
                + (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * t3
            )
            rad = r1 * (1.0 - t) + r2 * t
            out_p.append(pos)
            out_r.append(rad)
    return out_p, out_r


def _clamp01(v: float) -> float:
    return 0.0 if v < 0.0 else (1.0 if v > 1.0 else v)


def _sub_id(seed: int) -> float:
    return ((seed * 0.6180339887498949) % 1.0) * 0.92 + 0.04


class MeshBuilder:
    def __init__(self, name: str, *, botanical: bool = False):
        self.name = name
        self.botanical = botanical
        self.uv_seams: dict[int, tuple[float, tuple[int, int]]] = {}
        self.verts: list[Vector] = []
        self.faces: list[tuple[int, ...]] = []
        self.uv1: list[tuple[float, float]] = []
        self.uv2: list[tuple[float, float]] = []
        self.col: list[tuple[float, float, float, float]] = []

    def _push_v(
        self,
        pos: Vector,
        uv1: tuple[float, float],
        uv2: tuple[float, float],
        rgba: tuple[float, float, float, float],
    ) -> int:
        idx = len(self.verts)
        self.verts.append(pos)
        self.uv1.append(uv1)
        self.uv2.append(uv2)
        self.col.append(
            (_clamp01(rgba[0]), _clamp01(rgba[1]), _clamp01(rgba[2]), _clamp01(rgba[3]))
        )
        return idx

    def add_root_crown(
        self,
        center: Vector,
        r_collar: float = 0.055,
        n_roots: int = 5,
        spread: float = 0.14,
        root_h: float = 0.055,
        sink_z: float = -0.085,
        seed: int = 1,
        max_h: float = 1.0,
    ):
        """Compact, organically shouldered buttress roots arching softly and plunging steeply -0.08..-0.10m below soil."""
        rng = random.Random(seed * 97 + 13)
        eff_sink = min(sink_z, -0.080)
        # Central gnarled taproot collar core tapering & closing cleanly inside stem base (zero open hollow pipe!)
        core_pts = [
            center + Vector((0.0, 0.0, eff_sink)),
            center + Vector((0.0, 0.0, -0.014)),
            center + Vector((0.0, 0.0, root_h * 0.46)),
            center + Vector((0.0, 0.0, root_h)),
        ]
        core_rads = [r_collar * 0.58, r_collar * 0.98, r_collar * 0.72, max(0.004, r_collar * 0.22)]
        self.add_tube(
            core_pts,
            core_rads,
            sides=10,
            uv2_x=1.0,
            max_h=max_h,
            closed=True,
            closed_tip_bud=False,
            organic=True,
            subdivide=2,
            rib_freq=n_roots,
            rib_amp=0.07,
            anat_tag=0.55,
            wart_mask=0.68,
            base_ao=0.40,
            seed=seed,
        )
        # Compact hugging shoulders plunging steeply downward (zero horizontal/upward starfish spikes or boxy mounds!)
        max_sp = min(spread * 0.48, max(r_collar * 1.95, 0.042))
        for k in range(n_roots):
            ang = (k / n_roots) * math.tau + rng.uniform(-0.28, 0.28)
            wig = rng.uniform(-0.22, 0.22)
            sp = max_sp * rng.uniform(0.80, 1.15)
            r0 = r_collar * rng.uniform(0.32, 0.42)
            sh_h = min(root_h * 0.34, 0.022) * rng.uniform(0.75, 1.10)
            p0 = center + Vector((math.cos(ang) * r_collar * 0.24, math.sin(ang) * r_collar * 0.24, root_h * 0.52))
            p1 = center + Vector((math.cos(ang + wig * 0.25) * sp * 0.46, math.sin(ang + wig * 0.25) * sp * 0.46, sh_h))
            p2 = center + Vector((math.cos(ang + wig * 0.55) * sp * 0.76, math.sin(ang + wig * 0.55) * sp * 0.76, -0.026))
            p3 = center + Vector((math.cos(ang + wig * 0.75) * sp * 0.90, math.sin(ang + wig * 0.75) * sp * 0.90, eff_sink * rng.uniform(0.92, 1.15)))
            self.add_tube(
                [p0, p1, p2, p3],
                [r0, r0 * 0.74, r0 * 0.50, max(0.0028, r0 * 0.22)],
                sides=7,
                uv2_x=1.0,
                max_h=max_h,
                closed_tip_bud=False,
                organic=True,
                subdivide=2,
                collar_exit_q=0.08,
                rib_freq=3,
                rib_amp=0.06,
                anat_tag=0.55,
                wart_mask=0.66,
                base_ao=0.38,
                seed=seed * 31 + k + 3,
            )

    def add_tube(
        self,
        pts: list[Vector],
        radii: list[float],
        sides: int = 8,
        uv2_x: float = 1.0,
        max_h: float = 1.0,
        closed: bool = False,
        closed_tip_bud: bool = True,
        organic: bool = True,
        subdivide: int = 2,
        tile_m: float = 0.25,
        collar_base: bool = False,
        collar_exit_q: float | None = None,
        nodes: list[tuple[float, float, str]] | None = None,
        surface_warts: int = 0,
        rib_freq: int = 0,
        rib_amp: float = 0.0,
        anat_tag: float = 0.55,
        wart_mask: float = 0.55,
        base_ao: float = 0.45,
        tip_ao: float = 1.0,
        sub_id: float | None = None,
        seed: int = 1,
    ):
        """Organic Catmull-Rom tube with parent-skin collar, nodal sheaths/scars/buds, longitudinal ribs, surface warts & closed tip buds."""
        if subdivide > 1 and len(pts) >= 3:
            pts, radii = _catmull_rom(pts, radii, subdivide)
        else:
            pts, radii = list(pts), list(radii)

        n_pts = len(pts)
        if n_pts < 2:
            return

        rng = random.Random(seed * 73 + 5)
        organ_id = _sub_id(seed) if sub_id is None else sub_id
        eff_exit_q = collar_exit_q if collar_exit_q is not None else (0.08 if collar_base else None)
        tube_wrap = max(1, round(math.tau * max(radii) / max(0.05, tile_m)))
        tissue_q = [i / (n_pts - 1) for i in range(n_pts)]
        scar_sites = []
        if self.botanical:
            # Sample narrow transitions even on short, two-point petioles.
            detail_q = set(tissue_q)
            if eff_exit_q is not None:
                detail_q.update(eff_exit_q + d for d in (-0.072, -0.028, 0.0, 0.043, 0.105))
            for nq, _, ntype in nodes or ():
                detail_q.update(nq + d for d in (-0.065, -0.031, 0.0, 0.034, 0.071))
                if ntype == "scar":
                    scar_sites.append((nq, rng.uniform(0, math.tau)))
            if scar_sites:
                sides = max(sides, 12)
            tissue_q = sorted({round(q, 7) for q in detail_q if 0.0 <= q <= 1.0})
            authored_pts, authored_radii = pts, radii
            pts, radii = [], []
            for q in tissue_q:
                f = q * (n_pts - 1)
                j = min(n_pts - 2, int(f))
                pts.append(authored_pts[j].lerp(authored_pts[j + 1], f - j))
                radii.append(authored_radii[j] + (authored_radii[j + 1] - authored_radii[j]) * (f - j))

        # Optional rounded dome end-caps (watertight or organic closed tip bud so zero sawed-off pipes)
        if closed:
            t_start = (pts[1] - pts[0]).normalized()
            t_end = (pts[-1] - pts[-2]).normalized()
            r0, r1 = radii[0], radii[-1]
            pts = [pts[0] - t_start * (r0 * 0.55)] + pts + [pts[-1] + t_end * (r1 * 0.55)]
            radii = [max(0.0008, r0 * 0.28)] + radii + [max(0.0008, r1 * 0.28)]
            tissue_q = [0.0] + tissue_q + [1.0]
        elif closed_tip_bud and radii[-1] > 0.0012:
            t_end = (pts[-1] - pts[-2]).normalized()
            r1 = radii[-1]
            pts = pts + [pts[-1] + t_end * (r1 * 0.75), pts[-1] + t_end * (r1 * 1.45)]
            radii = radii + [r1 * 0.72, max(0.0006, r1 * 0.16)]
            tissue_q += [1.0, 1.0]
        n_pts = len(pts)

        start_idx = len(self.verts)
        arc_len = 0.0
        phase = (seed * 1.6180339) % math.tau

        tan0 = (pts[1] - pts[0]).normalized()
        if tan0.length < 1e-6:
            tan0 = Vector((0.0, 0.0, 1.0))
        ref = Vector((0.0, 0.0, 1.0)) if abs(tan0.z) < 0.92 else Vector((1.0, 0.0, 0.0))
        u_ax = ref.cross(tan0).normalized()
        v_ax = tan0.cross(u_ax).normalized()
        prev_tan = tan0

        ring_frames: list[tuple[Vector, Vector, Vector, Vector, float, float]] = []

        for i in range(n_pts):
            p = pts[i]
            if i > 0:
                arc_len += (p - pts[i - 1]).length
            if i == 0:
                tan = (pts[1] - pts[0]).normalized()
            elif i == n_pts - 1:
                tan = (pts[-1] - pts[-2]).normalized()
            else:
                tan = (pts[i + 1] - pts[i - 1]).normalized()
            if tan.length < 1e-6:
                tan = prev_tan

            rot_axis = prev_tan.cross(tan)
            if rot_axis.length > 1e-5:
                rot_axis.normalize()
                dot = max(-1.0, min(1.0, prev_tan.dot(tan)))
                ang_rot = math.acos(dot)
                c_r, s_r = math.cos(ang_rot), math.sin(ang_rot)
                u_ax = (
                    u_ax * c_r
                    + rot_axis.cross(u_ax) * s_r
                    + rot_axis * rot_axis.dot(u_ax) * (1.0 - c_r)
                ).normalized()
                v_ax = tan.cross(u_ax).normalized()
            prev_tan = tan

            q = tissue_q[i] if self.botanical else i / (n_pts - 1)
            r_mul = 1.0
            ao_val = base_ao + (tip_ao - base_ao) * min(1.0, q * 3.2)
            local_anat = anat_tag
            local_wart = wart_mask * (1.15 - 0.50 * q)

            # Parent-skin exit collar + organic bark-ridge ring (subtle crease AO, never bulging pitch-black ring)
            flare = 0.0
            if eff_exit_q is not None:
                dq = q - eff_exit_q
                if dq < 0.16:
                    flare = math.exp(-((dq / 0.075) ** 2))
                    crease = math.exp(-(((q - eff_exit_q * 0.55) / 0.055) ** 2))
                    r_mul *= 1.0 + (0.15 if self.botanical else 0.24) * flare + 0.12 * math.exp(-q * 12.0)
                    ao_val = min(ao_val, 1.0 - 0.34 * crease)
                    if flare > 0.35:
                        local_anat = anat_tag + 0.24 * flare if self.botanical else 0.75
                        local_wart = max(local_wart, 0.72)

            # Integrated nodal swellings / leaf scars / knot rings
            if nodes:
                for nq, nmul, ntype in nodes:
                    dn = (q - nq) / 0.042
                    if abs(dn) < 3.0:
                        g = math.exp(-(dn * dn))
                        r_mul *= 1.0 + (nmul - 1.0) * g
                        if g > 0.35:
                            local_anat = 0.75 if ntype == "ochrea" or not self.botanical else anat_tag + 0.22 * g
                            local_wart = max(local_wart, 0.80)
                            ao_val = min(ao_val, 1.0 - 0.48 * g * (1.0 - g))

            r = radii[i] * r_mul
            ring_frames.append((p, tan, u_ax.copy(), v_ax.copy(), r, q))
            v_coord = arc_len / max(0.05, tile_m)
            u_scale = tube_wrap if self.botanical else max(1.0, (math.tau * r) / max(0.05, tile_m))
            tip_t = max(0.0, min(1.0, p.z / max(0.12, max_h)))

            for s in range(sides):
                ang = (s / sides) * math.tau
                irr = 1.0
                ao_ang = ao_val
                if organic:
                    irr += 0.075 * math.sin(ang * 3.0 + arc_len * 18.0 + phase) + 0.045 * math.cos(ang * 5.0 - arc_len * 13.0)
                if self.botanical:
                    shoulder = 0.5 + 0.5 * math.cos(ang - phase)
                    irr += flare * (0.21 * shoulder * shoulder - 0.05)
                    ao_ang *= 1.0 - 0.13 * flare * (1.0 - shoulder)
                surface_anat = local_anat
                for scar_q, scar_angle in scar_sites:
                    dq = (q - scar_q) / 0.043
                    da = math.remainder(ang - scar_angle, math.tau) / 0.83
                    distance = math.hypot(dq * (1 + 0.23 * da), da)
                    lip = math.exp(-((distance - 0.77) / 0.24) ** 2)
                    bed = math.exp(-4.5 * distance * distance)
                    irr += 0.085 * lip - 0.11 * bed
                    ao_ang *= 1.0 - 0.23 * bed
                    surface_anat = max(surface_anat, anat_tag + 0.29 * lip)
                if rib_freq > 0 and rib_amp > 0.0:
                    rib = math.cos(ang * rib_freq + phase)
                    irr += rib_amp * rib
                    ao_ang *= 0.82 + 0.18 * (0.5 + 0.5 * rib)
                pos = p + (u_ax * math.cos(ang) + v_ax * math.sin(ang)) * (r * irr)
                self._push_v(
                    pos,
                    ((s / sides) * u_scale, v_coord),
                    (uv2_x, _clamp01(pos.z / max(0.12, max_h)) if self.botanical else tip_t),
                    (ao_ang, surface_anat, local_wart, organ_id),
                )

        for i in range(n_pts - 1):
            for s in range(sides):
                s_next = (s + 1) % sides
                a = start_idx + i * sides + s
                b = start_idx + i * sides + s_next
                c = start_idx + (i + 1) * sides + s_next
                d = start_idx + (i + 1) * sides + s
                self.faces.append((a, b, c, d))
                if self.botanical and s_next == 0:
                    self.uv_seams[len(self.faces) - 1] = (tube_wrap, (1, 2))

        # Close end caps cleanly when requested
        if (closed or closed_tip_bud) and sides >= 4:
            if closed:
                c0 = self._push_v(
                    pts[0],
                    (0.5, 0.0),
                    (uv2_x, _clamp01(pts[0].z / max(0.12, max_h))),
                    (base_ao, anat_tag, wart_mask, organ_id),
                )
                for s in range(sides):
                    sn = (s + 1) % sides
                    self.faces.append((c0, start_idx + sn, start_idx + s))
            c1 = self._push_v(
                pts[-1],
                (0.5, arc_len / max(0.05, tile_m)),
                (uv2_x, _clamp01(pts[-1].z / max(0.12, max_h))),
                (tip_ao, 0.75 if closed_tip_bud else anat_tag, wart_mask * 0.5, organ_id),
            )
            end_ring = start_idx + (n_pts - 1) * sides
            for s in range(sides):
                sn = (s + 1) % sides
                self.faces.append((c1, end_ring + s, end_ring + sn))

        # Emit nodal sheaths (ochrea), leaf scars, or axillary buds
        if nodes:
            for ni, (nq, nmul, ntype) in enumerate(nodes):
                f_idx = min(range(len(ring_frames)), key=lambda i: abs(ring_frames[i][5] - nq))
                np_p, np_t, np_u, np_v, np_r, _ = ring_frames[f_idx]
                if ntype == "ochrea":
                    # Toothed papery collar sheath hugging the node
                    s_segs = 10
                    s_base = len(self.verts)
                    sheath_h = max(0.012, np_r * 2.2)
                    for row in range(3):
                        rt = row / 2.0
                        for s in range(s_segs):
                            ang = (s / s_segs) * math.tau
                            tooth = (1.0 + 0.35 * ((s % 2) * 2 - 1)) if row == 2 else 1.0
                            rr = np_r * (0.89 + 0.53 * rt * tooth)
                            p_s = np_p + np_t * (sheath_h * (rt - 0.20) * tooth) + (np_u * math.cos(ang) + np_v * math.sin(ang)) * rr
                            ao_s = 0.28 if row == 0 else (0.72 if row == 1 else 0.92)
                            self._push_v(
                                p_s,
                                (s / s_segs, rt),
                                (uv2_x, _clamp01(p_s.z / max(0.12, max_h))),
                                (ao_s, 0.75, 0.65, _sub_id(seed * 17 + ni)),
                            )
                    for row in range(2):
                        for s in range(s_segs):
                            sn = (s + 1) % s_segs
                            a = s_base + row * s_segs + s
                            b = s_base + row * s_segs + sn
                            c = s_base + (row + 1) * s_segs + sn
                            d = s_base + (row + 1) * s_segs + s
                            self.faces.append((a, b, c, d))
                elif ntype == "bud" or (ntype == "scar" and not self.botanical):
                    ang = rng.uniform(0.0, math.tau)
                    out_d = (np_u * math.cos(ang) + np_v * math.sin(ang)).normalized()
                    bud_p = np_p + out_d * (np_r * 0.92)
                    if ntype == "bud":
                        self.add_sculpted_organ(
                            bud_p + (out_d * 0.5 + np_t * 0.8).normalized() * (np_r * 0.65),
                            np_r * 0.55,
                            np_r * 0.55,
                            np_r * 0.95,
                            flute_freq=4,
                            flute_amp=0.14,
                            taper_top=0.55,
                            seed=seed * 23 + ni,
                            uv2_x=uv2_x,
                            anat_tag=0.75,
                            wart_mask=0.75,
                            base_ao=0.35,
                            max_h=max_h,
                            stacks=5,
                            slices=7,
                        )
                    else:
                        self.add_sculpted_organ(
                            bud_p,
                            np_r * 0.62,
                            np_r * 0.45,
                            np_r * 0.34,
                            flute_freq=3,
                            flute_amp=0.15,
                            taper_top=0.15,
                            seed=seed * 29 + ni,
                            uv2_x=uv2_x,
                            anat_tag=0.75,
                            wart_mask=0.88,
                            base_ao=0.30,
                            max_h=max_h,
                            stacks=4,
                            slices=7,
                        )

        # Geometric 3D surface warts / burls / lenticels baked smoothly onto hero stems
        if surface_warts > 0 and len(ring_frames) >= 3:
            for w in range(surface_warts):
                wf = rng.uniform(0.10, 0.84)
                fi = min(len(ring_frames) - 1, max(1, int(wf * (len(ring_frames) - 1))))
                wp, wt, wu, wv, wr, _ = ring_frames[fi]
                ang = rng.uniform(0.0, math.tau)
                out = (wu * math.cos(ang) + wv * math.sin(ang)).normalized()
                w_sz = wr * rng.uniform(0.22, 0.42)
                w_pos = wp + out * (wr * 0.74)
                self.add_sculpted_organ(
                    w_pos,
                    w_sz * rng.uniform(0.80, 1.15),
                    w_sz * rng.uniform(0.80, 1.15),
                    w_sz * rng.uniform(0.90, 1.45),
                    flute_freq=4,
                    flute_amp=0.10,
                    taper_top=0.18,
                    seed=seed * 41 + w,
                    uv2_x=uv2_x,
                    anat_tag=0.60,
                    wart_mask=min(wart_mask, 0.65),
                    base_ao=0.78,
                    max_h=max_h,
                    stacks=5,
                    slices=8,
                )

        return {nq: min(ring_frames, key=lambda frame: abs(frame[5] - nq)) for nq, _, _ in nodes or ()}

    def add_volva_cup(
        self,
        center: Vector,
        r_cup: float = 0.042,
        cup_h: float = 0.062,
        lobes: int = 5,
        sink_z: float = -0.020,
        seed: int = 1,
        max_h: float = 0.55,
    ):
        """Fleshy fungal volva egg-cup with torn scalloped upper rim & fine soil-tucked mycelial cords (zero woody star-roots!)."""
        rng = random.Random(seed * 61 + 19)
        segs = 28
        rows = 9
        cuff = ((1.0, 1.0, 0.0), (1.0, 0.91, -0.002), (0.84, 0.77, -0.005), (0.48, 0.60, -0.008))
        base_idx = len(self.verts)
        oid = _sub_id(seed * 29 + 5)
        profile = [(ri / (rows - 1), 1.0, 0.0) for ri in range(rows - 1)] + list(cuff)
        for ri, (rt, fold, fold_z) in enumerate(profile):
            # Bulbous lower volva sac -> torn ruffled upper lip cradling stipe base
            rad_f = 0.45 + 0.65 * math.sin(rt * math.pi * 0.78) + 0.14 * (rt ** 2)
            z = sink_z + (cup_h - sink_z) * rt
            ao = 0.34 if ri == 0 else (0.72 if ri < rows - 2 else 0.90 * fold)
            for s in range(segs):
                a = (s / segs) * math.tau
                fold_wave = 0.74 * math.sin(a * lobes + seed) + 0.26 * math.sin(a * (lobes + 3) - seed)
                dz = cup_h * 0.20 * fold_wave * rt ** 2 * fold
                rr = r_cup * rad_f * fold * (0.94 + 0.08 * math.cos(a * 3.0 + seed) + 0.055 * fold_wave * rt)
                pos = center + Vector((math.cos(a) * rr, math.sin(a) * rr, z + dz + fold_z))
                self._push_v(pos, (s / segs, rt), (1.0, _clamp01(pos.z / max(0.12, max_h))), (ao, 0.75, 0.45, oid))
        for ri in range(len(profile) - 1):
            for s in range(segs):
                sn = (s + 1) % segs
                a = base_idx + ri * segs + s
                b = base_idx + ri * segs + sn
                c = base_idx + (ri + 1) * segs + sn
                d = base_idx + (ri + 1) * segs + s
                self.faces.append((a, b, c, d))
                if sn == 0:
                    self.uv_seams[len(self.faces) - 1] = (1.0, (1, 2))
        # Fine curving soil-tucked mycelial rhizomorph cords plunging cleanly into humus
        for m in range(4):
            ma = (m / 4.0) * math.tau + rng.uniform(-0.3, 0.3)
            p0 = center + Vector((math.cos(ma) * r_cup * 0.45, math.sin(ma) * r_cup * 0.45, -0.002))
            p1 = center + Vector((math.cos(ma + 0.22) * r_cup * 0.82, math.sin(ma + 0.22) * r_cup * 0.82, -0.018))
            p2 = center + Vector((math.cos(ma - 0.14) * r_cup * 1.05, math.sin(ma - 0.14) * r_cup * 1.05, min(sink_z, -0.055)))
            self.add_tube([p0, p1, p2], [0.0045, 0.0028, 0.0014], sides=5, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, anat_tag=0.75, wart_mask=0.35, base_ao=0.42, seed=seed * 17 + m)

    def add_textured_card(
        self,
        base: Vector,
        direction: Vector,
        up_hint: Vector,
        length: float,
        half_width: float,
        long_segs: int = 8,
        across_segs: int = 4,
        camber: float = 0.14,
        midrib_fold: float = 0.14,
        droop: float = 0.18,
        roll: float = 0.0,
        uv2_x: float = 0.0,
        max_h: float = 1.0,
        tip_taper: float = 0.0,
        sub_id: float = 0.5,
    ):
        d = direction.normalized()
        side = d.cross(up_hint)
        if side.length < 1e-5:
            side = d.cross(Vector((1.0, 0.0, 0.0)))
        side.normalize()
        up = side.cross(d).normalized()
        if up.dot(up_hint) < 0:
            up = -up
        side_r = side * math.cos(roll) + up * math.sin(roll)
        up_r = up * math.cos(roll) - side * math.sin(roll)

        start_idx = len(self.verts)
        cols = across_segs + 1
        rows = long_segs + 1
        for r in range(rows):
            v = r / long_segs
            arch = camber * length * math.sin(math.pi * v) - droop * length * (v * v)
            center = base + d * (length * v) + up_r * arch
            w_scale = 1.0 - tip_taper * (v ** 1.8)
            base_ao_v = 0.42 + 0.58 * min(1.0, v * 3.5)
            for c in range(cols):
                u = c / across_segs
                x_norm = (u - 0.5) * 2.0
                v_fold = midrib_fold * half_width * w_scale * abs(x_norm) * math.sin(math.pi * v * 0.9 + 0.1)
                pos = center + side_r * (x_norm * half_width * w_scale) + up_r * v_fold
                tip_t = _clamp01(pos.z / max(0.12, max_h))
                self._push_v(pos, (u, v), (uv2_x, tip_t), (base_ao_v, 0.0, 0.10, sub_id))
        for r in range(long_segs):
            for c in range(across_segs):
                a = start_idx + r * cols + c
                b = a + 1
                d_idx = start_idx + (r + 1) * cols + c
                e = d_idx + 1
                self.faces.append((a, b, e, d_idx))

    def add_sculpted_organ(
        self,
        center: Vector,
        rx: float,
        ry: float,
        rz: float,
        flute_freq: int = 6,
        flute_amp: float = 0.14,
        taper_top: float = 0.25,
        taper_bot: float = -0.15,
        noise_amp: float = 0.10,
        seed: int = 1,
        uv2_x: float = 2.0,
        anat_tag: float = 1.0,
        wart_mask: float = 0.72,
        base_ao: float = 0.35,
        max_h: float = 1.0,
        stacks: int = 9,
        slices: int = 12,
        axis: Vector | None = None,
    ):
        rng = random.Random(seed)
        phase = rng.uniform(0.0, math.tau)
        organ_id = _sub_id(seed)
        if axis is None:
            axis = Vector((0.0, 0.0, 1.0))
        rotation = Vector((0.0, 0.0, 1.0)).rotation_difference(axis)
        start_idx = len(self.verts)
        for i in range(stacks + 1):
            t = i / stacks
            phi = math.pi * t
            v = 1.0 - t
            y_norm = math.cos(phi)
            taper = 1.0 - taper_top * max(0.0, y_norm) + taper_bot * max(0.0, -y_norm)
            ao_i = base_ao + (1.0 - base_ao) * min(1.0, (1.0 - t) * 1.45 + 0.15)
            for j in range(slices + 1):
                u = j / slices
                th = math.tau * u
                flute = 1.0 + flute_amp * math.cos(th * flute_freq + phase) * math.sin(phi)
                bump = 1.0 + noise_amp * math.sin(th * 3.0 + t * 5.0 + phase)
                rad_mod = max(0.32, taper * flute * bump)
                local = Vector((
                    math.sin(phi) * math.cos(th) * rx * rad_mod,
                    math.sin(phi) * math.sin(th) * ry * rad_mod,
                    math.cos(phi) * rz,
                ))
                if self.botanical:
                    # Vary the shoulders as well as the ribs, anchored at both poles.
                    shoulder = math.sin(phi) ** 2
                    local.x += rx * 0.14 * shoulder * math.cos(phase + phi * 1.7)
                    local.y += ry * 0.14 * shoulder * math.sin(phase + phi * 1.7)
                pos = center + rotation @ local
                tip_t = _clamp01(pos.z / max(0.12, max_h))
                self._push_v(pos, (u, v), (uv2_x, tip_t), (ao_i, anat_tag, wart_mask, organ_id))
        cols = slices + 1
        for i in range(stacks):
            for j in range(slices):
                a = start_idx + i * cols + j
                b = a + 1
                d_idx = start_idx + (i + 1) * cols + j
                e = d_idx + 1
                # Outward-facing CCW winding: (d_idx - a) x (b - a) points radially outward
                self.faces.append((a, d_idx, e, b))

    def add_calyx_and_pod(
        self,
        anchor: Vector,
        organ_pos: Vector,
        rx: float,
        ry: float,
        rz: float,
        pedicel_r: float = 0.004,
        sepals: int = 5,
        flute_freq: int = 6,
        flute_amp: float = 0.16,
        wart_mask: float = 0.65,
        uv2_x_organ: float = 2.0,
        seed: int = 1,
        max_h: float = 1.0,
    ):
        """Curved swollen pedicel + flared calyx sepal teeth clasping a sculpted pod/bladder/capsule."""
        delta = organ_pos - anchor
        axis = delta.normalized() if delta.length_squared > 1e-8 else Vector((0.0, 0.0, 1.0))
        # Subtle organic arch in the pedicel
        perp = axis.cross(Vector((0.0, 0.0, 1.0)))
        if perp.length < 1e-4:
            perp = Vector((1.0, 0.0, 0.0))
        perp.normalize()
        calyx_base = organ_pos - axis * min(rz * 0.86, delta.length * 0.88)
        neck_span = (calyx_base - anchor).length
        mid = anchor.lerp(calyx_base, 0.50) + perp * (neck_span * 0.20 * math.sin(seed * 2.1))
        r_cup = max(pedicel_r * 1.6, min(rx, ry) * 0.58)
        self.add_tube(
            [anchor, mid, calyx_base, calyx_base + axis * (rz * 0.18)],
            [pedicel_r * 1.45, pedicel_r * 0.88, max(pedicel_r * 1.5, r_cup * 0.48), r_cup * 1.03],
            sides=max(8, sepals * 2),
            uv2_x=1.0,
            max_h=max_h,
            closed_tip_bud=False,
            collar_exit_q=0.10,
            anat_tag=0.30,
            wart_mask=0.55,
            base_ao=0.28,
            seed=seed,
        )
        # Flared calyx sepal teeth clasping the base of the pod
        ref = Vector((0.0, 0.0, 1.0)) if abs(axis.z) < 0.90 else Vector((1.0, 0.0, 0.0))
        u_ax = ref.cross(axis).normalized()
        v_ax = axis.cross(u_ax).normalized()
        organ_id = _sub_id(seed * 13 + 7)
        sepal_len = max(rz * 0.72, 0.012)
        for s in range(sepals):
            ang = (s / sepals) * math.tau + (seed * 0.7)
            rad_d = (u_ax * math.cos(ang) + v_ax * math.sin(ang)).normalized()
            tang = axis.cross(rad_d).normalized()
            sb = calyx_base + rad_d * (r_cup * 0.38)
            sm = calyx_base + rad_d * (r_cup * 1.21) + axis * (sepal_len * 0.42)
            st = calyx_base + rad_d * (r_cup * (1.35 + 0.16 * math.sin(ang * 3.0))) + axis * (sepal_len * (0.82 + 0.18 * math.cos(ang * 2.0)))
            hw = r_cup * 0.42
            v0 = self._push_v(sb - tang * hw, (0.0, 0.0), (1.0, _clamp01(sb.z / max_h)), (0.24, 0.75, 0.60, organ_id))
            v1 = self._push_v(sb + tang * hw, (1.0, 0.0), (1.0, _clamp01(sb.z / max_h)), (0.24, 0.75, 0.60, organ_id))
            v2 = self._push_v(sm + tang * (hw * 0.62), (1.0, 0.5), (1.0, _clamp01(sm.z / max_h)), (0.55, 0.75, 0.55, organ_id))
            v3 = self._push_v(sm - tang * (hw * 0.62), (0.0, 0.5), (1.0, _clamp01(sm.z / max_h)), (0.55, 0.75, 0.55, organ_id))
            v4 = self._push_v(st, (0.5, 1.0), (1.0, _clamp01(st.z / max_h)), (0.85, 0.75, 0.45, organ_id))
            self.faces.append((v0, v1, v2, v3))
            self.faces.append((v3, v2, v4))

        self.add_sculpted_organ(
            organ_pos,
            rx,
            ry,
            rz,
            flute_freq=flute_freq,
            flute_amp=flute_amp,
            taper_top=0.30,
            taper_bot=-0.12,
            seed=seed + 3,
            uv2_x=uv2_x_organ,
            anat_tag=1.0,
            wart_mask=wart_mask,
            base_ao=0.32,
            max_h=max_h,
            stacks=9,
            slices=12,
            axis=axis,
        )

    def add_pedicel_organ(
        self,
        anchor: Vector,
        organ_pos: Vector,
        rx: float,
        ry: float,
        rz: float,
        pedicel_r: float = 0.004,
        seed: int = 1,
        max_h: float = 1.0,
    ):
        """Backward-compatible wrapper routing through calyx + sculpted pod."""
        self.add_calyx_and_pod(anchor, organ_pos, rx, ry, rz, pedicel_r=pedicel_r, sepals=4, seed=seed, max_h=max_h)

    def add_fungal_cap_and_gills(
        self,
        stipe_top: Vector,
        cap_radius: float,
        cap_height: float,
        tilt_vec: Vector,
        stipe_r: float = 0.015,
        lobes: int = 9,
        segs: int = 32,
        gills: int = 28,
        seed: int = 1,
        max_h: float = 1.0,
    ):
        """32-segment asymmetric wavy/split fungal cap + underside gills + continuous flared stipe junction."""
        rng = random.Random(seed * 53 + 11)
        ph = rng.uniform(0.0, math.tau)
        organ_id = _sub_id(seed * 19 + 5)

        up = (Vector((0.0, 0.0, 1.0)) + tilt_vec).normalized()
        ref = Vector((1.0, 0.0, 0.0)) if abs(up.x) < 0.9 else Vector((0.0, 1.0, 0.0))
        u_ax = ref.cross(up).normalized()
        v_ax = up.cross(u_ax).normalized()

        # Upper dome surface (rings from apex to wavy margin)
        rings = 7
        top_start = len(self.verts)
        rim_pts: list[Vector] = []
        for r in range(rings + 1):
            rt = r / rings
            for s in range(segs):
                ang = (s / segs) * math.tau
                wave = 1.0 + 0.11 * math.sin(ang * lobes + ph) * (rt ** 1.3) + 0.06 * math.cos(ang * (lobes + 4) - ph * 1.4) * rt
                split = 1.0 - 0.14 * math.exp(-(((ang - (ph % math.tau)) / 0.14) ** 2)) * (rt ** 2)
                rr = cap_radius * rt * wave * split
                # Bell-like parabolic dome with subtle umbo peak
                z_local = cap_height * (math.cos(rt * math.pi * 0.52) + 0.14 * math.exp(-((rt * 4.5) ** 2))) - 0.012 * cap_height * math.sin(ang * 5.0 + ph) * rt
                pos = stipe_top + (u_ax * math.cos(ang) + v_ax * math.sin(ang)) * rr + up * z_local
                if r == rings:
                    rim_pts.append(pos)
                u_tex = 0.5 + math.cos(ang) * 0.45 * rt
                v_tex = 0.5 + math.sin(ang) * 0.45 * rt
                ao_c = 0.72 + 0.28 * (1.0 - rt * 0.3)
                self._push_v(pos, (u_tex, v_tex), (0.0, _clamp01(pos.z / max_h)), (ao_c, 1.0, 0.65 * (1.0 - 0.4 * rt), organ_id))

        for r in range(rings):
            for s in range(segs):
                sn = (s + 1) % segs
                a = top_start + r * segs + s
                b = top_start + r * segs + sn
                c = top_start + (r + 1) * segs + sn
                d = top_start + (r + 1) * segs + s
                # Outward upward-facing CCW winding
                self.faces.append((a, d, c, b))

        # Underside hymenium / concave gill cavity meeting flared stipe junction smoothly
        under_rings = 4
        under_start = len(self.verts)
        for r in range(under_rings + 1):
            rt = r / under_rings  # 0 at stipe neck -> 1 at cap margin
            for s in range(segs):
                ang = (s / segs) * math.tau
                if r == under_rings:
                    pos = rim_pts[s]
                else:
                    neck_p = stipe_top + (u_ax * math.cos(ang) + v_ax * math.sin(ang)) * (stipe_r * 1.25) - up * (cap_height * 0.18)
                    pos = neck_p.lerp(rim_pts[s], rt) + up * (cap_height * 0.28 * math.sin(rt * math.pi))
                # Deep under-cap AO darkening near stipe junction
                ao_u = 0.24 + 0.52 * rt
                self._push_v(pos, (s / segs * 2.0, rt), (0.0, _clamp01(pos.z / max_h)), (ao_u, 0.75, 0.30, organ_id))

        for r in range(under_rings):
            for s in range(segs):
                sn = (s + 1) % segs
                a = under_start + r * segs + s
                b = under_start + r * segs + sn
                c = under_start + (r + 1) * segs + sn
                d = under_start + (r + 1) * segs + s
                # Outward downward-facing CCW winding beneath cap
                self.faces.append((a, b, c, d))

        # Sculpted radial gill blades beneath the cap
        for g in range(gills):
            ang = (g / gills) * math.tau
            rad_d = (u_ax * math.cos(ang) + v_ax * math.sin(ang)).normalized()
            p_in_top = stipe_top + rad_d * (stipe_r * 1.15) + up * (cap_height * 0.18)
            p_in_bot = stipe_top + rad_d * (stipe_r * 1.15) - up * (cap_height * 0.08)
            rim_idx = int((g / gills) * segs) % segs
            p_out = rim_pts[rim_idx]
            p_mid_bot = p_in_bot.lerp(p_out, 0.55) + up * (cap_height * 0.04)
            v0 = self._push_v(p_in_top, (0.0, 0.0), (0.0, _clamp01(p_in_top.z / max_h)), (0.22, 0.75, 0.2, organ_id))
            v1 = self._push_v(p_in_bot, (0.0, 1.0), (0.0, _clamp01(p_in_bot.z / max_h)), (0.28, 0.75, 0.2, organ_id))
            v2 = self._push_v(p_mid_bot, (0.5, 1.0), (0.0, _clamp01(p_mid_bot.z / max_h)), (0.45, 0.75, 0.2, organ_id))
            v3 = self._push_v(p_out, (1.0, 0.5), (0.0, _clamp01(p_out.z / max_h)), (0.72, 0.75, 0.2, organ_id))
            self.faces.append((v0, v1, v2, v3))

        return rim_pts

    def add_reticulated_veil(
        self,
        cap_bottom: Vector,
        top_r: float,
        bot_r: float,
        height: float,
        rings: int = 8,
        cols: int = 16,
        strut_r: float = 0.0032,
        seed: int = 1,
        max_h: float = 0.55,
    ):
        """Continuous 3D tubular organic polygonal lace-net (indusium) struts — ZERO missing-quad square holes!"""
        rng = random.Random(seed * 61 + 3)
        grid: list[list[Vector]] = []
        for r in range(rings + 1):
            rt = r / rings
            rad = top_r + (bot_r - top_r) * (rt ** 0.78)
            z = cap_bottom.z - rt * height
            row_pts: list[Vector] = []
            for c in range(cols):
                ang = ((c + (0.5 if r % 2 == 1 else 0.0)) / cols) * math.tau
                wave = 1.0 + 0.08 * math.sin(ang * 6.0 + rt * 5.0 + seed)
                jit_r = rng.uniform(-0.003, 0.003) * rt
                jit_z = rng.uniform(-0.004, 0.004) * rt
                row_pts.append(
                    Vector((
                        cap_bottom.x + math.cos(ang) * (rad * wave + jit_r),
                        cap_bottom.y + math.sin(ang) * (rad * wave + jit_r),
                        z + jit_z,
                    ))
                )
            grid.append(row_pts)

        # Connect alternating diagonal & horizontal lace struts as continuous 3D organic tubes
        for r in range(rings):
            rt = r / rings
            sr = strut_r * (1.15 - 0.35 * rt)
            for c in range(cols):
                p0 = grid[r][c]
                p_down_l = grid[r + 1][c]
                p_down_r = grid[r + 1][(c + 1) % cols] if r % 2 == 1 else grid[r + 1][(c - 1) % cols]
                # Diagonal struts forming true polygonal honeycomb lace apertures
                for p_dst in (p_down_l, p_down_r):
                    mid = p0.lerp(p_dst, 0.5)
                    # Slight outward billow
                    out_xy = Vector((mid.x - cap_bottom.x, mid.y - cap_bottom.y, 0.0))
                    if out_xy.length > 1e-4:
                        mid += out_xy.normalized() * 0.003
                    self.add_tube(
                        [p0, mid, p_dst],
                        [sr * 1.15, sr * 0.85, sr * 1.15],
                        sides=5,
                        uv2_x=2.0,
                        max_h=max_h,
                        closed_tip_bud=False,
                        organic=False,
                        subdivide=1,
                        anat_tag=1.0,
                        wart_mask=0.35,
                        base_ao=0.55 + 0.35 * rt,
                        tip_ao=0.65 + 0.30 * rt,
                        seed=seed + r * 31 + c,
                    )
                # Bottom scalloped rim link
                if r == rings - 1:
                    p_next = grid[r + 1][(c + 1) % cols]
                    self.add_tube(
                        [p_down_l, p_down_l.lerp(p_next, 0.5) + Vector((0, 0, -0.004)), p_next],
                        [sr, sr * 0.78, sr],
                        sides=5,
                        uv2_x=2.0,
                        max_h=max_h,
                        closed_tip_bud=False,
                        organic=False,
                        subdivide=1,
                        anat_tag=1.0,
                        wart_mask=0.30,
                        base_ao=0.78,
                        tip_ao=0.85,
                        seed=seed + 500 + c,
                    )

    def add_woody_bracket_conk(
        self,
        bark_pt: Vector,
        rad_x: float,
        rad_y: float,
        thick: float,
        yaw: float = 0.0,
        seed: int = 1,
        max_h: float = 0.45,
    ):
        """Thick tiered semicircular bracket conk with concentric growth ridges, beveled crusty margin, porous pale underside & bark-clasping pad."""
        rng = random.Random(seed * 43 + 7)
        ph = rng.uniform(0.0, math.tau)
        organ_id = _sub_id(seed * 23 + 3)

        rings = 6
        segs = 20
        top_start = len(self.verts)
        cy, sy = math.cos(yaw), math.sin(yaw)

        def rot_xy(x: float, y: float) -> Vector:
            return Vector((x * cy - y * sy, x * sy + y * cy, 0.0))

        # Top terraced surface (concentric growth ridges + scalloped margin)
        for r in range(rings + 1):
            rt = r / rings
            for s in range(segs + 1):
                st = s / segs  # 0..1 across semicircular arc (-pi/2 .. +pi/2)
                ang = (st - 0.5) * math.pi * 1.12
                scallop = 1.0 + 0.12 * math.sin(st * math.pi * 5.0 + ph) * (rt ** 1.4) + 0.06 * math.cos(st * math.pi * 9.0 - ph) * rt
                lx = math.cos(ang) * rad_x * rt * scallop
                ly = math.sin(ang) * rad_y * rt * scallop
                # Concentric growth terraces + rounded beveled lip at rt -> 1
                ridge = 0.22 * thick * math.sin(rt * math.pi * 5.5 + ph) * (1.0 - 0.4 * rt)
                z_top = thick * (1.0 - 0.72 * (rt ** 1.6)) + ridge
                pos = bark_pt + rot_xy(lx, ly) + Vector((0.0, 0.0, z_top))
                ao_v = 0.34 + 0.66 * min(1.0, rt * 1.6)
                self._push_v(pos, (st, rt), (0.0, _clamp01(pos.z / max_h)), (ao_v, 1.0, 0.75 * (1.0 - 0.3 * rt), organ_id))

        cols = segs + 1
        for r in range(rings):
            for s in range(segs):
                a = top_start + r * cols + s
                b = a + 1
                c = a + cols + 1
                d = a + cols
                # Outward upward-facing CCW winding
                self.faces.append((a, d, c, b))

        # Underside porous hymenium surface (recessed slightly, pale/shaded)
        bot_start = len(self.verts)
        for r in range(rings + 1):
            rt = r / rings
            for s in range(segs + 1):
                st = s / segs
                ang = (st - 0.5) * math.pi * 1.12
                scallop = 1.0 + 0.12 * math.sin(st * math.pi * 5.0 + ph) * (rt ** 1.4) + 0.06 * math.cos(st * math.pi * 9.0 - ph) * rt
                lx = math.cos(ang) * rad_x * rt * scallop
                ly = math.sin(ang) * rad_y * rt * scallop
                # Slightly concave underneath, meeting top rim at rt=1
                z_bot = thick * (0.28 * (rt ** 2) - 0.42 * (1.0 - rt)) if r < rings else thick * (1.0 - 0.72)
                pos = bark_pt + rot_xy(lx, ly) + Vector((0.0, 0.0, z_bot))
                ao_u = 0.24 + 0.45 * rt
                self._push_v(pos, (st, rt), (2.0, _clamp01(pos.z / max_h)), (ao_u, 0.75, 0.45, organ_id))

        for r in range(rings):
            for s in range(segs):
                a = bot_start + r * cols + s
                b = a + 1
                c = a + cols + 1
                d = a + cols
                # Outward downward-facing CCW winding
                self.faces.append((a, b, c, d))

    def add_armored_caudex(
        self,
        center: Vector,
        base_r: float,
        top_r: float,
        height: float,
        rows: int = 8,
        cols: int = 12,
        seed: int = 1,
        max_h: float = 0.75,
    ):
        """Overlapping diamond leaf-base armor scales with dark fibrous crevices for cycad caudex."""
        rng = random.Random(seed * 37 + 9)
        # Inner fibrous woody core
        self.add_tube(
            [center + Vector((0, 0, -0.025)), center + Vector((0, 0, height * 0.48)), center + Vector((0, 0, height))],
            [base_r * 1.05, (base_r + top_r) * 0.54, top_r * 0.88],
            sides=12,
            uv2_x=1.0,
            max_h=max_h,
            closed_tip_bud=False,
            anat_tag=0.55,
            wart_mask=0.80,
            base_ao=0.26,
            tip_ao=0.55,
            seed=seed,
        )
        # Helical overlapping diamond armor plates
        for r in range(rows):
            rt = (r + 0.5) / rows
            z = center.z + height * (0.06 + 0.88 * rt)
            rad = base_r * (1.0 - rt) + top_r * rt
            for c in range(cols):
                ang = ((c + (r % 2) * 0.5) / cols) * math.tau + rng.uniform(-0.06, 0.06)
                out = Vector((math.cos(ang), math.sin(ang), 0.0))
                tang = Vector((-math.sin(ang), math.cos(ang), 0.0))
                sw = (math.tau * rad / cols) * rng.uniform(0.52, 0.64)
                sh = (height / rows) * rng.uniform(0.65, 0.84)
                sc = center + out * (rad * 0.96) + Vector((0, 0, z - center.z))
                tip = sc + out * (rad * 0.24) + Vector((0, 0, sh * 0.24))
                top = sc + Vector((0, 0, sh))
                bot = sc - Vector((0, 0, sh * 0.85)) + out * (rad * 0.06)
                lft = sc - tang * sw
                rgt = sc + tang * sw
                sid = _sub_id(seed * 71 + r * 19 + c)
                vt = self._push_v(tip, (0.5, 0.5), (1.0, _clamp01(tip.z / max_h)), (0.95, 0.75, 0.90, sid))
                vp = self._push_v(top, (0.5, 1.0), (1.0, _clamp01(top.z / max_h)), (0.24, 0.55, 0.70, sid))
                vb = self._push_v(bot, (0.5, 0.0), (1.0, _clamp01(bot.z / max_h)), (0.28, 0.55, 0.75, sid))
                vl = self._push_v(lft, (0.0, 0.5), (1.0, _clamp01(lft.z / max_h)), (0.26, 0.55, 0.70, sid))
                vr = self._push_v(rgt, (1.0, 0.5), (1.0, _clamp01(rgt.z / max_h)), (0.26, 0.55, 0.70, sid))
                self.faces.append((vt, vp, vr))
                self.faces.append((vt, vr, vb))
                self.faces.append((vt, vb, vl))
                self.faces.append((vt, vl, vp))

    def add_cratered_gall(
        self,
        stem_pos: Vector,
        out_dir: Vector,
        radius: float,
        seed: int = 1,
        max_h: float = 1.4,
    ):
        """Irregular multi-lobed dimpled woody gall fused to stem via flared callus collar."""
        rng = random.Random(seed * 47 + 3)
        od = out_dir.normalized()
        # Flared woody callus collar hugging the stem junction
        gall_c = stem_pos + od * (radius * 0.72)
        self.add_tube(
            [stem_pos - od * (radius * 0.25), stem_pos + od * (radius * 0.28), gall_c],
            [radius * 0.56, radius * 0.68, radius * 0.42],
            sides=8,
            uv2_x=1.0,
            max_h=max_h,
            closed_tip_bud=False,
            anat_tag=0.75,
            wart_mask=0.95,
            base_ao=0.24,
            tip_ao=0.60,
            seed=seed,
        )
        # Main dimpled/cratered multi-lobed spongy gall body
        ph = rng.uniform(0.0, math.tau)
        organ_id = _sub_id(seed * 17 + 9)
        stacks, slices = 10, 14
        start_idx = len(self.verts)
        craters = [Vector((rng.uniform(-1, 1), rng.uniform(-1, 1), rng.uniform(-1, 1))).normalized() for _ in range(5)]
        for i in range(stacks + 1):
            t = i / stacks
            phi = math.pi * t
            for j in range(slices + 1):
                u = j / slices
                th = math.tau * u
                unit = Vector((math.sin(phi) * math.cos(th), math.sin(phi) * math.sin(th), math.cos(phi)))
                lobe = 1.0 + 0.16 * math.sin(th * 3.0 + ph) * math.sin(phi) + 0.11 * math.cos(phi * 4.0 - th * 2.0 + ph)
                crater_dip = 0.0
                for cr in craters:
                    d = unit.dot(cr)
                    if d > 0.78:
                        c_t = (d - 0.78) / 0.22
                        # Raised crater lip + recessed spongy dimple center
                        crater_dip += 0.12 * math.sin(c_t * math.pi) - 0.24 * (c_t ** 2)
                rr = radius * max(0.45, lobe + crater_dip)
                pos = gall_c + unit * rr
                ao_g = 0.30 if crater_dip < -0.08 else (0.50 + 0.48 * max(0.0, unit.dot(od) * 0.5 + 0.5))
                self._push_v(pos, (u, 1.0 - t), (2.0, _clamp01(pos.z / max_h)), (ao_g, 1.0, 0.95, organ_id))
        cols = slices + 1
        for i in range(stacks):
            for j in range(slices):
                a = start_idx + i * cols + j
                b = a + 1
                d_idx = a + cols
                e = d_idx + 1
                # Outward-facing CCW winding
                self.faces.append((a, d_idx, e, b))

    def add_scaly_spikelet(
        self,
        base: Vector,
        axis: Vector,
        length: float,
        radius: float,
        scales: int = 8,
        seed: int = 1,
        max_h: float = 0.8,
    ):
        """Layered overlapping glume bracts & seed spikelets for sedges, reeds, horsetails & rushes."""
        ax = axis.normalized()
        ref = Vector((0.0, 0.0, 1.0)) if abs(ax.z) < 0.90 else Vector((1.0, 0.0, 0.0))
        u_ax = ref.cross(ax).normalized()
        v_ax = ax.cross(u_ax).normalized()
        organ_id = _sub_id(seed * 31 + 11)

        # Tapered inner rachis core
        self.add_tube(
            [base, base + ax * (length * 0.5), base + ax * length],
            [radius * 0.45, radius * 0.55, radius * 0.16],
            sides=6,
            uv2_x=2.0,
            max_h=max_h,
            closed_tip_bud=True,
            anat_tag=1.0,
            wart_mask=0.55,
            base_ao=0.32,
            seed=seed,
        )
        # Overlapping scaly glume bracts spiraling up the spikelet
        for k in range(scales):
            qt = k / max(1, scales - 1)
            ang = k * 2.3999632 + seed
            rad_d = (u_ax * math.cos(ang) + v_ax * math.sin(ang)).normalized()
            tang = ax.cross(rad_d).normalized()
            profile = math.sin(math.pi * (0.12 + 0.82 * qt))
            r_loc = radius * (0.45 + 0.85 * profile)
            sb = base + ax * (length * qt * 0.82)
            sm = sb + ax * (length * 0.22) + rad_d * r_loc
            st = sb + ax * (length * 0.40) + rad_d * (r_loc * 0.55)
            hw = r_loc * 0.65
            v0 = self._push_v(sb - tang * hw * 0.6, (0.0, 0.0), (2.0, _clamp01(sb.z / max_h)), (0.28, 0.75, 0.60, organ_id))
            v1 = self._push_v(sb + tang * hw * 0.6, (1.0, 0.0), (2.0, _clamp01(sb.z / max_h)), (0.28, 0.75, 0.60, organ_id))
            v2 = self._push_v(sm + tang * hw, (1.0, 0.5), (2.0, _clamp01(sm.z / max_h)), (0.72, 1.0, 0.65, organ_id))
            v3 = self._push_v(sm - tang * hw, (0.0, 0.5), (2.0, _clamp01(sm.z / max_h)), (0.72, 1.0, 0.65, organ_id))
            v4 = self._push_v(st, (0.5, 1.0), (2.0, _clamp01(st.z / max_h)), (0.95, 1.0, 0.55, organ_id))
            self.faces.append((v0, v1, v2, v3))
            self.faces.append((v3, v2, v4))

    def add_rhizome_and_fiddlehead(
        self,
        center: Vector,
        n_fiddleheads: int = 3,
        seed: int = 1,
        max_h: float = 0.60,
    ):
        """Scaly soil-tucked fern rhizome + tightly coiled spiral crosier fiddleheads."""
        rng = random.Random(seed * 59 + 17)
        # Soil-tucked scaly creeping rhizome crown plunging cleanly into slopes
        self.add_root_crown(center, r_collar=0.038, n_roots=5, spread=0.072, root_h=0.026, sink_z=-0.085, seed=seed, max_h=max_h)
        # Tightly coiled Archimedean-spiral crosier fiddleheads emerging from center
        for f in range(n_fiddleheads):
            ang = (f / max(1, n_fiddleheads)) * math.tau + rng.uniform(-0.35, 0.35)
            out = Vector((math.cos(ang), math.sin(ang), 0.0))
            stem_h = rng.uniform(0.085, 0.145)
            pts: list[Vector] = []
            rads: list[float] = []
            # Ascending hairy stipe
            for k in range(6):
                t = k / 5.0
                p = center + out * (0.012 + 0.026 * t) + Vector((0, 0, 0.015 + stem_h * t))
                pts.append(p)
                rads.append(0.0085 * (1.0 - 0.35 * t))
            # Tight inward spiral crosier coil at top (1.55 turns)
            coil_c = pts[-1] + out * 0.018
            coil_r0 = 0.022
            for k in range(1, 14):
                u = k / 13.0
                theta = math.pi - u * math.tau * 1.45
                rr = coil_r0 * (1.0 - 0.76 * u)
                p = coil_c + out * (math.cos(theta) * rr) + Vector((0, 0, math.sin(theta) * rr))
                pts.append(p)
                rads.append(max(0.0018, 0.0056 * (1.0 - 0.68 * u)))
            self.add_tube(
                pts,
                rads,
                sides=6,
                uv2_x=1.0,
                max_h=max_h,
                closed_tip_bud=True,
                subdivide=1,
                collar_exit_q=0.08,
                anat_tag=0.75,
                wart_mask=0.82,
                base_ao=0.30,
                seed=seed * 19 + f,
            )

    def add_ruffled_cushion(
        self,
        center: Vector,
        radius: float,
        height: float,
        lobes: int = 7,
        segs: int = 20,
        seed: int = 1,
        uv2_x: float = 0.0,
        anat_tag: float = 0.0,
        wart_mask: float = 0.55,
        max_h: float = 1.0,
        curve_bark_r: float = 0.0,
    ):
        """Organic multi-lobed cushion/thallus with planar UVs and optional bark-wrap curvature."""
        rng = random.Random(seed)
        ph = rng.uniform(0.0, math.tau)
        organ_id = _sub_id(seed * 13 + 2)
        start_idx = len(self.verts)
        rings = 6
        for r in range(rings + 1):
            rt = r / rings
            for s in range(segs):
                ang = (s / segs) * math.tau
                wave = 1.0 + 0.20 * math.sin(ang * lobes + ph) * rt + 0.10 * math.cos(ang * (lobes + 3) - ph) * rt
                x = math.cos(ang) * radius * rt * wave
                y = math.sin(ang) * radius * rt * wave
                z = height * math.cos(rt * math.pi * 0.5) * (0.78 + 0.22 * math.sin(ang * 3.0 + ph) + 0.12 * math.cos(rt * 9.0 + ang * 2.0))
                if curve_bark_r > 0.01:
                    # Gently curve cushion downward around cylindrical bark surface so outer edges hug trunk
                    z -= (x * x) / (2.0 * curve_bark_r)
                pos = center + Vector((x, y, z))
                tip_t = _clamp01(pos.z / max(0.12, max_h))
                ao_c = 0.38 + 0.62 * math.cos(rt * math.pi * 0.42)
                self._push_v(
                    pos,
                    (0.5 + x / max(0.04, radius * 2.2), 0.5 + y / max(0.04, radius * 2.2)),
                    (uv2_x, tip_t),
                    (ao_c, anat_tag, wart_mask, organ_id),
                )
        for r in range(rings):
            for s in range(segs):
                sn = (s + 1) % segs
                a = start_idx + r * segs + s
                b = start_idx + r * segs + sn
                c = start_idx + (r + 1) * segs + sn
                d = start_idx + (r + 1) * segs + s
                # Outward upward-facing CCW winding
                self.faces.append((a, d, c, b))

    def finish_and_export(self, out_path: Path):
        clear_scene()
        mesh = bpy.data.meshes.new(self.name)
        mesh.from_pydata(self.verts, [], self.faces)
        for p in mesh.polygons:
            p.use_smooth = True
        mesh.update()

        uv1 = mesh.uv_layers.new(name="UVMap")
        uv2 = mesh.uv_layers.new(name="GrowthUV")
        col_attr = mesh.color_attributes.new(name="Col", type="FLOAT_COLOR", domain="CORNER")
        mesh.color_attributes.active_color_index = 0

        for poly in mesh.polygons:
            seam = self.uv_seams.get(poly.index)
            for corner, li in enumerate(poly.loop_indices):
                vid = mesh.loops[li].vertex_index
                u, v = self.uv1[vid]
                if seam is not None and corner in seam[1]:
                    u = seam[0]
                uv1.data[li].uv = (u, v)
                uv2.data[li].uv = self.uv2[vid]
                col_attr.data[li].color = self.col[vid]

        obj = bpy.data.objects.new(self.name, mesh)
        bpy.context.collection.objects.link(obj)
        export_glb(obj, out_path)


def _export_flora(b: MeshBuilder, species_id: str, stage: int, variant: int):
    sp_dir = OUT_DIR / species_id
    if stage == 1:
        b.finish_and_export(sp_dir / "stage1.glb")
    else:
        v_path = sp_dir / f"stage2_v{variant}.glb"
        b.finish_and_export(v_path)
        if variant == 0:
            dst = sp_dir / "stage2.glb"
            tmp = sp_dir / ".tmp_stage2.glb"
            data = v_path.read_bytes()
            for attempt in range(5):
                try:
                    tmp.write_bytes(data)
                    os.replace(str(tmp), str(dst))
                    break
                except OSError:
                    if attempt == 4:
                        raise
                    time.sleep(0.2)


# ======================================================================
# WAVE 1 UNIFIED FLORA (7 Species)
# ======================================================================
def build_silt_umbrella_fern(stage: int, variant: int = 0):
    rng = random.Random(1100 + stage * 37 + variant * 131)
    b = MeshBuilder(f"silt_umbrella_fern_s{stage}_v{variant}", botanical=True)
    frond_count = 4 if stage == 1 else (8 + variant)
    frond_len = (0.36 if stage == 1 else 0.56) * rng.uniform(0.92, 1.08)
    max_h = 0.58

    # Scaly soil-tucked fern rhizome + coiled crosier fiddleheads (replaces floating grey ball!)
    b.add_rhizome_and_fiddlehead(Vector((0, 0, 0.0)), n_fiddleheads=2 if stage == 1 else (2 + variant % 2), seed=11 + variant, max_h=max_h)

    for i in range(frond_count):
        ang = (i / frond_count) * math.tau + rng.uniform(-0.18, 0.18)
        pitch = rng.uniform(0.56, 0.88) if stage == 1 else rng.uniform(0.42, 0.80)
        l = frond_len * rng.uniform(0.84, 1.14)
        # Ribbed arched petiole stipe feeding cleanly into frond base
        p0 = Vector((math.cos(ang) * 0.015, math.sin(ang) * 0.015, 0.018))
        p1 = p0 + Vector((math.cos(ang) * 0.06, math.sin(ang) * 0.06, 0.075))
        b.add_tube([p0, p1], [0.008, 0.0045], sides=6, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, collar_exit_q=0.12, rib_freq=4, rib_amp=0.10, anat_tag=0.30, wart_mask=0.55, seed=i + variant * 17)
        d = Vector((math.cos(ang) * math.cos(pitch), math.sin(ang) * math.cos(pitch), math.sin(pitch)))
        b.add_textured_card(
            base=p1 - d * 0.012,
            direction=d,
            up_hint=Vector((0.0, 0.0, 1.0)),
            length=l,
            half_width=l * 0.34,
            long_segs=10,
            across_segs=4,
            camber=0.18,
            midrib_fold=-0.16,
            droop=0.22,
            roll=rng.uniform(-0.16, 0.16),
            uv2_x=0.0,
            max_h=max_h,
            sub_id=_sub_id(i + variant * 11),
        )
    _export_flora(b, "silt_umbrella_fern", stage, variant)


def build_bladder_gourd_shrub(stage: int, variant: int = 0):
    rng = random.Random(2200 + stage * 41 + variant * 137)
    b = MeshBuilder(f"bladder_gourd_shrub_s{stage}_v{variant}", botanical=True)
    max_h = 1.48

    # Gnarled woody root crown diving -0.025m into soil (ZERO floating crab-leg roots!)
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.056 if stage == 2 else 0.032, n_roots=5 + (variant % 2), spread=0.20 if stage == 2 else 0.12, root_h=0.14 if stage == 2 else 0.08, sink_z=-0.028, seed=22 + variant, max_h=max_h)

    stems = 3 if stage == 1 else (5 + variant % 3)
    for s in range(stems):
        a = (s / stems) * math.tau + rng.uniform(-0.28, 0.28)
        h = (0.52 if stage == 1 else 1.24) * rng.uniform(0.82, 1.12)
        pts = [
            Vector((math.cos(a) * 0.018, math.sin(a) * 0.018, 0.05)),
            Vector((math.cos(a) * 0.10, math.sin(a) * 0.10, h * 0.28)),
            Vector((math.cos(a + 0.20 * (1 if s % 2 == 0 else -1)) * 0.20, math.sin(a + 0.20 * (1 if s % 2 == 0 else -1)) * 0.20, h * 0.56)),
            Vector((math.cos(a - 0.10) * 0.28, math.sin(a - 0.10) * 0.28, h * 0.80)),
            Vector((math.cos(a + 0.06) * 0.34, math.sin(a + 0.06) * 0.34, h)),
        ]
        stem_rads = [0.032 if stage == 2 else 0.018, 0.023, 0.015, 0.009, 0.0028]
        # Evaluate exact Catmull-Rom stem spline so twig bases seat cleanly on actual stem geometry
        cr_stem_pts, _ = _catmull_rom(pts, stem_rads, 2)
        b.add_tube(
            pts,
            stem_rads,
            sides=8,
            uv2_x=1.0,
            max_h=max_h,
            closed_tip_bud=False,
            collar_exit_q=0.08,
            nodes=[(0.30, 1.22, "scar"), (0.58, 1.20, "scar"), (0.80, 1.16, "bud")],
            surface_warts=3 if stage == 2 else 1,
            anat_tag=0.55,
            wart_mask=0.80,
            seed=s * 13 + variant * 29,
        )
        # Crown main stem tip with a terminal leaf pair so zero bare stem stub pokes above foliage
        stem_tip_d = (pts[-1] - pts[-2]).normalized()
        for tlf in (-1, 1):
            tla = a + tlf * 0.52
            tp_end = pts[-1] + (stem_tip_d * 0.55 + Vector((math.cos(tla) * 0.45, math.sin(tla) * 0.45, 0.35))).normalized() * 0.024
            b.add_tube([pts[-1], tp_end], [0.0022, 0.0011], sides=5, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, organic=False, subdivide=1, anat_tag=0.30, wart_mask=0.25, base_ao=0.58, seed=s * 97 + tlf)
            b.add_textured_card(tp_end, Vector((math.cos(tla), math.sin(tla), 0.24)).normalized(), Vector((0, 0, 1)), 0.125, 0.060, long_segs=5, across_segs=3, camber=0.09, midrib_fold=0.10, droop=0.07, roll=rng.uniform(-0.18, 0.18), uv2_x=0.0, max_h=max_h, sub_id=_sub_id(s * 83 + tlf))

        twigs = 4 if stage == 1 else 7
        for tw in range(twigs):
            t_frac = 0.26 + 0.68 * (tw / max(1, twigs - 1))
            s_f = t_frac * (len(cr_stem_pts) - 1)
            s_i = min(len(cr_stem_pts) - 2, int(s_f))
            origin = cr_stem_pts[s_i].lerp(cr_stem_pts[s_i + 1], s_f - s_i)
            ta = a + (1 if tw % 2 == 0 else -1) * rng.uniform(0.62, 1.38)
            tl = rng.uniform(0.19, 0.34) * (0.65 if stage == 1 else 1.0)
            t_mid = origin + Vector((math.cos(ta) * tl * 0.52, math.sin(ta) * tl * 0.52, tl * 0.20))
            t_end = origin + Vector((math.cos(ta) * tl, math.sin(ta) * tl, tl * rng.uniform(0.14, 0.40)))
            tw_rads = [0.0085, 0.0050, 0.0016]
            # Exact Catmull-Rom twig curve matching add_tube (subdivide=2) so petioles sit STRICTLY ABOVE/BESIDE actual twig wood!
            cr_tw_pts, cr_tw_rads = _catmull_rom([origin, t_mid, t_end], tw_rads, 2)
            b.add_tube([origin, t_mid, t_end], tw_rads, sides=6, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, collar_exit_q=0.10, anat_tag=0.55, wart_mask=0.58, base_ao=0.58, seed=s * 41 + tw + variant * 7)

            n_leaves = 3 if stage == 1 else 5
            twig_end_dir = (cr_tw_pts[-1] - cr_tw_pts[-2]).normalized()
            for lf in range(n_leaves):
                is_terminal = (lf == n_leaves - 1)
                if is_terminal:
                    # Terminal leaf attaches cleanly PAST t_end via a fine ascending petiole
                    pet_start = cr_tw_pts[-1]
                    la = ta + rng.uniform(-0.20, 0.20)
                    pet_dir = (twig_end_dir * 0.68 + Vector((math.cos(la) * 0.32, math.sin(la) * 0.32, 0.42))).normalized()
                    pet_end = pet_start + pet_dir * 0.028
                    ldir = Vector((math.cos(la), math.sin(la), rng.uniform(0.14, 0.34))).normalized()
                else:
                    # Sample exact Catmull-Rom twig centerline + radius so leaf blade clears twig top cleanly (ZERO piercing!)
                    u = 0.26 + 0.60 * (lf / max(1, n_leaves - 2))
                    tf = u * (len(cr_tw_pts) - 1)
                    ti = min(len(cr_tw_pts) - 2, int(tf))
                    q_pos = cr_tw_pts[ti].lerp(cr_tw_pts[ti + 1], tf - ti)
                    twig_r = cr_tw_rads[ti] * (1.0 - (tf - ti)) + cr_tw_rads[ti + 1] * (tf - ti)
                    side = 1 if (lf + tw) % 2 == 0 else -1
                    la = ta + side * rng.uniform(0.95, 1.42)
                    pet_start = q_pos + Vector((math.cos(la) * twig_r * 0.80, math.sin(la) * twig_r * 0.80, twig_r * 0.90))
                    pet_end = pet_start + Vector((math.cos(la) * 0.032, math.sin(la) * 0.032, 0.022))
                    ldir = Vector((math.cos(la), math.sin(la), rng.uniform(0.14, 0.34))).normalized()
                b.add_tube([pet_start, pet_end], [0.0020, 0.0011], sides=5, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, organic=False, subdivide=1, anat_tag=0.30, wart_mask=0.25, base_ao=0.58, seed=s * 61 + tw * 11 + lf)
                llen = rng.uniform(0.115, 0.170)
                b.add_textured_card(pet_end, ldir, Vector((0, 0, 1)), llen, llen * 0.48, long_segs=5, across_segs=3, camber=0.09, midrib_fold=0.11, droop=0.07, roll=rng.uniform(-0.20, 0.20), uv2_x=0.0, max_h=max_h, sub_id=_sub_id(s * 53 + tw * 7 + lf))

            # Calyx-clasped ribbed bladder gourds in stage 2
            if stage == 2 and (tw + variant) % 2 == 1:
                pod_anchor = cr_tw_pts[len(cr_tw_pts) // 2]
                pod_center = pod_anchor - Vector((0.0, 0.0, 0.068))
                b.add_calyx_and_pod(pod_anchor, pod_center, 0.042, 0.042, 0.062, pedicel_r=0.0030, sepals=5, flute_freq=6, flute_amp=0.18, wart_mask=0.55, seed=s * 71 + tw + variant * 19, max_h=max_h)

    _export_flora(b, "bladder_gourd_shrub", stage, variant)


def build_cleft_ear_herb(stage: int, variant: int = 0):
    rng = random.Random(3300 + stage * 31 + variant * 113)
    b = MeshBuilder(f"cleft_ear_herb_s{stage}_v{variant}", botanical=True)
    leaves = 4 if stage == 1 else (8 + variant)
    max_h = 0.20
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.022, n_roots=4, spread=0.055, root_h=0.022, sink_z=-0.020, seed=33 + variant, max_h=max_h)
    for i in range(leaves):
        ang = (i / leaves) * math.tau + rng.uniform(-0.24, 0.24)
        l = (0.09 if stage == 1 else 0.14) * rng.uniform(0.82, 1.18)
        h = rng.uniform(0.05, 0.12)
        pet_top = Vector((math.cos(ang) * l * 0.36, math.sin(ang) * l * 0.36, h))
        b.add_tube([Vector((0, 0, 0.006)), pet_top * 0.5 + Vector((0, 0, 0.022)), pet_top], [0.0045, 0.0032, 0.0022], sides=5, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, collar_exit_q=0.14, anat_tag=0.30, wart_mask=0.40, seed=i + variant * 13)
        ldir = Vector((math.cos(ang), math.sin(ang), rng.uniform(-0.08, 0.20))).normalized()
        b.add_textured_card(pet_top + Vector((0, 0, 0.004)), ldir, Vector((0, 0, 1)), l, l * 0.55, long_segs=5, across_segs=4, camber=0.08, midrib_fold=0.10, droop=0.16, roll=rng.uniform(-0.18, 0.18), uv2_x=0.0, max_h=max_h, sub_id=_sub_id(i + variant * 7))
    if stage == 2:
        for f in range(2 + variant % 2):
            fa = f * 2.1 + 0.5 + variant * 0.6
            anc = Vector((math.cos(fa) * 0.015, math.sin(fa) * 0.015, 0.014))
            b.add_calyx_and_pod(anc, Vector((math.cos(fa) * 0.052, math.sin(fa) * 0.052, 0.044)), 0.014, 0.014, 0.020, pedicel_r=0.0024, sepals=4, seed=f + variant * 19, max_h=max_h)
    _export_flora(b, "cleft_ear_herb", stage, variant)


def build_wire_stitch_runner(stage: int, variant: int = 0):
    rng = random.Random(4400 + stage * 29 + variant * 107)
    b = MeshBuilder(f"wire_stitch_runner_s{stage}_v{variant}", botanical=True)
    runners = 2 if stage == 1 else (4 + variant % 2)
    max_h = 0.12
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.016, n_roots=4, spread=0.042, root_h=0.016, sink_z=-0.018, seed=44 + variant, max_h=max_h)
    for r in range(runners):
        ang = (r / runners) * math.tau + rng.uniform(-0.25, 0.25)
        nodes = 5 if stage == 1 else 9
        pts = [Vector((0.0, 0.0, 0.008))]
        rads = [0.0052]
        for n in range(1, nodes + 1):
            t = n / nodes
            a_step = ang + math.sin(n * 0.85 + r + variant) * 0.28
            dist = n * 0.048
            pts.append(Vector((math.cos(a_step) * dist, math.sin(a_step) * dist, 0.012 + 0.006 * math.sin(n * 0.7))))
            rads.append(max(0.0014, 0.0052 * (1.0 - 0.74 * t)))
        b.add_tube(pts, rads, sides=6, uv2_x=1.0, max_h=max_h, subdivide=2, collar_exit_q=0.08, nodes=[(0.30, 1.35, "scar"), (0.56, 1.32, "scar"), (0.80, 1.28, "bud")], anat_tag=0.55, wart_mask=0.65, seed=r + variant * 17)

        for n in range(2, len(pts) - 1, 2):
            node_p = pts[n]
            # Ground-anchoring nodal rootlet diving into soil
            b.add_tube([node_p, node_p + Vector((0.0, 0.0, -0.022))], [0.0030, 0.0010], sides=5, uv2_x=1.0, max_h=max_h, collar_exit_q=0.14, anat_tag=0.75, wart_mask=0.55, base_ao=0.30, seed=r * 19 + n)
            tan = (pts[n] - pts[n - 1]).normalized()
            side = Vector((-tan.y, tan.x, 0.0)).normalized()
            for sign in (-1.0, 1.0):
                pet_end = node_p + side * (sign * 0.014) + Vector((0, 0, 0.008))
                b.add_tube([node_p, pet_end], [0.0024, 0.0014], sides=4, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, anat_tag=0.30, seed=r * 31 + n + int(sign + 2))
                ldir = (side * sign + tan * 0.25 + Vector((0, 0, 0.24))).normalized()
                b.add_textured_card(pet_end, ldir, Vector((0, 0, 1)), 0.052, 0.026, long_segs=4, across_segs=3, camber=0.08, midrib_fold=0.10, droop=0.06, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(r * 23 + n + int(sign + 2)))
    _export_flora(b, "wire_stitch_runner", stage, variant)


def build_calcifying_drip_moss(stage: int, variant: int = 0):
    rng = random.Random(5500 + stage * 43 + variant * 127)
    b = MeshBuilder(f"calcifying_drip_moss_s{stage}_v{variant}", botanical=True)
    domes = 4 if stage == 1 else (8 + variant)
    max_h = 0.12
    for d in range(domes):
        rad = (0.068 if d == 0 else rng.uniform(0.032, 0.058)) * (0.74 if stage == 1 else 1.0)
        ang = d * 2.3999 + variant * 0.7
        ox = 0.0 if d == 0 else math.cos(ang) * rad * rng.uniform(1.15, 1.65)
        oy = 0.0 if d == 0 else math.sin(ang) * rad * rng.uniform(1.15, 1.65)
        b.add_ruffled_cushion(
            Vector((ox, oy, -0.004)),
            rad,
            rad * rng.uniform(0.42, 0.62),
            lobes=rng.randint(5, 8),
            segs=18,
            seed=55 + d * 13 + variant * 7,
            uv2_x=0.0,
            anat_tag=0.0,
            wart_mask=0.72,
            max_h=max_h,
        )
        # Tiny calcified sporophyte setae rising from moss pillows
        if stage == 2 and d % 2 == 0:
            for k in range(2):
                ka = rng.uniform(0, math.tau)
                sb = Vector((ox + math.cos(ka) * rad * 0.35, oy + math.sin(ka) * rad * 0.35, rad * 0.35))
                st = sb + Vector((math.cos(ka) * 0.012, math.sin(ka) * 0.012, rng.uniform(0.032, 0.054)))
                b.add_calyx_and_pod(sb, st, 0.0055, 0.0055, 0.009, pedicel_r=0.0014, sepals=3, wart_mask=0.45, seed=d * 17 + k + variant, max_h=max_h)
    _export_flora(b, "calcifying_drip_moss", stage, variant)


def build_ribbon_vein_current_weed(stage: int, variant: int = 0):
    rng = random.Random(7700 + stage * 37 + variant * 109)
    b = MeshBuilder(f"ribbon_vein_current_weed_s{stage}_v{variant}", botanical=True)
    max_h = 0.55
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.028, n_roots=5, spread=0.075, root_h=0.025, sink_z=-0.022, seed=77 + variant, max_h=max_h)
    ribbons = 4 if stage == 1 else (8 + variant)
    for i in range(ribbons):
        ang = (i / ribbons) * math.tau + rng.uniform(-0.22, 0.22)
        l = (0.28 if stage == 1 else 0.50) * rng.uniform(0.82, 1.15)
        d = Vector((math.cos(ang) * 0.26, math.sin(ang) * 0.26, 0.96)).normalized()
        b.add_textured_card(
            base=Vector((math.cos(ang) * 0.014, math.sin(ang) * 0.014, 0.010)),
            direction=d,
            up_hint=Vector((math.cos(ang), math.sin(ang), 0.3)).normalized(),
            length=l,
            half_width=l * 0.14,
            long_segs=10,
            across_segs=3,
            camber=0.09,
            midrib_fold=0.06,
            droop=0.14,
            roll=rng.uniform(-0.4, 0.4),
            uv2_x=0.0,
            max_h=max_h,
            tip_taper=0.86,
            sub_id=_sub_id(i + variant * 13),
        )
    _export_flora(b, "ribbon_vein_current_weed", stage, variant)


def build_coin_pelt_floating_mat(stage: int, variant: int = 0):
    """Floating pads centered directly at z = 0.0 with peltate navel & curved underwater roots hanging z = -0.01..-0.14."""
    rng = random.Random(8800 + stage * 43 + variant * 139)
    b = MeshBuilder(f"coin_pelt_floating_mat_s{stage}_v{variant}", botanical=True)
    pads = 4 if stage == 1 else (10 + variant * 2)
    max_h = 0.12
    for i in range(pads):
        r_off = 0.0 if i == 0 else rng.uniform(0.055, 0.18 if stage == 1 else 0.27)
        ang = (i / max(1, pads - 1)) * math.tau + rng.uniform(-0.24, 0.24)
        cx = math.cos(ang) * r_off
        cy = math.sin(ang) * r_off
        pad_r = rng.uniform(0.052, 0.092) * (0.82 if stage == 1 else 1.0)
        pz = (i % 3) * 0.0025  # Seated directly at water plane z = 0.0!
        sid = _sub_id(i * 17 + variant * 11)

        # Slightly cupped floating coin pad with central peltate navel dimple
        start_idx = len(b.verts)
        grid = 6
        for iy in range(grid + 1):
            v = iy / grid
            for ix in range(grid + 1):
                u = ix / grid
                dx = (u - 0.5) * 2.0 * pad_r
                dy = (v - 0.5) * 2.0 * pad_r
                dist_norm = min(1.0, math.sqrt((u - 0.5) ** 2 + (v - 0.5) ** 2) * 2.0)
                navel = -0.0035 * math.exp(-((dist_norm * 4.5) ** 2))
                cup = 0.007 * (dist_norm ** 2) + navel
                ao_p = 0.55 + 0.45 * min(1.0, dist_norm * 1.4)
                b._push_v(Vector((cx + dx, cy + dy, pz + cup)), (u, v), (0.0, 0.25), (ao_p, 0.0, 0.15, sid))
        cols = grid + 1
        for iy in range(grid):
            for ix in range(grid):
                a = start_idx + iy * cols + ix
                b.faces.append((a, a + 1, a + cols + 1, a + cols))

        # Flared peltate underside hub + curved underwater roots hanging z = -0.01..-0.14
        hub = Vector((cx, cy, pz - 0.004))
        for rt in range(2 if stage == 1 else 3):
            ra = rng.uniform(0, math.tau)
            rlen = rng.uniform(0.07, 0.14)
            p1 = hub + Vector((math.cos(ra) * 0.018, math.sin(ra) * 0.018, -rlen * 0.45))
            p2 = hub + Vector((math.cos(ra + 0.6) * 0.024, math.sin(ra + 0.6) * 0.024, -rlen))
            b.add_tube(
                [hub, p1, p2],
                [0.0042, 0.0022, 0.0008],
                sides=5,
                uv2_x=1.0,
                max_h=max_h,
                collar_exit_q=0.12,
                anat_tag=0.30,
                wart_mask=0.35,
                base_ao=0.32,
                seed=i * 19 + rt + variant * 7,
            )
    _export_flora(b, "coin_pelt_floating_mat", stage, variant)


# ======================================================================
# STRATUM 2: UNDERSTORY (7 Species)
# ======================================================================
def build_knuckle_cane_reed(stage: int, variant: int = 0):
    rng = random.Random(201 + stage * 31 + variant * 101)
    b = MeshBuilder(f"knuckle_cane_reed_s{stage}_v{variant}", botanical=True)
    culms = 3 if stage == 1 else (5 + variant)
    max_h = 1.48
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.048, n_roots=5, spread=0.12, root_h=0.045, sink_z=-0.025, seed=201 + variant, max_h=max_h)
    for c in range(culms):
        ang = (c / culms) * math.tau + rng.uniform(-0.24, 0.24)
        off = Vector((math.cos(ang), math.sin(ang), 0.0)) * (0.035 + 0.045 * (c % 2))
        h = (0.85 if stage == 1 else 1.38) * rng.uniform(0.82, 1.08)
        lean = Vector((math.cos(ang), math.sin(ang), 0.0)) * rng.uniform(0.11, 0.24)
        pts, rads = [], []
        for i in range(11):
            t = i / 10.0
            p = off + lean * (t * t) + Vector((0, 0, h * t))
            pts.append(p)
            rads.append(max(0.0022, 0.018 * (1.0 - 0.85 * t)))
        nodes = [(q + rng.uniform(-0.035, 0.035), swell, "ochrea")
                 for q, swell in ((0.28, 1.58), (0.56, 1.52), (0.80, 1.44))]
        frames = b.add_tube(
            pts,
            rads,
            sides=8,
            uv2_x=1.0,
            max_h=max_h,
            collar_exit_q=0.08,
            nodes=nodes,
            rib_freq=6,
            rib_amp=0.08,
            surface_warts=2,
            anat_tag=0.30,
            wart_mask=0.65,
            seed=c * 13 + variant * 19,
        )
        for idx, (q, _, _) in enumerate(nodes):
            kp, tangent, u, v, radius, _ = frames[q]
            azimuth = ang + idx * 2.29 + rng.uniform(-0.24, 0.24)
            radial = u * math.cos(azimuth) + v * math.sin(azimuth)
            b_dir = (radial + tangent * 0.40).normalized()
            collar_h = max(0.012, radius * 2.2)
            blade_base = kp + radial * (radius * 1.02) + tangent * (collar_h * 0.40)
            b.add_textured_card(blade_base, b_dir, tangent, 0.28 if stage == 1 else 0.42, 0.048, long_segs=7, across_segs=3, camber=0.08, droop=0.18, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(c * 17 + idx))
        # Terminal scaly reed spikelet plume
        tip_ax = (pts[-1] - pts[-2]).normalized()
        b.add_scaly_spikelet(pts[-1], tip_ax, length=0.11 if stage == 2 else 0.07, radius=0.015, scales=9, seed=c * 29 + variant, max_h=max_h)
    _export_flora(b, "knuckle_cane_reed", stage, variant)


def build_soot_velvet_giant_forb(stage: int, variant: int = 0):
    """Curved ribbed petioles terminating cleanly inside an abaxial underside midrib saddle (ZERO pole-through-leaf!)."""
    rng = random.Random(202 + stage * 37 + variant * 113)
    b = MeshBuilder(f"soot_velvet_giant_forb_s{stage}_v{variant}", botanical=True)
    stems = 5 if stage == 1 else (8 + variant)
    max_h = 1.18
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.068, n_roots=6, spread=0.16, root_h=0.065, sink_z=-0.025, seed=202 + variant, max_h=max_h)
    for i in range(stems):
        tier = i % 2
        ang = (i / stems) * math.tau + rng.uniform(-0.20, 0.20)
        h = (0.52 if stage == 1 else (0.94 if tier == 0 else 0.68)) * rng.uniform(0.84, 1.08)
        r_out = (0.22 if stage == 1 else 0.38) * (1.0 if tier == 0 else 0.74)
        out = Vector((math.cos(ang), math.sin(ang), 0.0))
        p0 = out * 0.02 + Vector((0, 0, 0.025))
        p1 = out * (r_out * 0.42) + Vector((0, 0, h * 0.62))
        p2 = out * (r_out * 0.88) + Vector((0, 0, h - 0.032))
        # Abaxial saddle tip curves slightly outward UNDER the leaf midrib so zero stem pokes through
        p_saddle = p2 + out * 0.045 + Vector((0, 0, 0.008))
        b.add_tube(
            [p0, p1, p2, p_saddle],
            [0.022, 0.015, 0.010, 0.005],
            sides=7,
            uv2_x=1.0,
            max_h=max_h,
            closed_tip_bud=True,
            collar_exit_q=0.10,
            rib_freq=5,
            rib_amp=0.12,
            surface_warts=2,
            anat_tag=0.30,
            wart_mask=0.65,
            seed=i * 13 + variant * 23,
        )
        ldir = Vector((math.cos(ang), math.sin(ang), 0.14)).normalized()
        # Leaf blade begins cleanly ABOVE the abaxial petiole saddle
        b.add_textured_card(
            p2 + Vector((0, 0, 0.018)),
            ldir,
            Vector((0, 0, 1)),
            0.34 if stage == 1 else 0.50,
            0.20 if stage == 1 else 0.28,
            long_segs=9,
            across_segs=5,
            camber=0.16,
            midrib_fold=0.15,
            droop=0.26,
            uv2_x=0.0,
            max_h=max_h,
            sub_id=_sub_id(i * 19 + variant),
        )
    _export_flora(b, "soot_velvet_giant_forb", stage, variant)


def build_tallow_bell_stalk(stage: int, variant: int = 0):
    rng = random.Random(203 + stage * 41 + variant * 127)
    b = MeshBuilder(f"tallow_bell_stalk_s{stage}_v{variant}", botanical=True)
    count = 1 if stage == 1 else (3 + variant % 2)
    max_h = 0.62
    for i in range(count):
        ang_off = i * (math.tau / max(1, count)) + variant * 0.8
        off = Vector((0, 0, 0)) if i == 0 else Vector((math.cos(ang_off) * 0.11, math.sin(ang_off) * 0.11, 0))
        h = (0.34 if stage == 1 else (0.54 if i == 0 else rng.uniform(0.34, 0.44))) * rng.uniform(0.92, 1.08)
        # Fleshy cupped basal volva & fine mycelial cords (zero woody star-roots!)
        b.add_volva_cup(off, r_cup=0.042, cup_h=0.068, lobes=5, sink_z=-0.022, seed=203 + i * 7 + variant, max_h=max_h)
        lean_x = math.cos(ang_off) * rng.uniform(0.018, 0.042)
        lean_y = math.sin(ang_off) * rng.uniform(0.018, 0.042)
        pts = [
            off + Vector((0, 0, -0.01)),
            off + Vector((lean_x * 0.35, lean_y * 0.35, h * 0.33)),
            off + Vector((lean_x * 0.78, lean_y * 0.78, h * 0.68)),
            off + Vector((lean_x, lean_y, h)),
        ]
        # Fluted stipe with torn membranous annulus ring at q=0.68 and smooth pale waxy warts
        b.add_tube(
            pts,
            [0.030, 0.022, 0.016, 0.023],
            sides=14,
            uv2_x=1.0,
            max_h=max_h,
            closed_tip_bud=False,
            collar_exit_q=0.10,
            nodes=[(0.68, 1.42, "ochrea")],
            rib_freq=7,
            rib_amp=0.10,
            surface_warts=2,
            anat_tag=0.28,
            wart_mask=0.40,
            base_ao=0.68,
            seed=i * 19 + variant * 13,
        )
        cap_c = pts[-1]
        cap_r = (0.105 if stage == 1 else 0.155) * (1.0 if i == 0 else 0.78)
        cap_h = 0.072 if stage == 1 else 0.095
        tilt = Vector((lean_x * 2.2, lean_y * 2.2, 0.0))
        cap_rim = b.add_fungal_cap_and_gills(cap_c, cap_r, cap_h, tilt, stipe_r=0.018, lobes=9, segs=48, gills=34, seed=i * 23 + variant * 11, max_h=max_h)
        # Hanging warm creamy-amber waxy tallow droplets suspended by visible waxy threads from cap margin
        drops = 6 if stage == 1 else 8
        for k in range(drops):
            rim_idx = round((k / drops + rng.uniform(-0.022, 0.022)) * len(cap_rim)) % len(cap_rim)
            rim = cap_rim[rim_idx].lerp(cap_c, 0.032) + Vector((0, 0, 0.002))
            drop = rim + Vector((0, 0, -rng.uniform(0.028, 0.044)))
            b.add_tube([rim, rim.lerp(drop, 0.5), drop + Vector((0, 0, 0.010))], [0.0026, 0.0014, 0.0022], sides=5, uv2_x=2.0, max_h=max_h, closed_tip_bud=False, anat_tag=1.0, wart_mask=0.15, base_ao=0.72, seed=i * 31 + k)
            width = 0.0092 * rng.uniform(0.73, 1.18)
            length = 0.0155 * rng.uniform(0.84, 1.13)
            b.add_sculpted_organ(drop, width, width * 0.94, length, flute_freq=4, flute_amp=0.06, taper_top=0.52, seed=k * 13 + i, uv2_x=2.0, anat_tag=1.0, wart_mask=0.12, base_ao=0.78, max_h=max_h, stacks=9, slices=12)
    _export_flora(b, "tallow_bell_stalk", stage, variant)


def build_thigmotropic_resin_strangler(stage: int, variant: int = 0):
    """Smooth helical vines with closed tapered tips, bark-clinging adventitious rootlets & flush teardrop resin-ooze blisters."""
    rng = random.Random(204 + stage * 43 + variant * 131)
    b = MeshBuilder(f"thigmotropic_resin_strangler_s{stage}_v{variant}", botanical=True)
    max_h = 1.65
    coils = 1 if stage == 1 else (2 + variant % 2)
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.036, n_roots=4, spread=0.10, root_h=0.045, sink_z=-0.025, seed=204 + variant, max_h=max_h)
    for c in range(coils):
        pts, rads = [], []
        steps = 16 if stage == 1 else 26
        for s in range(steps):
            t = s / (steps - 1)
            ang = t * math.tau * (1.85 + 0.15 * variant) + c * (math.tau / coils) + 0.25 * math.sin(t * 8.0 + variant)
            # Emerge directly from unified root crown at t=0 before widening into helical coils (zero disconnected gap!)
            ramp = min(1.0, t / 0.16)
            ramp_s = ramp * ramp * (3.0 - 2.0 * ramp)
            rad = 0.022 + 0.074 * ramp_s + 0.030 * math.sin(t * math.pi)
            pts.append(Vector((math.cos(ang) * rad, math.sin(ang) * rad, -0.008 + t * (0.90 if stage == 1 else 1.55))))
            rads.append(max(0.0022, 0.019 * (1.0 - 0.78 * t)))
        node_spec = [(k / 6.0, 1.38, "scar") for k in range(1, 6)]
        b.add_tube(pts, rads, sides=7, uv2_x=1.0, max_h=max_h, closed_tip_bud=True, collar_exit_q=0.06, nodes=node_spec, surface_warts=4, anat_tag=0.55, wart_mask=0.82, seed=c * 19 + variant * 23)
        for i in range(3, steps - 2, 3):
            p = pts[i]
            ang = math.atan2(p.y, p.x) + rng.uniform(-0.35, 0.35)
            # Bark-clinging adventitious rootlets gripping inward
            in_d = Vector((-math.cos(ang), -math.sin(ang), -0.25)).normalized()
            b.add_tube([p, p + in_d * 0.035], [0.0038, 0.0012], sides=4, uv2_x=1.0, max_h=max_h, closed_tip_bud=True, collar_exit_q=0.15, anat_tag=0.75, seed=c * 53 + i)
            # Short petiole + leaf
            pet_end = p + Vector((math.cos(ang) * 0.042, math.sin(ang) * 0.042, 0.016))
            b.add_tube([p, pet_end], [0.0052, 0.0028], sides=5, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, collar_exit_q=0.14, anat_tag=0.30, seed=c * 37 + i)
            b.add_textured_card(pet_end, Vector((math.cos(ang), math.sin(ang), 0.16)).normalized(), Vector((0, 0, 1)), 0.22, 0.085, long_segs=6, across_segs=3, camber=0.10, droop=0.16, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(c * 41 + i))
            # Flush teardrop resin-ooze blister seated directly on nodal callus
            if i % 6 == 3:
                out_r = Vector((math.cos(ang + 0.9), math.sin(ang + 0.9), -0.15)).normalized()
                b.add_sculpted_organ(p + out_r * 0.015, 0.012, 0.012, 0.020, flute_freq=3, flute_amp=0.06, taper_top=0.58, taper_bot=-0.10, seed=i + c * 17, uv2_x=2.0, anat_tag=1.0, wart_mask=0.15, max_h=max_h, stacks=7, slices=10)
    _export_flora(b, "thigmotropic_resin_strangler", stage, variant)


def build_bell_rung_cane_horsetail(stage: int, variant: int = 0):
    rng = random.Random(205 + stage * 37 + variant * 107)
    b = MeshBuilder(f"bell_rung_cane_horsetail_s{stage}_v{variant}", botanical=True)
    culms = 4 if stage == 1 else (7 + variant)
    max_h = 1.28
    # Subterranean soil-tucked rhizome (zero chunky pale-green polygonal cup sitting above soil between stalks!)
    b.add_root_crown(Vector((0, 0, -0.008)), r_collar=0.024, n_roots=4, spread=0.060, root_h=0.010, sink_z=-0.080, seed=205 + variant, max_h=max_h)
    for c in range(culms):
        ang = (c / culms) * math.tau + rng.uniform(-0.18, 0.18)
        off = Vector((math.cos(ang) * 0.062, math.sin(ang) * 0.062, 0.0))
        h = (0.75 if stage == 1 else 1.18) * rng.uniform(0.84, 1.06)
        pts, rads = [], []
        # Plunge culm base -0.065m below ground so sloped creek banks never show floating tube ends
        pts.append(off + Vector((0.0, 0.0, -0.065)))
        rads.append(0.014)
        for i in range(10):
            t = i / 9.0
            pts.append(off + Vector((math.cos(ang) * 0.07 * (t * t), math.sin(ang) * 0.07 * (t * t), h * t)))
            rads.append(max(0.0022, 0.015 * (1.0 - 0.80 * t)))
        # Silica-grooved fluted culm + toothed papery ochrea sheaths at nodes
        b.add_tube(
            pts,
            rads,
            sides=9,
            uv2_x=1.0,
            max_h=max_h,
            closed_tip_bud=False,
            collar_exit_q=0.08,
            nodes=[(0.28, 1.32, "ochrea"), (0.55, 1.28, "ochrea"), (0.78, 1.24, "ochrea")],
            rib_freq=9,
            rib_amp=0.13,
            anat_tag=0.30,
            wart_mask=0.55,
            seed=c * 17 + variant * 13,
        )
        for idx in (4, 7, 9):
            np_pt = pts[idx]
            for k in range(6):
                ka = (k / 6.0) * math.tau + idx * 0.7
                d = Vector((math.cos(ka), math.sin(ka), 0.28)).normalized()
                b.add_textured_card(np_pt, d, Vector((0, 0, 1)), 0.16, 0.015, long_segs=5, across_segs=2, camber=0.05, droop=0.15, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(c * 23 + k))
        # Terminal strobilus spore cone
        tip_ax = (pts[-1] - pts[-2]).normalized()
        b.add_scaly_spikelet(pts[-1], tip_ax, length=0.068, radius=0.013, scales=9, seed=c * 31 + variant, max_h=max_h)
    _export_flora(b, "bell_rung_cane_horsetail", stage, variant)


def build_sponge_gall_elderbrush(stage: int, variant: int = 0):
    rng = random.Random(206 + stage * 41 + variant * 139)
    b = MeshBuilder(f"sponge_gall_elderbrush_s{stage}_v{variant}", botanical=True)
    max_h = 1.56
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.060 if stage == 2 else 0.036, n_roots=5 + variant % 2, spread=0.13 if stage == 2 else 0.085, root_h=0.085, sink_z=-0.088, seed=206 + variant, max_h=max_h)
    trunk_top = 0.28 if stage == 1 else 0.44
    t_p0 = Vector((0.0, 0.0, 0.01))
    t_p1 = Vector((0.018 * (variant - 1), -0.014, trunk_top * 0.50))
    t_p2 = Vector((0.010, 0.010, trunk_top))
    # Smoothly tapered closed crown apex tucked inside central branch fork (ZERO open pipe rim / jagged collar flap!)
    t_p3 = t_p2 + Vector((0.004, 0.004, 0.048))
    trunk_pts = [t_p0, t_p1, t_p2, t_p3]
    trunk_rads = [0.056 if stage == 2 else 0.034, 0.045, 0.033, 0.008]
    cr_tr_pts, _ = _catmull_rom(trunk_pts, trunk_rads, 2)
    b.add_tube(
        trunk_pts,
        trunk_rads,
        sides=10,
        uv2_x=1.0,
        max_h=max_h,
        closed=True,
        closed_tip_bud=False,
        collar_exit_q=0.08,
        surface_warts=2,
        anat_tag=0.55,
        wart_mask=0.56,
        base_ao=0.68,
        seed=206 + variant * 7,
    )
    branches = 5 if stage == 1 else (7 + variant)
    # Stratified asymmetric tiers (tall central leader + mid canopy + lower spreading lateral boughs)
    for i in range(branches):
        ang = (i / branches) * math.tau + rng.uniform(-0.34, 0.34)
        if i == 0:
            tier_scale = rng.uniform(1.26, 1.44)
            reach_scale = rng.uniform(0.66, 0.84)
            fork_q = rng.uniform(0.68, 0.78)
        elif i % 3 == 1:
            tier_scale = rng.uniform(0.62, 0.80)
            reach_scale = rng.uniform(1.08, 1.30)
            fork_q = rng.uniform(0.40, 0.57)
        else:
            tier_scale = rng.uniform(0.88, 1.15)
            reach_scale = rng.uniform(0.86, 1.14)
            fork_q = rng.uniform(0.52, 0.72)
        tf = fork_q * (len(cr_tr_pts) - 1)
        ti = min(len(cr_tr_pts) - 2, int(tf))
        trunk_c = cr_tr_pts[ti].lerp(cr_tr_pts[ti + 1], tf - ti)
        # Seat branch base strictly inside trunk centerline and sweep upward smoothly along trunk axis (zero crotch overhang!)
        p0 = trunk_c - Vector((0.0, 0.0, 0.025))
        p_neck = trunk_c + Vector((math.cos(ang) * 0.028, math.sin(ang) * 0.028, 0.085 * tier_scale))
        p1 = p_neck + Vector((math.cos(ang) * 0.12 * reach_scale, math.sin(ang) * 0.12 * reach_scale, 0.15 * tier_scale))
        p2 = p1 + Vector((math.cos(ang + rng.uniform(-0.26, 0.26)) * 0.17 * reach_scale, math.sin(ang + rng.uniform(-0.26, 0.26)) * 0.17 * reach_scale, (0.17 if stage == 1 else 0.27) * tier_scale))
        p3 = p2 + Vector((math.cos(ang + rng.uniform(-0.22, 0.22)) * 0.11 * reach_scale, math.sin(ang + rng.uniform(-0.22, 0.22)) * 0.11 * reach_scale, (0.08 if stage == 1 else 0.14) * tier_scale))
        r0 = (0.020 if stage == 2 else 0.015) * rng.uniform(0.88, 1.06)
        gall_q = rng.uniform(0.48, 0.74)
        has_gall = (i + variant) % (3 if variant == 1 else 2) == 0
        nodes = [(0.38, 1.10, "scar"), (0.79, 1.12, "scar")]
        if has_gall:
            nodes.append((gall_q, 1.14, "gall"))
        frames = b.add_tube(
            [p0, p_neck, p1, p2, p3],
            [r0, r0 * 0.88, r0 * 0.72, 0.010, 0.0024],
            sides=7,
            uv2_x=1.0,
            max_h=max_h,
            collar_exit_q=0.08,
            nodes=nodes,
            surface_warts=2,
            anat_tag=0.55,
            wart_mask=0.56,
            base_ao=0.76,
            seed=i * 19 + variant * 13,
        )
        # Cratered multi-lobed woody gall fused cleanly via callus collar
        if has_gall:
            gall_base, _, u, v, _, _ = frames[gall_q]
            gall_angle = rng.uniform(-0.2, 3.8)
            g_dir = u * math.cos(gall_angle) + v * math.sin(gall_angle)
            size = (0.046 if stage == 2 else 0.026) * rng.uniform(0.48, 1.18)
            if stage == 2 and variant == 1 and i == 2:
                size *= 1.45
            b.add_cratered_gall(gall_base, g_dir, radius=size, seed=i * 29 + variant * 11, max_h=max_h)
        for sub in (-1, 1):
            sa = ang + sub * rng.uniform(0.45, 0.72)
            sl = rng.uniform(0.15, 0.23) * reach_scale
            sh_rise = rng.uniform(0.06, 0.15) * tier_scale
            sp_mid = p2 + Vector((math.cos(sa) * sl * 0.52, math.sin(sa) * sl * 0.52, sh_rise * 0.65))
            sp_end = p2 + Vector((math.cos(sa) * sl, math.sin(sa) * sl, sh_rise))
            leaf_nodes = [(q + rng.uniform(-0.025, 0.025), 1.10, "leaf") for q in (0.38, 0.57, 0.75, 0.93)]
            twig_frames = b.add_tube([p2, sp_mid, sp_end], [0.0095, 0.0054, 0.0018], sides=5, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, collar_exit_q=0.14, nodes=leaf_nodes, anat_tag=0.55, wart_mask=0.52, base_ao=0.70, seed=i * 41 + sub + variant)
            for k, (q, _, _) in enumerate(leaf_nodes):
                ka = sa + (k - 1.5) * 0.58 + rng.uniform(-0.14, 0.14)
                node, _, _, _, radius, _ = twig_frames[q]
                blade_dir = Vector((math.cos(ka), math.sin(ka), rng.uniform(0.12, 0.34))).normalized()
                petiole = node + blade_dir * (radius + 0.018)
                part_seed = i * 53 + 8 * (sub + 1) + k
                b.add_tube([node, petiole], [0.0022, 0.0011], sides=5, max_h=max_h,
                           closed_tip_bud=False, collar_exit_q=0.18, anat_tag=0.30, seed=part_seed)
                b.add_textured_card(petiole, blade_dir, Vector((0, 0, 1)), 0.25 * rng.uniform(0.86, 1.14), 0.105, long_segs=6, across_segs=3, camber=0.09, droop=0.14, roll=rng.uniform(-0.22, 0.22), uv2_x=0.0, max_h=max_h, sub_id=_sub_id(part_seed))
        # Terminal leaf whorl sheathing p3 asymmetrically so zero naked twig spears poke above the crown
        for k in range(4):
            ka = ang + (k - 1.5) * 0.72 + rng.uniform(-0.18, 0.18)
            b.add_textured_card(p3 - Vector((0, 0, 0.010)), Vector((math.cos(ka), math.sin(ka), rng.uniform(0.16, 0.38))).normalized(), Vector((0, 0, 1)), 0.26 * rng.uniform(0.84, 1.16), 0.115, long_segs=6, across_segs=3, camber=0.10, droop=0.14, roll=rng.uniform(-0.20, 0.20), uv2_x=0.0, max_h=max_h, sub_id=_sub_id(i * 67 + k))
    _export_flora(b, "sponge_gall_elderbrush", stage, variant)


def build_lattice_veil_stinkhorn(stage: int, variant: int = 0):
    rng = random.Random(207 + stage * 37 + variant * 131)
    b = MeshBuilder(f"lattice_veil_stinkhorn_s{stage}_v{variant}", botanical=True)
    max_h = 0.54
    h = (0.28 if stage == 1 else 0.44) * rng.uniform(0.92, 1.08)
    # Basal ruptured fleshy egg volva cup + fine mycelial cords (zero woody star-roots!)
    b.add_volva_cup(Vector((0, 0, 0)), r_cup=0.048, cup_h=0.074, lobes=5, sink_z=-0.022, seed=207 + variant, max_h=max_h)
    lean_x = rng.uniform(-0.025, 0.025)
    lean_y = rng.uniform(-0.025, 0.025)
    pts = [
        Vector((0.0, 0.0, 0.0)),
        Vector((lean_x * 0.4 + 0.012, lean_y * 0.4, h * 0.35)),
        Vector((lean_x * 0.8 - 0.008, lean_y * 0.8, h * 0.70)),
        Vector((lean_x, lean_y, h)),
    ]
    b.add_tube(pts, [0.028, 0.022, 0.017, 0.013], sides=10, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, collar_exit_q=0.12, rib_freq=6, rib_amp=0.09, surface_warts=3, anat_tag=0.55, wart_mask=0.72, seed=207 + variant * 11)
    cap_c = pts[-1]
    # Honeycombed pitted olive-sepia gleba cap with apical ostiole collar
    b.add_sculpted_organ(cap_c + Vector((0, 0, 0.028)), 0.052, 0.052, 0.068, flute_freq=9, flute_amp=0.18, taper_top=0.45, taper_bot=-0.08, seed=9 + variant, uv2_x=0.0, anat_tag=1.0, wart_mask=0.85, max_h=max_h, stacks=10, slices=16)
    # Continuous 3D tubular organic polygonal lace-net veil (ZERO missing-quad square holes!)
    b.add_reticulated_veil(
        cap_c - Vector((0, 0, 0.008)),
        top_r=0.032,
        bot_r=0.105 if stage == 1 else (0.155 + variant * 0.012),
        height=h * 0.56,
        rings=6 if stage == 1 else 8,
        cols=14 if stage == 1 else 16,
        strut_r=0.0032,
        seed=207 + variant * 17,
        max_h=max_h,
    )
    _export_flora(b, "lattice_veil_stinkhorn", stage, variant)


# ======================================================================
# STRATUM 3: MICROCANOPY (7 Species)
# ======================================================================
def build_hump_leaf_bramble(stage: int, variant: int = 0):
    rng = random.Random(301 + stage * 31 + variant * 103)
    b = MeshBuilder(f"hump_leaf_bramble_s{stage}_v{variant}", botanical=True)
    canes = 5 if stage == 1 else (8 + variant)
    max_h = 0.70
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.052, n_roots=5, spread=0.13, root_h=0.055, sink_z=-0.025, seed=301 + variant, max_h=max_h)
    for c in range(canes):
        ang = (c / canes) * math.tau + rng.uniform(-0.22, 0.22)
        reach = (0.32 if stage == 1 else 0.50) * rng.uniform(0.85, 1.15)
        peak = (0.34 if stage == 1 else 0.54) * rng.uniform(0.85, 1.15)
        pts = [Vector((math.cos(ang) * reach * t, math.sin(ang) * reach * t, 0.02 + peak * math.sin(t * math.pi * 0.78))) for t in (0.0, 0.25, 0.5, 0.75, 1.0)]
        b.add_tube(pts, [0.019, 0.015, 0.011, 0.007, 0.0028], sides=7, uv2_x=1.0, max_h=max_h, collar_exit_q=0.10, nodes=[(0.30, 1.25, "scar"), (0.60, 1.22, "scar")], surface_warts=2, anat_tag=0.55, wart_mask=0.78, seed=c * 17 + variant * 11)
        for idx in (1, 2, 3):
            la = ang + (0.65 if idx % 2 == 0 else -0.65)
            pet = pts[idx] + Vector((math.cos(la) * 0.036, math.sin(la) * 0.036, 0.016))
            b.add_tube([pts[idx], pet], [0.005, 0.0028], sides=5, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, collar_exit_q=0.14, anat_tag=0.30, seed=c * 29 + idx)
            b.add_textured_card(pet, Vector((math.cos(la), math.sin(la), 0.08)).normalized(), Vector((0, 0, 1)), 0.22, 0.11, camber=0.22, droop=0.18, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(c * 31 + idx))
        b.add_textured_card(pts[-1], Vector((math.cos(ang), math.sin(ang), 0.16)).normalized(), Vector((0, 0, 1)), 0.16, 0.075, camber=0.18, droop=0.12, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(c * 43))
        for d in range(3):
            da = ang + d * 2.1
            b.add_calyx_and_pod(pts[2], pts[2] + Vector((math.cos(da) * 0.024, math.sin(da) * 0.024, 0.032)), 0.013, 0.013, 0.015, pedicel_r=0.0028, sepals=5, seed=c * 11 + d + variant, max_h=max_h)
    _export_flora(b, "hump_leaf_bramble", stage, variant)


def build_pitcher_cowl_fungus(stage: int, variant: int = 0):
    """Continuous trumpet-flared stipe opening seamlessly into a hollow wavy pitcher funnel (ZERO grey pipe poking out the top!)."""
    rng = random.Random(302 + stage * 41 + variant * 127)
    b = MeshBuilder(f"pitcher_cowl_fungus_s{stage}_v{variant}", botanical=True)
    cnt = 3 if stage == 1 else (6 + variant)
    max_h = 0.56
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.042, n_roots=5, spread=0.095, root_h=0.032, sink_z=-0.022, seed=302 + variant, max_h=max_h)
    for i in range(cnt):
        ang = (i / cnt) * math.tau + rng.uniform(-0.24, 0.24)
        rad = 0.035 + 0.075 * (i / max(1, cnt))
        h = (0.24 if stage == 1 else 0.40) * rng.uniform(0.75, 1.15)
        lean = rng.uniform(0.035, 0.075)
        organ_id = _sub_id(i * 19 + variant * 13)
        ph = rng.uniform(0, math.tau)
        # Continuous single-piece loft from basal foot -> curved stipe -> flared trumpet rim -> recessed hollow pitcher interior!
        rings = 16
        segs = 22
        start_idx = len(b.verts)
        # Profile: outer rings 0..10 go from base to wavy rim; inner rings 11..16 descend cleanly into hollow funnel cavity
        outer_steps = 10
        inner_steps = 6
        rim_r = (0.085 if stage == 1 else 0.125) * rng.uniform(0.85, 1.15)
        base_xy = Vector((math.cos(ang) * rad, math.sin(ang) * rad, 0.0))
        top_xy = base_xy + Vector((math.cos(ang) * lean, math.sin(ang) * lean, 0.0))

        for r in range(rings + 1):
            if r <= outer_steps:
                ot = r / outer_steps
                # Smooth exponential trumpet flare from stipe into funnel rim
                c_xy = base_xy.lerp(top_xy, ot ** 0.85)
                z = -0.012 + h * ot
                rr = 0.015 * (1.0 - 0.15 * ot) + rim_r * (ot ** 2.6)
                is_stem = ot < 0.45
                uv2_x = 1.0 if is_stem else 0.0
                anat = 0.55 if is_stem else 1.0
                ao_r = 0.34 + 0.64 * ot
                v_tex = ot
            else:
                it = (r - outer_steps) / inner_steps  # 0 at rim -> 1 deep inside funnel throat
                c_xy = top_xy.lerp(base_xy, it * 0.22)
                z = h - (h * 0.42) * (it ** 0.92)
                rr = max(0.006, rim_r * ((1.0 - it) ** 1.15))
                uv2_x = 0.0
                anat = 1.0
                ao_r = 0.92 - 0.70 * it  # Deep shadow inside hollow pitcher cavity!
                v_tex = 1.0 - it * 0.7

            for s in range(segs):
                a_s = (s / segs) * math.tau
                rim_w = 1.0 if r <= outer_steps else (1.0 - (r - outer_steps) / inner_steps)
                wave = 1.0 + 0.14 * math.sin(a_s * 6.0 + ph) * (min(1.0, r / outer_steps) ** 2) * rim_w
                flute = 1.0 + 0.08 * math.cos(a_s * 12.0 + ph) * (0.5 + 0.5 * rim_w)
                z_wave = 0.018 * math.sin(a_s * 5.0 + ph) * (min(1.0, r / outer_steps) ** 2.5) * rim_w
                pos = Vector((c_xy.x + math.cos(a_s) * rr * wave * flute, c_xy.y + math.sin(a_s) * rr * wave * flute, z + z_wave))
                b._push_v(pos, (s / segs * 2.0, v_tex), (uv2_x, _clamp01(pos.z / max_h)), (ao_r, anat, 0.65, organ_id))

        for r in range(rings):
            for s in range(segs):
                sn = (s + 1) % segs
                a = start_idx + r * segs + s
                b_i = start_idx + r * segs + sn
                c = start_idx + (r + 1) * segs + sn
                d = start_idx + (r + 1) * segs + s
                b.faces.append((a, b_i, c, d))
        # Close bottom of hollow throat
        throat_c = b._push_v(top_xy.lerp(base_xy, 0.22) + Vector((0, 0, h * 0.54)), (0.5, 0.2), (0.0, _clamp01(h * 0.54 / max_h)), (0.22, 1.0, 0.4, organ_id))
        last_ring = start_idx + rings * segs
        for s in range(segs):
            sn = (s + 1) % segs
            b.faces.append((throat_c, last_ring + s, last_ring + sn))
    _export_flora(b, "pitcher_cowl_fungus", stage, variant)


def build_pelt_shield_forb(stage: int, variant: int = 0):
    """Curved ribbed petioles terminating cleanly inside an abaxial peltate underside hub (ZERO pole-through-leaf!)."""
    rng = random.Random(303 + stage * 37 + variant * 109)
    b = MeshBuilder(f"pelt_shield_forb_s{stage}_v{variant}", botanical=True)
    cnt = 3 if stage == 1 else (5 + variant)
    max_h = 0.66
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.044, n_roots=5, spread=0.11, root_h=0.036, sink_z=-0.025, seed=303 + variant, max_h=max_h)
    for i in range(cnt):
        ang = (i / cnt) * math.tau + rng.uniform(-0.18, 0.18)
        h = (0.32 if stage == 1 else 0.52) * rng.uniform(0.82, 1.08)
        reach = 0.15 if stage == 1 else 0.22
        p0 = Vector((math.cos(ang) * 0.015, math.sin(ang) * 0.015, 0.015))
        p1 = Vector((math.cos(ang) * reach * 0.52, math.sin(ang) * reach * 0.52, h * 0.58))
        hub = Vector((math.cos(ang) * reach, math.sin(ang) * reach, h - 0.018))
        # Flared abaxial peltate vein-hub terminating strictly BELOW the shield lamina
        b.add_tube([p0, p1, hub], [0.014, 0.0095, 0.012], sides=7, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, collar_exit_q=0.10, rib_freq=5, rib_amp=0.10, surface_warts=1, anat_tag=0.30, wart_mask=0.55, tip_ao=0.30, seed=i * 17 + variant)
        # Cupped peltate shield umbrella positioned cleanly above hub
        b.add_ruffled_cushion(hub + Vector((0, 0, 0.020)), 0.14 if stage == 1 else 0.21, 0.018, lobes=8, segs=22, seed=i * 19 + variant + 9, uv2_x=0.0, anat_tag=0.0, wart_mask=0.22, max_h=max_h)
    _export_flora(b, "pelt_shield_forb", stage, variant)


def build_rattle_sedge_tussock(stage: int, variant: int = 0):
    rng = random.Random(304 + stage * 31 + variant * 113)
    b = MeshBuilder(f"rattle_sedge_tussock_s{stage}_v{variant}", botanical=True)
    blades = 12 if stage == 1 else (22 + variant * 2)
    max_h = 0.70
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.048, n_roots=5, spread=0.10, root_h=0.032, sink_z=-0.024, seed=304 + variant, max_h=max_h)
    for i in range(blades):
        ang = (i / blades) * math.tau + rng.uniform(-0.14, 0.14)
        elev = rng.uniform(0.42, 1.05)
        d = Vector((math.cos(ang), math.sin(ang), elev)).normalized()
        b.add_textured_card(Vector((0, 0, 0.016)), d, Vector((0, 0, 1)), 0.34 if stage == 1 else 0.54, 0.032, long_segs=7, across_segs=3, camber=0.14, midrib_fold=0.22, droop=0.26, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(i + variant * 7))
    spikes = 2 if stage == 1 else (4 + variant)
    for s in range(spikes):
        ang = (s / spikes) * math.tau + 0.4 + variant * 0.5
        p0 = Vector((0, 0, 0.012))
        p1 = Vector((math.cos(ang) * 0.07, math.sin(ang) * 0.07, 0.28 if stage == 1 else 0.42))
        top = Vector((math.cos(ang) * 0.14, math.sin(ang) * 0.14, 0.40 if stage == 1 else 0.58))
        b.add_tube([p0, p1, top], [0.0085, 0.0055, 0.0032], sides=6, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, collar_exit_q=0.10, rib_freq=3, rib_amp=0.12, anat_tag=0.30, wart_mask=0.45, seed=s * 13 + variant)
        ax = (top - p1 + Vector((0, 0, 0.05))).normalized()
        b.add_scaly_spikelet(top, ax, length=0.085, radius=0.017, scales=10, seed=s * 23 + variant, max_h=max_h)
    _export_flora(b, "rattle_sedge_tussock", stage, variant)


def build_bellows_frond_cycad(stage: int, variant: int = 0):
    rng = random.Random(305 + stage * 37 + variant * 131)
    b = MeshBuilder(f"bellows_frond_cycad_s{stage}_v{variant}", botanical=True)
    max_h = 0.74
    trunk_h = (0.14 if stage == 1 else 0.26) * rng.uniform(0.92, 1.08)
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.075, n_roots=6, spread=0.15, root_h=0.048, sink_z=-0.025, seed=305 + variant, max_h=max_h)
    # Armored caudex with overlapping diamond leaf-base scales & dark crevices
    b.add_armored_caudex(Vector((0, 0, 0.02)), base_r=0.088, top_r=0.068, height=trunk_h, rows=6 if stage == 1 else 8, cols=11, seed=305 + variant * 17, max_h=max_h)
    # Scaly central ovulate strobilus cone
    b.add_scaly_spikelet(Vector((0, 0, trunk_h + 0.01)), Vector((0, 0, 1)), length=0.095 if stage == 2 else 0.06, radius=0.036, scales=14, seed=305 + variant * 29, max_h=max_h)
    fronds = 6 if stage == 1 else (10 + variant)
    for i in range(fronds):
        ang = (i / fronds) * math.tau + rng.uniform(-0.10, 0.10)
        d = Vector((math.cos(ang), math.sin(ang), 0.58 if i % 2 == 0 else 0.26)).normalized()
        # Woody frond petiole emerging from armored crown
        p_base = Vector((math.cos(ang) * 0.035, math.sin(ang) * 0.035, trunk_h - 0.005))
        p_pet = p_base + d * 0.085
        b.add_tube([p_base, p_pet], [0.010, 0.006], sides=5, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, collar_exit_q=0.15, anat_tag=0.55, wart_mask=0.65, seed=i + variant * 7)
        b.add_textured_card(p_pet - d * 0.02, d, Vector((0, 0, 1)), 0.34 if stage == 1 else 0.56, 0.11, long_segs=8, across_segs=4, camber=0.12, midrib_fold=0.25, droop=0.18, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(i + variant * 13))
    _export_flora(b, "bellows_frond_cycad", stage, variant)


def build_wax_bead_umbrella_sedge(stage: int, variant: int = 0):
    rng = random.Random(306 + stage * 41 + variant * 127)
    b = MeshBuilder(f"wax_bead_umbrella_sedge_s{stage}_v{variant}", botanical=True)
    culms = 3 if stage == 1 else (5 + variant)
    max_h = 0.74
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.040, n_roots=5, spread=0.095, root_h=0.030, sink_z=-0.024, seed=306 + variant, max_h=max_h)
    for c in range(culms):
        ang = (c / culms) * math.tau + rng.uniform(-0.18, 0.18)
        h = (0.40 if stage == 1 else 0.62) * rng.uniform(0.86, 1.08)
        mid = Vector((math.cos(ang) * 0.035, math.sin(ang) * 0.035, h * 0.55))
        top = Vector((math.cos(ang) * 0.080, math.sin(ang) * 0.080, h))
        b.add_tube([Vector((0, 0, 0.01)), mid, top], [0.011, 0.008, 0.0055], sides=6, uv2_x=1.0, max_h=max_h, closed_tip_bud=True, collar_exit_q=0.10, nodes=[(0.92, 1.48, "ochrea")], rib_freq=3, rib_amp=0.14, anat_tag=0.30, wart_mask=0.45, seed=c * 13 + variant)
        for k in range(7):
            ka = (k / 7.0) * math.tau + c * 0.4 + variant * 0.3
            d = Vector((math.cos(ka), math.sin(ka), -0.16)).normalized()
            b.add_textured_card(top, d, Vector((0, 0, 1)), 0.18, 0.024, long_segs=5, across_segs=2, camber=0.06, droop=0.22, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(c * 17 + k))
            # Curved umbel ray terminating in calyx-clasped wax bead (zero floating spheres!)
            bead_pos = top + Vector((math.cos(ka) * 0.085, math.sin(ka) * 0.085, 0.022))
            b.add_calyx_and_pod(top, bead_pos, 0.0095, 0.0095, 0.013, pedicel_r=0.0022, sepals=4, flute_freq=5, flute_amp=0.10, wart_mask=0.35, seed=c * 23 + k + variant, max_h=max_h)
    _export_flora(b, "wax_bead_umbrella_sedge", stage, variant)


def build_chalk_plate_shelf_cluster(stage: int, variant: int = 0):
    """Tiered semicircular woody bracket conks fused into a lateral bark-clasping pad (ZERO vertical skewer pole!)."""
    rng = random.Random(307 + stage * 43 + variant * 137)
    b = MeshBuilder(f"chalk_plate_shelf_cluster_s{stage}_v{variant}", botanical=True)
    shelves = 5 if stage == 1 else (9 + variant)
    max_h = 0.42
    h_top = 0.22 if stage == 1 else 0.34
    # Recessed lateral mycelial bark-clasping pad embedded cleanly inside host wood contour
    for p in range(4):
        pz = 0.03 + (p / 3.0) * (h_top - 0.05)
        b.add_sculpted_organ(Vector((-0.018, rng.uniform(-0.022, 0.022), pz)), 0.016, 0.044, 0.038, flute_freq=4, flute_amp=0.18, seed=p + variant * 11, uv2_x=1.0, anat_tag=0.75, wart_mask=0.75, base_ao=0.35, max_h=max_h, stacks=6, slices=8)
    for i in range(shelves):
        t = i / max(1, shelves - 1)
        yaw = rng.uniform(-0.55, 0.55)
        z = 0.025 + t * (h_top - 0.04)
        rad = (0.075 if stage == 1 else 0.125) * rng.uniform(0.68, 1.16)
        thick = rad * rng.uniform(0.18, 0.28)
        bark_pt = Vector((-0.014, rng.uniform(-0.042, 0.042), z))
        b.add_woody_bracket_conk(bark_pt, rad_x=rad, rad_y=rad * rng.uniform(0.88, 1.18), thick=thick, yaw=yaw, seed=i * 19 + variant * 13, max_h=max_h)
    _export_flora(b, "chalk_plate_shelf_cluster", stage, variant)


# ======================================================================
# STRATUM 4: GROUNDCOVER (6 Species)
# ======================================================================
def build_bristle_mat_turf(stage: int, variant: int = 0):
    rng = random.Random(401 + stage * 31 + variant * 107)
    b = MeshBuilder(f"bristle_mat_turf_s{stage}_v{variant}", botanical=True)
    tufts = 14 if stage == 1 else (26 + variant * 3)
    max_h = 0.22
    for i in range(tufts):
        ang = rng.uniform(0, math.tau)
        r = rng.uniform(0.01, 0.12 if stage == 1 else 0.22)
        base = Vector((math.cos(ang) * r, math.sin(ang) * r, 0.0))
        d = Vector((math.cos(ang) * 0.42, math.sin(ang) * 0.42, 1.0)).normalized()
        L = (0.10 if stage == 1 else 0.16) * rng.uniform(0.82, 1.16)
        b.add_textured_card(base, d, Vector((0, 0, 1)), L, 0.018, long_segs=4, across_segs=2, camber=0.05, droop=0.10, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(i + variant * 7))
        if i % 4 == 0:
            tip = base + d * (L * 0.85)
            b.add_scaly_spikelet(tip, d, length=0.032, radius=0.007, scales=6, seed=i * 13 + variant, max_h=max_h)
    _export_flora(b, "bristle_mat_turf", stage, variant)


def build_litter_tongue_sedge(stage: int, variant: int = 0):
    rng = random.Random(402 + stage * 37 + variant * 113)
    b = MeshBuilder(f"litter_tongue_sedge_s{stage}_v{variant}", botanical=True)
    blades = 7 if stage == 1 else (13 + variant * 2)
    max_h = 0.30
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.034, n_roots=4, spread=0.075, root_h=0.024, sink_z=-0.022, seed=402 + variant, max_h=max_h)
    for i in range(blades):
        ang = (i / blades) * math.tau + rng.uniform(-0.22, 0.22)
        d = Vector((math.cos(ang), math.sin(ang), rng.uniform(0.45, 0.68))).normalized()
        b.add_textured_card(Vector((0, 0, 0.014)), d, Vector((0, 0, 1)), (0.18 if stage == 1 else 0.30) * rng.uniform(0.85, 1.12), 0.042, long_segs=7, across_segs=3, camber=0.18, droop=0.30, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(i + variant * 11))
    _export_flora(b, "litter_tongue_sedge", stage, variant)


def build_silt_cress_creeper(stage: int, variant: int = 0):
    rng = random.Random(403 + stage * 41 + variant * 127)
    b = MeshBuilder(f"silt_cress_creeper_s{stage}_v{variant}", botanical=True)
    runners = 4 if stage == 1 else (6 + variant)
    max_h = 0.18
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.018, n_roots=4, spread=0.048, root_h=0.016, sink_z=-0.018, seed=403 + variant, max_h=max_h)
    for r in range(runners):
        ang = (r / runners) * math.tau + rng.uniform(-0.24, 0.24)
        L = (0.18 if stage == 1 else 0.34) * rng.uniform(0.86, 1.14)
        pts = [Vector((math.cos(ang + 0.26 * math.sin(t * 4.2 + variant)) * L * t, math.sin(ang + 0.26 * math.sin(t * 4.2 + variant)) * L * t, 0.012 + 0.010 * math.sin(t * math.pi))) for t in (0.0, 0.33, 0.66, 1.0)]
        b.add_tube(pts, [0.0058, 0.0046, 0.0032, 0.0014], sides=5, uv2_x=1.0, max_h=max_h, collar_exit_q=0.10, nodes=[(0.33, 1.32, "bud"), (0.66, 1.28, "bud")], anat_tag=0.30, wart_mask=0.45, seed=r * 13 + variant)
        for idx in (1, 2):
            pos = pts[idx]
            la = ang + (0.8 if idx == 1 else -0.8)
            pet = pos + Vector((math.cos(la) * 0.022, math.sin(la) * 0.022, 0.016))
            b.add_tube([pos, pet], [0.0030, 0.0018], sides=4, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, anat_tag=0.30, seed=r * 19 + idx)
            b.add_textured_card(pet, Vector((math.cos(la), math.sin(la), 0.35)).normalized(), Vector((0, 0, 1)), 0.08, 0.045, long_segs=4, across_segs=3, camber=0.06, droop=0.10, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(r * 23 + idx))
        b.add_textured_card(pts[-1], Vector((math.cos(ang), math.sin(ang), 0.25)).normalized(), Vector((0, 0, 1)), 0.06, 0.032, long_segs=4, across_segs=2, camber=0.05, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(r * 29))
    _export_flora(b, "silt_cress_creeper", stage, variant)


def build_dew_lens_puddle_violet(stage: int, variant: int = 0):
    rng = random.Random(404 + stage * 37 + variant * 131)
    b = MeshBuilder(f"dew_lens_puddle_violet_s{stage}_v{variant}", botanical=True)
    leaves = 5 if stage == 1 else (8 + variant)
    max_h = 0.22
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.022, n_roots=4, spread=0.055, root_h=0.018, sink_z=-0.020, seed=404 + variant, max_h=max_h)
    for i in range(leaves):
        ang = (i / leaves) * math.tau + rng.uniform(-0.22, 0.22)
        d = Vector((math.cos(ang), math.sin(ang), rng.uniform(0.36, 0.56))).normalized()
        len_l = (0.11 if stage == 1 else 0.17) * rng.uniform(0.84, 1.16)
        b.add_textured_card(Vector((0, 0, 0.012)), d, Vector((0, 0, 1)), len_l, 0.055, long_segs=5, across_segs=4, camber=-0.08, midrib_fold=-0.16, droop=0.05, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(i + variant * 7))
        # Cupped basal dew-lens cradled inside a flared sepal cup on a curved axil pedicel
        if i % 2 == 0 or stage == 2:
            axil = Vector((math.cos(ang) * 0.022, math.sin(ang) * 0.022, 0.014))
            b.add_calyx_and_pod(axil, axil + Vector((math.cos(ang) * 0.028, math.sin(ang) * 0.028, 0.036)), 0.012, 0.012, 0.010, pedicel_r=0.0024, sepals=4, flute_freq=3, flute_amp=0.04, wart_mask=0.05, seed=i * 13 + variant, max_h=max_h)
    _export_flora(b, "dew_lens_puddle_violet", stage, variant)


def build_pebble_toe_succulent(stage: int, variant: int = 0):
    """Cleft lithops-like fleshy succulent bodies with apical fissure and cupped multi-petaled buds."""
    rng = random.Random(405 + stage * 43 + variant * 139)
    b = MeshBuilder(f"pebble_toe_succulent_s{stage}_v{variant}", botanical=True)
    toes = 6 if stage == 1 else (12 + variant * 2)
    max_h = 0.18
    b.add_root_crown(Vector((0, 0, -0.006)), r_collar=0.026, n_roots=4, spread=0.044, root_h=0.008, sink_z=-0.075, seed=405 + variant, max_h=max_h)
    for i in range(toes):
        ang = (i / toes) * math.tau + rng.uniform(-0.24, 0.24)
        rad = 0.018 + 0.028 * (i // 5)
        h_toe = 0.034 * rng.uniform(0.80, 1.22)
        c = Vector((math.cos(ang) * rad, math.sin(ang) * rad, h_toe * 0.65))
        # Paired cleft lithops lobes flanking an apical fissure
        cleft_perp = Vector((-math.sin(ang), math.cos(ang), 0.0))
        for sign in (-1.0, 1.0):
            lobe_c = c + cleft_perp * (sign * 0.0085)
            b.add_sculpted_organ(lobe_c, 0.015, 0.013, h_toe * 0.82, flute_freq=3, flute_amp=0.10, taper_top=-0.16, taper_bot=0.22, seed=i * 11 + int(sign + 2) + variant, uv2_x=0.0, anat_tag=0.55, wart_mask=0.68, base_ao=0.35, max_h=max_h, stacks=7, slices=10)
        # Cupped multi-petaled bud emerging cleanly from the apical cleft
        if (i + variant) % 3 == 0:
            bud_base = c + Vector((0, 0, h_toe * 0.45))
            b.add_calyx_and_pod(bud_base, bud_base + Vector((0, 0, 0.022)), 0.0075, 0.0075, 0.009, pedicel_r=0.0022, sepals=5, flute_freq=5, flute_amp=0.16, wart_mask=0.30, seed=i * 17 + variant, max_h=max_h)
    _export_flora(b, "pebble_toe_succulent", stage, variant)


def build_spore_quill_lawn_rush(stage: int, variant: int = 0):
    rng = random.Random(406 + stage * 37 + variant * 109)
    b = MeshBuilder(f"spore_quill_lawn_rush_s{stage}_v{variant}", botanical=True)
    quills = 16 if stage == 1 else (28 + variant * 4)
    max_h = 0.26
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.032, n_roots=4, spread=0.068, root_h=0.018, sink_z=-0.020, seed=406 + variant, max_h=max_h)
    for i in range(quills):
        ang = (i / quills) * math.tau + rng.uniform(-0.14, 0.14)
        tilt = rng.uniform(0.18, 0.58)
        d = Vector((math.cos(ang) * tilt, math.sin(ang) * tilt, 1.0)).normalized()
        L = (0.14 if stage == 1 else 0.22) * rng.uniform(0.84, 1.15)
        b.add_textured_card(Vector((0, 0, 0.010)), d, Vector((0, 0, 1)), L, 0.014, long_segs=5, across_segs=2, camber=0.06, droop=0.08, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(i + variant * 7))
        if i % 2 == 0:
            tip = Vector((0, 0, 0.010)) + d * (L * 0.82)
            b.add_scaly_spikelet(tip, d, length=0.034, radius=0.0075, scales=6, seed=i * 19 + variant, max_h=max_h)
    _export_flora(b, "spore_quill_lawn_rush", stage, variant)


# ======================================================================
# STRATUM 5: MOSSES, LICHENS & EPIPHYTES (6 Species)
# ======================================================================
def build_turgor_bladder_lichen(stage: int, variant: int = 0):
    rng = random.Random(501 + stage * 41 + variant * 127)
    b = MeshBuilder(f"turgor_bladder_lichen_s{stage}_v{variant}", botanical=True)
    lobes = 6 if stage == 1 else (11 + variant)
    max_h = 0.15
    b.add_ruffled_cushion(Vector((0, 0, -0.002)), 0.10 if stage == 1 else 0.16, 0.020, lobes=7, segs=22, seed=501 + variant, uv2_x=0.0, anat_tag=0.0, wart_mask=0.72, max_h=max_h)
    for i in range(lobes):
        ang = (i / lobes) * math.tau + rng.uniform(-0.24, 0.24)
        rad = rng.uniform(0.035, 0.075 if stage == 2 else 0.05)
        base = Vector((math.cos(ang) * rad, math.sin(ang) * rad, 0.008))
        b.add_calyx_and_pod(base, base + Vector((math.cos(ang) * 0.016, math.sin(ang) * 0.016, 0.022)), 0.017, 0.017, 0.015, pedicel_r=0.0042, sepals=4, flute_freq=5, flute_amp=0.14, wart_mask=0.78, seed=i * 17 + variant, max_h=max_h)
    _export_flora(b, "turgor_bladder_lichen", stage, variant)


def build_beard_skein_epiphyte(stage: int, variant: int = 0):
    """Braided mossy holdfast clasp (ZERO black saucer hat!) + irregular multi-length draping skeins."""
    rng = random.Random(502 + stage * 37 + variant * 131)
    b = MeshBuilder(f"beard_skein_epiphyte_s{stage}_v{variant}", botanical=True)
    strands = 8 if stage == 1 else (15 + variant * 2)
    max_h = 0.48
    # Braided fibrous woody-mossy holdfast tendrils clasping the bough overhead
    for h in range(4):
        ha = (h / 4.0) * math.tau + variant * 0.6
        p0 = Vector((math.cos(ha) * 0.055, math.sin(ha) * 0.055, 0.022))
        p1 = Vector((math.cos(ha + 0.3) * 0.025, math.sin(ha + 0.3) * 0.025, 0.006))
        p2 = Vector((0.0, 0.0, -0.014))
        b.add_tube([p0, p1, p2], [0.005, 0.009, 0.012], sides=6, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, anat_tag=0.75, wart_mask=0.70, base_ao=0.35, seed=502 + h * 11 + variant)
    # Irregular multi-length draping skeins anchored seamlessly into the braided holdfast
    for i in range(strands):
        ang = (i / strands) * math.tau + rng.uniform(-0.22, 0.22)
        r = rng.uniform(0.005, 0.024)
        top = Vector((math.cos(ang) * r, math.sin(ang) * r, 0.004))
        d = Vector((math.cos(ang) * rng.uniform(0.06, 0.16), math.sin(ang) * rng.uniform(0.06, 0.16), -1.0)).normalized()
        s_len = (0.24 if stage == 1 else 0.42) * rng.uniform(0.68, 1.24)
        b.add_textured_card(top, d, Vector((1, 0, 0)), s_len, rng.uniform(0.022, 0.034), long_segs=7, across_segs=2, camber=0.08, droop=0.05, roll=rng.uniform(-0.4, 0.4), uv2_x=0.0, max_h=max_h, tip_taper=0.72, sub_id=_sub_id(i + variant * 13))
    _export_flora(b, "beard_skein_epiphyte", stage, variant)


def build_tank_cradle_rosette(stage: int, variant: int = 0):
    """Steeply cupped water-holding bromeliad funnel with smooth recessed water meniscus, compact bud & -X bark-clasping roots."""
    rng = random.Random(503 + stage * 41 + variant * 137)
    b = MeshBuilder(f"tank_cradle_rosette_s{stage}_v{variant}", botanical=True)
    leaves = 10 if stage == 1 else (18 + variant * 2)
    max_h = 0.38
    # Compact organic basal rosette core + lateral clasping holdfast roots arching backward into -X trunk bark!
    b.add_sculpted_organ(Vector((0.0, 0.0, 0.016)), 0.044, 0.044, 0.028, flute_freq=6, flute_amp=0.10, taper_top=0.15, seed=503 + variant, uv2_x=1.0, anat_tag=0.55, wart_mask=0.60, base_ao=0.35, max_h=max_h, stacks=6, slices=10)
    for r_i in range(6):
        # Spread roots along the -X / +-Y bark face so they hug the trunk instead of poking into thin air!
        ang = math.pi + (r_i - 2.5) * 0.42 + rng.uniform(-0.08, 0.08)
        p0 = Vector((math.cos(ang) * 0.024, math.sin(ang) * 0.024, 0.018))
        p1 = Vector((math.cos(ang) * 0.068 - 0.015, math.sin(ang) * 0.068, -0.008))
        p2 = Vector((math.cos(ang) * 0.115 - 0.032, math.sin(ang) * 0.115, -0.055 - rng.uniform(0.0, 0.025)))
        b.add_tube([p0, p1, p2], [0.010, 0.0065, 0.0022], sides=6, uv2_x=1.0, max_h=max_h, closed_tip_bud=True, collar_exit_q=0.12, anat_tag=0.55, wart_mask=0.70, base_ao=0.30, seed=503 + r_i * 11 + variant)
    # Compact emerging central bract bud (woody/bract uv2_x=1.0 so it doesn't inherit translucent water shading!)
    b.add_sculpted_organ(Vector((0.0, 0.0, 0.064)), 0.016, 0.016, 0.032 if stage == 2 else 0.020, flute_freq=5, flute_amp=0.16, taper_top=0.55, seed=503 + variant * 17, uv2_x=1.0, anat_tag=0.75, wart_mask=0.55, base_ao=0.40, max_h=max_h, stacks=6, slices=10)
    # Translucent inner tank water meniscus disc tucked cleanly inside the basal leaf funnel
    m_start = len(b.verts)
    m_segs = 18
    m_c = b._push_v(Vector((0, 0, 0.036)), (0.5, 0.5), (2.0, 0.14), (0.55, 1.0, 0.0, 0.5))
    for s in range(m_segs):
        a = (s / m_segs) * math.tau
        b._push_v(Vector((math.cos(a) * 0.028, math.sin(a) * 0.028, 0.037)), (0.5 + 0.5 * math.cos(a), 0.5 + 0.5 * math.sin(a)), (2.0, 0.14), (0.28, 1.0, 0.0, 0.5))
    for s in range(m_segs):
        sn = (s + 1) % m_segs
        b.faces.append((m_c, m_start + 1 + s, m_start + 1 + sn))
    # Steeply cupped overlapping rosette blades forming a true water-holding tank funnel
    for i in range(leaves):
        tier = i % 3
        ang = (i / leaves) * math.tau + tier * 0.25 + rng.uniform(-0.08, 0.08)
        elev = 1.72 if tier == 0 else (1.18 if tier == 1 else 0.78)
        d = Vector((math.cos(ang), math.sin(ang), elev)).normalized()
        l_len = (0.17 if stage == 1 else 0.28) * (0.78 if tier == 0 else (0.98 if tier == 1 else 1.08))
        b.add_textured_card(Vector((math.cos(ang) * 0.018, math.sin(ang) * 0.018, 0.016)), d, Vector((0, 0, 1)), l_len, 0.054, long_segs=7, across_segs=3, camber=-0.12, midrib_fold=-0.24, droop=0.20, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(i + variant * 11))
    _export_flora(b, "tank_cradle_rosette", stage, variant)


def build_glass_bead_mist_lichen(stage: int, variant: int = 0):
    """Organic foliose thallus crust + curved podetia stalks flaring into cup-calyces cradling translucent mist droplets."""
    rng = random.Random(504 + stage * 37 + variant * 109)
    b = MeshBuilder(f"glass_bead_mist_lichen_s{stage}_v{variant}", botanical=True)
    stems = 8 if stage == 1 else (15 + variant * 2)
    max_h = 0.15
    # High-resolution smooth ruffled foliose lichen thallus pads (zero jagged 7-pointed ninja-star cutout!)
    b.add_ruffled_cushion(Vector((0, 0, -0.003)), 0.068, 0.017, lobes=6, segs=36, seed=504 + variant, uv2_x=0.0, anat_tag=0.0, wart_mask=0.68, max_h=max_h)
    b.add_ruffled_cushion(Vector((0.014, -0.010, -0.002)), 0.046, 0.015, lobes=5, segs=28, seed=531 + variant, uv2_x=0.0, anat_tag=0.0, wart_mask=0.65, max_h=max_h)
    for i in range(stems):
        ang = (i / stems) * math.tau + rng.uniform(-0.22, 0.22)
        h = (0.065 if stage == 1 else 0.115) * rng.uniform(0.75, 1.18)
        p0 = Vector((math.cos(ang) * 0.014, math.sin(ang) * 0.014, 0.008))
        p1 = Vector((math.cos(ang + 0.18) * 0.036, math.sin(ang + 0.18) * 0.036, h * 0.55))
        p2 = Vector((math.cos(ang) * 0.052, math.sin(ang) * 0.052, h))
        b.add_calyx_and_pod(p0, p2, 0.0078, 0.0078, 0.0095, pedicel_r=0.0026, sepals=4, flute_freq=3, flute_amp=0.04, wart_mask=0.05, seed=i * 17 + variant, max_h=max_h)
    _export_flora(b, "glass_bead_mist_lichen", stage, variant)


def build_rust_comb_bark_moss(stage: int, variant: int = 0):
    """Irregular undulating velvety bark-hugging moss cushion cluster curved around trunk + fine upright tufts & curved setae sporophytes."""
    rng = random.Random(505 + stage * 43 + variant * 131)
    b = MeshBuilder(f"rust_comb_bark_moss_s{stage}_v{variant}", botanical=True)
    max_h = 0.16
    # Lush irregular multi-lobed matte moss cushion cluster curving around trunk circumference (ZERO splayed daisy petals!)
    lobes_spec = [
        (Vector((0.0, 0.0, 0.002)), 0.095, 0.032, 7),
        (Vector((0.052, 0.032, 0.000)), 0.068, 0.026, 6),
        (Vector((-0.054, 0.024, 0.000)), 0.064, 0.024, 5),
        (Vector((0.016, -0.052, 0.000)), 0.058, 0.022, 5),
        (Vector((-0.032, -0.044, -0.001)), 0.050, 0.020, 5),
    ]
    for li, (lc, lr, lh, ll) in enumerate(lobes_spec[: (3 if stage == 1 else 5)]):
        b.add_ruffled_cushion(lc, lr * rng.uniform(0.92, 1.08), lh * rng.uniform(0.90, 1.12), lobes=ll, segs=20, seed=505 + variant * 13 + li * 7, uv2_x=0.0, anat_tag=0.0, wart_mask=0.72, max_h=max_h, curve_bark_r=0.42)
    # Sculpted organic micro-hummock moss pillows hugging the cushion surface (ZERO square non-alpha cards!)
    tufts = 9 if stage == 1 else (16 + variant * 2)
    for i in range(tufts):
        ang = rng.uniform(0.0, math.tau)
        rad = rng.uniform(0.012, 0.082)
        bx = math.cos(ang) * rad
        by = math.sin(ang) * rad
        curve_z = -(bx * bx) / (2.0 * 0.42)
        b.add_ruffled_cushion(Vector((bx, by, 0.012 + curve_z)), rng.uniform(0.022, 0.036), rng.uniform(0.016, 0.028), lobes=5, segs=12, seed=505 + variant * 31 + i * 11, uv2_x=0.0, anat_tag=0.0, wart_mask=0.78, max_h=max_h, curve_bark_r=0.42)
    # Slender curved setae sporophyte stalks emerging from cushion center
    setae = 5 if stage == 1 else (8 + variant)
    for s in range(setae):
        ang = (s / setae) * math.tau + rng.uniform(-0.22, 0.22)
        rad = rng.uniform(0.015, 0.055)
        bx = math.cos(ang) * rad
        by = math.sin(ang) * rad
        curve_z = -(bx * bx) / (2.0 * 0.42)
        sb = Vector((bx, by, 0.022 + curve_z))
        st = sb + Vector((math.cos(ang) * 0.018, math.sin(ang) * 0.018, rng.uniform(0.042, 0.068)))
        b.add_calyx_and_pod(sb, st, 0.0046, 0.0046, 0.0095, pedicel_r=0.0014, sepals=3, flute_freq=4, flute_amp=0.10, wart_mask=0.50, seed=s * 13 + variant, max_h=max_h)
    _export_flora(b, "rust_comb_bark_moss", stage, variant)


def build_siphon_bulb_air_vine(stage: int, variant: int = 0):
    rng = random.Random(506 + stage * 37 + variant * 107)
    b = MeshBuilder(f"siphon_bulb_air_vine_s{stage}_v{variant}", botanical=True)
    loops = 3 if stage == 1 else (5 + variant % 2)
    max_h = 0.36
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.032, n_roots=4, spread=0.085, root_h=0.026, sink_z=-0.022, seed=506 + variant, max_h=max_h)
    for l in range(loops):
        ang = (l / loops) * math.tau + rng.uniform(-0.24, 0.24)
        pts, rads = [], []
        for s in range(9):
            t = s / 8.0
            pts.append(Vector((math.cos(ang) * 0.24 * t, math.sin(ang) * 0.24 * t, 0.02 + 0.12 * math.sin(t * math.pi))))
            # Inline fusiform swelling near t = 0.38
            sw = 1.0 + 0.55 * math.exp(-(((t - 0.38) / 0.12) ** 2))
            rads.append(max(0.0020, 0.0065 * (1.0 - 0.65 * t) * sw))
        b.add_tube(pts, rads, sides=7, uv2_x=1.0, max_h=max_h, collar_exit_q=0.10, anat_tag=0.30, wart_mask=0.55, seed=l * 17 + variant)
        b.add_calyx_and_pod(pts[3], pts[3] + Vector((0, 0, -0.028)), 0.017, 0.017, 0.030, pedicel_r=0.0032, sepals=4, flute_freq=6, flute_amp=0.14, wart_mask=0.45, seed=l * 23 + variant, max_h=max_h)
        pet = pts[5] + Vector((math.cos(ang + 0.7) * 0.026, math.sin(ang + 0.7) * 0.026, 0.012))
        b.add_tube([pts[5], pet], [0.0038, 0.0020], sides=4, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, collar_exit_q=0.15, anat_tag=0.30, seed=l * 29)
        b.add_textured_card(pet, Vector((math.cos(ang + 0.7), math.sin(ang + 0.7), 0.22)).normalized(), Vector((0, 0, 1)), 0.11, 0.045, long_segs=5, across_segs=2, camber=0.08, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(l * 31 + variant))
    _export_flora(b, "siphon_bulb_air_vine", stage, variant)


# ======================================================================
# STRATUM 6: AQUATIC FLORA (5 Remaining + 2 Unified Above = 7 Aquatic)
# ======================================================================
def build_pebble_clasp_river_pod(stage: int, variant: int = 0):
    rng = random.Random(601 + stage * 37 + variant * 107)
    b = MeshBuilder(f"pebble_clasp_river_pod_s{stage}_v{variant}", botanical=True)
    max_h = 0.24
    # Clasping holdfast rootlets gripping river stones
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.042, n_roots=6, spread=0.095, root_h=0.028, sink_z=-0.022, seed=601 + variant, max_h=max_h)
    fronds = 5 if stage == 1 else (9 + variant)
    for i in range(fronds):
        ang = (i / fronds) * math.tau * 0.45 - 0.65 + rng.uniform(-0.12, 0.12)
        d = Vector((math.cos(ang), math.sin(ang), 0.28)).normalized()
        b.add_textured_card(Vector((0, 0, 0.022)), d, Vector((0, 0, 1)), 0.16 if stage == 1 else 0.26, 0.042, long_segs=6, across_segs=3, camber=0.08, droop=0.05, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(i + variant * 7))
    b.add_calyx_and_pod(Vector((0, 0, 0.022)), Vector((0.022, 0.0, 0.068)), 0.018, 0.014, 0.026, pedicel_r=0.0040, sepals=5, flute_freq=6, flute_amp=0.16, wart_mask=0.58, seed=601 + variant * 13, max_h=max_h)
    _export_flora(b, "pebble_clasp_river_pod", stage, variant)


def build_bubble_comb_creek_moss(stage: int, variant: int = 0):
    rng = random.Random(602 + stage * 41 + variant * 113)
    b = MeshBuilder(f"bubble_comb_creek_moss_s{stage}_v{variant}", botanical=True)
    plumes = 6 if stage == 1 else (11 + variant)
    max_h = 0.25
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.032, n_roots=5, spread=0.072, root_h=0.020, sink_z=-0.020, seed=602 + variant, max_h=max_h)
    for i in range(plumes):
        ang = (i / plumes) * math.tau + rng.uniform(-0.22, 0.22)
        d = Vector((math.cos(ang), math.sin(ang), 0.55)).normalized()
        L = (0.14 if stage == 1 else 0.22) * rng.uniform(0.85, 1.15)
        b.add_textured_card(Vector((0, 0, 0.012)), d, Vector((0, 0, 1)), L, 0.036, long_segs=6, across_segs=2, camber=0.10, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(i + variant * 7))
        anchor = d * (L * 0.62) + Vector((0, 0, 0.012))
        b.add_calyx_and_pod(anchor, anchor + Vector((math.cos(ang + 1.0) * 0.016, math.sin(ang + 1.0) * 0.016, 0.020)), 0.0085, 0.0085, 0.0105, pedicel_r=0.0020, sepals=3, flute_freq=3, flute_amp=0.04, wart_mask=0.05, seed=i * 13 + variant, max_h=max_h)
    _export_flora(b, "bubble_comb_creek_moss", stage, variant)


def build_lantern_bladder_wort(stage: int, variant: int = 0):
    rng = random.Random(603 + stage * 43 + variant * 127)
    b = MeshBuilder(f"lantern_bladder_wort_s{stage}_v{variant}", botanical=True)
    stems = 4 if stage == 1 else (7 + variant)
    max_h = 0.30
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.028, n_roots=4, spread=0.068, root_h=0.020, sink_z=-0.020, seed=603 + variant, max_h=max_h)
    for i in range(stems):
        ang = (i / stems) * math.tau + rng.uniform(-0.24, 0.24)
        d = Vector((math.cos(ang) * 0.52, math.sin(ang) * 0.52, 1.0)).normalized()
        L = (0.16 if stage == 1 else 0.26) * rng.uniform(0.85, 1.15)
        pts = [Vector((0, 0, 0.008)), d * (L * 0.48) + Vector((0.016 * math.sin(i + variant), 0.012 * math.cos(i), 0)), d * L]
        b.add_tube(pts, [0.006, 0.004, 0.0016], sides=5, uv2_x=1.0, max_h=max_h, collar_exit_q=0.10, anat_tag=0.30, wart_mask=0.35, seed=i * 13 + variant)
        b.add_textured_card(pts[1] * 0.72, d, Vector((0, 0, 1)), L * 0.68, 0.042, long_segs=6, across_segs=2, camber=0.06, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(i + variant * 11))
        b.add_calyx_and_pod(pts[1], pts[1] + Vector((math.cos(ang + 1.2) * 0.024, math.sin(ang + 1.2) * 0.024, 0.016)), 0.014, 0.014, 0.022, pedicel_r=0.0024, sepals=4, flute_freq=6, flute_amp=0.14, wart_mask=0.30, seed=i * 19 + variant, max_h=max_h)
    _export_flora(b, "lantern_bladder_wort", stage, variant)


def build_chimney_spore_bog_lotus(stage: int, variant: int = 0):
    """Curved petioles with peltate navel hubs + tall porous fluted spore chimney emerging cleanly above pond surface (z = 0.44..0.52m) with recessed ostiole hood."""
    rng = random.Random(604 + stage * 37 + variant * 131)
    b = MeshBuilder(f"chimney_spore_bog_lotus_s{stage}_v{variant}", botanical=True)
    pads = 4 if stage == 1 else (7 + variant)
    max_h = 0.54
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.044, n_roots=5, spread=0.11, root_h=0.032, sink_z=-0.024, seed=604 + variant, max_h=max_h)
    for i in range(pads):
        ang = (i / pads) * math.tau + rng.uniform(-0.16, 0.16)
        rad = (0.09 if stage == 1 else 0.17) * rng.uniform(0.85, 1.15)
        pad_z = 0.16 + rng.uniform(-0.015, 0.018)
        mid = Vector((math.cos(ang) * rad * 0.48, math.sin(ang) * rad * 0.48, pad_z * 0.62))
        hub = Vector((math.cos(ang) * rad, math.sin(ang) * rad, pad_z - 0.010))
        b.add_tube([Vector((0, 0, 0.01)), mid, hub], [0.0085, 0.0062, 0.0080], sides=6, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, collar_exit_q=0.10, rib_freq=4, rib_amp=0.08, anat_tag=0.30, tip_ao=0.30, seed=i * 11 + variant)
        b.add_ruffled_cushion(hub + Vector((0, 0, 0.012)), 0.075 if stage == 1 else 0.115, -0.012, lobes=7, segs=18, seed=i * 13 + variant, uv2_x=0.0, anat_tag=0.0, wart_mask=0.20, max_h=max_h)

    # Tall porous fluted spore chimney emerging cleanly above pond surface (z = 0.44..0.52m) with recessed ostiole hood
    ch = (0.30 if stage == 1 else (0.45 + variant * 0.03))
    lean_x = rng.uniform(-0.018, 0.018)
    lean_y = rng.uniform(-0.018, 0.018)
    c_pts = [
        Vector((0, 0, 0.0)),
        Vector((lean_x * 0.4 + 0.012, lean_y * 0.4, ch * 0.35)),
        Vector((lean_x * 0.8, lean_y * 0.8, ch * 0.72)),
        Vector((lean_x, lean_y, ch)),
    ]
    b.add_tube(c_pts, [0.022, 0.017, 0.015, 0.022], sides=10, uv2_x=1.0, max_h=max_h, closed_tip_bud=False, collar_exit_q=0.10, rib_freq=8, rib_amp=0.14, surface_warts=4, anat_tag=0.55, wart_mask=0.80, seed=604 + variant * 19)
    # Gracefully flared, fluted trumpet spore cowl with rolled margin & dark recessed ostiole throat (zero blocky potato!)
    top_c = c_pts[-1]
    hood_segs = 24
    h_start = len(b.verts)
    oid = _sub_id(604 + variant * 23)
    profile = [
        (0.020, -0.004, 0.45),
        (0.026, 0.018, 0.72),
        (0.036, 0.042, 0.88),
        (0.046, 0.064, 0.96),
        (0.048, 0.074, 0.94),
        (0.038, 0.078, 0.80),
        (0.024, 0.062, 0.42),
        (0.012, 0.036, 0.22),
        (0.005, 0.016, 0.16),
    ]
    for ri, (rr, dz, ao_h) in enumerate(profile):
        for s in range(hood_segs):
            a = (s / hood_segs) * math.tau
            fl = 1.0 + 0.11 * math.cos(a * 8.0 + variant)
            hood_lip = 0.016 * (0.5 + 0.5 * math.cos(a)) if ri in (3, 4, 5) else 0.0
            pos = top_c + Vector((math.cos(a) * rr * fl, math.sin(a) * rr * fl, dz + hood_lip))
            b._push_v(pos, (s / hood_segs, ri / (len(profile) - 1)), (2.0, _clamp01(pos.z / max_h)), (ao_h, 1.0, 0.30, oid))
    for ri in range(len(profile) - 1):
        for s in range(hood_segs):
            sn = (s + 1) % hood_segs
            a = h_start + ri * hood_segs + s
            b_i = h_start + ri * hood_segs + sn
            c = h_start + (ri + 1) * hood_segs + sn
            d = h_start + (ri + 1) * hood_segs + s
            b.faces.append((a, b_i, c, d))
    _export_flora(b, "chimney_spore_bog_lotus", stage, variant)


def build_silt_curtain_horn_alga(stage: int, variant: int = 0):
    rng = random.Random(605 + stage * 37 + variant * 113)
    b = MeshBuilder(f"silt_curtain_horn_alga_s{stage}_v{variant}", botanical=True)
    fronds = 7 if stage == 1 else (14 + variant * 2)
    max_h = 0.35
    b.add_root_crown(Vector((0, 0, 0)), r_collar=0.036, n_roots=5, spread=0.080, root_h=0.024, sink_z=-0.022, seed=605 + variant, max_h=max_h)
    for i in range(fronds):
        ang = (i / fronds) * math.tau + rng.uniform(-0.22, 0.22)
        d = Vector((math.cos(ang) * 0.45, math.sin(ang) * 0.45, 1.0)).normalized()
        b.add_textured_card(Vector((0, 0, 0.012)), d, Vector((0, 0, 1)), (0.18 if stage == 1 else 0.30) * rng.uniform(0.85, 1.15), 0.035, long_segs=7, across_segs=3, camber=0.10, droop=0.05, uv2_x=0.0, max_h=max_h, sub_id=_sub_id(i + variant * 7))
    _export_flora(b, "silt_curtain_horn_alga", stage, variant)


# ======================================================================
# UTILITY FAUNA (All 7 — High-Detail Segmented Anatomy, Recessed Coxal Sockets, Seam-Hidden UVs, Crease AO)
# ======================================================================
def _add_segmented_hull(
    b: MeshBuilder,
    pts: list[Vector],
    rx_list: list[float],
    rz_list: list[float],
    sides: int = 16,
    seg_grooves: list[int] | None = None,
    uv2_x: float = 0.0,
    max_h: float = 0.35,
    seed: int = 1,
):
    """Smooth rounded dorso-ventrally sculpted segmented hull with zero flat cap pinching and recessed inter-segment AO."""
    n_pts = len(pts)
    # Add rounded anterior & posterior dome poles (2 smooth taper rings each, zero flat planar cap!)
    t0 = (pts[1] - pts[0]).normalized()
    t1 = (pts[-1] - pts[-2]).normalized()
    p_list = [pts[0] - t0 * (rx_list[0] * 0.72), pts[0] - t0 * (rx_list[0] * 0.34)] + list(pts) + [pts[-1] + t1 * (rx_list[-1] * 0.34), pts[-1] + t1 * (rx_list[-1] * 0.72)]
    rx_l = [rx_list[0] * 0.14, rx_list[0] * 0.65] + list(rx_list) + [rx_list[-1] * 0.65, rx_list[-1] * 0.14]
    rz_l = [rz_list[0] * 0.14, rz_list[0] * 0.65] + list(rz_list) + [rz_list[-1] * 0.65, rz_list[-1] * 0.14]
    total = len(p_list)

    groove_set = set((g + 2) for g in (seg_grooves or []))
    oid = _sub_id(seed * 17 + 3)
    start_idx = len(b.verts)
    arc = 0.0

    for i in range(total):
        p = p_list[i]
        if i > 0:
            arc += (p - p_list[i - 1]).length
        is_groove = i in groove_set
        rx = rx_l[i] * (0.86 if is_groove else 1.0)
        rz = rz_l[i] * (0.86 if is_groove else 1.0)
        ao_seg = 0.32 if is_groove else 0.96
        for s in range(sides):
            ang = (s / sides) * math.tau
            # Seam-hidden cylindrical UVs mapped smoothly around ventral seam
            ca = math.cos(ang)
            sa = math.sin(ang)
            # Flattened ventral belly + domed dorsal carapace
            z_off = sa * rz * (0.62 if sa < 0.0 else 1.08)
            x_off = ca * rx
            pos = Vector((p.x + x_off, p.y, p.z + z_off))
            u_coord = 0.5 + 0.48 * math.sin(ang * 0.5)
            v_coord = arc * 1.4
            ao_v = ao_seg * (0.65 if sa < -0.35 else 1.0)
            b._push_v(pos, (u_coord, v_coord), (uv2_x, _clamp01(pos.z / max_h)), (ao_v, 0.55, 0.65 if sa > 0 else 0.30, oid))

    for i in range(total - 1):
        for s in range(sides):
            sn = (s + 1) % sides
            a = start_idx + i * sides + s
            b_i = start_idx + i * sides + sn
            c = start_idx + (i + 1) * sides + sn
            d = start_idx + (i + 1) * sides + s
            b.faces.append((a, b_i, c, d))

    # Tiny smooth pole vertices at anterior/posterior tips
    c0 = b._push_v(p_list[0] - t0 * (rx_list[0] * 0.12), (0.5, 0.0), (uv2_x, _clamp01(p_list[0].z / max_h)), (0.72, 0.55, 0.4, oid))
    for s in range(sides):
        sn = (s + 1) % sides
        b.faces.append((c0, start_idx + sn, start_idx + s))
    c1 = b._push_v(p_list[-1] + t1 * (rx_list[-1] * 0.12), (0.5, arc * 1.4), (uv2_x, _clamp01(p_list[-1].z / max_h)), (0.72, 0.55, 0.4, oid))
    last = start_idx + (total - 1) * sides
    for s in range(sides):
        sn = (s + 1) % sides
        b.faces.append((c1, last + s, last + sn))


def _add_coxal_leg(
    b: MeshBuilder,
    socket: Vector,
    coxa: Vector,
    femur: Vector,
    tibia: Vector,
    tarsus: Vector,
    r_base: float = 0.020,
    seed: int = 1,
    max_h: float = 0.35,
):
    """Articulated coxa/trochanter/femur/tibia/tarsus leg seated in a recessed ventral coxal socket with crease AO."""
    # Recessed coxal rim collar on body wall
    b.add_sculpted_organ(socket, r_base * 1.45, r_base * 1.45, r_base * 1.20, flute_freq=4, flute_amp=0.10, seed=seed * 7, uv2_x=1.0, anat_tag=0.75, wart_mask=0.35, base_ao=0.25, max_h=max_h, stacks=4, slices=8)
    b.add_tube(
        [socket, coxa, femur, tibia, tarsus],
        [r_base * 1.25, r_base * 1.05, r_base * 0.78, r_base * 0.48, max(0.003, r_base * 0.20)],
        sides=7,
        uv2_x=1.0,
        max_h=max_h,
        closed=True,
        organic=False,
        subdivide=2,
        tile_m=0.40,
        collar_exit_q=0.10,
        nodes=[(0.36, 1.24, "scar"), (0.68, 1.18, "scar")],
        anat_tag=0.55,
        wart_mask=0.35,
        base_ao=0.26,
        seed=seed,
    )


def build_glass_edge_aerator():
    """Segmented dorsal tergite body + feathered dorsal gill filaments in sockets + articulated antennae."""
    b = MeshBuilder("glass_edge_aerator")
    pts = [Vector((0, -0.34 + i * 0.072, 0.10 + 0.055 * math.sin(i * 0.40))) for i in range(11)]
    rxs = [0.036, 0.068, 0.095, 0.108, 0.104, 0.092, 0.078, 0.062, 0.046, 0.032, 0.020]
    rzs = [0.030, 0.056, 0.080, 0.088, 0.084, 0.074, 0.062, 0.050, 0.038, 0.026, 0.016]
    _add_segmented_hull(b, pts, rxs, rzs, sides=16, seg_grooves=[2, 4, 6, 8], seed=1)
    # Feathered/lobed dorsal gill filaments seated in paired dorsal sockets
    for i in range(2, 8):
        for sgn in (-1, 1):
            base = pts[i] + Vector((sgn * rxs[i] * 0.34, 0.0, rzs[i] * 0.84))
            mid = base + Vector((sgn * 0.022, 0.015, 0.042))
            tip = mid + Vector((sgn * 0.016, 0.022, 0.036))
            b.add_tube([base, mid, tip], [0.013, 0.009, 0.0025], sides=6, uv2_x=2.0, max_h=0.35, closed=True, collar_exit_q=0.14, base_ao=0.28, seed=i * 11 + sgn)
    # Articulated cephalic antennae + paired cerci tails + ventral swimming legs
    for k in (-1, 1):
        p0 = pts[1] + Vector((k * 0.032, -0.025, 0.010))
        b.add_tube([p0, p0 + Vector((k * 0.075, -0.11, 0.048)), p0 + Vector((k * 0.135, -0.22, 0.024))], [0.014, 0.008, 0.0025], sides=6, uv2_x=1.0, max_h=0.35, closed=True, collar_exit_q=0.12, base_ao=0.28, seed=30 + k)
        b.add_tube([pts[-2], pts[-1] + Vector((k * 0.055, 0.11, -0.012))], [0.014, 0.004], sides=6, uv2_x=1.0, max_h=0.35, closed=True, collar_exit_q=0.14, base_ao=0.30, seed=40 + k)
        # Anchor all 6 legs directly inside ventral hull at pts[idx] (ZERO floating detached legs!)
        for lg, seg_idx in enumerate((2, 4, 6)):
            bp = pts[seg_idx]
            rx_s = rxs[seg_idx]
            rz_s = rzs[seg_idx]
            coxa = Vector((k * rx_s * 0.52, bp.y, bp.z - rz_s * 0.28))
            troch = Vector((k * (rx_s * 0.95 + 0.012), bp.y - 0.008, bp.z - rz_s * 0.38))
            knee = Vector((k * (rx_s + 0.068), bp.y - 0.015, bp.z - rz_s * 0.15))
            tibia = Vector((k * (rx_s + 0.115), bp.y - 0.025, 0.052))
            tarsus = Vector((k * (rx_s + 0.132), bp.y - 0.028, 0.005))
            _add_coxal_leg(b, coxa, troch, knee, tibia, tarsus, r_base=0.014, seed=50 + k * 7 + lg)
    b.finish_and_export(OUT_DIR / "glass_edge_aerator" / "model.glb")


def build_caddis_masonry_shredder():
    """Open-mouthed beveled tubular masonry case with varied angular stone plates + articulated head/thorax & socketed grasping legs."""
    rng = random.Random(702)
    b = MeshBuilder("caddis_masonry_shredder")
    # Open-mouthed beveled masonry tube casing (anterior rim at y=-0.16, tapered closed rear at y=+0.28)
    case_pts = [Vector((0, -0.16 + i * 0.088, 0.115 + 0.008 * math.sin(i))) for i in range(6)]
    case_rxs = [0.115, 0.122, 0.116, 0.102, 0.080, 0.044]
    case_rzs = [0.110, 0.118, 0.112, 0.098, 0.076, 0.042]
    _add_segmented_hull(b, case_pts, case_rxs, case_rzs, sides=16, seg_grooves=[], seed=2)
    # Varied angular stone/pebble masonry plates seated along exterior of case
    for i in range(5):
        cy = -0.13 + i * 0.082
        cr = 0.112 - i * 0.012
        for k in range(6):
            ang = (k / 6.0) * math.tau + i * 0.52 + rng.uniform(-0.18, 0.18)
            p = Vector((math.cos(ang) * cr * 0.88, cy + rng.uniform(-0.015, 0.015), 0.115 + math.sin(ang) * cr * 0.86))
            b.add_sculpted_organ(p, rng.uniform(0.028, 0.044), rng.uniform(0.032, 0.048), rng.uniform(0.022, 0.034), flute_freq=rng.randint(3, 5), flute_amp=0.22, noise_amp=0.14, seed=i * 13 + k + 70, uv2_x=0.0, anat_tag=0.55, wart_mask=0.80, base_ao=0.26, max_h=0.35, stacks=6, slices=8)
    # Protruding segmented larval head & thorax emerging cleanly from open mouth
    head_pts = [Vector((0, -0.12, 0.105)), Vector((0, -0.20, 0.098)), Vector((0, -0.28, 0.092)), Vector((0, -0.34, 0.084))]
    _add_segmented_hull(b, head_pts, [0.082, 0.074, 0.062, 0.045], [0.074, 0.066, 0.056, 0.040], sides=14, seg_grooves=[1, 2], uv2_x=1.0, seed=3)
    for side in (-1, 1):
        for leg in range(3):
            y = -0.18 - leg * 0.048
            _add_coxal_leg(b, Vector((side * 0.052, y, 0.082)), Vector((side * 0.085, y - 0.01, 0.086)), Vector((side * 0.155, y - 0.025, 0.115)), Vector((side * 0.195, y - 0.045, 0.055)), Vector((side * 0.215, y - 0.055, 0.005)), r_base=0.016, seed=80 + side * 9 + leg)
    b.finish_and_export(OUT_DIR / "caddis_masonry_shredder" / "model.glb")


def build_lichen_fringe_grazer():
    """Smooth dorso-ventrally flattened slug-like body with rounded oral veil + undulating organic mantle-skirt lobes."""
    b = MeshBuilder("lichen_fringe_grazer")
    pts = [Vector((0, -0.26 + i * 0.088, 0.056 + 0.014 * math.sin(i * 0.72))) for i in range(7)]
    rxs = [0.062, 0.108, 0.132, 0.138, 0.120, 0.088, 0.042]
    rzs = [0.036, 0.062, 0.078, 0.082, 0.070, 0.052, 0.026]
    _add_segmented_hull(b, pts, rxs, rzs, sides=16, seg_grooves=[2, 4], seed=4)
    # Undulating organic mantle-skirt lobes integrated along body perimeter + paired anterior tentacles
    for side in (-1, 1):
        for i in range(1, 6):
            p = pts[i] + Vector((side * rxs[i] * 0.72, 0.0, 0.004))
            lobe_mid = p + Vector((side * 0.045, 0.012 * math.sin(i * 1.4), 0.018))
            lobe_tip = p + Vector((side * 0.082, 0.020 * math.cos(i * 1.2), 0.005))
            b.add_tube([p, lobe_mid, lobe_tip], [0.024, 0.018, 0.006], sides=7, uv2_x=2.0, max_h=0.25, closed=True, collar_exit_q=0.14, base_ao=0.30, seed=40 + side * 11 + i)
        # Paired anterior sensory rhinophores
        rh0 = pts[0] + Vector((side * 0.028, -0.020, 0.020))
        b.add_tube([rh0, rh0 + Vector((side * 0.035, -0.065, 0.048)), rh0 + Vector((side * 0.055, -0.105, 0.065))], [0.012, 0.007, 0.003], sides=6, uv2_x=1.0, max_h=0.25, closed=True, collar_exit_q=0.14, base_ao=0.28, seed=90 + side)
    b.finish_and_export(OUT_DIR / "lichen_fringe_grazer" / "model.glb")


def build_spore_mite_courier():
    """Articulated cephalothorax + pedicel waist + ovoid abdomen + anatomical chelicerae/palps + 8 coxal-socketed legs."""
    b = MeshBuilder("spore_mite_courier")
    pts = [Vector((0, -0.20, 0.095)), Vector((0, -0.11, 0.112)), Vector((0, -0.03, 0.105)), Vector((0, 0.08, 0.132)), Vector((0, 0.20, 0.118))]
    rxs = [0.056, 0.082, 0.062, 0.148, 0.105]
    rzs = [0.048, 0.070, 0.054, 0.125, 0.090]
    _add_segmented_hull(b, pts, rxs, rzs, sides=16, seg_grooves=[2], seed=5)
    # Anatomical paired pedipalps & chelicerae at anterior head
    for side in (-1, 1):
        p0 = Vector((side * 0.028, -0.22, 0.088))
        b.add_tube([p0, p0 + Vector((side * 0.028, -0.055, 0.012)), p0 + Vector((side * 0.015, -0.095, -0.014))], [0.014, 0.009, 0.003], sides=6, uv2_x=1.0, max_h=0.30, closed=True, collar_exit_q=0.14, base_ao=0.28, seed=110 + side)
        # 4 articulated legs per side anchored cleanly inside cephalothorax prosoma (never on narrow pedicel waist!)
        for leg in range(4):
            y = -0.175 + leg * 0.034
            spread_y = (leg - 1.5) * 0.062
            _add_coxal_leg(
                b,
                Vector((side * 0.044, y, 0.088)),
                Vector((side * 0.082, y + spread_y * 0.22, 0.094)),
                Vector((side * 0.185, y + spread_y * 0.65, 0.148)),
                Vector((side * 0.248, y + spread_y * 0.92, 0.074)),
                Vector((side * 0.272, y + spread_y, 0.005)),
                r_base=0.014,
                seed=120 + side * 13 + leg,
            )
    b.finish_and_export(OUT_DIR / "spore_mite_courier" / "model.glb")


def build_cup_skimmer_amphipod():
    """Curved segmented amphipod carapace plates with rounded head/telson + antennae + coxal-socketed oar legs."""
    b = MeshBuilder("cup_skimmer_amphipod")
    pts = [Vector((0, -0.28 + i * 0.092, 0.075 + 0.036 * math.sin(i * 0.52))) for i in range(7)]
    rxs = [0.065, 0.125, 0.165, 0.160, 0.132, 0.092, 0.044]
    rzs = [0.054, 0.098, 0.128, 0.122, 0.098, 0.068, 0.032]
    _add_segmented_hull(b, pts, rxs, rzs, sides=16, seg_grooves=[1, 2, 3, 4, 5], seed=6)
    for side in (-1, 1):
        # Curved anterior antennae
        a0 = pts[0] + Vector((side * 0.032, -0.025, 0.015))
        b.add_tube([a0, a0 + Vector((side * 0.065, -0.095, 0.032)), a0 + Vector((side * 0.115, -0.175, 0.012))], [0.013, 0.007, 0.0025], sides=6, uv2_x=1.0, max_h=0.25, closed=True, collar_exit_q=0.14, base_ao=0.28, seed=160 + side)
        # 3 articulated paddle-oar legs per side with recessed sternal sockets
        for oar in range(3):
            y = -0.14 + oar * 0.11
            _add_coxal_leg(
                b,
                Vector((side * 0.115, y, 0.068)),
                Vector((side * 0.155, y - 0.01, 0.065)),
                Vector((side * 0.245, y - 0.035, 0.055)),
                Vector((side * 0.325, y + 0.025, 0.032)),
                Vector((side * 0.365, y + 0.065, 0.015)),
                r_base=0.018,
                seed=170 + side * 11 + oar,
            )
    b.finish_and_export(OUT_DIR / "cup_skimmer_amphipod" / "model.glb")


def build_snorkel_silt_grazer():
    """Soft muscular foot/head emerging cleanly from spiral-ribbed domed shell + fleshy mantle collar feeding tapered breathing siphon."""
    b = MeshBuilder("snorkel_silt_grazer")
    # Soft muscular snail foot with rounded anterior head & paired eye-tentacles
    foot_pts = [Vector((0, -0.19, 0.038)), Vector((0, -0.08, 0.044)), Vector((0, 0.04, 0.046)), Vector((0, 0.15, 0.036))]
    _add_segmented_hull(b, foot_pts, [0.068, 0.092, 0.088, 0.058], [0.038, 0.048, 0.046, 0.032], sides=14, seg_grooves=[], uv2_x=1.0, max_h=0.45, seed=7)
    for side in (-1, 1):
        t0 = Vector((side * 0.032, -0.21, 0.048))
        b.add_tube([t0, t0 + Vector((side * 0.042, -0.055, 0.032)), t0 + Vector((side * 0.065, -0.095, 0.045))], [0.010, 0.006, 0.0025], sides=6, uv2_x=1.0, max_h=0.45, closed=True, collar_exit_q=0.14, base_ao=0.28, seed=210 + side)
    # Sculpted spiral-whorled aquatic shell (main body whorl + offset apex whorl)
    b.add_sculpted_organ(Vector((0.0, 0.02, 0.125)), 0.142, 0.168, 0.118, flute_freq=10, flute_amp=0.10, taper_top=0.30, seed=5, uv2_x=0.0, anat_tag=0.55, wart_mask=0.50, base_ao=0.30, max_h=0.45, stacks=12, slices=18)
    b.add_sculpted_organ(Vector((0.068, 0.078, 0.158)), 0.075, 0.082, 0.068, flute_freq=8, flute_amp=0.12, taper_top=0.42, seed=6, uv2_x=0.0, anat_tag=0.55, wart_mask=0.50, base_ao=0.28, max_h=0.45, stacks=8, slices=12)
    # Fleshy mantle collar fold around shell aperture + organically curved tapered breathing siphon with rolled flared ostiole lip
    b.add_sculpted_organ(Vector((0.0, -0.095, 0.092)), 0.062, 0.052, 0.040, flute_freq=6, flute_amp=0.14, seed=7, uv2_x=1.0, anat_tag=0.75, wart_mask=0.40, base_ao=0.26, max_h=0.45, stacks=6, slices=12)
    b.add_tube(
        [
            Vector((0.0, -0.095, 0.082)),
            Vector((-0.012, -0.145, 0.195)),
            Vector((-0.008, -0.168, 0.310)),
            Vector((0.0, -0.155, 0.398)),
            Vector((0.002, -0.152, 0.415)),
            Vector((0.001, -0.154, 0.402)),
        ],
        [0.032, 0.023, 0.017, 0.019, 0.023, 0.010],
        sides=12,
        uv2_x=2.0,
        max_h=0.45,
        closed=False,
        closed_tip_bud=False,
        collar_exit_q=0.10,
        base_ao=0.26,
        tip_ao=0.22,
        seed=8,
    )
    b.finish_and_export(OUT_DIR / "snorkel_silt_grazer" / "model.glb")


def build_pebble_back_shredder():
    """Sculpted segmented isopod dome carapace + embedded organic mineral nodules + jointed coxal-socketed legs + antennae."""
    rng = random.Random(707)
    b = MeshBuilder("pebble_back_shredder")
    pts = [Vector((0, -0.24 + i * 0.096, 0.082 + 0.014 * math.sin(i * 0.6))) for i in range(6)]
    rxs = [0.080, 0.142, 0.172, 0.165, 0.130, 0.062]
    rzs = [0.058, 0.102, 0.122, 0.118, 0.092, 0.046]
    _add_segmented_hull(b, pts, rxs, rzs, sides=16, seg_grooves=[1, 2, 3, 4], seed=9)
    # Embedded irregular mineral/chitin nodules integrated smoothly into dorsal ridges
    for i in range(1, 5):
        for k in range(3):
            ox = (k - 1) * 0.068 + rng.uniform(-0.012, 0.012)
            pz = pts[i].z + rzs[i] * (0.94 - abs(k - 1) * 0.18)
            b.add_sculpted_organ(Vector((ox, pts[i].y + rng.uniform(-0.015, 0.015), pz)), rng.uniform(0.032, 0.048), rng.uniform(0.030, 0.044), rng.uniform(0.020, 0.030), flute_freq=5, flute_amp=0.18, seed=i * 19 + k, uv2_x=0.0, anat_tag=0.75, wart_mask=0.85, base_ao=0.28, max_h=0.30, stacks=6, slices=8)
    for side in (-1, 1):
        # Short tactile antennae
        a0 = pts[0] + Vector((side * 0.036, -0.025, 0.008))
        b.add_tube([a0, a0 + Vector((side * 0.055, -0.075, 0.018)), a0 + Vector((side * 0.088, -0.125, -0.008))], [0.013, 0.008, 0.003], sides=6, uv2_x=1.0, max_h=0.30, closed=True, collar_exit_q=0.14, base_ao=0.28, seed=240 + side)
        for leg in range(3):
            y = -0.12 + leg * 0.115
            _add_coxal_leg(b, Vector((side * 0.112, y, 0.068)), Vector((side * 0.145, y, 0.072)), Vector((side * 0.215, y, 0.102)), Vector((side * 0.252, y, 0.050)), Vector((side * 0.268, y, 0.005)), r_base=0.017, seed=250 + side * 11 + leg)
    b.finish_and_export(OUT_DIR / "pebble_back_shredder" / "model.glb")


# ======================================================================
# ORGANIC FACETED RIVER PEBBLE PROP (Replaces SphereMesh CreekPebbles)
# ======================================================================
def build_creek_pebble_prop():
    """Water-worn faceted river cobble with organic asymmetry & smooth bevels."""
    b = MeshBuilder("creek_pebble")
    b.add_sculpted_organ(
        Vector((0.0, 0.0, 0.0)),
        0.52,
        0.44,
        0.34,
        flute_freq=4,
        flute_amp=0.14,
        taper_top=0.16,
        taper_bot=-0.08,
        noise_amp=0.14,
        seed=9091,
        uv2_x=0.0,
        anat_tag=0.55,
        wart_mask=0.50,
        base_ao=0.55,
        max_h=0.50,
        stacks=9,
        slices=12,
    )
    b.finish_and_export(PROPS_DIR / "creek_pebble.glb")


FLORA_BUILDERS = [
    # Wave 1 Unified (7)
    build_silt_umbrella_fern,
    build_bladder_gourd_shrub,
    build_cleft_ear_herb,
    build_wire_stitch_runner,
    build_calcifying_drip_moss,
    build_ribbon_vein_current_weed,
    build_coin_pelt_floating_mat,
    # Stratum 2-6 Remaining (31) -> Total = 38 active flora
    build_knuckle_cane_reed,
    build_soot_velvet_giant_forb,
    build_tallow_bell_stalk,
    build_thigmotropic_resin_strangler,
    build_bell_rung_cane_horsetail,
    build_sponge_gall_elderbrush,
    build_lattice_veil_stinkhorn,
    build_hump_leaf_bramble,
    build_pitcher_cowl_fungus,
    build_pelt_shield_forb,
    build_rattle_sedge_tussock,
    build_bellows_frond_cycad,
    build_wax_bead_umbrella_sedge,
    build_chalk_plate_shelf_cluster,
    build_bristle_mat_turf,
    build_litter_tongue_sedge,
    build_silt_cress_creeper,
    build_dew_lens_puddle_violet,
    build_pebble_toe_succulent,
    build_spore_quill_lawn_rush,
    build_turgor_bladder_lichen,
    build_beard_skein_epiphyte,
    build_tank_cradle_rosette,
    build_glass_bead_mist_lichen,
    build_rust_comb_bark_moss,
    build_siphon_bulb_air_vine,
    build_pebble_clasp_river_pod,
    build_bubble_comb_creek_moss,
    build_lantern_bladder_wort,
    build_chimney_spore_bog_lotus,
    build_silt_curtain_horn_alga,
]


def main():
    for fn in FLORA_BUILDERS:
        fn(1, 0)
        for v in (0, 1, 2):
            fn(2, v)
    build_glass_edge_aerator()
    build_caddis_masonry_shredder()
    build_lichen_fringe_grazer()
    build_spore_mite_courier()
    build_cup_skimmer_amphipod()
    build_snorkel_silt_grazer()
    build_pebble_back_shredder()
    build_creek_pebble_prop()
    print(f"Built {len(FLORA_BUILDERS)} flora species (stage1 + 3 mature variants each), 7 fauna GLBs, and creek_pebble.glb.")


if __name__ == "__main__":
    main()
