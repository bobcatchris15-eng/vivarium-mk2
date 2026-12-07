"""
Geological Voronoi / Planar-Cleavage Rock Kit Generator for Vivarium Mk 2 (Blender 5.2+).

Generates 4 geologically distinct rock archetypes (10 GLBs total) using iterative
planar cleavage cuts + subtle stratified shear + chipped edge bevels (zero Perlin potatoes!):
  - cliff_ledge_slab_0..2.glb   : Flat-bedded sedimentary slabs to embed in steep rock faces
  - talus_boulder_0..2.glb      : Sharp angular fractured chunks for cliff bases / scree
  - river_cobble_0..2.glb       : Smooth water-worn oblate stones for creek beds & splash zones
  - crevice_hero_rock_0..1.glb  : Sculptural erratic boulders with cupped mossy top shelves

Vertex Attribute Contract (`rock_surface.gdshader`):
  - Pivot: (0, 0, 0) seated slightly into base (-15% height) so rocks never float on slopes.
  - Col (`COLOR_0`, FLOAT_COLOR on CORNER domain):
      R = CreviceAO    (0.30 in concave/base faces -> 1.0 exposed ridges)
      G = EdgeWear     (0.0 flat face -> 1.0 sharp fractured ridge/corner)
      B = StrataHeight (0.0 base -> 1.0 top)
      A = RockSeed     (deterministic 0.04..0.96)

Usage:
  blender --background --python tools/rock_kit_generator.py -- --all
  python3 tools/rock_kit_generator.py --dry-run
"""

from __future__ import annotations

import argparse
import math
import os
import random
import sys
import time
from pathlib import Path
from typing import Any

try:
    import bpy
    from mathutils import Vector
    HAS_BLENDER = True
except ImportError:
    HAS_BLENDER = False

    class Vector:
        __slots__ = ("x", "y", "z")
        def __init__(self, c=(0.0, 0.0, 0.0)):
            self.x, self.y, self.z = float(c[0]), float(c[1]), float(c[2])
        def __add__(self, o): return Vector((self.x + o.x, self.y + o.y, self.z + o.z))
        def __sub__(self, o): return Vector((self.x - o.x, self.y - o.y, self.z - o.z))
        def __mul__(self, s): return Vector((self.x * s, self.y * s, self.z * s))
        def __rmul__(self, s): return self.__mul__(s)
        @property
        def length(self): return math.sqrt(self.x * self.x + self.y * self.y + self.z * self.z)
        def normalized(self):
            l = self.length
            return Vector((self.x / l, self.y / l, self.z / l)) if l > 1e-8 else Vector((0, 0, 1))
        def dot(self, o): return self.x * o.x + self.y * o.y + self.z * o.z


ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "src" / "RenderClient" / "assets" / "models" / "props" / "rocks"


def clamp01(v: float) -> float:
    return 0.0 if v < 0.0 else (1.0 if v > 1.0 else v)


def make_icosphere(subdivisions: int = 3) -> tuple[list[Vector], list[tuple[int, int, int]]]:
    phi = (1.0 + math.sqrt(5.0)) * 0.5
    verts = [
        Vector((-1, phi, 0)), Vector((1, phi, 0)), Vector((-1, -phi, 0)), Vector((1, -phi, 0)),
        Vector((0, -1, phi)), Vector((0, 1, phi)), Vector((0, -1, -phi)), Vector((0, 1, -phi)),
        Vector((phi, 0, -1)), Vector((phi, 0, 1)), Vector((-phi, 0, -1)), Vector((-phi, 0, 1)),
    ]
    verts = [v.normalized() for v in verts]
    faces = [
        (0, 11, 5), (0, 5, 1), (0, 1, 7), (0, 7, 10), (0, 10, 11),
        (1, 5, 9), (5, 11, 4), (11, 10, 2), (10, 7, 6), (7, 1, 8),
        (3, 9, 4), (3, 4, 2), (3, 2, 6), (3, 6, 8), (3, 8, 9),
        (4, 9, 5), (2, 4, 11), (6, 2, 10), (8, 6, 7), (9, 8, 1),
    ]
    for _ in range(subdivisions):
        mid_cache: dict[tuple[int, int], int] = {}
        new_faces: list[tuple[int, int, int]] = []
        def midpoint(a: int, b: int) -> int:
            key = (a, b) if a < b else (b, a)
            if key not in mid_cache:
                mid_cache[key] = len(verts)
                verts.append((verts[a] + verts[b]).normalized())
            return mid_cache[key]
        for a, b, c in faces:
            ab, bc, ca = midpoint(a, b), midpoint(b, c), midpoint(c, a)
            new_faces.extend([(a, ab, ca), (b, bc, ab), (c, ca, bc), (ab, bc, ca)])
        faces = new_faces
    return verts, faces


