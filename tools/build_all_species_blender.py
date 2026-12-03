"""
Author organic, non-primitive stage1.glb & stage2.glb for all 30 remaining Flora
and watertight, socketed, proportional-UV model.glb for all 7 Utility Fauna in Blender 5.2.
"""

import math
import random
from pathlib import Path
import bpy
from mathutils import Vector

ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "src" / "RenderClient" / "assets" / "species"


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def export_glb(obj, filepath: Path):
    filepath.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.gltf(
        filepath=str(filepath),
        use_selection=True,
        export_format="GLB",
        export_texcoords=True,
        export_normals=True,
        export_materials="NONE",
        export_yup=True,
    )


def _catmull_rom(pts: list[Vector], radii: list[float], subs_per_seg: int = 3) -> tuple[list[Vector], list[float]]:
    if len(pts) < 3 or subs_per_seg <= 1:
        return pts, radii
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


class MeshBuilder:
    def __init__(self, name: str):
        self.name = name
        self.verts: list[Vector] = []
        self.faces: list[tuple[int, ...]] = []
        self.uv1: list[tuple[float, float]] = []
        self.uv2: list[tuple[float, float]] = []

    def add_tube(
        self,
        pts: list[Vector],
        radii: list[float],
        sides: int = 8,
        uv2_x: float = 1.0,
        max_h: float = 1.0,
        closed: bool = False,
        organic: bool = True,
        subdivide: int = 2,
        tile_m: float = 0.25,
        collar_base: bool = False,
        seed: int = 1,
    ):
        """Organic Hermite/Catmull-Rom tube with irregular cross-section, flared collar, and proportional arc-length UVs."""
        if subdivide > 1 and len(pts) >= 3:
            pts, radii = _catmull_rom(pts, radii, subdivide)

        n_pts = len(pts)
        if n_pts < 2:
            return

        # Optional rounded organic end-caps (adds dome rings instead of flat pinched discs)
        if closed:
            t_start = (pts[1] - pts[0]).normalized()
            t_end = (pts[-1] - pts[-2]).normalized()
            r0, r1 = radii[0], radii[-1]
            pts = [pts[0] - t_start * (r0 * 0.65)] + pts + [pts[-1] + t_end * (r1 * 0.65)]
            radii = [max(0.001, r0 * 0.25)] + radii + [max(0.001, r1 * 0.25)]
            n_pts = len(pts)

        start_idx = len(self.verts)
        arc_len = 0.0
        phase = (seed * 1.6180339) % math.tau

        # Parallel transport frame to prevent UV twisting
        tan0 = (pts[1] - pts[0]).normalized()
        if tan0.length < 1e-6:
            tan0 = Vector((0.0, 0.0, 1.0))
        ref = Vector((0.0, 0.0, 1.0)) if abs(tan0.z) < 0.92 else Vector((1.0, 0.0, 0.0))
        u_ax = ref.cross(tan0).normalized()
        v_ax = tan0.cross(u_ax).normalized()
        prev_tan = tan0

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

            # Parallel transport rotation from prev_tan -> tan
            rot_axis = prev_tan.cross(tan)
            if rot_axis.length > 1e-5:
                rot_axis.normalize()
                dot = max(-1.0, min(1.0, prev_tan.dot(tan)))
                ang_rot = math.acos(dot)
                # Rodrigues rotation on u_ax
                c_r, s_r = math.cos(ang_rot), math.sin(ang_rot)
                u_ax = (u_ax * c_r + rot_axis.cross(u_ax) * s_r + rot_axis * rot_axis.dot(u_ax) * (1.0 - c_r)).normalized()
                v_ax = tan.cross(u_ax).normalized()
            prev_tan = tan

            q = i / max(1, n_pts - 1)
            collar = (1.0 + 0.42 * math.exp(-q * 11.0)) if collar_base else 1.0
            r = radii[i] * collar
            v_coord = arc_len / max(0.05, tile_m)
            u_scale = max(1.0, (math.tau * r) / max(0.05, tile_m))
            tip_t = max(0.0, min(1.0, p.z / max(0.12, max_h)))

            for s in range(sides):
                ang = (s / sides) * math.tau
                irr = 1.0
                if organic:
                    irr += 0.08 * math.sin(ang * 3.0 + arc_len * 18.0 + phase) + 0.05 * math.cos(ang * 5.0 - arc_len * 12.0)
                pos = p + (u_ax * math.cos(ang) + v_ax * math.sin(ang)) * (r * irr)
                self.verts.append(pos)
                self.uv1.append(((s / sides) * u_scale, v_coord))
                self.uv2.append((uv2_x, tip_t))

        for i in range(n_pts - 1):
            for s in range(sides):
                s_next = (s + 1) % sides
                a = start_idx + i * sides + s
                b = start_idx + i * sides + s_next
                c = start_idx + (i + 1) * sides + s_next
                d = start_idx + (i + 1) * sides + s
                self.faces.append((a, b, c, d))

        if closed and sides >= 4:
            c0 = len(self.verts)
            self.verts.append(pts[0])
            self.uv1.append((0.5, 0.0))
            self.uv2.append((uv2_x, max(0.0, min(1.0, pts[0].z / max(0.12, max_h)))))
            for s in range(sides):
                sn = (s + 1) % sides
                self.faces.append((c0, start_idx + sn, start_idx + s))
            c1 = len(self.verts)
            self.verts.append(pts[-1])
            self.uv1.append((0.5, arc_len / max(0.05, tile_m)))
            self.uv2.append((uv2_x, max(0.0, min(1.0, pts[-1].z / max(0.12, max_h)))))
            end_ring = start_idx + (n_pts - 1) * sides
            for s in range(sides):
                sn = (s + 1) % sides
                self.faces.append((c1, end_ring + s, end_ring + sn))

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
            for c in range(cols):
                u = c / across_segs
                x_norm = (u - 0.5) * 2.0
                v_fold = midrib_fold * half_width * abs(x_norm) * math.sin(math.pi * v * 0.9 + 0.1)
                pos = center + side_r * (x_norm * half_width) + up_r * v_fold
                tip_t = max(0.0, min(1.0, pos.z / max(0.12, max_h)))
                self.verts.append(pos)
                self.uv1.append((u, v))
                self.uv2.append((uv2_x, tip_t))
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
        max_h: float = 1.0,
        stacks: int = 9,
        slices: int = 12,
    ):
        rng = random.Random(seed)
        phase = rng.uniform(0.0, math.tau)
        start_idx = len(self.verts)
        for i in range(stacks + 1):
            t = i / stacks
            phi = math.pi * t
            v = 1.0 - t
            y_norm = math.cos(phi)
            taper = 1.0 - taper_top * max(0.0, y_norm) + taper_bot * max(0.0, -y_norm)
            for j in range(slices + 1):
                u = j / slices
                th = math.tau * u
                flute = 1.0 + flute_amp * math.cos(th * flute_freq + phase) * math.sin(phi)
                bump = 1.0 + noise_amp * math.sin(th * 3.0 + t * 5.0 + phase)
                rad_mod = max(0.35, taper * flute * bump)
                pos = center + Vector((
                    math.sin(phi) * math.cos(th) * rx * rad_mod,
                    math.sin(phi) * math.sin(th) * ry * rad_mod,
                    math.cos(phi) * rz,
                ))
                tip_t = max(0.0, min(1.0, pos.z / max(0.12, max_h)))
                self.verts.append(pos)
                self.uv1.append((u, v))
                self.uv2.append((uv2_x, tip_t))
        cols = slices + 1
        for i in range(stacks):
            for j in range(slices):
                a = start_idx + i * cols + j
                b = a + 1
                d_idx = start_idx + (i + 1) * cols + j
                e = d_idx + 1
                self.faces.append((a, b, e, d_idx))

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
        """Connects an organ cleanly to its anchor with a curved pedicel & calyx collar."""
        mid = anchor.lerp(organ_pos, 0.5) + Vector((0.0, 0.0, (organ_pos - anchor).length * 0.14))
        self.add_tube([anchor, mid, organ_pos], [pedicel_r * 1.35, pedicel_r * 0.85, pedicel_r * 1.45], sides=6, uv2_x=1.0, max_h=max_h, collar_base=True, seed=seed)
        self.add_sculpted_organ(organ_pos, rx, ry, rz, flute_freq=6, flute_amp=0.16, taper_top=0.32, seed=seed, uv2_x=2.0, max_h=max_h)

    def add_ruffled_cushion(self, center: Vector, radius: float, height: float, lobes: int = 7, segs: int = 20, seed: int = 1, uv2_x: float = 0.0, max_h: float = 1.0):
        """Organic multi-lobed cushion/thallus with planar world-space UVs (no concentric rings)."""
        rng = random.Random(seed)
        ph = rng.uniform(0.0, math.tau)
        start_idx = len(self.verts)
        rings = 5
        for r in range(rings + 1):
            rt = r / rings
            for s in range(segs):
                ang = (s / segs) * math.tau
                wave = 1.0 + 0.18 * math.sin(ang * lobes + ph) * rt + 0.09 * math.cos(ang * (lobes + 3) - ph) * rt
                x = math.cos(ang) * radius * rt * wave
                y = math.sin(ang) * radius * rt * wave
                z = height * math.cos(rt * math.pi * 0.5) * (0.82 + 0.18 * math.sin(ang * 3.0 + ph))
                pos = center + Vector((x, y, z))
                tip_t = max(0.0, min(1.0, pos.z / max(0.12, max_h)))
                self.verts.append(pos)
                self.uv1.append((0.5 + x / max(0.04, radius * 2.2), 0.5 + y / max(0.04, radius * 2.2)))
                self.uv2.append((uv2_x, tip_t))
        for r in range(rings):
            for s in range(segs):
                sn = (s + 1) % segs
                a = start_idx + r * segs + s
                b = start_idx + r * segs + sn
                c = start_idx + (r + 1) * segs + sn
                d = start_idx + (r + 1) * segs + s
                self.faces.append((a, b, c, d))

    def finish_and_export(self, out_path: Path):
        clear_scene()
        mesh = bpy.data.meshes.new(self.name)
        mesh.from_pydata(self.verts, [], self.faces)
        for p in mesh.polygons:
            p.use_smooth = True
        mesh.update()
        uv1 = mesh.uv_layers.new(name="UVMap")
        uv2 = mesh.uv_layers.new(name="GrowthUV")
        for poly in mesh.polygons:
            for li in poly.loop_indices:
                vid = mesh.loops[li].vertex_index
                uv1.data[li].uv = self.uv1[vid]
                uv2.data[li].uv = self.uv2[vid]
        obj = bpy.data.objects.new(self.name, mesh)
        bpy.context.collection.objects.link(obj)
        export_glb(obj, out_path)
        print(f"Exported {out_path.parent.name}/{out_path.name}: {len(self.verts)} verts, {len(self.faces)} faces")


