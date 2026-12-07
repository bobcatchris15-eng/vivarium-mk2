"""
Extensible Botanical Organ-Kit Generator for Vivarium Mk 2 (Blender 5.2+ / Godot 4).

Generates modular, per-species organ kits (`crown.glb`, `leaf_*.glb`, `organ_*.glb`)
designed for true FSPM organ-level tropism, continuous UV2 unfurling, and PBR visual
parity with `species_pbr_flora.gdshader`.

Design philosophy:
  - Functional slots (`crown`, `leaf`, `organ`) are decoupled from anatomical form:
    e.g. a `crown` can be a gnarled buttress root, an imbricated palm/cycad leaf-sheath
    pseudostem, a fissured pachycaul water-storage caudex, or a mycelial volva cup.
  - Fictional species are grounded in real ecological adaptations (drip-tips, cistern
    gutters, sori clusters, thigmotropic tendrils, corky galls, lacy indusium veils,
    peristome pitchers) — uncanny, lumpy, tactile, and utilitarian rather than cute.

Vertex Attribute Contract (matches `species_pbr_flora.gdshader` 1:1):
  - Pivot: Strictly at (0, 0, 0) (attachment base / soil collar), Blender Z-up -> glTF Y-up.
  - UVMap (`UV`): Material texture coordinates.
  - GrowthUV (`UV2`):
      x = part_tag (0.0 = leaf/frond, 1.0 = stem/petiole/sheath, 2.0 = secondary organ, 3.0 = tertiary fuzz/tassel)
      y = tip_t    (0.0 at base/attachment -> 1.0 at distal tip; flipped by glTF exporter & shader)
  - Col (`COLOR_0`, linear FLOAT_COLOR on CORNER domain):
      R = JointAO        (0.22 at forks/sheaths/crevices -> 1.0 exposed)
      G = AnatomicalTag  (0.0 leaf, 0.30 petiole/culm, 0.55 woody bark/stipe, 0.75 collar/sheath/volva, 1.0 organ)
      B = WartPropensity (0.0..1.0)
      A = SubOrganID     (0.04..0.96 deterministic per-sub-organ hash)

Usage:
  blender --background --python tools/organ_kit_generator.py -- --species all
  blender --background --python tools/organ_kit_generator.py -- --species silt_umbrella_fern
  python3 tools/organ_kit_generator.py --dry-run --species all   # Geometry/contract validation without Blender
"""

from __future__ import annotations

import argparse
import json
import math
import os
import random
import sys
import time
import zlib
from dataclasses import dataclass, field
from pathlib import Path
from typing import Callable, Any

try:
    import bpy
    from mathutils import Vector
    HAS_BLENDER = True
except ImportError:
    HAS_BLENDER = False

    class Vector:  # Minimal 3D vector fallback for headless dry-run validation
        __slots__ = ("x", "y", "z")

        def __init__(self, coords=(0.0, 0.0, 0.0)):
            self.x = float(coords[0])
            self.y = float(coords[1])
            self.z = float(coords[2])

        def __add__(self, o: "Vector") -> "Vector":
            return Vector((self.x + o.x, self.y + o.y, self.z + o.z))

        def __sub__(self, o: "Vector") -> "Vector":
            return Vector((self.x - o.x, self.y - o.y, self.z - o.z))

        def __mul__(self, s: float) -> "Vector":
            return Vector((self.x * s, self.y * s, self.z * s))

        def __rmul__(self, s: float) -> "Vector":
            return self.__mul__(s)

        def __neg__(self) -> "Vector":
            return Vector((-self.x, -self.y, -self.z))

        @property
        def length(self) -> float:
            return math.sqrt(self.x * self.x + self.y * self.y + self.z * self.z)

        def normalized(self) -> "Vector":
            l = self.length
            return Vector((self.x / l, self.y / l, self.z / l)) if l > 1e-8 else Vector((0.0, 0.0, 1.0))

        def cross(self, o: "Vector") -> "Vector":
            return Vector((
                self.y * o.z - self.z * o.y,
                self.z * o.x - self.x * o.z,
                self.x * o.y - self.y * o.x,
            ))

        def dot(self, o: "Vector") -> float:
            return self.x * o.x + self.y * o.y + self.z * o.z

        def copy(self) -> "Vector":
            return Vector((self.x, self.y, self.z))


ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "src" / "RenderClient" / "assets" / "species"


# ---------------------------------------------------------------------------
# Math & Organic Noise Helpers
# ---------------------------------------------------------------------------

def clamp01(v: float) -> float:
    return 0.0 if v < 0.0 else (1.0 if v > 1.0 else v)


def smoothstep(edge0: float, edge1: float, x: float) -> float:
    t = clamp01((x - edge0) / max(1e-6, edge1 - edge0))
    return t * t * (3.0 - 2.0 * t)


def sub_id(seed: int) -> float:
    return ((abs(seed) * 0.6180339887498949) % 1.0) * 0.92 + 0.04