def fracture_rock(
    name: str,
    *,
    scale_xyz: tuple[float, float, float],
    n_planes: int,
    sharpness: float,
    strata_steps: int,
    strata_amp: float,
    cup_top: float,
    seed: int,
) -> dict[str, Any]:
    """
    Sculpts a rock by clipping/flattening a subdivided sphere against random geological
    cleavage planes (Voronoi-style facets), adding stepped sedimentary shear and micro-grain.
    """
    rng = random.Random(seed * 131 + 17)
    verts, faces = make_icosphere(subdivisions=2)  # 162 verts, 320 tris (crisp, fast, LOD-friendly)

    # Generate cleavage planes (unit normal + cut distance)
    planes: list[tuple[Vector, float]] = []
    for _ in range(n_planes):
        u = rng.uniform(-1.0, 1.0)
        th = rng.uniform(0.0, math.tau)
        r_xy = math.sqrt(max(0.0, 1.0 - u * u))
        n = Vector((r_xy * math.cos(th), r_xy * math.sin(th), u)).normalized()
        dist = rng.uniform(0.56, 0.88)
        planes.append((n, dist))

    out_verts: list[Vector] = []
    cols: list[tuple[float, float, float, float]] = []
    rock_seed = ((seed * 0.6180339887) % 1.0) * 0.92 + 0.04

    for v in verts:
        p = Vector((v.x, v.y, v.z))
        max_cut = 0.0
        second_cut = 0.0
        for n, d in planes:
            proj = p.dot(n)
            if proj > d:
                # Smoothly clamp toward cleavage plane (sharpness controls bevel tightness)
                excess = proj - d
                pull = excess * (1.0 - math.exp(-excess * sharpness))
                p = p - n * pull
                if excess > max_cut:
                    second_cut = max_cut
                    max_cut = excess
                elif excess > second_cut:
                    second_cut = excess

        # Sedimentary bedding / strata step shear along Z
        if strata_steps > 0 and strata_amp > 0.0:
            step_val = math.sin(p.z * strata_steps * math.pi + seed * 0.5)
            p = Vector((p.x + step_val * strata_amp, p.y - step_val * strata_amp * 0.6, p.z))

        # Subtle cupped mossy top pocket for hero crevice boulders
        if cup_top > 0.0 and p.z > 0.25:
            r2 = p.x * p.x + p.y * p.y
            p = Vector((p.x, p.y, p.z - cup_top * math.exp(-r2 * 4.5)))

        # Micro surface irregularity
        grain = 0.018 * math.sin(p.x * 19.0 + seed) * math.cos(p.y * 23.0 - p.z * 17.0)
        p = Vector((
            (p.x + grain) * scale_xyz[0],
            (p.y + grain) * scale_xyz[1],
            (p.z + grain * 0.6) * scale_xyz[2],
        ))
        out_verts.append(p)

        # Edge wear peaks where two cleavage planes meet
        edge_wear = clamp01(second_cut * 4.2)
        ao = clamp01(0.45 + 0.55 * clamp01((v.z + 1.0) * 0.5) - max_cut * 0.35)
        cols.append((ao, edge_wear, clamp01((v.z + 1.0) * 0.5), rock_seed))

    # Seat rock pivot cleanly slightly below bottom (-15% of height) so it embeds into slopes
    min_z = min(v.z for v in out_verts)
    max_z = max(v.z for v in out_verts)
    height = max(0.01, max_z - min_z)
    z_shift = -min_z - height * 0.16
    out_verts = [Vector((v.x, v.y, v.z + z_shift)) for v in out_verts]

    return {"name": name, "verts": out_verts, "faces": faces, "cols": cols, "tris": len(faces)}