# ----------------------------------------------------------------------
# Stratum 2: Understory
# ----------------------------------------------------------------------
def build_knuckle_cane_reed(stage: int):
    rng = random.Random(201 + stage)
    b = MeshBuilder(f"knuckle_cane_reed_s{stage}")
    culms = 3 if stage == 1 else 6
    max_h = 1.45
    for c in range(culms):
        ang = (c / culms) * math.tau + rng.uniform(-0.2, 0.2)
        off = Vector((math.cos(ang), math.sin(ang), 0.0)) * (0.04 + 0.05 * (c % 2))
        h = (0.85 if stage == 1 else 1.38) * rng.uniform(0.82, 1.05)
        lean = Vector((math.cos(ang), math.sin(ang), 0.0)) * rng.uniform(0.10, 0.22)
        pts, rads = [], []
        for i in range(11):
            t = i / 10.0
            p = off + lean * (t * t) + Vector((0, 0, h * t))
            pts.append(p)
            base_r = 0.017 * (1.0 - 0.88 * t)
            if i in (3, 6, 8):
                base_r *= 1.65  # integrated nodal swelling (no detached torus/spheres)
            rads.append(max(0.0015, base_r))
        b.add_tube(pts, rads, sides=8, uv2_x=1.0, max_h=max_h, collar_base=True, seed=c + 1)
        for idx in (3, 6, 8):
            kp = pts[idx]
            b_dir = Vector((math.cos(ang + idx * 1.1), math.sin(ang + idx * 1.1), 0.35)).normalized()
            b.add_textured_card(kp - b_dir * 0.01, b_dir, Vector((0, 0, 1)), 0.28 if stage == 1 else 0.42, 0.048, long_segs=7, across_segs=3, camber=0.08, droop=0.18, uv2_x=0.0, max_h=max_h)
        # Terminal leaf sheathing the tapered tip
        tip_dir = (pts[-1] - pts[-2] + Vector((math.cos(ang) * 0.2, math.sin(ang) * 0.2, 0.5))).normalized()
        b.add_textured_card(pts[-2], tip_dir, Vector((0, 0, 1)), 0.22, 0.032, long_segs=6, across_segs=2, camber=0.05, droop=0.10, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "knuckle_cane_reed" / f"stage{stage}.glb")


def build_soot_velvet_giant_forb(stage: int):
    rng = random.Random(202 + stage)
    b = MeshBuilder(f"soot_velvet_giant_forb_s{stage}")
    stems = 5 if stage == 1 else 10
    max_h = 1.35
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.08, 0.04, lobes=5, segs=14, seed=2, uv2_x=1.0, max_h=max_h)
    for i in range(stems):
        tier = i % 2
        ang = (i / stems) * math.tau + rng.uniform(-0.18, 0.18)
        h = (0.62 if stage == 1 else (1.18 if tier == 0 else 0.82)) * rng.uniform(0.85, 1.05)
        r_out = (0.24 if stage == 1 else 0.44) * (1.0 if tier == 0 else 0.72)
        p0 = Vector((0, 0, 0.01))
        p1 = Vector((math.cos(ang) * r_out * 0.45, math.sin(ang) * r_out * 0.45, h * 0.65))
        p2 = Vector((math.cos(ang) * r_out, math.sin(ang) * r_out, h - 0.012))
        b.add_tube([p0, p1, p2], [0.026, 0.018, 0.010], sides=7, uv2_x=1.0, max_h=max_h, collar_base=True, seed=i + 1)
        # Leaf attaches slightly ABOVE petiole tip so stem never pokes through top surface
        ldir = Vector((math.cos(ang), math.sin(ang), -0.25)).normalized()
        b.add_textured_card(p2 + Vector((0, 0, 0.008)), ldir, Vector((0, 0, 1)), 0.38 if stage == 1 else 0.62, 0.22 if stage == 1 else 0.34, long_segs=9, across_segs=5, camber=0.16, midrib_fold=0.14, droop=0.28, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "soot_velvet_giant_forb" / f"stage{stage}.glb")


def build_tallow_bell_stalk(stage: int):
    rng = random.Random(203 + stage)
    b = MeshBuilder(f"tallow_bell_stalk_s{stage}")
    count = 1 if stage == 1 else 3
    max_h = 1.15
    for i in range(count):
        off = Vector((0, 0, 0)) if i == 0 else Vector((math.cos(i * 2.2) * 0.16, math.sin(i * 2.2) * 0.16, 0))
        h = 0.62 if stage == 1 else (1.05 if i == 0 else 0.78)
        b.add_ruffled_cushion(off, 0.085, 0.065, lobes=6, segs=16, seed=i + 1, uv2_x=1.0, max_h=max_h)
        pts = [off + Vector((math.sin(t * 2.8) * 0.022, math.cos(t * 2.1) * 0.014, h * t)) for t in (0.0, 0.33, 0.68, 1.0)]
        b.add_tube(pts, [0.052, 0.038, 0.028, 0.018], sides=10, uv2_x=1.0, max_h=max_h, collar_base=True, seed=i + 5)
        cap_c = pts[-1]
        b.add_ruffled_cushion(cap_c - Vector((0, 0, 0.04)), 0.16 if stage == 1 else 0.23, 0.12, lobes=9, segs=22, seed=i + 7, uv2_x=0.0, max_h=max_h)
        for k in range(8):
            ka = (k / 8.0) * math.tau + rng.uniform(-0.1, 0.1)
            r = 0.12 if stage == 1 else 0.18
            rim = cap_c + Vector((math.cos(ka) * r, math.sin(ka) * r, -0.04))
            drop = rim + Vector((0, 0, -0.055))
            b.add_pedicel_organ(rim, drop, 0.012, 0.012, 0.024, pedicel_r=0.003, seed=k + 20, max_h=max_h)
    b.finish_and_export(OUT_DIR / "tallow_bell_stalk" / f"stage{stage}.glb")