def catmull_rom(
    pts: list[Vector],
    radii: list[float],
    subs_per_seg: int = 3,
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
        r1, r2 = radii[i], radii[i + 1]
        steps = subs_per_seg if i < n - 2 else subs_per_seg + 1
        for s in range(steps):
            t = s / subs_per_seg
            t2, t3 = t * t, t * t * t
            pos = (
                (2.0 * p1)
                + (-p0 + p2) * t
                + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t2
                + (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * t3
            ) * 0.5
            out_p.append(pos)
            out_r.append(r1 * (1.0 - t) + r2 * t)
    return out_p, out_r


def ortho_frame(tangent: Vector, ref_up: Vector | None = None) -> tuple[Vector, Vector]:
    t = tangent.normalized()
    ref = ref_up if ref_up is not None else (Vector((0.0, 0.0, 1.0)) if abs(t.z) < 0.92 else Vector((1.0, 0.0, 0.0)))
    side = ref.cross(t)
    if side.length < 1e-6:
        side = Vector((1.0, 0.0, 0.0)).cross(t)
    side = side.normalized()
    up = t.cross(side).normalized()
    return side, up


def organic_bump(p: Vector, seed: float) -> float:
    """Deterministic multi-octave trig bump for gnarls, burls, and asymmetry."""
    return (
        0.55 * math.sin(p.x * 31.0 + seed * 1.7) * math.cos(p.y * 27.0 - seed * 0.9)
        + 0.30 * math.sin(p.z * 43.0 + p.x * 19.0 + seed * 2.3)
        + 0.15 * math.cos(p.y * 61.0 - p.z * 53.0 + seed * 3.1)
    )


# ---------------------------------------------------------------------------
# Core OrganMeshBuilder (Shader-Contract-Compliant Geometry Engine)
# ---------------------------------------------------------------------------

class OrganMeshBuilder:
    """Builds organic botanical organ meshes with Vivarium Mk 2 UV2 + COLOR_0 attributes."""

    def __init__(self, name: str):
        self.name = name
        self.verts: list[Vector] = []
        self.faces: list[tuple[int, ...]] = []
        self.uv1: list[tuple[float, float]] = []
        self.uv2: list[tuple[float, float]] = []
        self.col: list[tuple[float, float, float, float]] = []
        self._organ_counter = 1

    def next_sub_id(self) -> float:
        self._organ_counter += 1
        return sub_id(self._organ_counter * 17 + 3)

    def inset_leaf_uvs(self, u0: float = 0.24, v0: float = 0.22, u1: float = 0.76, v1: float = 0.78) -> None:
        """Remap leaf lamina UVs (part_tag < 0.5) into the opaque interior of cutout textures."""
        for i, (pt_tag, _) in enumerate(self.uv2):
            if pt_tag < 0.5:
                u, v = self.uv1[i]
                self.uv1[i] = (u0 + (u1 - u0) * clamp01(u), v0 + (v1 - v0) * clamp01(v))

    def add_textured_card(
        self,
        base: Vector,
        direction: Vector,
        up_hint: Vector,
        length: float,
        half_width: float,
        *,
        long_segs: int = 8,
        across_segs: int = 4,
        camber: float = 0.14,
        midrib_fold: float = 0.14,
        droop: float = 0.18,
        roll: float = 0.0,
        part_tag: float = 0.0,
        anat_tag: float = 0.0,
        wart_mask: float = 0.10,
        tip_t_range: tuple[float, float] = (0.05, 1.0),
        tip_taper: float = 0.0,
    ) -> None:
        """Port of build_all_species_blender.MeshBuilder.add_textured_card: maps [0,1]x[0,1] UV cleanly."""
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

        sid = self.next_sub_id()
        start_idx = len(self.verts)
        cols = across_segs + 1
        rows = long_segs + 1
        t0, t1 = tip_t_range
        for r in range(rows):
            v = r / long_segs
            tip_t = t0 + (t1 - t0) * v
            arch = camber * length * math.sin(math.pi * v) - droop * length * (v * v)
            center = base + d * (length * v) + up_r * arch
            w_scale = 1.0 - tip_taper * (v ** 1.8)
            base_ao_v = 0.42 + 0.58 * min(1.0, v * 3.5)
            for c in range(cols):
                u = c / across_segs
                x_norm = (u - 0.5) * 2.0
                v_fold = midrib_fold * half_width * w_scale * abs(x_norm) * math.sin(math.pi * v * 0.9 + 0.1)
                pos = center + side_r * (x_norm * half_width * w_scale) + up_r * v_fold
                self.push_v(pos, (u, v), (part_tag, tip_t), (base_ao_v, anat_tag, wart_mask, sid))
        for r in range(long_segs):
            for c in range(across_segs):
                a = start_idx + r * cols + c
                b = a + 1
                d_idx = start_idx + (r + 1) * cols + c
                e = d_idx + 1
                self.faces.append((a, b, e, d_idx))

    def push_v(
        self,
        pos: Vector,
        uv1: tuple[float, float],
        uv2: tuple[float, float],
        rgba: tuple[float, float, float, float],
    ) -> int:
        idx = len(self.verts)
        self.verts.append(pos)
        self.uv1.append(uv1)
        self.uv2.append((uv2[0], clamp01(uv2[1])))
        self.col.append((clamp01(rgba[0]), clamp01(rgba[1]), clamp01(rgba[2]), clamp01(rgba[3])))
        return idx

    def add_spline_tube(
        self,
        pts: list[Vector],
        radii: list[float],
        *,
        sides: int = 8,
        subdivide: int = 3,
        part_tag: float = 1.0,
        anat_tag: float = 0.55,
        wart_mask: float = 0.45,
        rib_freq: int = 0,
        rib_amp: float = 0.0,
        flatten_y: float = 1.0,
        twist_rad: float = 0.0,
        collar_base: float = 1.0,
        gnarl_amp: float = 0.0,
        tip_t_range: tuple[float, float] = (0.0, 1.0),
        base_ao: float = 0.35,
        uv_box: tuple[float, float, float, float] | None = None,
        cap_start: bool = True,
        cap_end: bool = True,
        seed: int = 1,
    ) -> None:
        """Sweeps an organically ribbed, twisted, or flattened tube along a Catmull-Rom spline."""
        s_pts, s_rads = catmull_rom(pts, radii, subs_per_seg=subdivide)
        n_rings = len(s_pts)
        if n_rings < 2:
            return
        sid = self.next_sub_id()
        start_idx = len(self.verts)
        t0, t1 = tip_t_range

        for r in range(n_rings):
            frac = r / (n_rings - 1)
            tip_t = t0 + (t1 - t0) * frac
            p = s_pts[r]
            if r == 0:
                tang = s_pts[1] - s_pts[0]
            elif r == n_rings - 1:
                tang = s_pts[-1] - s_pts[-2]
            else:
                tang = s_pts[r + 1] - s_pts[r - 1]
            side, up = ortho_frame(tang)

            collar = 1.0 + (collar_base - 1.0) * math.exp(-frac * 9.0)
            rad = s_rads[r] * collar
            ao = base_ao + (1.0 - base_ao) * smoothstep(0.0, 0.25, frac)

            for s in range(sides):
                ang = (s / sides) * math.tau + twist_rad * frac
                rib = 1.0 + (rib_amp * math.cos(ang * rib_freq) if rib_freq > 0 else 0.0)
                local_x = math.cos(ang) * rad * rib
                local_y = math.sin(ang) * rad * rib * flatten_y
                v_pos = p + side * local_x + up * local_y
                if gnarl_amp > 0.0:
                    b = organic_bump(v_pos, seed * 0.73)
                    v_pos = v_pos + (side * math.cos(ang) + up * math.sin(ang)) * (b * gnarl_amp)
                u_coord = (uv_box[0] + (uv_box[1] - uv_box[0]) * (s / sides)) if uv_box else (s / sides)
                v_coord = (uv_box[2] + (uv_box[3] - uv_box[2]) * frac) if uv_box else (frac * 2.5)
                self.push_v(
                    v_pos,
                    (u_coord, v_coord),
                    (part_tag, tip_t),
                    (ao, anat_tag, wart_mask, sid),
                )

        for r in range(n_rings - 1):
            for s in range(sides):
                sn = (s + 1) % sides
                a = start_idx + r * sides + s
                b = start_idx + r * sides + sn
                c = start_idx + (r + 1) * sides + sn
                d = start_idx + (r + 1) * sides + s
                self.faces.append((a, b, c, d))

        if cap_start:
            c_idx = self.push_v(s_pts[0], (0.5, 0.0), (part_tag, t0), (base_ao * 0.8, anat_tag, wart_mask, sid))
            for s in range(sides):
                sn = (s + 1) % sides
                self.faces.append((c_idx, start_idx + sn, start_idx + s))
        if cap_end:
            last_ring = start_idx + (n_rings - 1) * sides
            c_idx = self.push_v(s_pts[-1], (0.5, 1.0), (part_tag, t1), (0.95, anat_tag, wart_mask, sid))
            for s in range(sides):
                sn = (s + 1) % sides
                self.faces.append((c_idx, last_ring + s, last_ring + sn))

    def add_sculpted_blade(
        self,
        spine_pts: list[Vector],
        width_fn: Callable[[float], float],
        *,
        u_segs: int = 6,
        v_segs: int = 12,
        camber_depth: float = 0.012,
        keel_depth: float = 0.004,
        ruffle_freq: float = 0.0,
        ruffle_amp: float = 0.0,
        serration_freq: float = 0.0,
        serration_amp: float = 0.0,
        asymmetry: float = 0.0,
        part_tag: float = 0.0,
        anat_tag: float = 0.0,
        wart_mask: float = 0.12,
        tip_t_range: tuple[float, float] = (0.12, 1.0),
        seed: int = 1,
    ) -> None:
        """
        Builds a 3D cambered, keeled, optionally ruffled/serrated leaf or frond blade
        along a curved spine. Suitable for gutter blades, drip-tips, and broad understory leaves.
        """
        dummy_r = [1.0] * len(spine_pts)
        s_pts, _ = catmull_rom(spine_pts, dummy_r, subs_per_seg=max(1, v_segs // max(1, len(spine_pts) - 1)))
        n_v = len(s_pts)
        if n_v < 2:
            return
        sid = self.next_sub_id()
        start_idx = len(self.verts)
        t0, t1 = tip_t_range
        cols = u_segs + 1

        for iv in range(n_v):
            v_frac = iv / (n_v - 1)
            tip_t = t0 + (t1 - t0) * v_frac
            p = s_pts[iv]
            tang = (s_pts[min(n_v - 1, iv + 1)] - s_pts[max(0, iv - 1)]).normalized()
            side, up = ortho_frame(tang, Vector((0.0, 0.0, 1.0)))
            half_w = max(0.0005, width_fn(v_frac))

            serr = 1.0
            if serration_freq > 0.0 and 0.08 < v_frac < 0.94:
                serr = 1.0 + serration_amp * math.sin(v_frac * serration_freq * math.tau)

            for iu in range(cols):
                u_norm = (iu / u_segs) * 2.0 - 1.0  # -1..+1 across blade
                u_abs = abs(u_norm)
                asym_mul = 1.0 + asymmetry * (0.25 if u_norm > 0 else -0.25)
                x_off = u_norm * half_w * asym_mul * (1.0 + (serr - 1.0) * smoothstep(0.55, 1.0, u_abs))

                # Camber (gutter / V-trough) + midrib keel + margin ruffle
                gutter_z = camber_depth * (u_abs * u_abs) * math.sin(v_frac * math.pi)
                keel_z = -keel_depth * (1.0 - smoothstep(0.0, 0.28, u_abs)) * (1.0 - v_frac * 0.7)
                ruffle_z = 0.0
                if ruffle_freq > 0.0:
                    ruffle_z = ruffle_amp * math.sin(v_frac * ruffle_freq * math.tau + seed) * (u_abs ** 1.6)

                v_pos = p + side * x_off + up * (gutter_z + keel_z + ruffle_z)
                ao = 0.42 + 0.58 * smoothstep(0.0, 0.25, v_frac) * (0.85 + 0.15 * u_abs)
                self.push_v(
                    v_pos,
                    ((u_norm + 1.0) * 0.5, v_frac),
                    (part_tag, tip_t),
                    (ao, anat_tag, wart_mask * (0.4 + 0.6 * u_abs), sid),
                )

        for iv in range(n_v - 1):
            for iu in range(u_segs):
                a = start_idx + iv * cols + iu
                b = a + 1
                c = a + cols + 1
                d = a + cols
                self.faces.append((a, b, c, d))

    def add_sculpted_pod(
        self,
        center: Vector,
        axis_up: Vector,
        height: float,
        radius_fn: Callable[[float, float], float],
        *,
        rings: int = 12,
        segs: int = 12,
        open_top: bool = False,
        part_tag: float = 2.0,
        anat_tag: float = 1.0,
        wart_mask: float = 0.65,
        tip_t_range: tuple[float, float] = (0.2, 1.0),
        gnarl_amp: float = 0.0,
        seed: int = 1,
    ) -> None:
        """Builds volumetric organs: bladders, galls, pitchers, succulent wedges, fungal caps."""
        sid = self.next_sub_id()
        start_idx = len(self.verts)
        up = axis_up.normalized()
        side, fwd = ortho_frame(up)
        t0, t1 = tip_t_range

        for r in range(rings + 1):
            v = r / rings
            tip_t = t0 + (t1 - t0) * v
            z_off = v * height
            ao = 0.32 + 0.68 * smoothstep(0.0, 0.30, v)
            for s in range(segs):
                ang = (s / segs) * math.tau
                rad = max(0.0004, radius_fn(v, ang))
                dir_r = side * math.cos(ang) + fwd * math.sin(ang)
                pos = center + up * z_off + dir_r * rad
                if gnarl_amp > 0.0:
                    pos = pos + dir_r * (organic_bump(pos, seed * 1.17) * gnarl_amp)
                self.push_v(
                    pos,
                    (s / segs, v),
                    (part_tag, tip_t),
                    (ao, anat_tag, wart_mask, sid),
                )

        for r in range(rings):
            for s in range(segs):
                sn = (s + 1) % segs
                a = start_idx + r * segs + s
                b = start_idx + r * segs + sn
                c = start_idx + (r + 1) * segs + sn
                d = start_idx + (r + 1) * segs + s
                self.faces.append((a, b, c, d))

        if not open_top:
            top_ring = start_idx + rings * segs
            c_idx = self.push_v(center + up * height, (0.5, 1.0), (part_tag, t1), (0.95, anat_tag, wart_mask, sid))
            for s in range(segs):
                sn = (s + 1) % segs
                self.faces.append((c_idx, top_ring + s, top_ring + sn))

    def validate(self, max_tris: int = 2200) -> dict[str, Any]:
        """Verifies pivot alignment, bounds, attribute integrity, and triangle budget."""
        if not self.verts or not self.faces:
            raise ValueError(f"{self.name}: empty mesh")
        tri_count = sum(len(f) - 2 for f in self.faces)
        xs = [v.x for v in self.verts]
        ys = [v.y for v in self.verts]
        zs = [v.z for v in self.verts]
        min_pt = (min(xs), min(ys), min(zs))
        max_pt = (max(xs), max(ys), max(zs))
        if tri_count > max_tris:
            raise ValueError(f"{self.name}: tri_count {tri_count} exceeds budget {max_tris}")
        if not (len(self.uv1) == len(self.uv2) == len(self.col) == len(self.verts)):
            raise ValueError(f"{self.name}: attribute array length mismatch")
        # Exported glTF nodes are left at identity transform, so the mesh must own (0,0,0) as pivot.
        pivot_tol = 0.001  # exported node transform is identity; allow 1 mm spline slack at the attachment plane
        if not (min_pt[0] <= pivot_tol and max_pt[0] >= -pivot_tol
                and min_pt[1] <= pivot_tol and max_pt[1] >= -pivot_tol
                and min_pt[2] <= pivot_tol and max_pt[2] >= -pivot_tol):
            raise ValueError(f"{self.name}: pivot (0,0,0) is outside mesh bounds {min_pt}..{max_pt}")
        for i, uv2 in enumerate(self.uv2):
            if uv2[0] not in (0.0, 1.0, 2.0, 3.0) or not (0.0 <= uv2[1] <= 1.0):
                raise ValueError(f"{self.name}: bad GrowthUV/UV2 at vert {i}: {uv2}")
        for i, rgba in enumerate(self.col):
            if any(c < 0.0 or c > 1.0 for c in rgba):
                raise ValueError(f"{self.name}: bad COLOR_0 at vert {i}: {rgba}")
        return {
            "name": self.name,
            "verts": len(self.verts),
            "tris": tri_count,
            "bounds_min": tuple(round(v, 4) for v in min_pt),
            "bounds_max": tuple(round(v, 4) for v in max_pt),
        }

    def export_glb(self, out_path: Path) -> dict[str, Any]:
        stats = self.validate()
        if not HAS_BLENDER:
            return stats

        bpy.ops.wm.read_factory_settings(use_empty=True)
        mesh = bpy.data.meshes.new(self.name)
        mesh.from_pydata([(v.x, v.y, v.z) for v in self.verts], [], self.faces)
        for p in mesh.polygons:
            p.use_smooth = True
        mesh.update()

        uv1 = mesh.uv_layers.new(name="UVMap")
        uv2 = mesh.uv_layers.new(name="GrowthUV")
        col_attr = mesh.color_attributes.new(name="Col", type="FLOAT_COLOR", domain="CORNER")
        mesh.color_attributes.active_color_index = 0

        for poly in mesh.polygons:
            for li in poly.loop_indices:
                vid = mesh.loops[li].vertex_index
                uv1.data[li].uv = self.uv1[vid]
                uv2.data[li].uv = self.uv2[vid]
                col_attr.data[li].color = self.col[vid]

        obj = bpy.data.objects.new(self.name, mesh)
        bpy.context.collection.objects.link(obj)
        out_path.parent.mkdir(parents=True, exist_ok=True)
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj

        tmp_path = out_path.parent / f".tmp_{out_path.name}"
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
                os.replace(str(tmp_path), str(out_path))
                return stats
            except Exception:
                if attempt == 3:
                    raise
                time.sleep(0.15)
        return stats


# ---------------------------------------------------------------------------
# Extensible Organ Archetype Registries
# ---------------------------------------------------------------------------

CROWN_BUILDERS: dict[str, Callable[[OrganMeshBuilder, dict[str, Any], int], None]] = {}
LEAF_BUILDERS: dict[str, Callable[[OrganMeshBuilder, dict[str, Any], int], None]] = {}
ORGAN_BUILDERS: dict[str, Callable[[OrganMeshBuilder, dict[str, Any], int], None]] = {}


def register_crown(name: str):
    def dec(fn):
        CROWN_BUILDERS[name] = fn
        return fn
    return dec


def register_leaf(name: str):
    def dec(fn):
        LEAF_BUILDERS[name] = fn
        return fn
    return dec


def register_organ(name: str):
    def dec(fn):
        ORGAN_BUILDERS[name] = fn
        return fn
    return dec


# ===========================================================================
# 1. CROWN / BASAL STRUCTURE ARCHETYPES
#    (Same functional slot, wildly different anatomical strategies)
# ===========================================================================

@register_crown("leaf_sheath_pseudostem")
def build_leaf_sheath_pseudostem(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    Palm / cycad / tree-fern / giant-aroid pseudostem:
    Not a woody trunk at all—built from imbricated, overlapping fibrous leaf-base sheaths
    wrapping a dark fibrous core, leaving ragged stepped collar scars up the column.
    """
    rng = random.Random(seed * 41 + 7)
    height = cfg.get("height", 0.22)
    base_r = cfg.get("base_r", 0.042)
    tiers = cfg.get("tiers", 7)
    sheaths_per_tier = cfg.get("sheaths_per_tier", 5)

    # Inner fibrous pith core anchored below soil (-0.08m)
    b.add_spline_tube(
        [
            Vector((0.0, 0.0, -0.085)),
            Vector((0.0, 0.0, 0.0)),
            Vector((rng.uniform(-0.006, 0.006), rng.uniform(-0.006, 0.006), height * 0.55)),
            Vector((rng.uniform(-0.010, 0.010), rng.uniform(-0.010, 0.010), height)),
        ],
        [base_r * 0.65, base_r * 0.92, base_r * 0.78, base_r * 0.52],
        sides=10,
        part_tag=1.0,
        anat_tag=0.55,
        wart_mask=0.72,
        rib_freq=6,
        rib_amp=0.06,
        seed=seed,
    )

    # Overlapping clasping leaf-base sheaths spiraling up the pseudostem (golden angle)
    for t in range(tiers):
        tf = t / max(1, tiers - 1)
        z_base = -0.015 + tf * (height * 0.86)
        r_here = base_r * (0.98 - 0.36 * tf)
        sheath_h = (height / tiers) * rng.uniform(1.45, 1.85)
        for k in range(sheaths_per_tier):
            ang = (t * 2.39996 + (k / sheaths_per_tier) * math.tau) + rng.uniform(-0.18, 0.18)
            dir_xy = Vector((math.cos(ang), math.sin(ang), 0.0))
            flare = 0.008 + 0.014 * (1.0 - tf * 0.4)
            spine = [
                dir_xy * (r_here * 0.88) + Vector((0.0, 0.0, z_base)),
                dir_xy * (r_here * 1.06) + Vector((0.0, 0.0, z_base + sheath_h * 0.48)),
                dir_xy * (r_here * 1.02 + flare) + Vector((0.0, 0.0, z_base + sheath_h)),
            ]
            w_max = (math.tau * r_here / sheaths_per_tier) * 0.72
            b.add_sculpted_blade(
                spine,
                lambda v, wm=w_max: wm * (0.95 - 0.55 * (v ** 1.4)),
                u_segs=4,
                v_segs=5,
                camber_depth=-0.009,  # cups inward around core
                keel_depth=0.003,
                part_tag=1.0,
                anat_tag=0.75,        # nodal collar / fibrous sheath tissue
                wart_mask=0.78,
                tip_t_range=(tf * 0.7, min(1.0, tf * 0.7 + 0.25)),
                seed=seed + t * 13 + k,
            )


@register_crown("caudex_pachycaul_bulb")
def build_caudex_pachycaul_bulb(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    Swollen, lumpy, corky water-storage caudex / pachycaul tuber with deep vertical
    fissures and gnarly basal anchor roots—built for arid ledges or epiphytic pockets.
    """
    rng = random.Random(seed * 53 + 11)
    h = cfg.get("height", 0.11)
    r_max = cfg.get("radius", 0.055)
    lobes = cfg.get("lobes", 5)

    def caudex_r(v: float, ang: float) -> float:
        belly = max(0.0, math.sin(clamp01(v) * math.pi)) ** 0.65
        neck = 0.38 * smoothstep(0.75, 1.0, v)
        lobe_mod = 1.0 + 0.14 * math.cos(ang * lobes + v * 1.4) + 0.07 * math.sin(ang * 3.0 - seed)
        return r_max * (0.28 + 0.72 * belly - neck * 0.35) * lobe_mod

    b.add_sculpted_pod(
        Vector((0.0, 0.0, -0.025)),
        Vector((rng.uniform(-0.08, 0.08), rng.uniform(-0.08, 0.08), 1.0)),
        h + 0.025,
        caudex_r,
        rings=12,
        segs=14,
        part_tag=1.0,
        anat_tag=0.55,
        wart_mask=0.88,
        gnarl_amp=0.0045,
        tip_t_range=(0.0, 0.35),
        seed=seed,
    )

    # Plunging anchor rootlets
    for k in range(5):
        ang = (k / 5) * math.tau + rng.uniform(-0.3, 0.3)
        d = Vector((math.cos(ang), math.sin(ang), 0.0))
        b.add_spline_tube(
            [
                d * (r_max * 0.45) + Vector((0.0, 0.0, 0.012)),
                d * (r_max * 0.95) + Vector((0.0, 0.0, -0.018)),
                d * (r_max * 1.25) + Vector((0.0, 0.0, -0.085)),
            ],
            [r_max * 0.22, r_max * 0.15, 0.003],
            sides=6,
            part_tag=1.0,
            anat_tag=0.55,
            wart_mask=0.70,
            seed=seed + k * 7,
        )


@register_crown("buttress_root_crown")
def build_buttress_root_crown(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """Gnarled terrestrial taproot collar with fluted, soil-plunging buttress shoulders."""
    rng = random.Random(seed * 71 + 5)
    r_col = cfg.get("r_collar", 0.036)
    n_roots = cfg.get("n_roots", 5)
    h = cfg.get("height", 0.048)

    b.add_spline_tube(
        [Vector((0.0, 0.0, -0.085)), Vector((0.0, 0.0, -0.01)), Vector((0.0, 0.0, h))],
        [r_col * 0.55, r_col * 0.98, r_col * 0.36],
        sides=10,
        rib_freq=n_roots,
        rib_amp=0.08,
        gnarl_amp=0.002,
        part_tag=1.0,
        anat_tag=0.55,
        wart_mask=0.68,
        seed=seed,
    )
    for k in range(n_roots):
        ang = (k / n_roots) * math.tau + rng.uniform(-0.25, 0.25)
        d = Vector((math.cos(ang), math.sin(ang), 0.0))
        sp = r_col * rng.uniform(1.6, 2.3)
        b.add_spline_tube(
            [
                d * (r_col * 0.25) + Vector((0.0, 0.0, h * 0.5)),
                d * (sp * 0.55) + Vector((0.0, 0.0, 0.014)),
                d * (sp * 0.90) + Vector((0.0, 0.0, -0.032)),
                d * (sp * 1.02) + Vector((0.0, 0.0, -0.088)),
            ],
            [r_col * 0.38, r_col * 0.28, r_col * 0.18, 0.003],
            sides=7,
            part_tag=1.0,
            anat_tag=0.55,
            wart_mask=0.65,
            seed=seed + k * 19,
        )


@register_crown("mycelial_volva_cup")
def build_mycelial_volva_cup(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """Split fleshy fungal volva cup with radiating subterranean/litter rhizomorph cords."""
    rng = random.Random(seed * 37 + 9)
    r = cfg.get("radius", 0.026)
    h = cfg.get("height", 0.042)

    b.add_sculpted_pod(
        Vector((0.0, 0.0, -0.015)),
        Vector((0.0, 0.0, 1.0)),
        h,
        lambda v, ang: r * (0.45 + 0.65 * math.sin(v * math.pi * 0.85)) * (1.0 + 0.12 * math.cos(ang * 4.0)),
        rings=8,
        segs=12,
        open_top=True,
        part_tag=1.0,
        anat_tag=0.75,
        wart_mask=0.52,
        gnarl_amp=0.0018,
        seed=seed,
    )
    for k in range(6):
        ang = (k / 6) * math.tau + rng.uniform(-0.35, 0.35)
        d = Vector((math.cos(ang), math.sin(ang), 0.0))
        b.add_spline_tube(
            [
                d * (r * 0.5) + Vector((0.0, 0.0, -0.008)),
                d * (r * 1.6) + Vector((0.0, 0.0, -0.014)),
                d * (r * 2.8) + Vector((0.0, 0.0, -0.028)),
            ],
            [0.004, 0.0025, 0.001],
            sides=5,
            part_tag=1.0,
            anat_tag=0.75,
            wart_mask=0.35,
            seed=seed + k,
        )


# ===========================================================================
# 2. LEAF / FROND / PHOTOSYNTHETIC ORGAN ARCHETYPES
# ===========================================================================

@register_leaf("pinnate_sori_frond")
def build_pinnate_sori_frond(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    Single arching fern frond pivoted at (0,0,0) with paired pinnae, subtle hook-tips,
    and raised 3D sori (spore-cluster bumps) along the fertile undersides.
    """
    rng = random.Random(seed * 89 + 3)
    length = cfg.get("length", 0.28)
    max_w = cfg.get("width", 0.11)
    n_pairs = cfg.get("pinna_pairs", 13)
    arch = cfg.get("arch", 0.09)
    with_sori = cfg.get("sori", True)

    # Central rachis curving gracefully out along +Y and arching up in +Z
    rachis = [
        Vector((0.0, 0.0, 0.0)),
        Vector((0.0, length * 0.25, arch * 0.72)),
        Vector((0.0, length * 0.62, arch * 1.05)),
        Vector((0.0, length * 1.00, arch * 0.52)),
    ]
    b.add_spline_tube(
        rachis,
        [0.0040, 0.0030, 0.0020, 0.0008],
        sides=6,
        part_tag=1.0,
        anat_tag=0.30,
        wart_mask=0.38,
        tip_t_range=(0.0, 1.0),
        seed=seed,
    )

    if cfg.get("card_cutout", False):
        # Track 2: arched, cambered 3D frond card mapped 1:1 to [0,1] UV so compound alpha_cutout
        # textures preserve crisp pinnate silhouettes without double-clipping tiny pinnae.
        b.add_sculpted_blade(
            rachis,
            lambda v: max_w * 0.52 * (math.sin(clamp01(v) * math.pi) ** 0.62),
            u_segs=6,
            v_segs=14,
            camber_depth=0.008,
            keel_depth=0.003,
            ruffle_freq=2.5,
            ruffle_amp=0.0018,
            part_tag=0.0,
            anat_tag=0.0,
            wart_mask=0.12,
            tip_t_range=(0.08, 1.0),
            seed=seed,
        )
        return

    s_pts, _ = catmull_rom(rachis, [1.0] * 4, subs_per_seg=max(3, n_pairs // 2))

    for i in range(n_pairs):
        frac = 0.16 + 0.78 * (i / max(1, n_pairs - 1))
        idx = min(len(s_pts) - 1, int(frac * (len(s_pts) - 1)))
        origin = s_pts[idx]
        tang = (s_pts[min(len(s_pts) - 1, idx + 1)] - s_pts[max(0, idx - 1)]).normalized()
        side, up = ortho_frame(tang, Vector((0.0, 0.0, 1.0)))

        # Envelope peaks in lower-middle frond, tapers cleanly to tip
        env = math.sin(clamp01((frac - 0.10) / 0.90) * math.pi) ** 0.78
        pinna_len = max_w * 0.52 * env * rng.uniform(0.92, 1.08)
        pinna_w = max(0.0035, (length / n_pairs) * 0.44 * (0.65 + 0.35 * env))

        for sign in (-1.0, 1.0):
            p_dir = (side * sign + tang * 0.36 + up * 0.12).normalized()
            p_spine = [
                origin,
                origin + p_dir * (pinna_len * 0.52) + up * (pinna_len * 0.08),
                origin + p_dir * pinna_len - up * (pinna_len * 0.06),
            ]
            b.add_sculpted_blade(
                p_spine,
                lambda v, pw=pinna_w: pw * math.sin(clamp01(v) * math.pi) ** 0.55,
                u_segs=3,
                v_segs=5,
                camber_depth=0.0018,
                serration_freq=4.0,
                serration_amp=0.14,
                part_tag=0.0,
                anat_tag=0.0,
                wart_mask=0.20,
                tip_t_range=(frac * 0.85, min(1.0, frac * 0.85 + 0.15)),
                seed=seed + i * 11 + int(sign > 0),
            )
            # Subtle 3D raised sori bumps on fertile middle pinnae
            if with_sori and 0.25 < frac < 0.82 and i % 2 == 0:
                for sp_t in (0.35, 0.65):
                    sorus_pos = origin + p_dir * (pinna_len * sp_t) - up * 0.0018
                    b.add_sculpted_pod(
                        sorus_pos,
                        -up,
                        0.0024,
                        lambda v, a: 0.0022 * math.sin(v * math.pi),
                        rings=3,
                        segs=5,
                        part_tag=2.0,
                        anat_tag=1.0,
                        wart_mask=0.80,
                        tip_t_range=(frac, min(1.0, frac + 0.08)),
                        seed=seed + i * 29,
                    )


@register_leaf("gutter_cistern_blade")
def build_gutter_cistern_blade(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    Deeply channeled, waxy shade/epiphyte leaf with a water-funneling cistern base,
    corrugated/ribbed lamina, and an elongated rain-shedding drip-tip.
    """
    rng = random.Random(seed * 67 + 13)
    petiole_l = cfg.get("petiole", 0.06)
    blade_l = cfg.get("length", 0.20)
    blade_w = cfg.get("width", 0.085)
    droop = cfg.get("droop", 0.05)

    # Sheathing petiole
    if petiole_l > 0.001:
        b.add_spline_tube(
            [
                Vector((0.0, 0.0, 0.0)),
                Vector((0.0, petiole_l * 0.5, petiole_l * 0.65)),
                Vector((0.0, petiole_l, petiole_l * 0.92)),
            ],
            [0.0065, 0.0048, 0.0038],
            sides=7,
            collar_base=1.35,
            part_tag=1.0,
            anat_tag=0.30,
            tip_t_range=(0.0, 0.22),
            seed=seed,
        )
    base = Vector((0.0, petiole_l, petiole_l * 0.90))
    spine = [
        base,
        base + Vector((0.0, blade_l * 0.35, blade_l * 0.28)),
        base + Vector((rng.uniform(-0.01, 0.01), blade_l * 0.72, blade_l * 0.14 - droop * 0.4)),
        base + Vector((rng.uniform(-0.014, 0.014), blade_l * 1.05, -droop)),  # attenuated drip-tip
    ]

    def width_fn(v: float) -> float:
        # Broad cordate/ovate belly tapering to sharp rain-shedding drip-tip
        if v > 0.82:
            t = (v - 0.82) / 0.18
            return blade_w * 0.24 * (max(0.0, 1.0 - t) ** 1.3)
        return blade_w * 0.5 * (max(0.0, math.sin(clamp01(v / 0.92) * math.pi)) ** 0.62)

    b.add_sculpted_blade(
        spine,
        width_fn,
        u_segs=8,
        v_segs=14,
        camber_depth=cfg.get("camber", 0.016),
        keel_depth=0.005,
        ruffle_freq=cfg.get("ruffle_freq", 3.5),
        ruffle_amp=cfg.get("ruffle_amp", 0.0045),
        asymmetry=rng.uniform(-0.18, 0.18),
        part_tag=0.0,
        anat_tag=0.0,
        wart_mask=0.18,
        tip_t_range=(0.20, 1.0),
        seed=seed,
    )


@register_leaf("clasper_tendril_leaf")
def build_clasper_tendril_leaf(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    Facultative climber module: asymmetric veined leaf paired with a helical
    thigmotropic tendril ending in a tiny flattened adhesive hook-pad.
    """
    rng = random.Random(seed * 47 + 19)
    leaf_l = cfg.get("length", 0.11)
    leaf_w = cfg.get("width", 0.055)
    tendril_l = cfg.get("tendril_length", 0.13)

    # Asymmetric blade
    spine = [
        Vector((0.0, 0.0, 0.0)),
        Vector((0.0, leaf_l * 0.45, leaf_l * 0.18)),
        Vector((rng.uniform(-0.01, 0.01), leaf_l, leaf_l * 0.04)),
    ]
    b.add_sculpted_blade(
        spine,
        lambda v: leaf_w * 0.5 * (max(0.0, math.sin(clamp01(v) * math.pi)) ** 0.7),
        u_segs=5,
        v_segs=9,
        camber_depth=0.006,
        asymmetry=0.32,
        part_tag=0.0,
        anat_tag=0.0,
        tip_t_range=(0.10, 0.90),
        seed=seed,
    )

    # Coiling axillary tendril spiraling outward from petiole base
    coil_pts: list[Vector] = []
    coil_rads: list[float] = []
    n_steps = 14
    side_sign = 1.0 if (seed % 2 == 0) else -1.0
    for i in range(n_steps):
        t = i / (n_steps - 1)
        coil_r = 0.004 + 0.012 * (t ** 1.3)
        ang = t * math.tau * 2.4 * side_sign
        pt = Vector((
            side_sign * (0.012 + t * 0.035) + math.cos(ang) * coil_r,
            t * tendril_l,
            0.010 + math.sin(ang) * coil_r + t * 0.025,
        ))
        coil_pts.append(pt)
        coil_rads.append(0.0022 * (1.0 - 0.55 * t))

    b.add_spline_tube(
        coil_pts,
        coil_rads,
        sides=5,
        subdivide=2,
        part_tag=1.0,
        anat_tag=0.30,
        wart_mask=0.25,
        tip_t_range=(0.15, 1.0),
        seed=seed + 5,
    )
    # Adhesive clasper pad at tendril tip
    b.add_sculpted_pod(
        coil_pts[-1],
        Vector((0.0, 1.0, 0.2)),
        0.0055,
        lambda v, a: 0.0048 * max(0.0, math.sin(clamp01(v) * math.pi)) ** 0.5,
        rings=4,
        segs=6,
        part_tag=2.0,
        anat_tag=1.0,
        wart_mask=0.75,
        tip_t_range=(0.90, 1.0),
        seed=seed + 9,
    )


@register_leaf("nitrogen_nodule_trifoliate")
def build_nitrogen_nodule_trifoliate(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    Nitrogen-fixing groundcover leaf: slender arching petiole with 3 slightly folded,
    notched leaflets arranged at 120 deg—compact, matte, and low-hugging.
    """
    rng = random.Random(seed * 29 + 3)
    pet_h = cfg.get("petiole", 0.045)
    leaflet_l = cfg.get("leaflet_length", 0.038)

    top = Vector((rng.uniform(-0.005, 0.005), pet_h * 0.45, pet_h))
    b.add_spline_tube(
        [Vector((0.0, 0.0, 0.0)), top * 0.5 + Vector((0.0, 0.0, 0.006)), top],
        [0.0024, 0.0018, 0.0014],
        sides=5,
        part_tag=1.0,
        anat_tag=0.30,
        tip_t_range=(0.0, 0.35),
        seed=seed,
    )
    for k in range(3):
        ang = (k / 3) * math.tau + rng.uniform(-0.15, 0.15)
        d = Vector((math.cos(ang), math.sin(ang), 0.12)).normalized()
        l_spine = [
            top,
            top + d * (leaflet_l * 0.55) + Vector((0.0, 0.0, 0.004)),
            top + d * leaflet_l - Vector((0.0, 0.0, 0.002)),
        ]
        # Obcordate (heart-notched) leaflet profile
        b.add_sculpted_blade(
            l_spine,
            lambda v, ll=leaflet_l: ll * 0.42 * (v ** 0.55) * (1.0 - 0.65 * (v ** 3.2)),
            u_segs=4,
            v_segs=6,
            camber_depth=0.0035,
            part_tag=0.0,
            anat_tag=0.0,
            tip_t_range=(0.35, 1.0),
            seed=seed + k * 7,
        )


@register_leaf("card_spray")
def build_card_spray(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    4-5 overlapping petioled leaf cards fanning outward along +Y (glTF -Z),
    matching _add_terminal_cluster in build_all_species_blender.py.
    """
    rng = random.Random(seed * 43 + 17)
    n_leaves = int(cfg.get("n_leaves", 5))
    length = float(cfg.get("length", 0.115))
    half_w = float(cfg.get("half_width", length * 0.48))
    pet_l = float(cfg.get("petiole", 0.014))
    camber = float(cfg.get("camber", 0.09))
    droop = float(cfg.get("droop", 0.11))
    pitch_bias = float(cfg.get("pitch_bias", 0.22))
    spread = float(cfg.get("spread_rad", math.tau * 0.72))

    start_ang = math.pi * 0.5 - spread * 0.5
    for k in range(n_leaves):
        frac = (k + 0.5) / max(1, n_leaves)
        ka = start_ang + frac * spread + rng.uniform(-0.18, 0.18)
        pitch = pitch_bias + rng.uniform(-0.14, 0.18)
        ldir = Vector((math.cos(ka), math.sin(ka), pitch)).normalized()
        anchor = Vector((rng.uniform(-0.003, 0.003), rng.uniform(-0.003, 0.003), 0.0))
        if pet_l > 0.002:
            pet = anchor + ldir * pet_l + Vector((0.0, 0.0, pet_l * 0.25))
            b.add_spline_tube([anchor, pet], [0.0018, 0.0010], sides=4, part_tag=1.0, anat_tag=0.30, tip_t_range=(0.0, 0.18), seed=seed + k * 7)
        else:
            pet = anchor
        llen = length * rng.uniform(0.84, 1.14)
        lhw = half_w * rng.uniform(0.86, 1.12)
        b.add_textured_card(
            pet,
            ldir,
            Vector((0.0, 0.0, 1.0)),
            llen,
            lhw,
            long_segs=4,
            across_segs=3,
            camber=camber,
            midrib_fold=0.06,
            droop=droop,
            roll=rng.uniform(-0.18, 0.18),
        )


@register_leaf("stalked_umbrella")
def build_stalked_umbrella(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    Soil-grounded slender petiole rising to a horizontal 3-leaflet umbrella
    (matches jade_shamrock_sorrel_mat, copper_rim_pennywort_mat, dew_lens_puddle_violet, etc.).
    """
    rng = random.Random(seed * 31 + 11)
    pet_h = float(cfg.get("petiole_h", 0.055)) * rng.uniform(0.75, 1.25)
    leaflet_l = float(cfg.get("leaflet_length", 0.072)) * rng.uniform(0.85, 1.15)
    leaflet_hw = float(cfg.get("leaflet_half_w", leaflet_l * 0.62))
    n_leaflets = int(cfg.get("n_leaflets", 3))
    lean = rng.uniform(0.005, 0.016)
    lean_ang = rng.uniform(0.0, math.tau)
    p0 = Vector((0.0, 0.0, -0.006))
    mid = Vector((math.cos(lean_ang) * lean * 0.5, math.sin(lean_ang) * lean * 0.5, pet_h * 0.55))
    top = Vector((math.cos(lean_ang) * lean, math.sin(lean_ang) * lean, pet_h))
    b.add_spline_tube([p0, mid, top], [0.0026, 0.0020, 0.0014], sides=4, part_tag=1.0, anat_tag=0.30, tip_t_range=(0.0, 0.25), seed=seed)

    base_ang = rng.uniform(0.0, math.tau)
    for k in range(n_leaflets):
        la = base_ang + (k / max(1, n_leaflets)) * math.tau + rng.uniform(-0.20, 0.20)
        ldir = Vector((math.cos(la), math.sin(la), rng.uniform(0.06, 0.18))).normalized()
        b.add_textured_card(
            top,
            ldir,
            Vector((0.0, 0.0, 1.0)),
            leaflet_l,
            leaflet_hw,
            long_segs=3,
            across_segs=2,
            camber=0.06,
            midrib_fold=0.04,
            droop=0.08,
            roll=rng.uniform(-0.12, 0.12),
        )


@register_leaf("frond_card")
def build_frond_card(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    Slender petiole + single curved textured card along +Y (glTF -Z) for ferns, hostas,
    cycads, agaves, sedges, flags, reeds, and strap blades.
    """
    rng = random.Random(seed * 59 + 5)
    length = float(cfg.get("length", 0.34)) * rng.uniform(0.90, 1.12)
    half_w = float(cfg.get("half_width", length * 0.30))
    pet_l = float(cfg.get("petiole", 0.035))
    camber = float(cfg.get("camber", 0.15))
    midrib_fold = float(cfg.get("midrib_fold", -0.12))
    droop = float(cfg.get("droop", 0.18))

    if pet_l > 0.002:
        p0 = Vector((0.0, 0.0, 0.0))
        p1 = Vector((0.0, pet_l, pet_l * 0.45))
        b.add_spline_tube([p0, p1], [0.0045, 0.0026], sides=5, part_tag=1.0, anat_tag=0.30, tip_t_range=(0.0, 0.15), seed=seed)
        base = p1 - Vector((0.0, 0.006, 0.002))
    else:
        base = Vector((0.0, 0.0, 0.0))

    b.add_textured_card(
        base,
        Vector((0.0, 1.0, 0.12)).normalized(),
        Vector((0.0, 0.0, 1.0)),
        length,
        half_w,
        long_segs=8,
        across_segs=4,
        camber=camber,
        midrib_fold=midrib_fold,
        droop=droop,
        roll=rng.uniform(-0.14, 0.14),
    )


@register_leaf("succulent_window_wedge")
def build_succulent_window_wedge(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    Arid/mineral-ledge water-storing leaf: plump, faceted, translucent-tipped
    pebble-wedge with zero petiole—uncanny lithops/haworthia-like morphology.
    """
    h = cfg.get("length", 0.048)
    r = cfg.get("radius", 0.019)
    b.add_sculpted_pod(
        Vector((0.0, 0.0, 0.0)),
        Vector((0.0, 0.25, 1.0)),
        h,
        lambda v, a: r * (0.42 + 0.68 * (v ** 0.45) * (1.0 - 0.22 * (v ** 4.0))) * (1.0 + 0.10 * math.cos(a * 3.0)),
        rings=8,
        segs=9,
        part_tag=0.0,
        anat_tag=0.0,
        wart_mask=0.45,
        gnarl_amp=0.0012,
        tip_t_range=(0.0, 1.0),
        seed=seed,
    )


# ===========================================================================
# 3. SPECIALIZED / REPRODUCTIVE ORGAN ARCHETYPES
#    (Uncanny, tactile, niche-adapted structures)
# ===========================================================================

@register_organ("lattice_veil_stinkhorn")
def build_lattice_veil_stinkhorn(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    Saprotrophic stinkhorn fruiting body: spongy curved stipe, pitted honeycomb gleba cap,
    and a true 3D geometric diamond-lattice indusium veil flaring beneath the cap.
    """
    rng = random.Random(seed * 97 + 1)
    h = cfg.get("height", 0.15)
    cap_r = cfg.get("cap_r", 0.022)

    # Spongy stipe
    tip = Vector((rng.uniform(-0.012, 0.012), rng.uniform(-0.012, 0.012), h))
    b.add_spline_tube(
        [Vector((0.0, 0.0, 0.0)), tip * 0.5 + Vector((0.006, -0.004, 0.0)), tip],
        [cap_r * 0.52, cap_r * 0.48, cap_r * 0.34],
        sides=10,
        part_tag=1.0,
        anat_tag=0.55,
        wart_mask=0.58,
        gnarl_amp=0.0014,
        tip_t_range=(0.0, 0.72),
        seed=seed,
    )

    # Pitted gleba cap
    b.add_sculpted_pod(
        tip - Vector((0.0, 0.0, cap_r * 0.4)),
        Vector((0.0, 0.0, 1.0)),
        cap_r * 1.9,
        lambda v, a: cap_r * (0.40 + 0.65 * max(0.0, math.sin(clamp01(v) * math.pi)) ** 0.7) * (1.0 + 0.10 * math.sin(a * 7.0) * math.cos(v * 18.0)),
        rings=10,
        segs=14,
        part_tag=2.0,
        anat_tag=1.0,
        wart_mask=0.92,
        gnarl_amp=0.0015,
        tip_t_range=(0.68, 1.0),
        seed=seed + 3,
    )

    # 3D Geometric Diamond-Lattice Indusium Veil Skirt
    veil_top = tip - Vector((0.0, 0.0, cap_r * 0.35))
    veil_h = h * 0.58
    n_strands = 10
    n_rings = 6
    for s in range(n_strands):
        for twist_dir in (-1.0, 1.0):
            pts: list[Vector] = []
            rads: list[float] = []
            for r in range(n_rings):
                vf = r / (n_rings - 1)
                rad = cap_r * (0.85 + 2.15 * (vf ** 0.85))
                ang = (s / n_strands) * math.tau + twist_dir * vf * (math.tau * 0.35)
                pts.append(veil_top + Vector((math.cos(ang) * rad, math.sin(ang) * rad, -vf * veil_h)))
                rads.append(0.0018 * (1.0 - 0.25 * vf))
            b.add_spline_tube(
                pts,
                rads,
                sides=4,
                subdivide=2,
                part_tag=2.0,
                anat_tag=1.0,
                wart_mask=0.20,
                tip_t_range=(0.45, 0.95),
                cap_start=False,
                cap_end=False,
                seed=seed + s * 7,
            )


@register_organ("pitcher_urn_trap")
def build_pitcher_urn_trap(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    Ribbed, hooded carnivorous/detritus pitcher urn with a rolled peristome collar
    and overhanging operculum lid to keep rain from diluting digestive fluid.
    """
    h = cfg.get("height", 0.11)
    r_belly = cfg.get("radius", 0.026)

    def urn_r(v: float, a: float) -> float:
        profile = 0.25 + 0.80 * math.sin(v * math.pi * 0.78) - 0.18 * smoothstep(0.65, 0.90, v) + 0.16 * smoothstep(0.90, 1.0, v)
        wings = 1.0 + (0.14 if abs(math.sin(a)) > 0.85 else 0.0)
        return r_belly * profile * wings

    b.add_sculpted_pod(
        Vector((0.0, 0.0, 0.0)),
        Vector((0.0, 0.18, 1.0)),
        h,
        urn_r,
        rings=12,
        segs=14,
        open_top=True,
        part_tag=2.0,
        anat_tag=1.0,
        wart_mask=0.62,
        gnarl_amp=0.0014,
        tip_t_range=(0.15, 0.92),
        seed=seed,
    )
    # Overhanging operculum hood
    hood_base = Vector((0.0, -r_belly * 0.65, h * 0.96))
    b.add_sculpted_blade(
        [hood_base, hood_base + Vector((0.0, r_belly * 0.75, h * 0.16)), hood_base + Vector((0.0, r_belly * 1.65, h * 0.06))],
        lambda v: r_belly * 0.85 * max(0.0, math.sin(clamp01(v) * math.pi)) ** 0.6,
        u_segs=5,
        v_segs=6,
        camber_depth=-0.008,
        part_tag=2.0,
        anat_tag=1.0,
        tip_t_range=(0.88, 1.0),
        seed=seed + 11,
    )


@register_organ("turgor_bladder_gall")
def build_turgor_bladder_gall(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    Lumpy, corky woody gall or turgid water-storage bladder seated in a pinched calyx collar.
    """
    r = cfg.get("radius", 0.024)
    # Calyx collar
    b.add_spline_tube(
        [Vector((0.0, 0.0, 0.0)), Vector((0.0, 0.0, r * 0.55))],
        [r * 0.25, r * 0.52],
        sides=7,
        part_tag=1.0,
        anat_tag=0.75,
        wart_mask=0.75,
        tip_t_range=(0.0, 0.25),
        seed=seed,
    )
    # Lumpy gall/bladder body
    b.add_sculpted_pod(
        Vector((0.0, 0.0, r * 0.35)),
        Vector((0.0, 0.0, 1.0)),
        r * 2.1,
        lambda v, a: r * (max(0.0, math.sin(clamp01(v) * math.pi)) ** 0.68) * (1.0 + 0.15 * math.cos(a * 4.0 + v * 3.0)),
        rings=10,
        segs=12,
        part_tag=2.0,
        anat_tag=1.0,
        wart_mask=0.90,
        gnarl_amp=r * 0.12,
        tip_t_range=(0.20, 1.0),
        seed=seed + 5,
    )


@register_organ("shelf_conk_bracket")
def build_shelf_conk_bracket(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """
    Layered, concentric-ringed woody shelf fungus bracket extending along +X from bark (-X clasp).
    """
    rng = random.Random(seed * 61 + 7)
    span = cfg.get("span", 0.11)
    width = cfg.get("width", 0.14)
    tiers = cfg.get("tiers", 3)

    for t in range(tiers):
        s_mul = 1.0 - t * 0.22
        z_off = t * 0.018 + rng.uniform(-0.004, 0.004)
        y_off = rng.uniform(-0.025, 0.025)
        spine = [
            Vector((-0.015, y_off, z_off)),
            Vector((span * 0.45 * s_mul, y_off, z_off + 0.006)),
            Vector((span * s_mul, y_off, z_off - 0.003)),
        ]
        b.add_sculpted_blade(
            spine,
            lambda v, w=width * s_mul: w * 0.5 * (math.sin(clamp01(v) * math.pi) ** 0.45),
            u_segs=8,
            v_segs=8,
            camber_depth=-0.006,
            ruffle_freq=2.5,
            ruffle_amp=0.004,
            part_tag=2.0,
            anat_tag=1.0,
            wart_mask=0.72,
            tip_t_range=(0.15, 1.0),
            seed=seed + t * 17,
        )


@register_organ("coral_club_fruiting")
def build_coral_club_fruiting(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """Doubly-forked golden antler/coral fruiting cluster matching amber_antler_clavaria."""
    rng = random.Random(seed * 41 + 9)
    h = float(cfg.get("height", 0.15))
    r = float(cfg.get("radius", 0.0075))
    forks = int(cfg.get("forks", 4))
    for f in range(forks):
        ang = f * 2.399963 + rng.uniform(-0.28, 0.28)
        r0 = rng.uniform(0.0, 0.014)
        hf = h * rng.uniform(0.76, 1.16)
        p0 = Vector((math.cos(ang) * r0, math.sin(ang) * r0, 0.0))
        p1 = p0 + Vector((math.cos(ang) * 0.016, math.sin(ang) * 0.016, hf * 0.42))
        b.add_spline_tube([p0, p1], [r * 1.1, r * 0.78], sides=6, part_tag=2.0, anat_tag=1.0, wart_mask=0.35, tip_t_range=(0.05, 0.45), uv_box=(0.45, 0.56, 0.65, 0.85), seed=seed + f * 11)
        for fork in (-1, 1):
            fa = ang + fork * rng.uniform(0.28, 0.68)
            p2 = p1 + Vector((math.cos(fa) * 0.022, math.sin(fa) * 0.022, hf * 0.34))
            b.add_spline_tube([p1, p1.lerp(p2, 0.5) + Vector((0.0, 0.0, 0.008)), p2], [r * 0.72, r * 0.52, r * 0.36], sides=5, part_tag=2.0, anat_tag=1.0, wart_mask=0.25, tip_t_range=(0.45, 0.78), uv_box=(0.45, 0.56, 0.65, 0.85), seed=seed + f * 23 + fork)
            for tine in (-1, 1):
                if tine == 1 or rng.random() < 0.75:
                    ta = fa + tine * rng.uniform(0.24, 0.54)
                    p3 = p2 + Vector((math.cos(ta) * 0.016, math.sin(ta) * 0.016, hf * 0.24))
                    b.add_spline_tube([p2, p2.lerp(p3, 0.5) + Vector((0.0, 0.0, 0.004)), p3], [r * 0.36, r * 0.26, r * 0.16], sides=5, part_tag=2.0, anat_tag=1.0, wart_mask=0.20, tip_t_range=(0.75, 1.0), uv_box=(0.45, 0.56, 0.65, 0.85), seed=seed + f * 41 + fork * 7 + tine)


@register_organ("drooping_bell_raceme")
def build_drooping_bell_raceme(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """Arched peduncle bearing 3-4 hanging waxy bell/urn inflorescences."""
    rng = random.Random(seed * 53 + 11)
    span = cfg.get("span", 0.065)
    bell_r = cfg.get("bell_r", 0.009)
    n_bells = 3
    tip = Vector((span * 0.5, span * 0.15, span * 0.85))
    b.add_spline_tube(
        [Vector((0.0, 0.0, 0.0)), Vector((span * 0.2, 0.0, span * 0.65)), tip],
        [0.0020, 0.0015, 0.0010],
        sides=5,
        subdivide=2,
        part_tag=1.0,
        anat_tag=0.30,
        tip_t_range=(0.0, 0.45),
        seed=seed,
    )
    for k in range(n_bells):
        frac = 0.45 + 0.25 * k
        attach = Vector((span * 0.2 * frac, span * 0.05 * k, span * (0.55 + 0.15 * k)))
        b.add_sculpted_pod(
            attach,
            Vector((rng.uniform(-0.15, 0.15), rng.uniform(-0.15, 0.15), -1.0)),
            bell_r * 2.2,
            lambda v, a, br=bell_r: br * (0.35 + 0.70 * smoothstep(0.0, 0.85, v) + 0.15 * smoothstep(0.85, 1.0, v)),
            rings=6,
            segs=8,
            open_top=True,
            part_tag=2.0,
            anat_tag=1.0,
            wart_mask=0.25,
            tip_t_range=(0.45, 1.0),
            seed=seed + k * 19,
        )


@register_organ("bottlebrush_catkin_plume")
def build_bottlebrush_catkin_plume(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """Bristled cylindrical flower/strobilus spike with whorled bracts and filaments."""
    rng = random.Random(seed * 67 + 5)
    h = cfg.get("height", 0.075)
    r = cfg.get("radius", 0.012)
    b.add_spline_tube(
        [Vector((0.0, 0.0, 0.0)), Vector((0.0, 0.0, h))],
        [0.0022, 0.0014],
        sides=5,
        part_tag=1.0,
        anat_tag=0.30,
        tip_t_range=(0.0, 0.55),
        seed=seed,
    )
    whorls = 7
    per_whorl = 4
    for w in range(whorls):
        vf = 0.22 + 0.72 * (w / (whorls - 1))
        z = h * vf
        env = math.sin(clamp01((vf - 0.15) / 0.85) * math.pi) ** 0.55
        for k in range(per_whorl):
            ang = (k / per_whorl) * math.tau + w * 0.75 + rng.uniform(-0.2, 0.2)
            d = Vector((math.cos(ang), math.sin(ang), 0.35)).normalized()
            p0 = Vector((0.0, 0.0, z))
            p1 = p0 + d * (r * (0.65 + 0.55 * env))
            b.add_spline_tube(
                [p0, p1],
                [0.0015, 0.0005],
                sides=4,
                subdivide=1,
                part_tag=2.0,
                anat_tag=1.0,
                wart_mask=0.45,
                tip_t_range=(0.45, 1.0),
                seed=seed + w * 11 + k,
            )


@register_organ("drupe_berry_cluster")
def build_drupe_berry_cluster(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """Gnarled woody peduncle with 5 dimpled drupes/capsules."""
    rng = random.Random(seed * 71 + 3)
    r = cfg.get("radius", 0.0085)
    span = r * 3.8
    b.add_spline_tube(
        [Vector((0.0, 0.0, 0.0)), Vector((span * 0.35, 0.0, span * 0.65))],
        [r * 0.26, r * 0.16],
        sides=5,
        part_tag=1.0,
        anat_tag=0.55,
        tip_t_range=(0.0, 0.35),
        seed=seed,
    )
    for k in range(5):
        ang = (k / 5.0) * math.tau + rng.uniform(-0.25, 0.25)
        dist = r * rng.uniform(0.9, 1.8)
        base = Vector((span * 0.35 + math.cos(ang) * dist, math.sin(ang) * dist, span * 0.55 + rng.uniform(-0.004, 0.008)))
        dr = r * rng.uniform(0.75, 1.10)
        b.add_sculpted_pod(
            base,
            Vector((math.cos(ang) * 0.25, math.sin(ang) * 0.25, 1.0)),
            dr * 1.9,
            lambda v, a, rad=dr: rad * (max(0.0, math.sin(clamp01(v) * math.pi)) ** 0.62) * (1.0 + 0.08 * math.cos(a * 4.0)),
            rings=5,
            segs=7,
            part_tag=2.0,
            anat_tag=1.0,
            wart_mask=0.55,
            tip_t_range=(0.35, 1.0),
            seed=seed + k * 17,
        )


@register_organ("sori_spore_cone")
def build_sori_spore_cone(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """Imbricated scaly strobilus cone or raised sori cluster."""
    h = cfg.get("height", 0.048)
    r = cfg.get("radius", 0.013)
    b.add_spline_tube(
        [Vector((0.0, 0.0, 0.0)), Vector((0.0, 0.0, h * 0.25))],
        [r * 0.28, r * 0.35],
        sides=6,
        part_tag=1.0,
        anat_tag=0.55,
        tip_t_range=(0.0, 0.22),
        seed=seed,
    )
    b.add_sculpted_pod(
        Vector((0.0, 0.0, h * 0.22)),
        Vector((0.0, 0.0, 1.0)),
        h * 0.85,
        lambda v, a: r * (0.40 + 0.65 * math.sin(clamp01(v) * math.pi) ** 0.7) * (1.0 + 0.16 * math.cos(a * 6.0 + v * 16.0)),
        rings=9,
        segs=10,
        part_tag=2.0,
        anat_tag=1.0,
        wart_mask=0.88,
        gnarl_amp=r * 0.10,
        tip_t_range=(0.20, 1.0),
        seed=seed + 7,
    )


@register_organ("sporophyte_capsule_tuft")
def build_sporophyte_capsule_tuft(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """Slender seta stalks topped with hooded spore capsules or floating bladders."""
    rng = random.Random(seed * 89 + 13)
    h = cfg.get("height", 0.042)
    r = cfg.get("radius", 0.0055)
    for k in range(3):
        ang = (k / 3.0) * math.tau + rng.uniform(-0.35, 0.35)
        spread = h * 0.28
        tip = Vector((math.cos(ang) * spread, math.sin(ang) * spread, h * rng.uniform(0.82, 1.12)))
        b.add_spline_tube(
            [Vector((0.0, 0.0, 0.0)), tip * 0.5 + Vector((0.0, 0.0, h * 0.15)), tip],
            [0.0014, 0.0010, 0.0008],
            sides=4,
            part_tag=1.0,
            anat_tag=0.30,
            tip_t_range=(0.0, 0.65),
            seed=seed + k * 7,
        )
        b.add_sculpted_pod(
            tip,
            Vector((math.cos(ang) * 0.4, math.sin(ang) * 0.4, 0.85)),
            r * 2.4,
            lambda v, a, rad=r: rad * (0.35 + 0.70 * math.sin(clamp01(v) * math.pi) ** 0.6),
            rings=5,
            segs=7,
            part_tag=2.0,
            anat_tag=1.0,
            wart_mask=0.50,
            tip_t_range=(0.62, 1.0),
            seed=seed + k * 19,
        )


@register_crown("moss_lichen_cushion_crown")
def build_moss_lichen_cushion_crown(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """Low bryophyte/lichen cushion: lumpy mat hugging the substrate plus tiny sporophyte/antler spikes."""
    rng = random.Random(seed * 83 + 17)
    r = cfg.get("radius", 0.030)
    h = cfg.get("height", 0.022)
    spikes = cfg.get("spikes", 7)

    b.add_sculpted_pod(
        Vector((0.0, 0.0, -0.012)),
        Vector((0.0, 0.0, 1.0)),
        h + 0.012,
        lambda v, a: r * (0.55 + 0.45 * math.sin(clamp01(v) * math.pi) ** 0.75) * (1.0 + 0.16 * math.cos(a * 5.0 + v * 9.0)),
        rings=8,
        segs=12,
        part_tag=1.0,
        anat_tag=0.75,
        wart_mask=0.60,
        gnarl_amp=0.0022,
        tip_t_range=(0.0, 0.28),
        seed=seed,
    )
    for k in range(spikes):
        ang = (k / spikes) * math.tau + rng.uniform(-0.35, 0.35)
        rad = r * rng.uniform(0.25, 0.82)
        d = Vector((math.cos(ang), math.sin(ang), 0.0))
        b.add_spline_tube(
            [
                d * rad + Vector((0.0, 0.0, 0.002)),
                d * (rad + rng.uniform(0.004, 0.010)) + Vector((rng.uniform(-0.004, 0.004), rng.uniform(-0.004, 0.004), h * rng.uniform(0.8, 1.6))),
            ],
            [0.0018, 0.0006],
            sides=5,
            subdivide=1,
            part_tag=3.0,
            anat_tag=0.75,
            wart_mask=0.42,
            tip_t_range=(0.05, 0.32),
            seed=seed + k * 13,
        )


@register_leaf("strap_blade")
def build_strap_blade(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """Narrow sedge/rush/needle strap blade: long, slightly arching, keeled, with a pointed tip."""
    rng = random.Random(seed * 73 + 23)
    length = cfg.get("length", 0.24)
    width = cfg.get("width", 0.018)
    droop = cfg.get("droop", 0.03)
    twist = cfg.get("twist", 0.10)
    spine = [
        Vector((0.0, 0.0, 0.0)),
        Vector((rng.uniform(-0.006, 0.006), length * 0.38, length * 0.10)),
        Vector((rng.uniform(-0.010, 0.010), length * 0.72, length * 0.16 - droop * 0.35)),
        Vector((rng.uniform(-0.014, 0.014), length * 1.04, -droop)),
    ]

    def width_fn(v: float) -> float:
        belly = math.sin(clamp01(v / 0.92) * math.pi) ** 0.72
        tip = max(0.0, 1.0 - max(0.0, (v - 0.86) / 0.14) ** 1.25)
        return width * 0.5 * belly * (0.25 + 0.75 * tip) + 0.0004

    b.add_sculpted_blade(
        spine,
        width_fn,
        u_segs=4,
        v_segs=12,
        camber_depth=cfg.get("camber", 0.004),
        keel_depth=0.0025,
        ruffle_freq=cfg.get("ruffle_freq", 0.0),
        ruffle_amp=cfg.get("ruffle_amp", 0.0),
        serration_freq=cfg.get("serration_freq", 0.0),
        serration_amp=cfg.get("serration_amp", 0.0),
        asymmetry=twist,
        part_tag=0.0,
        anat_tag=0.0,
        wart_mask=0.16,
        tip_t_range=(0.08, 1.0),
        seed=seed,
    )


@register_leaf("floating_pad")
def build_floating_pad(b: OrganMeshBuilder, cfg: dict[str, Any], seed: int) -> None:
    """Aquatic floating pad/disk centered on the attachment pivot, with a shallow notch."""
    r = cfg.get("radius", 0.045)
    h = cfg.get("height", 0.012)

    def pad_r(v: float, ang: float) -> float:
        base = r * (0.42 + 0.58 * math.sin(clamp01(v) * math.pi) ** 0.65)
        notch = 1.0 - 0.18 * smoothstep(0.55, 1.0, abs(math.sin(ang * 0.5)))
        return base * notch

    b.add_sculpted_pod(
        Vector((0.0, 0.0, 0.0)),
        Vector((0.0, 0.08, 1.0)),
        h,
        pad_r,
        rings=8,
        segs=14,
        part_tag=0.0,
        anat_tag=0.0,
        wart_mask=0.22,
        gnarl_amp=0.0008,
        tip_t_range=(0.05, 1.0),
        seed=seed,
    )


# ---------------------------------------------------------------------------
# Declarative Species Organ-Kit Catalog (Extensible)
# ---------------------------------------------------------------------------

@dataclass
class SpeciesKitSpec:
    species_id: str
    growth_arch: str = "BushyShrub"
    emit_stems: bool = True
    basal_stems: int = 4
    branch_angle_deg: float = 36.0
    stem_gnarl: float = 0.25
    stem_radius_m: float = 0.012
    target_height_m: float = 0.65
    max_organs: int = 18
    organ_pitch_min_deg: float = 12.0
    organ_pitch_max_deg: float = 42.0
    spread_radius_m: float = 0.24
    crown_archetype: str | None = None
    crown_cfg: dict[str, Any] = field(default_factory=dict)
    leaf_archetype: str | None = None
    leaf_cfg: dict[str, Any] = field(default_factory=dict)
    leaf_variants: int = 3
    organ_archetype: str | None = None
    organ_cfg: dict[str, Any] = field(default_factory=dict)
    organ_variants: int = 2
    leaf_axis: str = "-Z"
    organ_axis: str = "+Y"
    use_alpha_scissor: bool = False
    inset_leaf_uv: bool = False
    stem_color: list[float] = field(default_factory=lambda: [0.34, 0.25, 0.16])
    stem_woodiness: float = 0.65


_BUSHY_SHRUBS = {
    "copper_scale_tea_bush", "wax_lantern_kalmia", "peat_wing_myrtle",
    "tiered_pagoda_dogwood", "bladder_gourd_shrub", "sponge_gall_elderbrush",
    "cinder_plume_bottlebrush", "brook_tassel_willowwort", "fenestrate_rib_aralia",
    "hump_leaf_bramble", "resin_needle_krummholz",
}
_GNARLED_BONSAI = {"gnarl_loom_drupebrush"}
_CANDELABRA_SHRUBS = {"jaw_spindle_candelabra"}
_CANE_REEDS = {"knuckle_cane_reed", "bell_rung_cane_horsetail", "whorl_plume_mare_tail"}
_ROSETTE_FERN_OR_BLADE = {
    "silt_umbrella_fern", "shuttlecock_plume_fern", "hook_comb_velvet_fern",
    "bellows_frond_cycad", "ribbed_drum_hosta", "mottled_parasol_mandrake",
    "flint_dagger_rosette", "tank_cradle_rosette", "pelt_shield_forb",
    "soot_velvet_giant_forb", "mist_feather_spire_forb", "rattle_sedge_tussock",
    "wax_bead_umbrella_sedge", "slate_sabre_flag", "goblet_snare_rush",
    "spore_quill_lawn_rush", "litter_tongue_sedge", "bristle_mat_turf",
    "silver_awn_meadow_sward", "cleft_ear_herb", "velvet_spur_knucklewort",
}
_STALKED_CARPET_MATS = {
    "jade_shamrock_sorrel_mat", "copper_rim_pennywort_mat", "silt_cress_creeper",
    "dew_lens_puddle_violet", "frost_vein_deadnettle_patch", "black_wire_maidenhair_patch",
    "sunstone_thyme_cushion", "peacock_scale_spikemoss", "emerald_velvet_bolster_moss",
    "pebble_toe_succulent", "ruby_bead_stonecrop_mat",
}
_TRAILING_RUNNERS_OR_CLIMBERS = {
    "creeping_garnet_cotoneaster", "velvet_lobelia_trail_mat", "wire_stitch_runner",
    "fen_pearl_cranberry_weave", "thigmotropic_resin_strangler", "siphon_bulb_air_vine",
}
_FRUITING_FUNGI_OR_LICHEN = {
    "amber_antler_clavaria", "lattice_veil_stinkhorn", "pitcher_cowl_fungus",
    "chalk_plate_shelf_cluster", "tallow_bell_stalk", "glass_bead_mist_lichen",
    "rust_comb_bark_moss", "beard_skein_epiphyte", "calcifying_drip_moss",
    "turgor_bladder_lichen",
}
_AQUATIC_FLORA = {
    "coin_pelt_floating_mat", "chimney_spore_bog_lotus", "lantern_bladder_wort",
    "ribbon_vein_current_weed", "pebble_clasp_river_pod", "bubble_comb_creek_moss",
    "silt_curtain_horn_alga",
}

_STEM_COLOR_OVERRIDES = {
    "wire_stitch_runner": [0.50, 0.28, 0.16],
    "rust_comb_bark_moss": [0.50, 0.28, 0.16],
    "copper_scale_tea_bush": [0.46, 0.24, 0.14],
    "coin_pelt_floating_mat": [0.24, 0.18, 0.20],
    "soot_velvet_giant_forb": [0.24, 0.18, 0.20],
    "black_wire_maidenhair_patch": [0.22, 0.16, 0.15],
    "knuckle_cane_reed": [0.38, 0.46, 0.24],
    "bell_rung_cane_horsetail": [0.38, 0.44, 0.26],
    "whorl_plume_mare_tail": [0.38, 0.44, 0.26],
    "tallow_bell_stalk": [0.76, 0.70, 0.58],
    "lattice_veil_stinkhorn": [0.76, 0.70, 0.58],
    "pitcher_cowl_fungus": [0.54, 0.37, 0.24],
    "amber_antler_clavaria": [0.84, 0.68, 0.42],
    "silt_umbrella_fern": [0.34, 0.27, 0.17],
    "bellows_frond_cycad": [0.34, 0.27, 0.17],
    "shuttlecock_plume_fern": [0.34, 0.27, 0.17],
    "beard_skein_epiphyte": [0.42, 0.44, 0.30],
    "tiered_pagoda_dogwood": [0.42, 0.34, 0.24],
    "fenestrate_rib_aralia": [0.42, 0.34, 0.24],
    "brook_tassel_willowwort": [0.44, 0.35, 0.22],
    "peat_wing_myrtle": [0.44, 0.35, 0.22],
    "gnarl_loom_drupebrush": [0.26, 0.18, 0.12],
    "jaw_spindle_candelabra": [0.28, 0.26, 0.24],
    "hook_comb_velvet_fern": [0.20, 0.15, 0.14],
    "goblet_snare_rush": [0.28, 0.26, 0.22],
    "velvet_spur_knucklewort": [0.66, 0.62, 0.54],
}


def _has_alpha_cutout_tex(sid: str) -> bool:
    return (ROOT / "src" / "RenderClient" / "assets" / "species" / sid / "albedo_alpha.png").exists()


def _load_species_specs() -> dict[str, SpeciesKitSpec]:
    """Build a kit spec for every flora JSON in data/species (71 plantable species)."""
    specs: dict[str, SpeciesKitSpec] = {}
    species_dir = ROOT / "data" / "species"
    for path in sorted(species_dir.glob("flora_*.json")):
        doc = json.loads(path.read_text(encoding="utf-8"))
        sid = doc["species_id"]
        guild = str(doc.get("guild", "")).lower()
        archetype = str(doc.get("archetype", "")).lower()
        group = str(doc.get("placement_group", "")).lower()
        organs = doc.get("organs", {}) or {}
        morph = doc.get("morphogenesis", {}) or {}
        optical = doc.get("optical", {}) or {}
        organ_arch = str(organs.get("archetype_id", "")).lower()
        growth_mode = str(morph.get("growth_mode", "")).lower()
        raw_scale = organs.get("organ_scale_cm", 2.0)
        scale = float(raw_scale or 2.0)

        base_col = optical.get("color", [0.30, 0.45, 0.22])
        if not isinstance(base_col, list) or len(base_col) < 3:
            base_col = [0.30, 0.45, 0.22]

        has_cutout = _has_alpha_cutout_tex(sid)

        # Determine canonical 9-arch classification
        if sid in _GNARLED_BONSAI:
            growth_arch = "GnarledBonsai"
        elif sid in _CANDELABRA_SHRUBS:
            growth_arch = "CandelabraShrub"
        elif sid in _CANE_REEDS:
            growth_arch = "CaneReed"
        elif sid in _BUSHY_SHRUBS:
            growth_arch = "BushyShrub"
        elif sid in _STALKED_CARPET_MATS:
            growth_arch = "StalkedCarpetMat"
        elif sid in _TRAILING_RUNNERS_OR_CLIMBERS:
            growth_arch = "TrailingRunnerOrClimber"
        elif sid in _FRUITING_FUNGI_OR_LICHEN or archetype == "fungus":
            growth_arch = "FruitingFungusOrLichen"
        elif sid in _AQUATIC_FLORA or growth_mode == "aquatic_vascular":
            growth_arch = "AquaticFlora"
        else:
            growth_arch = "RosetteFernOrBlade"

        emit_stems = growth_arch in ("BushyShrub", "GnarledBonsai", "CandelabraShrub", "CaneReed", "TrailingRunnerOrClimber")
        basal_stems = 4
        branch_angle_deg = 36.0
        stem_gnarl = 0.25
        stem_radius_m = 0.012
        target_height_m = 0.65
        max_organs = 18
        organ_pitch_min_deg = 12.0
        organ_pitch_max_deg = 42.0
        spread_radius_m = 0.24

        if growth_arch == "BushyShrub":
            basal_stems = 4 + (int(scale) % 2)
            branch_angle_deg = 38.0
            stem_gnarl = 0.28
            stem_radius_m = 0.014 + scale * 0.0025
            target_height_m = 0.55 + scale * 0.14
            max_organs = 22
            organ_pitch_min_deg = 10.0
            organ_pitch_max_deg = 38.0
            spread_radius_m = 0.34
            stem_woodiness = 0.85
            stem_color = _STEM_COLOR_OVERRIDES.get(sid, [0.36, 0.26, 0.18])
            crown_arch = "buttress_root_crown"
            crown_cfg = {"r_collar": 0.024 + scale * 0.004, "n_roots": 5, "height": 0.030 + scale * 0.006}
            leaf_arch = "card_spray"
            leaf_cfg = {"n_leaves": 5, "length": 0.105 + scale * 0.014, "half_width": 0.048 + scale * 0.008, "petiole": 0.014, "camber": 0.08, "droop": 0.10}
            use_alpha_scissor = has_cutout
        elif growth_arch == "GnarledBonsai":
            basal_stems = 3
            branch_angle_deg = 46.0
            stem_gnarl = 0.85
            stem_radius_m = 0.022
            target_height_m = 0.52
            max_organs = 18
            organ_pitch_min_deg = 8.0
            organ_pitch_max_deg = 30.0
            spread_radius_m = 0.36
            stem_woodiness = 0.95
            stem_color = _STEM_COLOR_OVERRIDES.get(sid, [0.26, 0.18, 0.12])
            crown_arch = "buttress_root_crown"
            crown_cfg = {"r_collar": 0.034, "n_roots": 5, "height": 0.042}
            leaf_arch = "card_spray"
            leaf_cfg = {"n_leaves": 5, "length": 0.095, "half_width": 0.052, "petiole": 0.012, "camber": 0.06, "droop": 0.08, "spread_rad": math.tau * 0.82}
            use_alpha_scissor = has_cutout
        elif growth_arch == "CandelabraShrub":
            basal_stems = 2
            branch_angle_deg = 42.0
            stem_gnarl = 0.22
            stem_radius_m = 0.016
            target_height_m = 0.68
            max_organs = 16
            organ_pitch_min_deg = 16.0
            organ_pitch_max_deg = 42.0
            spread_radius_m = 0.34
            stem_woodiness = 0.85
            stem_color = _STEM_COLOR_OVERRIDES.get(sid, [0.28, 0.26, 0.24])
            crown_arch = "caudex_pachycaul_bulb"
            crown_cfg = {"height": 0.032, "radius": 0.022, "lobes": 4}
            leaf_arch = "card_spray"
            leaf_cfg = {"n_leaves": 5, "length": 0.085, "half_width": 0.032, "petiole": 0.008, "camber": 0.05, "droop": 0.06, "pitch_bias": 0.28}
            use_alpha_scissor = has_cutout
        elif growth_arch == "CaneReed":
            basal_stems = 5
            branch_angle_deg = 8.0
            stem_gnarl = 0.08
            stem_radius_m = 0.009
            target_height_m = 0.78 + scale * 0.10
            max_organs = 18
            organ_pitch_min_deg = 14.0
            organ_pitch_max_deg = 40.0
            spread_radius_m = 0.20
            stem_woodiness = 0.22
            stem_color = _STEM_COLOR_OVERRIDES.get(sid, [0.38, 0.46, 0.24])
            crown_arch = "moss_lichen_cushion_crown"
            crown_cfg = {"radius": 0.024, "height": 0.012, "spikes": 4}
            leaf_arch = "frond_card"
            leaf_cfg = {"length": 0.16 + scale * 0.03, "half_width": 0.022, "petiole": 0.004, "camber": 0.10, "midrib_fold": -0.08, "droop": 0.22}
            use_alpha_scissor = has_cutout
        elif growth_arch == "TrailingRunnerOrClimber":
            basal_stems = 3
            branch_angle_deg = 52.0
            stem_gnarl = 0.45
            stem_radius_m = 0.006
            target_height_m = 0.22 if "mat" in sid or "runner" in sid or "cotoneaster" in sid or "weave" in sid else 0.75
            max_organs = 18
            organ_pitch_min_deg = 5.0
            organ_pitch_max_deg = 24.0
            spread_radius_m = 0.34
            stem_woodiness = 0.50
            stem_color = _STEM_COLOR_OVERRIDES.get(sid, [0.36, 0.25, 0.16])
            crown_arch = "moss_lichen_cushion_crown"
            crown_cfg = {"radius": 0.016, "height": 0.010, "spikes": 4}
            leaf_arch = "card_spray"
            leaf_cfg = {"n_leaves": 4, "length": 0.075 + scale * 0.012, "half_width": 0.036 + scale * 0.006, "petiole": 0.010, "camber": 0.06, "droop": 0.10}
            use_alpha_scissor = has_cutout
        elif growth_arch == "StalkedCarpetMat":
            basal_stems = 1
            branch_angle_deg = 20.0
            stem_gnarl = 0.10
            stem_radius_m = 0.003
            target_height_m = 0.10
            max_organs = 16
            organ_pitch_min_deg = 0.0
            organ_pitch_max_deg = 8.0
            spread_radius_m = 0.24
            stem_woodiness = 0.18
            stem_color = _STEM_COLOR_OVERRIDES.get(sid, [0.32, 0.36, 0.22])
            crown_arch = "moss_lichen_cushion_crown"
            crown_cfg = {"radius": 0.014, "height": 0.008, "spikes": 4}
            if sid in ("pebble_toe_succulent", "ruby_bead_stonecrop_mat"):
                leaf_arch = "succulent_window_wedge"
                leaf_cfg = {"length": 0.030 + scale * 0.005, "radius": 0.012 + scale * 0.0025}
                use_alpha_scissor = False
            elif has_cutout:
                leaf_arch = "stalked_umbrella"
                leaf_cfg = {"petiole_h": 0.042 + scale * 0.010, "leaflet_length": 0.064 + scale * 0.012, "leaflet_half_w": 0.042 + scale * 0.008, "n_leaflets": 3}
                use_alpha_scissor = True
            else:
                leaf_arch = "strap_blade" if "moss" in sid else "nitrogen_nodule_trifoliate"
                leaf_cfg = {"length": 0.032, "width": 0.006, "droop": 0.005} if "moss" in sid else {"petiole": 0.022, "leaflet_length": 0.026}
                use_alpha_scissor = False
        elif growth_arch == "FruitingFungusOrLichen":
            basal_stems = 1
            branch_angle_deg = 15.0
            stem_gnarl = 0.15
            stem_radius_m = 0.008
            target_height_m = 0.18 + scale * 0.04
            max_organs = 8 if sid in ("amber_antler_clavaria", "glass_bead_mist_lichen", "tallow_bell_stalk", "rust_comb_bark_moss") else 4
            organ_pitch_min_deg = 65.0
            organ_pitch_max_deg = 88.0
            spread_radius_m = 0.12
            stem_woodiness = 0.10
            stem_color = _STEM_COLOR_OVERRIDES.get(sid, [0.72, 0.65, 0.52])
            crown_arch = "mycelial_volva_cup" if archetype == "fungus" else "moss_lichen_cushion_crown"
            crown_cfg = {"radius": 0.018, "height": 0.020} if archetype == "fungus" else {"radius": 0.020, "height": 0.012, "spikes": 5}
            leaf_arch = None
            leaf_cfg = {}
            use_alpha_scissor = False
        elif growth_arch == "AquaticFlora":
            basal_stems = 1
            branch_angle_deg = 20.0
            stem_gnarl = 0.10
            stem_radius_m = 0.004
            target_height_m = 0.16
            max_organs = 12
            organ_pitch_min_deg = 4.0
            organ_pitch_max_deg = 24.0
            spread_radius_m = 0.22
            stem_woodiness = 0.14
            stem_color = [0.24, 0.36, 0.20]
            crown_arch = "moss_lichen_cushion_crown"
            crown_cfg = {"radius": 0.014, "height": 0.008, "spikes": 4}
            if "floating" in guild or sid in ("coin_pelt_floating_mat", "chimney_spore_bog_lotus"):
                leaf_arch = "floating_pad"
                leaf_cfg = {"radius": 0.038 + scale * 0.008, "height": 0.008}
                use_alpha_scissor = False
            elif has_cutout:
                leaf_arch = "frond_card"
                leaf_cfg = {"length": 0.16 + scale * 0.035, "half_width": 0.040 + scale * 0.008, "petiole": 0.012, "camber": 0.08, "midrib_fold": -0.04, "droop": 0.05}
                use_alpha_scissor = True
            else:
                leaf_arch = "strap_blade"
                leaf_cfg = {"length": 0.14 + scale * 0.03, "width": 0.016, "droop": 0.015, "twist": 0.10, "camber": 0.003}
                use_alpha_scissor = False
        else:
            # RosetteFernOrBlade: ferns, cycads, hostas, agaves, sedges, rushes, large forbs
            basal_stems = 1
            branch_angle_deg = 24.0
            stem_gnarl = 0.12
            stem_radius_m = 0.012
            target_height_m = 0.28 + scale * 0.08
            is_sedge_or_rush = any(k in sid for k in ("sedge", "rush", "turf", "sward", "flag"))
            max_organs = 20 if is_sedge_or_rush else 14
            organ_pitch_min_deg = 12.0
            organ_pitch_max_deg = 52.0 if is_sedge_or_rush else 42.0
            spread_radius_m = 0.30 + scale * 0.04
            stem_woodiness = 0.25
            stem_color = _STEM_COLOR_OVERRIDES.get(sid, [0.32, 0.27, 0.18])
            crown_arch = "leaf_sheath_pseudostem"
            crown_cfg = {"height": 0.024 + scale * 0.008, "base_r": 0.018 + scale * 0.003, "tiers": 3, "sheaths_per_tier": 5}
            if has_cutout:
                leaf_arch = "frond_card"
                hw_ratio = 0.18 if is_sedge_or_rush else 0.34
                flen = 0.24 + scale * 0.055
                leaf_cfg = {
                    "length": flen,
                    "half_width": flen * hw_ratio,
                    "petiole": 0.012 if is_sedge_or_rush else 0.035,
                    "camber": 0.14 if is_sedge_or_rush else 0.16,
                    "midrib_fold": -0.14,
                    "droop": 0.18 if is_sedge_or_rush else 0.20,
                }
                use_alpha_scissor = True
            else:
                leaf_arch = "strap_blade" if is_sedge_or_rush else "gutter_cistern_blade"
                leaf_cfg = {"length": 0.22 + scale * 0.04, "width": 0.016 if is_sedge_or_rush else 0.055, "droop": 0.025, "camber": 0.008}
                use_alpha_scissor = False

        leaf_axis = "+Y" if leaf_arch in ("floating_pad", "succulent_window_wedge", "stalked_umbrella") else "-Z"

        # Specialized / reproductive organ slot.
        organ_axis = "+Y"
        if sid == "lattice_veil_stinkhorn" or "stinkhorn" in organ_arch:
            organ_arch_name = "lattice_veil_stinkhorn"
            organ_cfg = {"height": 0.13 + scale * 0.02, "cap_r": 0.020}
        elif "pitcher" in organ_arch:
            organ_arch_name = "pitcher_urn_trap"
            organ_cfg = {"height": 0.085 + scale * 0.016, "radius": 0.018 + scale * 0.003}
        elif "shelf" in organ_arch or "bracket" in organ_arch:
            organ_arch_name = "shelf_conk_bracket"
            organ_cfg = {"span": 0.085 + scale * 0.016, "width": 0.10 + scale * 0.025, "tiers": 3}
            organ_axis = "+X"
        elif sid in ("amber_antler_clavaria", "tallow_bell_stalk", "glass_bead_mist_lichen") or "coral" in organ_arch or "antler" in organ_arch:
            organ_arch_name = "coral_club_fruiting"
            organ_cfg = {"height": 0.14 + scale * 0.02, "radius": 0.0075, "forks": 4}
        elif "bell" in organ_arch or sid in ("wax_lantern_kalmia", "dew_lens_puddle_violet", "velvet_spur_knucklewort", "hook_comb_velvet_fern"):
            organ_arch_name = "drooping_bell_raceme"
            organ_cfg = {"span": 0.045 + scale * 0.008, "bell_r": 0.0065 + scale * 0.001}
        elif "blade_strap_sedge" in organ_arch or sid in ("cinder_plume_bottlebrush", "brook_tassel_willowwort", "whorl_plume_mare_tail"):
            organ_arch_name = "bottlebrush_catkin_plume"
            organ_cfg = {"height": 0.052 + scale * 0.010, "radius": 0.0085 + scale * 0.0015}
        elif sid in ("gnarl_loom_drupebrush", "creeping_garnet_cotoneaster", "hump_leaf_bramble",
                     "tiered_pagoda_dogwood", "copper_scale_tea_bush", "peat_wing_myrtle",
                     "fenestrate_rib_aralia", "fen_pearl_cranberry_weave", "jade_shamrock_sorrel_mat",
                     "velvet_lobelia_trail_mat", "wire_stitch_runner"):
            organ_arch_name = "drupe_berry_cluster"
            organ_cfg = {"radius": 0.0062 + scale * 0.001}
        elif "fern" in organ_arch or sid in ("bellows_frond_cycad", "resin_needle_krummholz"):
            organ_arch_name = "sori_spore_cone"
            organ_cfg = {"height": 0.036 + scale * 0.006, "radius": 0.0095 + scale * 0.0015}
        elif growth_arch == "FruitingFungusOrLichen" or growth_arch == "AquaticFlora" or "moss" in organ_arch:
            organ_arch_name = "sporophyte_capsule_tuft"
            organ_cfg = {"height": 0.034 + scale * 0.006, "radius": 0.0048 + scale * 0.0008}
        else:
            organ_arch_name = "turgor_bladder_gall"
            organ_cfg = {"radius": 0.012 + scale * 0.003}

        specs[sid] = SpeciesKitSpec(
            species_id=sid,
            growth_arch=growth_arch,
            emit_stems=emit_stems,
            basal_stems=basal_stems,
            branch_angle_deg=branch_angle_deg,
            stem_gnarl=stem_gnarl,
            stem_radius_m=round(stem_radius_m, 4),
            target_height_m=round(target_height_m, 3),
            max_organs=max_organs,
            organ_pitch_min_deg=organ_pitch_min_deg,
            organ_pitch_max_deg=organ_pitch_max_deg,
            spread_radius_m=round(spread_radius_m, 3),
            crown_archetype=crown_arch,
            crown_cfg=crown_cfg,
            leaf_archetype=leaf_arch,
            leaf_cfg=leaf_cfg,
            leaf_variants=3,
            organ_archetype=organ_arch_name,
            organ_cfg=organ_cfg,
            organ_variants=2,
            leaf_axis=leaf_axis,
            organ_axis=organ_axis,
            use_alpha_scissor=use_alpha_scissor,
            inset_leaf_uv=False,
            stem_color=stem_color,
            stem_woodiness=stem_woodiness,
        )
    return specs


SPECIES_KITS: dict[str, SpeciesKitSpec] = _load_species_specs()


def build_species_kit(spec: SpeciesKitSpec, dry_run: bool = False) -> tuple[list[dict[str, Any]], dict[str, Any]]:
    results: list[dict[str, Any]] = []
    sp_dir = OUT_DIR / spec.species_id
    base_seed = zlib.crc32(spec.species_id.encode("utf-8")) % 10000

    crown_bmin = (0.0, 0.0, 0.0)
    crown_bmax = (0.0, 0.0, 0.02)
    leaf_bmin = (0.0, 0.0, 0.0)
    leaf_bmax = (0.04, 0.08, 0.03)
    organ_bmin = (0.0, 0.0, 0.0)
    organ_bmax = (0.02, 0.02, 0.04)

    if spec.crown_archetype:
        builder = OrganMeshBuilder(f"{spec.species_id}_crown")
        CROWN_BUILDERS[spec.crown_archetype](builder, spec.crown_cfg, base_seed + 1)
        stats = builder.validate() if dry_run else builder.export_glb(sp_dir / "crown.glb")
        results.append(stats)
        crown_bmin, crown_bmax = stats["bounds_min"], stats["bounds_max"]

    if spec.leaf_archetype:
        for v in range(spec.leaf_variants):
            builder = OrganMeshBuilder(f"{spec.species_id}_leaf_{v}")
            LEAF_BUILDERS[spec.leaf_archetype](builder, spec.leaf_cfg, base_seed + 101 + v * 31)
            stats = builder.validate() if dry_run else builder.export_glb(sp_dir / f"leaf_{v}.glb")
            results.append(stats)
            if v == 0:
                leaf_bmin, leaf_bmax = stats["bounds_min"], stats["bounds_max"]
    elif not dry_run:
        # Remove any stale leaf_*.glb / .import so non-leaf fungi/lichens never load leftover leaves
        for stale in sp_dir.glob("leaf_*.glb*"):
            try:
                stale.unlink()
            except OSError:
                pass

    if spec.organ_archetype:
        for v in range(spec.organ_variants):
            builder = OrganMeshBuilder(f"{spec.species_id}_organ_{v}")
            ORGAN_BUILDERS[spec.organ_archetype](builder, spec.organ_cfg, base_seed + 501 + v * 37)
            stats = builder.validate() if dry_run else builder.export_glb(sp_dir / f"organ_{v}.glb")
            results.append(stats)
            if v == 0:
                organ_bmin, organ_bmax = stats["bounds_min"], stats["bounds_max"]

    # Blender Z-up -> glTF Y-up: Blender X=width, Blender Y=-Z outward, Blender Z=Y height.
    crown_h = max(0.005, crown_bmax[2] - max(0.0, crown_bmin[2]))
    crown_r = max(0.01, 0.5 * max(crown_bmax[0] - crown_bmin[0], crown_bmax[1] - crown_bmin[1]))
    leaf_len = max(0.01, leaf_bmax[1] - leaf_bmin[1]) if spec.leaf_archetype else 0.0
    leaf_w = max(0.005, leaf_bmax[0] - leaf_bmin[0]) if spec.leaf_archetype else 0.0
    organ_h = max(0.01, organ_bmax[2] - max(0.0, organ_bmin[2]))
    organ_r = max(0.005, 0.5 * max(organ_bmax[0] - organ_bmin[0], organ_bmax[1] - organ_bmin[1]))
    canopy_r = max(spec.spread_radius_m, leaf_len * 0.90 if spec.leaf_archetype else organ_r * 1.6)

    manifest_entry = {
        "species_id": spec.species_id,
        "growth_arch": spec.growth_arch,
        "emit_stems": spec.emit_stems,
        "basal_stems": spec.basal_stems,
        "branch_angle_deg": spec.branch_angle_deg,
        "stem_gnarl": spec.stem_gnarl,
        "stem_radius_m": spec.stem_radius_m,
        "target_height_m": spec.target_height_m,
        "max_organs": spec.max_organs,
        "organ_pitch_min_deg": spec.organ_pitch_min_deg,
        "organ_pitch_max_deg": spec.organ_pitch_max_deg,
        "spread_radius_m": spec.spread_radius_m,
        "crown_attach_y_m": round(crown_h * 0.78, 4),
        "crown_radius_m": round(crown_r, 4),
        "leaf_length_m": round(leaf_len, 4),
        "leaf_width_m": round(leaf_w, 4),
        "organ_height_m": round(organ_h, 4),
        "organ_radius_m": round(organ_r, 4),
        "canopy_radius_m": round(canopy_r, 4),
        "has_leaves": spec.leaf_archetype is not None,
        "leaf_axis": spec.leaf_axis,
        "organ_axis": spec.organ_axis,
        "use_alpha_scissor": spec.use_alpha_scissor,
        "stem_color": spec.stem_color,
        "stem_woodiness": spec.stem_woodiness,
    }
    return results, manifest_entry


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    parser = argparse.ArgumentParser(description="Vivarium Mk 2 Modular Organ-Kit Generator")
    parser.add_argument("--species", default="all", help="Species ID or 'all'")
    parser.add_argument("--dry-run", action="store_true", help="Validate geometry without exporting GLBs")
    args = parser.parse_args(argv)

    targets = list(SPECIES_KITS.values()) if args.species == "all" else [SPECIES_KITS[args.species]]
    total_meshes = 0
    manifest: dict[str, Any] = {}
    manifest_path = ROOT / "data" / "organ_kit_manifest.json"
    if args.species != "all" and manifest_path.exists():
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))

    for spec in targets:
        stats_list, m_entry = build_species_kit(spec, dry_run=args.dry_run or not HAS_BLENDER)
        manifest[spec.species_id] = m_entry
        for st in stats_list:
            total_meshes += 1
            print(f"[OK] {st['name']:42s} | verts={st['verts']:5d} | tris={st['tris']:5d} | z=[{st['bounds_min'][2]:+.3f}, {st['bounds_max'][2]:+.3f}]")

    if not args.dry_run:
        manifest_path.write_text(json.dumps(manifest, indent=2), encoding="utf-8")
        print(f"Wrote {len(manifest)} entries to {manifest_path}")
    print(f"\nValidated/built {total_meshes} organ meshes across {len(targets)} species kits.")


if __name__ == "__main__":
    main()