def export_rock(data: dict[str, Any], out_path: Path, dry_run: bool = False) -> dict[str, Any]:
    if data["tris"] > 1200:
        raise ValueError(f"{data['name']}: tri count {data['tris']} exceeds 1200 budget")
    if dry_run or not HAS_BLENDER:
        return data

    bpy.ops.wm.read_factory_settings(use_empty=True)
    mesh = bpy.data.meshes.new(data["name"])
    mesh.from_pydata([(v.x, v.y, v.z) for v in data["verts"]], [], data["faces"])
    for p in mesh.polygons:
        p.use_smooth = True
    mesh.update()

    col_attr = mesh.color_attributes.new(name="Col", type="FLOAT_COLOR", domain="CORNER")
    mesh.color_attributes.active_color_index = 0
    for poly in mesh.polygons:
        for li in poly.loop_indices:
            vid = mesh.loops[li].vertex_index
            col_attr.data[li].color = data["cols"][vid]

    obj = bpy.data.objects.new(data["name"], mesh)
    bpy.context.collection.objects.link(obj)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

    tmp = out_path.parent / f".tmp_{out_path.name}"
    for attempt in range(4):
        try:
            bpy.ops.export_scene.gltf(
                filepath=str(tmp),
                use_selection=True,
                export_format="GLB",
                export_texcoords=False,
                export_normals=True,
                export_materials="NONE",
                export_vertex_color="ACTIVE",
                export_active_vertex_color_when_no_material=True,
                export_yup=True,
            )
            os.replace(str(tmp), str(out_path))
            return data
        except Exception:
            if attempt == 3:
                raise
            time.sleep(0.15)
    return data


ROCK_RECIPES = [
    ("cliff_ledge_slab_0", (0.42, 0.28, 0.14), 11, 7.5, 4, 0.055, 0.0, 101),
    ("cliff_ledge_slab_1", (0.38, 0.32, 0.16), 12, 8.0, 5, 0.060, 0.0, 102),
    ("cliff_ledge_slab_2", (0.46, 0.24, 0.13), 10, 7.2, 4, 0.050, 0.0, 103),
    ("talus_boulder_0",    (0.18, 0.14, 0.13), 13, 9.5, 2, 0.025, 0.0, 201),
    ("talus_boulder_1",    (0.16, 0.15, 0.11), 14, 10.0, 2, 0.020, 0.0, 202),
    ("talus_boulder_2",    (0.21, 0.13, 0.14), 12, 9.0, 3, 0.030, 0.0, 203),
    ("river_cobble_0",     (0.11, 0.085, 0.055), 8, 2.6, 0, 0.0, 0.0, 301),
    ("river_cobble_1",     (0.095, 0.080, 0.050), 7, 2.4, 0, 0.0, 0.0, 302),
    ("river_cobble_2",     (0.125, 0.075, 0.048), 9, 2.8, 0, 0.0, 0.0, 303),
    ("crevice_hero_rock_0",(0.34, 0.28, 0.24), 14, 8.2, 4, 0.040, 0.18, 401),
    ("crevice_hero_rock_1",(0.30, 0.32, 0.22), 15, 8.6, 3, 0.035, 0.16, 402),
]


def main() -> None:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    parser = argparse.ArgumentParser(description="Vivarium Mk 2 Geological Rock Kit Generator")
    parser.add_argument("--all", action="store_true", help="Build all rock archetypes")
    parser.add_argument("--dry-run", action="store_true", help="Validate geometry without Blender export")
    args = parser.parse_args(argv)

    for name, scale_xyz, n_planes, sharp, s_steps, s_amp, cup, seed in ROCK_RECIPES:
        data = fracture_rock(
            name,
            scale_xyz=scale_xyz,
            n_planes=n_planes,
            sharpness=sharp,
            strata_steps=s_steps,
            strata_amp=s_amp,
            cup_top=cup,
            seed=seed,
        )
        export_rock(data, OUT_DIR / f"{name}.glb", dry_run=args.dry_run or not HAS_BLENDER)
        print(f"[OK] {name:24s} | verts={len(data['verts']):4d} | tris={data['tris']:4d}")
    print(f"\nValidated/built {len(ROCK_RECIPES)} geological rock meshes.")


if __name__ == "__main__":
    main()