def build_thigmotropic_resin_strangler(stage: int):
    rng = random.Random(204 + stage)
    b = MeshBuilder(f"thigmotropic_resin_strangler_s{stage}")
    max_h = 1.65
    coils = 1 if stage == 1 else 2
    for c in range(coils):
        pts, rads = [], []
        steps = 16 if stage == 1 else 26
        for s in range(steps):
            t = s / (steps - 1)
            ang = t * math.tau * 2.0 + c * math.pi + 0.25 * math.sin(t * 9.0)
            rad = 0.095 + 0.035 * math.sin(t * math.pi)
            pts.append(Vector((math.cos(ang) * rad, math.sin(ang) * rad, t * (0.90 if stage == 1 else 1.55))))
            # Fusiform resin-swollen nodes along smooth vine
            node_bulge = 1.35 if (s % 4 == 2) else 1.0
            rads.append(max(0.002, 0.018 * (1.0 - 0.78 * t) * node_bulge))
        b.add_tube(pts, rads, sides=7, uv2_x=1.0, max_h=max_h, collar_base=True, seed=c + 1)
        for i in range(3, steps - 2, 3):
            p = pts[i]
            ang = math.atan2(p.y, p.x) + rng.uniform(-0.4, 0.4)
            # Short petiole then leaf
            pet_end = p + Vector((math.cos(ang) * 0.04, math.sin(ang) * 0.04, 0.015))
            b.add_tube([p, pet_end], [0.005, 0.003], sides=5, uv2_x=1.0, max_h=max_h, collar_base=True)
            b.add_textured_card(pet_end, Vector((math.cos(ang), math.sin(ang), 0.15)), Vector((0, 0, 1)), 0.22, 0.085, long_segs=6, across_segs=3, camber=0.10, droop=0.16, uv2_x=0.0, max_h=max_h)
            if i % 6 == 3:
                b.add_pedicel_organ(p, p + Vector((math.cos(ang + 1.2) * 0.025, math.sin(ang + 1.2) * 0.025, -0.015)), 0.014, 0.014, 0.018, pedicel_r=0.003, seed=i, max_h=max_h)
    b.finish_and_export(OUT_DIR / "thigmotropic_resin_strangler" / f"stage{stage}.glb")


def build_bell_rung_cane_horsetail(stage: int):
    rng = random.Random(205 + stage)
    b = MeshBuilder(f"bell_rung_cane_horsetail_s{stage}")
    culms = 4 if stage == 1 else 8
    max_h = 1.25
    for c in range(culms):
        ang = (c / culms) * math.tau + rng.uniform(-0.15, 0.15)
        off = Vector((math.cos(ang) * 0.08, math.sin(ang) * 0.08, 0.0))
        h = (0.75 if stage == 1 else 1.18) * rng.uniform(0.84, 1.02)
        pts, rads = [], []
        for i in range(10):
            t = i / 9.0
            pts.append(off + Vector((math.cos(ang) * 0.06 * (t * t), math.sin(ang) * 0.06 * (t * t), h * t)))
            collar_mul = 1.55 if i in (3, 6, 8) else 1.0
            rads.append(max(0.0015, 0.015 * (1.0 - 0.88 * t) * collar_mul))
        b.add_tube(pts, rads, sides=7, uv2_x=1.0, max_h=max_h, collar_base=True, seed=c + 2)
        for idx in (3, 6, 8):
            np_pt = pts[idx]
            for k in range(5):
                ka = (k / 5.0) * math.tau + idx * 0.7
                d = Vector((math.cos(ka), math.sin(ka), 0.25)).normalized()
                b.add_textured_card(np_pt, d, Vector((0, 0, 1)), 0.16, 0.015, long_segs=5, across_segs=2, camber=0.04, droop=0.14, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "bell_rung_cane_horsetail" / f"stage{stage}.glb")


def build_sponge_gall_elderbrush(stage: int):
    rng = random.Random(206 + stage)
    b = MeshBuilder(f"sponge_gall_elderbrush_s{stage}")
    max_h = 1.35
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.12, 0.045, lobes=5, segs=14, seed=1, uv2_x=1.0, max_h=max_h)
    b.add_tube([Vector((0, 0, 0.01)), Vector((0.01, -0.01, 0.14)), Vector((0, 0, 0.28 if stage == 1 else 0.44))], [0.060 if stage == 2 else 0.036, 0.044, 0.032], sides=8, uv2_x=1.0, max_h=max_h, collar_base=True, seed=2)
    branches = 5 if stage == 1 else 8
    for i in range(branches):
        ang = (i / branches) * math.tau + rng.uniform(-0.2, 0.2)
        p0 = Vector((0, 0, 0.22 if stage == 1 else 0.38))
        p1 = p0 + Vector((math.cos(ang) * 0.16, math.sin(ang) * 0.16, 0.18))
        p2 = p1 + Vector((math.cos(ang + 0.18) * 0.20, math.sin(ang + 0.18) * 0.20, 0.20 if stage == 1 else 0.34))
        p3 = p2 + Vector((math.cos(ang - 0.12) * 0.18, math.sin(ang - 0.12) * 0.18, 0.14 if stage == 1 else 0.26))
        b.add_tube([p0, p1, p2, p3], [0.028, 0.020, 0.012, 0.004], sides=7, uv2_x=1.0, max_h=max_h, collar_base=True, seed=i + 10)
        b.add_pedicel_organ(p2, p2 + Vector((math.cos(ang + 0.4) * 0.03, math.sin(ang + 0.4) * 0.03, 0.02)), 0.048, 0.042, 0.046, pedicel_r=0.006, seed=i + 11, max_h=max_h)
        for sub in (-1, 1):
            sa = ang + sub * 0.55
            sp_end = p2 + Vector((math.cos(sa) * 0.22, math.sin(sa) * 0.22, 0.14))
            b.add_tube([p2, sp_end], [0.012, 0.003], sides=5, uv2_x=1.0, max_h=max_h, collar_base=True)
            for k in range(4):
                ka = sa + (k - 1.5) * 0.55
                lpos = p2.lerp(sp_end, 0.35 + 0.65 * (k / 3.0))
                b.add_textured_card(lpos, Vector((math.cos(ka), math.sin(ka), 0.14)), Vector((0, 0, 1)), 0.26, 0.11, long_segs=6, across_segs=3, camber=0.08, droop=0.14, uv2_x=0.0, max_h=max_h)
        for k in range(3):
            ka = ang + (k - 1) * 0.70
            b.add_textured_card(p3, Vector((math.cos(ka), math.sin(ka), 0.12)), Vector((0, 0, 1)), 0.28, 0.12, long_segs=6, across_segs=3, camber=0.08, droop=0.14, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "sponge_gall_elderbrush" / f"stage{stage}.glb")


def build_lattice_veil_stinkhorn(stage: int):
    b = MeshBuilder(f"lattice_veil_stinkhorn_s{stage}")
    max_h = 1.15
    h = 0.56 if stage == 1 else 1.02
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.085, 0.065, lobes=5, segs=14, seed=5, uv2_x=1.0, max_h=max_h)
    pts = [Vector((0.015 * math.sin(t * 3.0), 0.0, h * t)) for t in (0.0, 0.35, 0.7, 1.0)]
    b.add_tube(pts, [0.044, 0.036, 0.028, 0.018], sides=9, uv2_x=1.0, max_h=max_h, collar_base=True, seed=9)
    cap_c = pts[-1]
    b.add_sculpted_organ(cap_c + Vector((0, 0, 0.04)), 0.086, 0.086, 0.105, flute_freq=8, flute_amp=0.18, taper_top=0.45, seed=9, uv2_x=0.0, max_h=max_h)
    # Continuous undulating reticulated veil skirt attached cleanly under cap rim
    veil_rings = 7
    veil_segs = 18
    start_idx = len(b.verts)
    for r in range(veil_rings + 1):
        rt = r / veil_rings
        rad = 0.045 + (0.18 if stage == 1 else 0.28) * (rt ** 0.8)
        z = cap_c.z - rt * h * 0.52
        for s in range(veil_segs):
            ang = (s / veil_segs) * math.tau
            wave = 1.0 + 0.12 * math.sin(ang * 9.0 + rt * 6.0)
            pos = Vector((cap_c.x + math.cos(ang) * rad * wave, cap_c.y + math.sin(ang) * rad * wave, z))
            b.verts.append(pos)
            b.uv1.append((s / veil_segs, rt))
            b.uv2.append((2.0, max(0.0, min(1.0, z / max_h))))
    for r in range(veil_rings):
        for s in range(veil_segs):
            if (r + s) % 2 == 1 and r > 0 and r < veil_rings - 1:
                continue  # reticulated lace perforations
            sn = (s + 1) % veil_segs
            a = start_idx + r * veil_segs + s
            b_idx = start_idx + r * veil_segs + sn
            c = start_idx + (r + 1) * veil_segs + sn
            d = start_idx + (r + 1) * veil_segs + s
            b.faces.append((a, b_idx, c, d))
    b.finish_and_export(OUT_DIR / "lattice_veil_stinkhorn" / f"stage{stage}.glb")


# ----------------------------------------------------------------------
# Stratum 3: Microcanopy
# ----------------------------------------------------------------------
def build_hump_leaf_bramble(stage: int):
    rng = random.Random(301 + stage)
    b = MeshBuilder(f"hump_leaf_bramble_s{stage}")
    canes = 5 if stage == 1 else 9
    max_h = 0.68
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.08, 0.04, lobes=5, segs=12, seed=1, uv2_x=1.0, max_h=max_h)
    for c in range(canes):
        ang = (c / canes) * math.tau + rng.uniform(-0.2, 0.2)
        reach = (0.32 if stage == 1 else 0.50) * rng.uniform(0.85, 1.15)
        peak = (0.34 if stage == 1 else 0.54) * rng.uniform(0.85, 1.15)
        pts = [Vector((math.cos(ang) * reach * t, math.sin(ang) * reach * t, 0.02 + peak * math.sin(t * math.pi * 0.78))) for t in (0.0, 0.25, 0.5, 0.75, 1.0)]
        b.add_tube(pts, [0.020, 0.016, 0.012, 0.008, 0.003], sides=7, uv2_x=1.0, max_h=max_h, collar_base=True, seed=c + 1)
        for idx in (1, 2, 3):
            la = ang + (0.65 if idx % 2 == 0 else -0.65)
            pet = pts[idx] + Vector((math.cos(la) * 0.035, math.sin(la) * 0.035, 0.015))
            b.add_tube([pts[idx], pet], [0.005, 0.003], sides=5, uv2_x=1.0, max_h=max_h, collar_base=True)
            b.add_textured_card(pet, Vector((math.cos(la), math.sin(la), 0.05)), Vector((0, 0, 1)), 0.22, 0.11, camber=0.22, droop=0.18, uv2_x=0.0, max_h=max_h)
        # Terminal leaf so bare stick never stabs ground
        b.add_textured_card(pts[-1], Vector((math.cos(ang), math.sin(ang), 0.15)).normalized(), Vector((0, 0, 1)), 0.16, 0.075, camber=0.18, droop=0.12, uv2_x=0.0, max_h=max_h)
        for d in range(3):
            da = ang + d * 2.1
            b.add_pedicel_organ(pts[2], pts[2] + Vector((math.cos(da) * 0.022, math.sin(da) * 0.022, 0.030)), 0.014, 0.014, 0.016, pedicel_r=0.003, seed=c * 5 + d, max_h=max_h)
    b.finish_and_export(OUT_DIR / "hump_leaf_bramble" / f"stage{stage}.glb")


def build_pitcher_cowl_fungus(stage: int):
    rng = random.Random(302 + stage)
    b = MeshBuilder(f"pitcher_cowl_fungus_s{stage}")
    cnt = 3 if stage == 1 else 7
    max_h = 0.55
    for i in range(cnt):
        ang = (i / cnt) * math.tau + rng.uniform(-0.2, 0.2)
        rad = 0.05 + 0.08 * (i / max(1, cnt))
        h = (0.24 if stage == 1 else 0.42) * rng.uniform(0.75, 1.15)
        base = Vector((math.cos(ang) * rad, math.sin(ang) * rad, 0.0))
        mid = base + Vector((math.cos(ang) * 0.025, math.sin(ang) * 0.025, h * 0.55))
        top = base + Vector((math.cos(ang) * 0.04, math.sin(ang) * 0.04, h))
        b.add_tube([base, mid, top], [0.016, 0.018, 0.026], sides=8, uv2_x=1.0, max_h=max_h, collar_base=True, seed=i + 1)
        b.add_ruffled_cushion(top - Vector((0, 0, 0.02)), 0.09 if stage == 1 else 0.13, -0.05, lobes=7, segs=20, seed=i + 3, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "pitcher_cowl_fungus" / f"stage{stage}.glb")


def build_pelt_shield_forb(stage: int):
    rng = random.Random(303 + stage)
    b = MeshBuilder(f"pelt_shield_forb_s{stage}")
    cnt = 3 if stage == 1 else 6
    max_h = 0.65
    for i in range(cnt):
        ang = (i / cnt) * math.tau + rng.uniform(-0.15, 0.15)
        h = (0.32 if stage == 1 else 0.52) * rng.uniform(0.82, 1.08)
        p0 = Vector((0, 0, 0))
        p1 = Vector((math.cos(ang) * 0.08, math.sin(ang) * 0.08, h * 0.55))
        top = Vector((math.cos(ang) * 0.15, math.sin(ang) * 0.15, h - 0.012))
        b.add_tube([p0, p1, top], [0.014, 0.010, 0.006], sides=6, uv2_x=1.0, max_h=max_h, collar_base=True, seed=i + 1)
        # Peltate umbrella sits cleanly ABOVE petiole tip (no pole-through-leaf!)
        b.add_ruffled_cushion(top + Vector((0, 0, 0.010)), 0.14 if stage == 1 else 0.21, -0.022, lobes=8, segs=20, seed=i + 9, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "pelt_shield_forb" / f"stage{stage}.glb")


def build_rattle_sedge_tussock(stage: int):
    rng = random.Random(304 + stage)
    b = MeshBuilder(f"rattle_sedge_tussock_s{stage}")
    blades = 12 if stage == 1 else 24
    max_h = 0.68
    for i in range(blades):
        ang = (i / blades) * math.tau + rng.uniform(-0.12, 0.12)
        elev = rng.uniform(0.35, 1.05)
        d = Vector((math.cos(ang), math.sin(ang), elev)).normalized()
        b.add_textured_card(Vector((0, 0, 0.02)), d, Vector((0, 0, 1)), 0.34 if stage == 1 else 0.54, 0.032, long_segs=7, across_segs=3, camber=0.14, midrib_fold=0.22, droop=0.30, uv2_x=0.0, max_h=max_h)
    spikes = 2 if stage == 1 else 5
    for s in range(spikes):
        ang = (s / spikes) * math.tau + 0.4
        p1 = Vector((math.cos(ang) * 0.07, math.sin(ang) * 0.07, 0.28 if stage == 1 else 0.42))
        top = Vector((math.cos(ang) * 0.13, math.sin(ang) * 0.13, 0.42 if stage == 1 else 0.62))
        b.add_tube([Vector((0, 0, 0)), p1], [0.009, 0.006], sides=5, uv2_x=1.0, max_h=max_h, collar_base=True, seed=s + 1)
        b.add_pedicel_organ(p1, top, 0.018, 0.018, 0.044, pedicel_r=0.004, seed=s + 1, max_h=max_h)
    b.finish_and_export(OUT_DIR / "rattle_sedge_tussock" / f"stage{stage}.glb")


def build_bellows_frond_cycad(stage: int):
    b = MeshBuilder(f"bellows_frond_cycad_s{stage}")
    max_h = 0.72
    trunk_h = 0.14 if stage == 1 else 0.26
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.10, 0.04, lobes=5, segs=12, seed=1, uv2_x=1.0, max_h=max_h)
    b.add_tube([Vector((0, 0, 0)), Vector((0, 0, trunk_h * 0.5)), Vector((0, 0, trunk_h))], [0.085, 0.078, 0.064], sides=10, uv2_x=1.0, max_h=max_h, collar_base=True, seed=2)
    b.add_sculpted_organ(Vector((0, 0, trunk_h + 0.04)), 0.036, 0.036, 0.072, flute_freq=8, flute_amp=0.22, taper_top=0.45, seed=2, uv2_x=2.0, max_h=max_h)
    fronds = 6 if stage == 1 else 11
    for i in range(fronds):
        ang = (i / fronds) * math.tau
        d = Vector((math.cos(ang), math.sin(ang), 0.55 if i % 2 == 0 else 0.25)).normalized()
        b.add_textured_card(Vector((0, 0, trunk_h - 0.01)), d, Vector((0, 0, 1)), 0.34 if stage == 1 else 0.56, 0.11, long_segs=8, across_segs=4, camber=0.12, midrib_fold=0.25, droop=0.18, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "bellows_frond_cycad" / f"stage{stage}.glb")


def build_wax_bead_umbrella_sedge(stage: int):
    b = MeshBuilder(f"wax_bead_umbrella_sedge_s{stage}")
    culms = 3 if stage == 1 else 6
    max_h = 0.72
    for c in range(culms):
        ang = (c / culms) * math.tau
        h = (0.40 if stage == 1 else 0.62) * (1.0 - 0.1 * (c % 2))
        mid = Vector((math.cos(ang) * 0.03, math.sin(ang) * 0.03, h * 0.55))
        top = Vector((math.cos(ang) * 0.07, math.sin(ang) * 0.07, h))
        b.add_tube([Vector((0, 0, 0)), mid, top], [0.012, 0.009, 0.005], sides=6, uv2_x=1.0, max_h=max_h, collar_base=True, seed=c + 1)
        for k in range(7):
            ka = (k / 7.0) * math.tau + c * 0.4
            d = Vector((math.cos(ka), math.sin(ka), -0.18)).normalized()
            b.add_textured_card(top, d, Vector((0, 0, 1)), 0.18, 0.025, long_segs=5, across_segs=2, camber=0.06, droop=0.22, uv2_x=0.0, max_h=max_h)
            b.add_pedicel_organ(top, top + d * 0.09, 0.010, 0.010, 0.014, pedicel_r=0.0025, seed=c * 7 + k, max_h=max_h)
    b.finish_and_export(OUT_DIR / "wax_bead_umbrella_sedge" / f"stage{stage}.glb")


def build_chalk_plate_shelf_cluster(stage: int):
    rng = random.Random(307 + stage)
    b = MeshBuilder(f"chalk_plate_shelf_cluster_s{stage}")
    shelves = 5 if stage == 1 else 11
    max_h = 0.45
    h_top = 0.24 if stage == 1 else 0.38
    # Shared vertical woody attachment seam uniting all shelves
    b.add_tube([Vector((0, 0, 0)), Vector((0.01, 0.0, h_top * 0.5)), Vector((0, 0, h_top))], [0.038, 0.030, 0.022], sides=8, uv2_x=1.0, max_h=max_h, collar_base=True, seed=4)
    for i in range(shelves):
        t = i / max(1, shelves - 1)
        ang = rng.uniform(-1.1, 1.1)
        z = 0.04 + t * (h_top - 0.04)
        rad = (0.08 if stage == 1 else 0.13) * rng.uniform(0.7, 1.15)
        c = Vector((math.cos(ang) * (rad * 0.55), math.sin(ang) * (rad * 0.55), z))
        b.add_ruffled_cushion(c, rad, 0.016, lobes=6, segs=18, seed=i + 3, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "chalk_plate_shelf_cluster" / f"stage{stage}.glb")


# ----------------------------------------------------------------------
# Stratum 4: Groundcover
# ----------------------------------------------------------------------
def build_bristle_mat_turf(stage: int):
    rng = random.Random(401 + stage)
    b = MeshBuilder(f"bristle_mat_turf_s{stage}")
    tufts = 14 if stage == 1 else 28
    max_h = 0.20
    for i in range(tufts):
        ang = rng.uniform(0, math.tau)
        r = rng.uniform(0.01, 0.12 if stage == 1 else 0.22)
        base = Vector((math.cos(ang) * r, math.sin(ang) * r, 0.0))
        d = Vector((math.cos(ang) * 0.4, math.sin(ang) * 0.4, 1.0)).normalized()
        L = 0.10 if stage == 1 else 0.16
        b.add_textured_card(base, d, Vector((0, 0, 1)), L, 0.018, long_segs=4, across_segs=2, camber=0.04, droop=0.10, uv2_x=0.0, max_h=max_h)
        if i % 4 == 0:
            tip = base + d * L
            b.add_pedicel_organ(base + d * (L * 0.7), tip + Vector((0, 0, 0.015)), 0.006, 0.006, 0.014, pedicel_r=0.002, seed=i, max_h=max_h)
    b.finish_and_export(OUT_DIR / "bristle_mat_turf" / f"stage{stage}.glb")


def build_litter_tongue_sedge(stage: int):
    rng = random.Random(402 + stage)
    b = MeshBuilder(f"litter_tongue_sedge_s{stage}")
    blades = 7 if stage == 1 else 14
    max_h = 0.28
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.042, 0.025, lobes=5, segs=12, seed=1, uv2_x=1.0, max_h=max_h)
    for i in range(blades):
        ang = (i / blades) * math.tau + rng.uniform(-0.2, 0.2)
        d = Vector((math.cos(ang), math.sin(ang), 0.55)).normalized()
        b.add_textured_card(Vector((0, 0, 0.01)), d, Vector((0, 0, 1)), 0.18 if stage == 1 else 0.30, 0.042, long_segs=7, across_segs=3, camber=0.18, droop=0.38, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "litter_tongue_sedge" / f"stage{stage}.glb")


def build_silt_cress_creeper(stage: int):
    rng = random.Random(403 + stage)
    b = MeshBuilder(f"silt_cress_creeper_s{stage}")
    runners = 4 if stage == 1 else 7
    max_h = 0.18
    for r in range(runners):
        ang = (r / runners) * math.tau + rng.uniform(-0.2, 0.2)
        L = 0.18 if stage == 1 else 0.34
        pts = [Vector((math.cos(ang + 0.22 * math.sin(t * 4.0)) * L * t, math.sin(ang + 0.22 * math.sin(t * 4.0)) * L * t, 0.012 + 0.010 * math.sin(t * math.pi))) for t in (0.0, 0.33, 0.66, 1.0)]
        b.add_tube(pts, [0.006, 0.005, 0.0035, 0.0015], sides=5, uv2_x=1.0, max_h=max_h, collar_base=True, seed=r + 1)
        for idx in (1, 2):
            pos = pts[idx]
            la = ang + (0.8 if idx == 1 else -0.8)
            pet = pos + Vector((math.cos(la) * 0.02, math.sin(la) * 0.02, 0.015))
            b.add_tube([pos, pet], [0.003, 0.002], sides=4, uv2_x=1.0, max_h=max_h)
            b.add_textured_card(pet, Vector((math.cos(la), math.sin(la), 0.35)).normalized(), Vector((0, 0, 1)), 0.08, 0.045, long_segs=4, across_segs=3, camber=0.06, droop=0.10, uv2_x=0.0, max_h=max_h)
        b.add_textured_card(pts[-1], Vector((math.cos(ang), math.sin(ang), 0.25)).normalized(), Vector((0, 0, 1)), 0.06, 0.032, long_segs=4, across_segs=2, camber=0.05, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "silt_cress_creeper" / f"stage{stage}.glb")


def build_dew_lens_puddle_violet(stage: int):
    b = MeshBuilder(f"dew_lens_puddle_violet_s{stage}")
    leaves = 5 if stage == 1 else 9
    max_h = 0.22
    for i in range(leaves):
        ang = (i / leaves) * math.tau
        d = Vector((math.cos(ang), math.sin(ang), 0.45)).normalized()
        len_l = 0.11 if stage == 1 else 0.17
        b.add_textured_card(Vector((0, 0, 0.01)), d, Vector((0, 0, 1)), len_l, 0.055, long_segs=5, across_segs=4, camber=-0.08, midrib_fold=-0.16, droop=0.05, uv2_x=0.0, max_h=max_h)
        # Cupped basal dew-lens borne on short axil pedicel (not perched on leaf tip)
        axil = Vector((math.cos(ang) * 0.025, math.sin(ang) * 0.025, 0.015))
        b.add_pedicel_organ(axil, axil + Vector((math.cos(ang) * 0.025, math.sin(ang) * 0.025, 0.032)), 0.013, 0.013, 0.011, pedicel_r=0.0025, seed=i, max_h=max_h)
    b.finish_and_export(OUT_DIR / "dew_lens_puddle_violet" / f"stage{stage}.glb")


def build_pebble_toe_succulent(stage: int):
    rng = random.Random(405 + stage)
    b = MeshBuilder(f"pebble_toe_succulent_s{stage}")
    toes = 6 if stage == 1 else 14
    max_h = 0.18
    for i in range(toes):
        ang = (i / toes) * math.tau + rng.uniform(-0.2, 0.2)
        rad = 0.02 + 0.025 * (i // 5)
        c = Vector((math.cos(ang) * rad, math.sin(ang) * rad, 0.022))
        b.add_sculpted_organ(c, 0.022, 0.018, 0.030 * rng.uniform(0.8, 1.2), flute_freq=2, flute_amp=0.22, taper_top=-0.1, seed=i + 4, uv2_x=0.0, max_h=max_h)
        if i % 3 == 0:
            b.add_pedicel_organ(c + Vector((0, 0, 0.022)), c + Vector((0, 0, 0.042)), 0.008, 0.008, 0.010, pedicel_r=0.0025, seed=i + 9, max_h=max_h)
    b.finish_and_export(OUT_DIR / "pebble_toe_succulent" / f"stage{stage}.glb")


def build_spore_quill_lawn_rush(stage: int):
    rng = random.Random(406 + stage)
    b = MeshBuilder(f"spore_quill_lawn_rush_s{stage}")
    quills = 16 if stage == 1 else 32
    max_h = 0.25
    for i in range(quills):
        ang = (i / quills) * math.tau + rng.uniform(-0.1, 0.1)
        tilt = rng.uniform(0.18, 0.55)
        d = Vector((math.cos(ang) * tilt, math.sin(ang) * tilt, 1.0)).normalized()
        L = 0.14 if stage == 1 else 0.22
        b.add_textured_card(Vector((0, 0, 0.01)), d, Vector((0, 0, 1)), L, 0.014, long_segs=5, across_segs=2, camber=0.05, droop=0.06, uv2_x=0.0, max_h=max_h)
        if i % 2 == 0:
            b.add_pedicel_organ(Vector((0, 0, 0.01)) + d * (L * 0.72), Vector((0, 0, 0.01)) + d * L, 0.007, 0.007, 0.015, pedicel_r=0.002, seed=i, max_h=max_h)
    b.finish_and_export(OUT_DIR / "spore_quill_lawn_rush" / f"stage{stage}.glb")


# ----------------------------------------------------------------------
# Stratum 5: Mosses, Lichens & Epiphytes
# ----------------------------------------------------------------------
def build_turgor_bladder_lichen(stage: int):
    rng = random.Random(501 + stage)
    b = MeshBuilder(f"turgor_bladder_lichen_s{stage}")
    lobes = 6 if stage == 1 else 12
    max_h = 0.14
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.10 if stage == 1 else 0.16, 0.018, lobes=7, segs=20, seed=1, uv2_x=0.0, max_h=max_h)
    for i in range(lobes):
        ang = (i / lobes) * math.tau + rng.uniform(-0.2, 0.2)
        base = Vector((math.cos(ang) * 0.05, math.sin(ang) * 0.05, 0.010))
        b.add_pedicel_organ(base, base + Vector((math.cos(ang) * 0.018, math.sin(ang) * 0.018, 0.022)), 0.018, 0.018, 0.016, pedicel_r=0.004, seed=i, max_h=max_h)
    b.finish_and_export(OUT_DIR / "turgor_bladder_lichen" / f"stage{stage}.glb")


def build_beard_skein_epiphyte(stage: int):
    rng = random.Random(502 + stage)
    b = MeshBuilder(f"beard_skein_epiphyte_s{stage}")
    strands = 6 if stage == 1 else 12
    max_h = 0.45
    top_z = 0.24 if stage == 1 else 0.40
    b.add_ruffled_cushion(Vector((0, 0, top_z)), 0.055, 0.028, lobes=5, segs=14, seed=3, uv2_x=1.0, max_h=max_h)
    for i in range(strands):
        ang = (i / strands) * math.tau + rng.uniform(-0.2, 0.2)
        r = 0.018 + 0.015 * (i % 2)  # anchored inside holdfast cushion!
        top = Vector((math.cos(ang) * r, math.sin(ang) * r, top_z))
        d = Vector((math.cos(ang) * 0.15, math.sin(ang) * 0.15, -1.0)).normalized()
        b.add_textured_card(top, d, Vector((1, 0, 0)), 0.22 if stage == 1 else 0.38, 0.032, long_segs=6, across_segs=2, camber=0.08, droop=0.05, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "beard_skein_epiphyte" / f"stage{stage}.glb")


def build_tank_cradle_rosette(stage: int):
    b = MeshBuilder(f"tank_cradle_rosette_s{stage}")
    leaves = 8 if stage == 1 else 16
    max_h = 0.35
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.055, 0.030, lobes=6, segs=14, seed=4, uv2_x=1.0, max_h=max_h)
    b.add_sculpted_organ(Vector((0, 0, 0.07)), 0.024, 0.024, 0.052, flute_freq=7, flute_amp=0.22, taper_top=0.45, seed=4, uv2_x=2.0, max_h=max_h)
    for i in range(leaves):
        ang = (i / leaves) * math.tau + (i % 2) * 0.25
        elev = 1.25 if i % 2 == 0 else 0.65  # steep cupped tank funnel
        d = Vector((math.cos(ang), math.sin(ang), elev)).normalized()
        b.add_textured_card(Vector((0, 0, 0.02)), d, Vector((0, 0, 1)), 0.18 if stage == 1 else 0.29, 0.048, long_segs=6, across_segs=3, camber=-0.08, midrib_fold=-0.18, droop=0.20, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "tank_cradle_rosette" / f"stage{stage}.glb")


def build_glass_bead_mist_lichen(stage: int):
    rng = random.Random(504 + stage)
    b = MeshBuilder(f"glass_bead_mist_lichen_s{stage}")
    stems = 8 if stage == 1 else 16
    max_h = 0.20
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.075, 0.018, lobes=6, segs=16, seed=2, uv2_x=1.0, max_h=max_h)
    for i in range(stems):
        ang = (i / stems) * math.tau + rng.uniform(-0.2, 0.2)
        h = (0.09 if stage == 1 else 0.16) * rng.uniform(0.7, 1.2)
        p0 = Vector((math.cos(ang) * 0.018, math.sin(ang) * 0.018, 0.01))
        p1 = Vector((math.cos(ang) * 0.042, math.sin(ang) * 0.042, h * 0.55))
        p2 = Vector((math.cos(ang) * 0.058, math.sin(ang) * 0.058, h))
        b.add_tube([p0, p1], [0.008, 0.005], sides=6, uv2_x=1.0, max_h=max_h, collar_base=True, seed=i)
        b.add_pedicel_organ(p1, p2, 0.013, 0.013, 0.015, pedicel_r=0.004, seed=i, max_h=max_h)
    b.finish_and_export(OUT_DIR / "glass_bead_mist_lichen" / f"stage{stage}.glb")


def build_rust_comb_bark_moss(stage: int):
    rng = random.Random(505 + stage)
    b = MeshBuilder(f"rust_comb_bark_moss_s{stage}")
    fronds = 8 if stage == 1 else 16
    max_h = 0.16
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.09, 0.018, lobes=7, segs=18, seed=7, uv2_x=0.0, max_h=max_h)
    for i in range(fronds):
        ang = (i / fronds) * math.tau + rng.uniform(-0.2, 0.2)
        d = Vector((math.cos(ang), math.sin(ang), 0.35)).normalized()
        b.add_textured_card(Vector((0, 0, 0.01)), d, Vector((0, 0, 1)), 0.09 if stage == 1 else 0.15, 0.028, long_segs=5, across_segs=2, camber=0.10, droop=0.14, uv2_x=0.0, max_h=max_h)
        if i % 2 == 0:
            base = Vector((math.cos(ang) * 0.025, math.sin(ang) * 0.025, 0.015))
            b.add_pedicel_organ(base, base + Vector((math.cos(ang) * 0.02, math.sin(ang) * 0.02, 0.055)), 0.006, 0.006, 0.012, pedicel_r=0.0018, seed=i, max_h=max_h)
    b.finish_and_export(OUT_DIR / "rust_comb_bark_moss" / f"stage{stage}.glb")


def build_siphon_bulb_air_vine(stage: int):
    rng = random.Random(506 + stage)
    b = MeshBuilder(f"siphon_bulb_air_vine_s{stage}")
    loops = 3 if stage == 1 else 5
    max_h = 0.35
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.055, 0.025, lobes=5, segs=12, seed=1, uv2_x=1.0, max_h=max_h)
    for l in range(loops):
        ang = (l / loops) * math.tau + rng.uniform(-0.2, 0.2)
        pts, rads = [], []
        for s in range(9):
            t = s / 8.0
            pts.append(Vector((math.cos(ang) * 0.24 * t, math.sin(ang) * 0.24 * t, 0.02 + 0.12 * math.sin(t * math.pi))))
            rads.append(max(0.002, 0.007 * (1.0 - 0.65 * t)))
        b.add_tube(pts, rads, sides=6, uv2_x=1.0, max_h=max_h, collar_base=True, seed=l + 1)
        b.add_pedicel_organ(pts[3], pts[3] + Vector((0, 0, -0.025)), 0.018, 0.018, 0.032, pedicel_r=0.004, seed=l + 2, max_h=max_h)
        pet = pts[5] + Vector((math.cos(ang + 0.7) * 0.025, math.sin(ang + 0.7) * 0.025, 0.01))
        b.add_tube([pts[5], pet], [0.004, 0.002], sides=4, uv2_x=1.0, max_h=max_h)
        b.add_textured_card(pet, Vector((math.cos(ang + 0.7), math.sin(ang + 0.7), 0.2)), Vector((0, 0, 1)), 0.11, 0.045, long_segs=5, across_segs=2, camber=0.08, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "siphon_bulb_air_vine" / f"stage{stage}.glb")


# ----------------------------------------------------------------------
# Stratum 6: Aquatic Flora
# ----------------------------------------------------------------------
def build_pebble_clasp_river_pod(stage: int):
    b = MeshBuilder(f"pebble_clasp_river_pod_s{stage}")
    max_h = 0.22
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.065, 0.026, lobes=6, segs=14, seed=1, uv2_x=1.0, max_h=max_h)
    for r in range(5):
        ra = (r / 5.0) * math.tau
        b.add_tube([Vector((0, 0, 0.015)), Vector((math.cos(ra) * 0.06, math.sin(ra) * 0.06, 0.002))], [0.008, 0.002], sides=5, uv2_x=1.0, max_h=max_h)
    fronds = 5 if stage == 1 else 10
    for i in range(fronds):
        ang = (i / fronds) * math.tau * 0.4 - 0.6
        d = Vector((math.cos(ang), math.sin(ang), 0.25)).normalized()
        b.add_textured_card(Vector((0, 0, 0.02)), d, Vector((0, 0, 1)), 0.16 if stage == 1 else 0.26, 0.042, long_segs=6, across_segs=3, camber=0.08, droop=0.05, uv2_x=0.0, max_h=max_h)
    b.add_pedicel_organ(Vector((0, 0, 0.02)), Vector((0.02, 0.0, 0.065)), 0.018, 0.014, 0.026, pedicel_r=0.004, seed=2, max_h=max_h)
    b.finish_and_export(OUT_DIR / "pebble_clasp_river_pod" / f"stage{stage}.glb")


def build_bubble_comb_creek_moss(stage: int):
    rng = random.Random(602 + stage)
    b = MeshBuilder(f"bubble_comb_creek_moss_s{stage}")
    plumes = 6 if stage == 1 else 12
    max_h = 0.24
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.045, 0.02, lobes=5, segs=12, seed=1, uv2_x=1.0, max_h=max_h)
    for i in range(plumes):
        ang = (i / plumes) * math.tau + rng.uniform(-0.2, 0.2)
        d = Vector((math.cos(ang), math.sin(ang), 0.55)).normalized()
        L = 0.14 if stage == 1 else 0.22
        b.add_textured_card(Vector((0, 0, 0.01)), d, Vector((0, 0, 1)), L, 0.036, long_segs=6, across_segs=2, camber=0.10, uv2_x=0.0, max_h=max_h)
        anchor = d * (L * 0.65) + Vector((0, 0, 0.01))
        b.add_pedicel_organ(anchor, anchor + Vector((math.cos(ang + 1.0) * 0.014, math.sin(ang + 1.0) * 0.014, 0.018)), 0.009, 0.009, 0.011, pedicel_r=0.002, seed=i, max_h=max_h)
    b.finish_and_export(OUT_DIR / "bubble_comb_creek_moss" / f"stage{stage}.glb")


def build_lantern_bladder_wort(stage: int):
    rng = random.Random(603 + stage)
    b = MeshBuilder(f"lantern_bladder_wort_s{stage}")
    stems = 4 if stage == 1 else 8
    max_h = 0.28
    for i in range(stems):
        ang = (i / stems) * math.tau + rng.uniform(-0.2, 0.2)
        d = Vector((math.cos(ang) * 0.55, math.sin(ang) * 0.55, 1.0)).normalized()
        L = 0.16 if stage == 1 else 0.26
        pts = [Vector((0, 0, 0)), d * (L * 0.5) + Vector((0.01 * math.sin(i), 0, 0)), d * L]
        b.add_tube(pts, [0.006, 0.004, 0.0015], sides=5, uv2_x=1.0, max_h=max_h, collar_base=True, seed=i + 1)
        b.add_textured_card(pts[1] * 0.7, d, Vector((0, 0, 1)), L * 0.65, 0.042, long_segs=6, across_segs=2, camber=0.06, uv2_x=0.0, max_h=max_h)
        b.add_pedicel_organ(pts[1], pts[1] + Vector((math.cos(ang + 1.2) * 0.022, math.sin(ang + 1.2) * 0.022, 0.015)), 0.014, 0.014, 0.022, pedicel_r=0.0025, seed=i, max_h=max_h)
    b.finish_and_export(OUT_DIR / "lantern_bladder_wort" / f"stage{stage}.glb")


def build_chimney_spore_bog_lotus(stage: int):
    b = MeshBuilder(f"chimney_spore_bog_lotus_s{stage}")
    pads = 4 if stage == 1 else 8
    max_h = 0.42
    for i in range(pads):
        ang = (i / pads) * math.tau
        rad = 0.09 if stage == 1 else 0.16
        mid = Vector((math.cos(ang) * rad * 0.45, math.sin(ang) * rad * 0.45, 0.08))
        c = Vector((math.cos(ang) * rad, math.sin(ang) * rad, 0.132))
        b.add_tube([Vector((0, 0, 0)), mid, c], [0.008, 0.006, 0.004], sides=5, uv2_x=1.0, max_h=max_h, collar_base=True, seed=i)
        b.add_ruffled_cushion(c + Vector((0, 0, 0.008)), 0.075 if stage == 1 else 0.11, -0.012, lobes=7, segs=16, seed=i, uv2_x=0.0, max_h=max_h)
    ch = 0.24 if stage == 1 else 0.36
    b.add_tube([Vector((0, 0, 0)), Vector((0.012, 0, ch * 0.5)), Vector((0, 0, ch))], [0.018, 0.014, 0.008], sides=8, uv2_x=1.0, max_h=max_h, collar_base=True, seed=7)
    b.add_pedicel_organ(Vector((0, 0, ch)), Vector((0, 0, ch + 0.04)), 0.028, 0.028, 0.044, pedicel_r=0.006, seed=7, max_h=max_h)
    b.finish_and_export(OUT_DIR / "chimney_spore_bog_lotus" / f"stage{stage}.glb")


def build_silt_curtain_horn_alga(stage: int):
    rng = random.Random(605 + stage)
    b = MeshBuilder(f"silt_curtain_horn_alga_s{stage}")
    fronds = 7 if stage == 1 else 15
    max_h = 0.34
    b.add_ruffled_cushion(Vector((0, 0, 0)), 0.05, 0.022, lobes=5, segs=12, seed=1, uv2_x=1.0, max_h=max_h)
    for i in range(fronds):
        ang = (i / fronds) * math.tau + rng.uniform(-0.2, 0.2)
        d = Vector((math.cos(ang) * 0.45, math.sin(ang) * 0.45, 1.0)).normalized()
        b.add_textured_card(Vector((0, 0, 0.01)), d, Vector((0, 0, 1)), 0.18 if stage == 1 else 0.30, 0.035, long_segs=7, across_segs=3, camber=0.10, droop=0.05, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "silt_curtain_horn_alga" / f"stage{stage}.glb")


# ----------------------------------------------------------------------
# Utility Fauna (All 7 — Watertight, Socketed, Proportional UVs)
# ----------------------------------------------------------------------
def _add_socketed_leg(b: MeshBuilder, root: Vector, knee: Vector, foot: Vector, r_root: float = 0.018, max_h: float = 0.35):
    b.add_tube([root, knee, foot], [r_root, r_root * 0.65, r_root * 0.28], sides=6, uv2_x=1.0, max_h=max_h, closed=True, organic=False, subdivide=2, tile_m=0.4, collar_base=True)


def build_glass_edge_aerator():
    b = MeshBuilder("glass_edge_aerator")
    pts = [Vector((0, -0.32 + i * 0.075, 0.10 + 0.065 * math.sin(i * 0.42))) for i in range(10)]
    rads = [0.028, 0.068, 0.098, 0.112, 0.106, 0.092, 0.075, 0.055, 0.038, 0.020]
    b.add_tube(pts, rads, sides=12, uv2_x=0.0, max_h=0.35, closed=True, organic=True, subdivide=2, tile_m=0.5, seed=1)
    for i in range(2, 8):
        p = pts[i] + Vector((0, 0, rads[i] * 0.6))
        b.add_tube([p, p + Vector((0, 0.02, 0.06))], [0.012, 0.002], sides=5, uv2_x=2.0, max_h=0.35, closed=True, collar_base=True, tile_m=0.4)
    for k in (-1, 1):
        p0 = pts[1] + Vector((k * 0.025, -0.02, 0.01))
        p1 = p0 + Vector((k * 0.08, -0.14, 0.05))
        p2 = p1 + Vector((k * 0.06, -0.12, 0.02))
        b.add_tube([p0, p1, p2], [0.015, 0.008, 0.003], sides=6, uv2_x=1.0, max_h=0.35, closed=True, collar_base=True, tile_m=0.4)
        b.add_tube([pts[-2], pts[-1] + Vector((k * 0.06, 0.10, -0.02))], [0.018, 0.005], sides=5, uv2_x=1.0, max_h=0.35, closed=True, collar_base=True, tile_m=0.4)
    b.finish_and_export(OUT_DIR / "glass_edge_aerator" / "model.glb")


def build_caddis_masonry_shredder():
    b = MeshBuilder("caddis_masonry_shredder")
    case_pts = [Vector((0, -0.16 + i * 0.08, 0.11)) for i in range(6)]
    case_rads = [0.11, 0.12, 0.115, 0.10, 0.082, 0.048]
    b.add_tube(case_pts, case_rads, sides=12, uv2_x=0.0, max_h=0.35, closed=True, organic=True, subdivide=2, tile_m=0.45, seed=2)
    for i in range(1, 5):
        for k in range(5):
            ang = k * (math.tau / 5.0) + i * 0.5
            p = case_pts[i] + Vector((math.cos(ang) * case_rads[i] * 0.80, 0, math.sin(ang) * case_rads[i] * 0.80))
            b.add_sculpted_organ(p, 0.036, 0.042, 0.030, flute_freq=4, flute_amp=0.20, seed=i * 7 + k, uv2_x=0.0, max_h=0.35)
    b.add_tube([Vector((0, -0.10, 0.10)), Vector((0, -0.22, 0.09)), Vector((0, -0.32, 0.08))], [0.085, 0.072, 0.048], sides=10, uv2_x=1.0, max_h=0.35, closed=True, organic=True, subdivide=2, tile_m=0.45, seed=3)
    for side in (-1, 1):
        for leg in range(3):
            y = -0.18 - leg * 0.045
            _add_socketed_leg(b, Vector((side * 0.055, y, 0.085)), Vector((side * 0.16, y - 0.03, 0.11)), Vector((side * 0.20, y - 0.05, 0.005)), r_root=0.018)
    b.finish_and_export(OUT_DIR / "caddis_masonry_shredder" / "model.glb")


def build_lichen_fringe_grazer():
    b = MeshBuilder("lichen_fringe_grazer")
    pts = [Vector((0, -0.24 + i * 0.09, 0.055 + 0.015 * math.sin(i * 0.8))) for i in range(7)]
    rads = [0.042, 0.085, 0.105, 0.110, 0.095, 0.070, 0.032]
    b.add_tube(pts, rads, sides=12, uv2_x=0.0, max_h=0.25, closed=True, organic=True, subdivide=2, tile_m=0.45, seed=4)
    for side in (-1, 1):
        for i in range(1, 6):
            p = pts[i] + Vector((side * rads[i] * 0.72, 0, 0.015))
            b.add_tube([p, p + Vector((side * 0.05, 0.01, 0.03)), p + Vector((side * 0.09, 0.02, 0.01))], [0.022, 0.014, 0.004], sides=6, uv2_x=2.0, max_h=0.25, closed=True, collar_base=True, tile_m=0.4)
    b.finish_and_export(OUT_DIR / "lichen_fringe_grazer" / "model.glb")


def build_spore_mite_courier():
    b = MeshBuilder("spore_mite_courier")
    b.add_tube([Vector((0, 0.18, 0.11)), Vector((0, 0.04, 0.12)), Vector((0, -0.08, 0.11)), Vector((0, -0.18, 0.095))], [0.08, 0.14, 0.075, 0.055], sides=12, uv2_x=0.0, max_h=0.30, closed=True, organic=True, subdivide=2, tile_m=0.45, seed=5)
    for side in (-1, 1):
        for leg in range(4):
            y = -0.11 + leg * 0.062
            _add_socketed_leg(b, Vector((side * 0.07, y, 0.095)), Vector((side * 0.22, y - 0.02, 0.14)), Vector((side * 0.27, y - 0.03, 0.005)), r_root=0.016)
    b.finish_and_export(OUT_DIR / "spore_mite_courier" / "model.glb")


def build_cup_skimmer_amphipod():
    b = MeshBuilder("cup_skimmer_amphipod")
    pts = [Vector((0, -0.26 + i * 0.10, 0.08)) for i in range(6)]
    b.add_tube(pts, [0.065, 0.14, 0.18, 0.17, 0.12, 0.045], sides=12, uv2_x=0.0, max_h=0.25, closed=True, organic=True, subdivide=2, tile_m=0.5, seed=6)
    for side in (-1, 1):
        for oar in range(3):
            y = -0.12 + oar * 0.11
            _add_socketed_leg(b, Vector((side * 0.12, y, 0.075)), Vector((side * 0.28, y - 0.04, 0.05)), Vector((side * 0.36, y + 0.06, 0.015)), r_root=0.020)
    b.finish_and_export(OUT_DIR / "cup_skimmer_amphipod" / "model.glb")


def build_snorkel_silt_grazer():
    b = MeshBuilder("snorkel_silt_grazer")
    b.add_tube([Vector((0, -0.16, 0.04)), Vector((0, 0.0, 0.045)), Vector((0, 0.14, 0.04))], [0.065, 0.085, 0.055], sides=10, uv2_x=1.0, max_h=0.45, closed=True, organic=True, subdivide=2, tile_m=0.45, seed=7)
    b.add_sculpted_organ(Vector((0, 0.02, 0.13)), 0.14, 0.17, 0.12, flute_freq=9, flute_amp=0.14, taper_top=0.35, seed=5, uv2_x=0.0, max_h=0.45)
    b.add_tube([Vector((0, -0.09, 0.11)), Vector((0, -0.16, 0.26)), Vector((0, -0.15, 0.40))], [0.032, 0.022, 0.015], sides=8, uv2_x=2.0, max_h=0.45, closed=True, collar_base=True, tile_m=0.45, seed=8)
    b.finish_and_export(OUT_DIR / "snorkel_silt_grazer" / "model.glb")


def build_pebble_back_shredder():
    b = MeshBuilder("pebble_back_shredder")
    pts = [Vector((0, -0.22 + i * 0.09, 0.08)) for i in range(6)]
    b.add_tube(pts, [0.06, 0.13, 0.16, 0.15, 0.11, 0.045], sides=12, uv2_x=0.0, max_h=0.30, closed=True, organic=True, subdivide=2, tile_m=0.5, seed=9)
    for i in range(1, 5):
        b.add_sculpted_organ(pts[i] + Vector((0, 0, 0.11)), 0.075, 0.065, 0.035, flute_freq=5, flute_amp=0.18, seed=i + 3, uv2_x=0.0, max_h=0.30)
    for side in (-1, 1):
        for leg in range(3):
            y = -0.12 + leg * 0.11
            _add_socketed_leg(b, Vector((side * 0.11, y, 0.075)), Vector((side * 0.22, y, 0.10)), Vector((side * 0.26, y, 0.005)), r_root=0.018)
    b.finish_and_export(OUT_DIR / "pebble_back_shredder" / "model.glb")


FLORA_BUILDERS = [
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
        fn(1)
        fn(2)
    build_glass_edge_aerator()
    build_caddis_masonry_shredder()
    build_lichen_fringe_grazer()
    build_spore_mite_courier()
    build_cup_skimmer_amphipod()
    build_snorkel_silt_grazer()
    build_pebble_back_shredder()
    print(f"Built {len(FLORA_BUILDERS) * 2} flora GLBs and 7 fauna GLBs.")


if __name__ == "__main__":
    main()
