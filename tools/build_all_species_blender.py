"""
Author bespoke stage1.glb & stage2.glb for all 31 remaining Flora and watertight
articulated model.glb for Utility Fauna in Blender 5.2.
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


class MeshBuilder:
    def __init__(self, name: str):
        self.name = name
        self.verts: list[Vector] = []
        self.faces: list[tuple[int, int, int, int]] = []
        self.uv1: list[tuple[float, float]] = []
        self.uv2: list[tuple[float, float]] = []

    def add_tube(self, pts: list[Vector], radii: list[float], sides: int = 7, uv2_x: float = 1.0, max_h: float = 1.0, closed: bool = False):
        n_pts = len(pts)
        start_idx = len(self.verts)
        for i in range(n_pts):
            p = pts[i]
            if i == 0:
                tan = (pts[1] - pts[0]).normalized()
            elif i == n_pts - 1:
                tan = (pts[-1] - pts[-2]).normalized()
            else:
                tan = (pts[i + 1] - pts[i - 1]).normalized()
            if tan.length < 1e-6:
                tan = Vector((0.0, 0.0, 1.0))
            ref = Vector((0.0, 0.0, 1.0)) if abs(tan.z) < 0.92 else Vector((1.0, 0.0, 0.0))
            u_ax = ref.cross(tan).normalized()
            v_ax = tan.cross(u_ax).normalized()
            r = radii[i]
            v_coord = i / max(1, n_pts - 1)
            tip_t = max(0.0, min(1.0, p.z / max(0.12, max_h)))
            for s in range(sides):
                ang = (s / sides) * math.tau
                pos = p + (u_ax * math.cos(ang) + v_ax * math.sin(ang)) * r
                self.verts.append(pos)
                self.uv1.append((s / sides, v_coord))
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
            # Cap start and end rings cleanly
            c0 = len(self.verts)
            self.verts.append(pts[0])
            self.uv1.append((0.5, 0.0))
            self.uv2.append((uv2_x, max(0.0, min(1.0, pts[0].z / max(0.12, max_h)))))
            for s in range(sides):
                sn = (s + 1) % sides
                self.faces.append((c0, start_idx + sn, start_idx + s))
            c1 = len(self.verts)
            self.verts.append(pts[-1])
            self.uv1.append((0.5, 1.0))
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
        noise_amp: float = 0.08,
        seed: int = 1,
        uv2_x: float = 2.0,
        max_h: float = 1.0,
        stacks: int = 9,
        slices: int = 12,
    ):
        """Sculpted organic pod/bladder/gall/cup (never a smooth sphere)."""
        rng = random.Random(seed)
        phase = rng.uniform(0.0, math.tau)
        start_idx = len(self.verts)
        for i in range(stacks + 1):
            t = i / stacks  # 0 at top, 1 at bottom
            phi = math.pi * t
            v = 1.0 - t
            # Asymmetric botanical taper
            y_norm = math.cos(phi)  # +1 top, -1 bottom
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

    def add_disc(self, center: Vector, radius: float, height: float = 0.0, segs: int = 14, cup: float = 0.02, uv2_x: float = 0.0, max_h: float = 1.0):
        start_idx = len(self.verts)
        rings = 4
        for r in range(rings + 1):
            rt = r / rings
            for s in range(segs):
                ang = (s / segs) * math.tau
                wave = 1.0 + 0.07 * math.sin(ang * 5.0) * rt
                x = math.cos(ang) * radius * rt * wave
                y = math.sin(ang) * radius * rt * wave
                z = height + cup * (rt * rt)
                pos = center + Vector((x, y, z))
                tip_t = max(0.0, min(1.0, pos.z / max(0.12, max_h)))
                self.verts.append(pos)
                self.uv1.append((0.5 + 0.5 * rt * math.cos(ang), 0.5 + 0.5 * rt * math.sin(ang)))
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
        print(f"Exported {out_path.parent.name}/{out_path.name}: {len(self.verts)} verts, {len(self.faces)} quads")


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
        lean = Vector((math.cos(ang), math.sin(ang), 0.0)) * rng.uniform(0.08, 0.18)
        # 9-point curved culm with flared nodal collars
        pts, rads = [], []
        for i in range(9):
            t = i / 8.0
            p = off + lean * (t * t) + Vector((0, 0, h * t))
            pts.append(p)
            base_r = 0.017 * (1.0 - 0.62 * t)
            if i in (2, 4, 6):
                base_r *= 1.45
            rads.append(base_r)
        b.add_tube(pts, rads, sides=8, uv2_x=1.0, max_h=max_h)
        for idx in (2, 4, 6):
            kp = pts[idx]
            b.add_sculpted_organ(kp, 0.026, 0.026, 0.024, flute_freq=6, flute_amp=0.16, taper_top=0.35, taper_bot=0.25, seed=c * 10 + idx, uv2_x=2.0, max_h=max_h)
            b_dir = Vector((math.cos(ang + idx * 1.1), math.sin(ang + idx * 1.1), 0.35)).normalized()
            b.add_textured_card(kp, b_dir, Vector((0, 0, 1)), 0.28 if stage == 1 else 0.42, 0.048, long_segs=7, across_segs=3, camber=0.08, droop=0.18, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "knuckle_cane_reed" / f"stage{stage}.glb")


def build_soot_velvet_giant_forb(stage: int):
    rng = random.Random(202 + stage)
    b = MeshBuilder(f"soot_velvet_giant_forb_s{stage}")
    stems = 5 if stage == 1 else 10
    max_h = 1.35
    for i in range(stems):
        tier = i % 2
        ang = (i / stems) * math.tau + rng.uniform(-0.18, 0.18)
        h = (0.65 if stage == 1 else (1.22 if tier == 0 else 0.85)) * rng.uniform(0.85, 1.05)
        r_out = (0.24 if stage == 1 else 0.44) * (1.0 if tier == 0 else 0.72)
        p0 = Vector((0, 0, 0))
        p1 = Vector((math.cos(ang) * r_out * 0.4, math.sin(ang) * r_out * 0.4, h * 0.62))
        p2 = Vector((math.cos(ang) * r_out, math.sin(ang) * r_out, h))
        b.add_tube([p0, p1, p2], [0.028, 0.020, 0.014], sides=7, uv2_x=1.0, max_h=max_h)
        ldir = Vector((math.cos(ang), math.sin(ang), -0.35)).normalized()
        b.add_textured_card(p2, ldir, Vector((0, 0, 1)), 0.38 if stage == 1 else 0.62, 0.22 if stage == 1 else 0.34, long_segs=9, across_segs=5, camber=0.14, midrib_fold=0.16, droop=0.28, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "soot_velvet_giant_forb" / f"stage{stage}.glb")


def build_tallow_bell_stalk(stage: int):
    rng = random.Random(203 + stage)
    b = MeshBuilder(f"tallow_bell_stalk_s{stage}")
    count = 1 if stage == 1 else 3
    max_h = 1.15
    for i in range(count):
        off = Vector((0, 0, 0)) if i == 0 else Vector((math.cos(i * 2.2) * 0.16, math.sin(i * 2.2) * 0.16, 0))
        h = (0.62 if stage == 1 else (1.05 if i == 0 else 0.78))
        b.add_sculpted_organ(off + Vector((0, 0, 0.05)), 0.075, 0.075, 0.065, flute_freq=5, flute_amp=0.18, taper_top=0.35, seed=i + 1, uv2_x=2.0, max_h=max_h)
        pts = [off + Vector((math.sin(t * 2.5) * 0.015, 0, h * t)) for t in (0.0, 0.3, 0.65, 1.0)]
        b.add_tube(pts, [0.052, 0.042, 0.034, 0.026], sides=10, uv2_x=1.0, max_h=max_h)
        cap_c = pts[-1]
        b.add_sculpted_organ(cap_c, 0.16 if stage == 1 else 0.23, 0.16 if stage == 1 else 0.23, 0.12, flute_freq=10, flute_amp=0.14, taper_top=0.45, taper_bot=-0.25, seed=i + 7, uv2_x=0.0, max_h=max_h)
        for k in range(8):
            ka = (k / 8.0) * math.tau + rng.uniform(-0.1, 0.1)
            r = 0.12 if stage == 1 else 0.18
            b.add_sculpted_organ(cap_c + Vector((math.cos(ka) * r, math.sin(ka) * r, -0.09)), 0.014, 0.014, 0.042, flute_freq=4, flute_amp=0.12, taper_top=0.4, taper_bot=0.2, seed=k + 20, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "tallow_bell_stalk" / f"stage{stage}.glb")


def build_thigmotropic_resin_strangler(stage: int):
    rng = random.Random(204 + stage)
    b = MeshBuilder(f"thigmotropic_resin_strangler_s{stage}")
    max_h = 1.65
    coils = 1 if stage == 1 else 2
    for c in range(coils):
        pts = []
        steps = 12 if stage == 1 else 20
        for s in range(steps):
            t = s / (steps - 1)
            ang = t * math.tau * 2.2 + c * math.pi
            rad = 0.10 + 0.03 * math.sin(t * math.pi)
            pts.append(Vector((math.cos(ang) * rad, math.sin(ang) * rad, t * (0.90 if stage == 1 else 1.55))))
        b.add_tube(pts, [0.018 * (1.0 - 0.5 * (i / (steps - 1))) for i in range(steps)], sides=7, uv2_x=1.0, max_h=max_h)
        for i in range(2, steps - 1, 2):
            p = pts[i]
            b.add_sculpted_organ(p, 0.020, 0.020, 0.026, flute_freq=5, flute_amp=0.15, taper_top=0.35, seed=i * 3, uv2_x=2.0, max_h=max_h)
            ang = math.atan2(p.y, p.x) + rng.uniform(-0.5, 0.5)
            b.add_textured_card(p, Vector((math.cos(ang), math.sin(ang), 0.15)), Vector((0, 0, 1)), 0.24, 0.09, long_segs=6, across_segs=3, camber=0.10, droop=0.16, uv2_x=0.0, max_h=max_h)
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
        pts = [off + Vector((math.cos(ang) * 0.05 * (t * t), math.sin(ang) * 0.05 * (t * t), h * t)) for t in (0.0, 0.33, 0.66, 1.0)]
        b.add_tube(pts, [0.015, 0.013, 0.010, 0.006], sides=7, uv2_x=1.0, max_h=max_h)
        for nt in (0.28, 0.55, 0.80):
            np_pt = off + Vector((math.cos(ang) * 0.05 * (nt * nt), math.sin(ang) * 0.05 * (nt * nt), h * nt))
            b.add_sculpted_organ(np_pt, 0.032, 0.032, 0.022, flute_freq=10, flute_amp=0.22, taper_top=0.55, taper_bot=-0.35, seed=c * 7 + int(nt * 10), uv2_x=2.0, max_h=max_h)
            for k in range(5):
                ka = (k / 5.0) * math.tau + nt * 2.0
                b.add_textured_card(np_pt, Vector((math.cos(ka), math.sin(ka), 0.25)), Vector((0, 0, 1)), 0.16, 0.016, long_segs=5, across_segs=2, camber=0.04, droop=0.14, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "bell_rung_cane_horsetail" / f"stage{stage}.glb")


def build_sponge_gall_elderbrush(stage: int):
    rng = random.Random(206 + stage)
    b = MeshBuilder(f"sponge_gall_elderbrush_s{stage}")
    max_h = 1.35
    # Gnarled woody rootstock & flared buttresses
    b.add_tube([Vector((0, 0, -0.02)), Vector((0, 0, 0.28 if stage == 1 else 0.44))], [0.062 if stage == 2 else 0.038, 0.036], sides=8, uv2_x=1.0, max_h=max_h)
    for r in range(4):
        ra = (r / 4.0) * math.tau + 0.4
        b.add_tube([Vector((0, 0, 0.08)), Vector((math.cos(ra) * 0.16, math.sin(ra) * 0.16, 0.005))], [0.024, 0.006], sides=6, uv2_x=1.0, max_h=max_h)

    branches = 5 if stage == 1 else 8
    for i in range(branches):
        ang = (i / branches) * math.tau + rng.uniform(-0.2, 0.2)
        p0 = Vector((0, 0, 0.22 if stage == 1 else 0.38))
        p1 = p0 + Vector((math.cos(ang) * 0.16, math.sin(ang) * 0.16, 0.18))
        p2 = p1 + Vector((math.cos(ang + 0.18) * 0.20, math.sin(ang + 0.18) * 0.20, 0.20 if stage == 1 else 0.34))
        p3 = p2 + Vector((math.cos(ang - 0.12) * 0.18, math.sin(ang - 0.12) * 0.18, 0.14 if stage == 1 else 0.26))
        b.add_tube([p0, p1, p2, p3], [0.030, 0.022, 0.014, 0.006], sides=7, uv2_x=1.0, max_h=max_h)
        b.add_sculpted_organ(p2 + Vector((0.02, 0.0, 0.01)), 0.056, 0.048, 0.052, flute_freq=7, flute_amp=0.24, taper_top=0.2, noise_amp=0.16, seed=i + 11, uv2_x=2.0, max_h=max_h)
        # Secondary twigs & dense foliage
        for sub in (-1, 1):
            sa = ang + sub * 0.55
            sp_end = p2 + Vector((math.cos(sa) * 0.22, math.sin(sa) * 0.22, 0.14))
            b.add_tube([p2, sp_end], [0.012, 0.004], sides=5, uv2_x=1.0, max_h=max_h)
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
    b.add_sculpted_organ(Vector((0, 0, 0.05)), 0.072, 0.072, 0.062, flute_freq=6, flute_amp=0.16, taper_top=0.3, seed=5, uv2_x=1.0, max_h=max_h)
    pts = [Vector((0, 0, h * t)) for t in (0.0, 0.35, 0.7, 1.0)]
    b.add_tube(pts, [0.046, 0.038, 0.030, 0.022], sides=9, uv2_x=1.0, max_h=max_h)
    cap_c = pts[-1]
    b.add_sculpted_organ(cap_c + Vector((0, 0, 0.04)), 0.088, 0.088, 0.105, flute_freq=8, flute_amp=0.18, taper_top=0.45, seed=9, uv2_x=0.0, max_h=max_h)
    ribs = 10 if stage == 1 else 14
    for r in range(ribs):
        ang = (r / ribs) * math.tau
        r_top = 0.07
        r_bot = 0.22 if stage == 1 else 0.34
        z_bot = h * 0.42
        p_top = cap_c + Vector((math.cos(ang) * r_top, math.sin(ang) * r_top, -0.02))
        p_mid = Vector((math.cos(ang + 0.18) * (r_top + r_bot) * 0.5, math.sin(ang + 0.18) * (r_top + r_bot) * 0.5, (h + z_bot) * 0.5))
        p_bot = Vector((math.cos(ang) * r_bot, math.sin(ang) * r_bot, z_bot))
        b.add_tube([p_top, p_mid, p_bot], [0.010, 0.008, 0.006], sides=5, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "lattice_veil_stinkhorn" / f"stage{stage}.glb")


# ----------------------------------------------------------------------
# Stratum 3: Microcanopy
# ----------------------------------------------------------------------
def build_hump_leaf_bramble(stage: int):
    rng = random.Random(301 + stage)
    b = MeshBuilder(f"hump_leaf_bramble_s{stage}")
    canes = 5 if stage == 1 else 9
    max_h = 0.68
    b.add_sculpted_organ(Vector((0, 0, 0.03)), 0.065, 0.065, 0.045, flute_freq=6, flute_amp=0.20, seed=1, uv2_x=1.0, max_h=max_h)
    for c in range(canes):
        ang = (c / canes) * math.tau + rng.uniform(-0.2, 0.2)
        reach = (0.34 if stage == 1 else 0.54) * rng.uniform(0.85, 1.15)
        peak = (0.34 if stage == 1 else 0.54) * rng.uniform(0.85, 1.15)
        pts = [
            Vector((math.cos(ang) * reach * t, math.sin(ang) * reach * t, 0.02 + peak * math.sin(t * math.pi * 0.85)))
            for t in (0.0, 0.25, 0.5, 0.75, 1.0)
        ]
        b.add_tube(pts, [0.020, 0.016, 0.013, 0.009, 0.004], sides=7, uv2_x=1.0, max_h=max_h)
        for idx in (1, 2, 3):
            la = ang + (0.65 if idx % 2 == 0 else -0.65)
            b.add_textured_card(pts[idx], Vector((math.cos(la), math.sin(la), 0.05)), Vector((0, 0, 1)), 0.22, 0.11, camber=0.22, droop=0.18, uv2_x=0.0, max_h=max_h)
        for d in range(4):
            da = ang + d * 1.57
            b.add_sculpted_organ(pts[2] + Vector((math.cos(da) * 0.015, math.sin(da) * 0.015, 0.028)), 0.014, 0.014, 0.016, flute_freq=5, flute_amp=0.15, seed=c * 5 + d, uv2_x=2.0, max_h=max_h)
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
        top = base + Vector((math.cos(ang) * 0.04, math.sin(ang) * 0.04, h))
        b.add_tube([base, top], [0.016, 0.024], sides=8, uv2_x=1.0, max_h=max_h)
        b.add_disc(top, 0.09 if stage == 1 else 0.13, 0.0, segs=14, cup=-0.06, uv2_x=0.0, max_h=max_h)
        b.add_sculpted_organ(top + Vector((0, 0, 0.012)), 0.026, 0.026, 0.016, flute_freq=8, flute_amp=0.18, seed=i + 3, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "pitcher_cowl_fungus" / f"stage{stage}.glb")


def build_pelt_shield_forb(stage: int):
    rng = random.Random(303 + stage)
    b = MeshBuilder(f"pelt_shield_forb_s{stage}")
    cnt = 3 if stage == 1 else 6
    max_h = 0.65
    for i in range(cnt):
        ang = (i / cnt) * math.tau + rng.uniform(-0.15, 0.15)
        h = (0.32 if stage == 1 else 0.52) * rng.uniform(0.82, 1.08)
        top = Vector((math.cos(ang) * 0.14, math.sin(ang) * 0.14, h))
        b.add_tube([Vector((0, 0, 0)), top], [0.014, 0.009], sides=6, uv2_x=1.0, max_h=max_h)
        b.add_disc(top, 0.14 if stage == 1 else 0.21, 0.0, segs=16, cup=-0.025, uv2_x=0.0, max_h=max_h)
        b.add_sculpted_organ(top + Vector((0, 0, 0.008)), 0.022, 0.022, 0.012, flute_freq=6, flute_amp=0.18, taper_top=0.4, seed=i + 9, uv2_x=2.0, max_h=max_h)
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
        top = Vector((math.cos(ang) * 0.12, math.sin(ang) * 0.12, 0.42 if stage == 1 else 0.62))
        b.add_tube([Vector((0, 0, 0)), top], [0.008, 0.005], sides=5, uv2_x=1.0, max_h=max_h)
        b.add_sculpted_organ(top, 0.020, 0.020, 0.048, flute_freq=6, flute_amp=0.22, taper_top=0.45, seed=s + 1, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "rattle_sedge_tussock" / f"stage{stage}.glb")


def build_bellows_frond_cycad(stage: int):
    b = MeshBuilder(f"bellows_frond_cycad_s{stage}")
    max_h = 0.72
    trunk_h = 0.14 if stage == 1 else 0.26
    b.add_sculpted_organ(Vector((0, 0, trunk_h * 0.5)), 0.085, 0.085, trunk_h * 0.6, flute_freq=9, flute_amp=0.16, seed=1, uv2_x=1.0, max_h=max_h)
    b.add_sculpted_organ(Vector((0, 0, trunk_h + 0.05)), 0.038, 0.038, 0.075, flute_freq=8, flute_amp=0.22, taper_top=0.45, seed=2, uv2_x=2.0, max_h=max_h)
    fronds = 6 if stage == 1 else 11
    for i in range(fronds):
        ang = (i / fronds) * math.tau
        d = Vector((math.cos(ang), math.sin(ang), 0.55 if i % 2 == 0 else 0.25)).normalized()
        b.add_textured_card(Vector((0, 0, trunk_h)), d, Vector((0, 0, 1)), 0.34 if stage == 1 else 0.56, 0.11, long_segs=8, across_segs=4, camber=0.12, midrib_fold=0.25, droop=0.18, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "bellows_frond_cycad" / f"stage{stage}.glb")


def build_wax_bead_umbrella_sedge(stage: int):
    b = MeshBuilder(f"wax_bead_umbrella_sedge_s{stage}")
    culms = 3 if stage == 1 else 6
    max_h = 0.72
    for c in range(culms):
        ang = (c / culms) * math.tau
        h = (0.40 if stage == 1 else 0.62) * (1.0 - 0.1 * (c % 2))
        top = Vector((math.cos(ang) * 0.07, math.sin(ang) * 0.07, h))
        b.add_tube([Vector((0, 0, 0)), top], [0.012, 0.008], sides=5, uv2_x=1.0, max_h=max_h)
        for k in range(7):
            ka = (k / 7.0) * math.tau + c * 0.4
            d = Vector((math.cos(ka), math.sin(ka), -0.18)).normalized()
            b.add_textured_card(top, d, Vector((0, 0, 1)), 0.18, 0.025, long_segs=5, across_segs=2, camber=0.06, droop=0.22, uv2_x=0.0, max_h=max_h)
            b.add_sculpted_organ(top + d * 0.11, 0.012, 0.012, 0.016, flute_freq=5, flute_amp=0.18, taper_top=0.35, seed=c * 7 + k, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "wax_bead_umbrella_sedge" / f"stage{stage}.glb")


def build_chalk_plate_shelf_cluster(stage: int):
    rng = random.Random(307 + stage)
    b = MeshBuilder(f"chalk_plate_shelf_cluster_s{stage}")
    shelves = 5 if stage == 1 else 11
    max_h = 0.45
    for i in range(shelves):
        t = i / max(1, shelves - 1)
        ang = rng.uniform(-1.1, 1.1)
        z = 0.04 + t * (0.22 if stage == 1 else 0.36)
        rad = (0.09 if stage == 1 else 0.14) * rng.uniform(0.7, 1.2)
        c = Vector((math.cos(ang) * 0.08, math.sin(ang) * 0.08, z))
        b.add_disc(c, rad, 0.0, segs=14, cup=0.015, uv2_x=0.0, max_h=max_h)
        b.add_disc(c + Vector((0, 0, -0.008)), rad * 0.78, 0.0, segs=12, cup=0.010, uv2_x=2.0, max_h=max_h)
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
        b.add_textured_card(base, d, Vector((0, 0, 1)), 0.10 if stage == 1 else 0.16, 0.018, long_segs=4, across_segs=2, camber=0.04, droop=0.10, uv2_x=0.0, max_h=max_h)
        if i % 3 == 0:
            b.add_sculpted_organ(base + d * (0.10 if stage == 1 else 0.16), 0.007, 0.007, 0.015, flute_freq=4, flute_amp=0.20, taper_top=0.45, seed=i, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "bristle_mat_turf" / f"stage{stage}.glb")


def build_litter_tongue_sedge(stage: int):
    rng = random.Random(402 + stage)
    b = MeshBuilder(f"litter_tongue_sedge_s{stage}")
    blades = 7 if stage == 1 else 14
    max_h = 0.28
    for i in range(blades):
        ang = (i / blades) * math.tau + rng.uniform(-0.2, 0.2)
        d = Vector((math.cos(ang), math.sin(ang), 0.55)).normalized()
        b.add_textured_card(Vector((0, 0, 0.01)), d, Vector((0, 0, 1)), 0.18 if stage == 1 else 0.30, 0.042, long_segs=7, across_segs=3, camber=0.18, droop=0.38, uv2_x=0.0, max_h=max_h)
    b.add_sculpted_organ(Vector((0, 0, 0.02)), 0.032, 0.032, 0.022, flute_freq=6, flute_amp=0.15, seed=1, uv2_x=1.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "litter_tongue_sedge" / f"stage{stage}.glb")


def build_silt_cress_creeper(stage: int):
    rng = random.Random(403 + stage)
    b = MeshBuilder(f"silt_cress_creeper_s{stage}")
    runners = 3 if stage == 1 else 6
    max_h = 0.18
    for r in range(runners):
        ang = (r / runners) * math.tau + rng.uniform(-0.2, 0.2)
        L = 0.18 if stage == 1 else 0.34
        pts = [Vector((math.cos(ang) * L * t, math.sin(ang) * L * t, 0.015 + 0.012 * math.sin(t * math.pi))) for t in (0.0, 0.5, 1.0)]
        b.add_tube(pts, [0.006, 0.005, 0.004], sides=5, uv2_x=1.0, max_h=max_h)
        for t in (0.35, 0.70, 0.98):
            pos = Vector((math.cos(ang) * L * t, math.sin(ang) * L * t, 0.02))
            b.add_textured_card(pos, Vector((math.cos(ang + t), math.sin(ang + t), 0.35)).normalized(), Vector((0, 0, 1)), 0.08, 0.045, long_segs=4, across_segs=3, camber=0.06, droop=0.10, uv2_x=0.0, max_h=max_h)
            if t > 0.8:
                b.add_sculpted_organ(pos + Vector((0, 0, 0.018)), 0.009, 0.009, 0.012, flute_freq=5, flute_amp=0.18, seed=r * 3, uv2_x=2.0, max_h=max_h)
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
        b.add_sculpted_organ(d * (len_l * 0.55) + Vector((0, 0, 0.025)), 0.015, 0.015, 0.010, flute_freq=4, flute_amp=0.08, taper_top=0.15, seed=i, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "dew_lens_puddle_violet" / f"stage{stage}.glb")


def build_pebble_toe_succulent(stage: int):
    rng = random.Random(405 + stage)
    b = MeshBuilder(f"pebble_toe_succulent_s{stage}")
    toes = 6 if stage == 1 else 14
    max_h = 0.18
    for i in range(toes):
        ang = (i / toes) * math.tau + rng.uniform(-0.2, 0.2)
        rad = 0.02 + 0.025 * (i // 5)
        c = Vector((math.cos(ang) * rad, math.sin(ang) * rad, 0.025))
        b.add_sculpted_organ(c, 0.022, 0.018, 0.032 * rng.uniform(0.8, 1.2), flute_freq=2, flute_amp=0.22, taper_top=-0.1, seed=i + 4, uv2_x=0.0, max_h=max_h)
        if i % 3 == 0:
            b.add_sculpted_organ(c + Vector((0, 0, 0.032)), 0.008, 0.008, 0.012, flute_freq=5, flute_amp=0.2, taper_top=0.4, seed=i + 9, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "pebble_toe_succulent" / f"stage{stage}.glb")


def build_spore_quill_lawn_rush(stage: int):
    rng = random.Random(406 + stage)
    b = MeshBuilder(f"spore_quill_lawn_rush_s{stage}")
    quills = 16 if stage == 1 else 32
    max_h = 0.25
    for i in range(quills):
        ang = (i / quills) * math.tau + rng.uniform(-0.1, 0.1)
        tilt = rng.uniform(0.15, 0.55)
        d = Vector((math.cos(ang) * tilt, math.sin(ang) * tilt, 1.0)).normalized()
        L = 0.14 if stage == 1 else 0.22
        b.add_textured_card(Vector((0, 0, 0.01)), d, Vector((0, 0, 1)), L, 0.014, long_segs=4, across_segs=2, camber=0.02, droop=0.04, uv2_x=0.0, max_h=max_h)
        b.add_sculpted_organ(Vector((0, 0, 0.01)) + d * L, 0.007, 0.007, 0.016, flute_freq=5, flute_amp=0.22, taper_top=0.5, seed=i, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "spore_quill_lawn_rush" / f"stage{stage}.glb")


# ----------------------------------------------------------------------
# Stratum 5: Mosses, Lichens & Epiphytes
# ----------------------------------------------------------------------
def build_turgor_bladder_lichen(stage: int):
    rng = random.Random(501 + stage)
    b = MeshBuilder(f"turgor_bladder_lichen_s{stage}")
    lobes = 6 if stage == 1 else 12
    max_h = 0.14
    for i in range(lobes):
        ang = (i / lobes) * math.tau + rng.uniform(-0.2, 0.2)
        c = Vector((math.cos(ang) * 0.06, math.sin(ang) * 0.06, 0.015 + 0.01 * (i % 2)))
        b.add_disc(c, 0.055 if stage == 1 else 0.08, 0.0, segs=12, cup=0.012, uv2_x=0.0, max_h=max_h)
        b.add_sculpted_organ(c + Vector((0, 0, 0.020)), 0.020, 0.020, 0.018, flute_freq=6, flute_amp=0.20, taper_top=0.25, seed=i, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "turgor_bladder_lichen" / f"stage{stage}.glb")


def build_beard_skein_epiphyte(stage: int):
    rng = random.Random(502 + stage)
    b = MeshBuilder(f"beard_skein_epiphyte_s{stage}")
    strands = 6 if stage == 1 else 12
    max_h = 0.45
    for i in range(strands):
        ang = (i / strands) * math.tau + rng.uniform(-0.2, 0.2)
        r = 0.04 + 0.03 * (i % 2)
        top = Vector((math.cos(ang) * r, math.sin(ang) * r, 0.24 if stage == 1 else 0.40))
        d = Vector((math.cos(ang) * 0.2, math.sin(ang) * 0.2, -1.0)).normalized()
        b.add_textured_card(top, d, Vector((1, 0, 0)), 0.22 if stage == 1 else 0.38, 0.035, long_segs=6, across_segs=2, camber=0.08, droop=0.05, uv2_x=0.0, max_h=max_h)
    b.add_sculpted_organ(Vector((0, 0, 0.24 if stage == 1 else 0.40)), 0.042, 0.042, 0.028, flute_freq=7, flute_amp=0.20, seed=3, uv2_x=1.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "beard_skein_epiphyte" / f"stage{stage}.glb")


def build_tank_cradle_rosette(stage: int):
    b = MeshBuilder(f"tank_cradle_rosette_s{stage}")
    leaves = 7 if stage == 1 else 14
    max_h = 0.35
    b.add_sculpted_organ(Vector((0, 0, 0.05)), 0.042, 0.042, 0.032, flute_freq=6, flute_amp=0.14, taper_top=0.35, seed=4, uv2_x=2.0, max_h=max_h)
    for i in range(leaves):
        ang = (i / leaves) * math.tau + (i % 2) * 0.3
        elev = 0.75 if i % 2 == 0 else 0.40
        d = Vector((math.cos(ang), math.sin(ang), elev)).normalized()
        b.add_textured_card(Vector((0, 0, 0.02)), d, Vector((0, 0, 1)), 0.18 if stage == 1 else 0.29, 0.048, long_segs=6, across_segs=3, camber=-0.08, midrib_fold=-0.18, droop=0.20, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "tank_cradle_rosette" / f"stage{stage}.glb")


def build_glass_bead_mist_lichen(stage: int):
    rng = random.Random(504 + stage)
    b = MeshBuilder(f"glass_bead_mist_lichen_s{stage}")
    stems = 8 if stage == 1 else 16
    max_h = 0.20
    for i in range(stems):
        ang = (i / stems) * math.tau + rng.uniform(-0.2, 0.2)
        h = (0.09 if stage == 1 else 0.16) * rng.uniform(0.7, 1.2)
        p0 = Vector((math.cos(ang) * 0.02, math.sin(ang) * 0.02, 0.0))
        p1 = Vector((math.cos(ang) * 0.045, math.sin(ang) * 0.045, h * 0.55))
        p2 = Vector((math.cos(ang) * 0.06, math.sin(ang) * 0.06, h))
        b.add_tube([p0, p1, p2], [0.008, 0.006, 0.004], sides=5, uv2_x=1.0, max_h=max_h)
        b.add_sculpted_organ(p2, 0.014, 0.014, 0.016, flute_freq=6, flute_amp=0.16, taper_top=0.3, seed=i, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "glass_bead_mist_lichen" / f"stage{stage}.glb")


def build_rust_comb_bark_moss(stage: int):
    rng = random.Random(505 + stage)
    b = MeshBuilder(f"rust_comb_bark_moss_s{stage}")
    fronds = 8 if stage == 1 else 16
    max_h = 0.16
    for i in range(fronds):
        ang = (i / fronds) * math.tau + rng.uniform(-0.2, 0.2)
        d = Vector((math.cos(ang), math.sin(ang), 0.35)).normalized()
        b.add_textured_card(Vector((0, 0, 0.01)), d, Vector((0, 0, 1)), 0.09 if stage == 1 else 0.15, 0.028, long_segs=5, across_segs=2, camber=0.10, droop=0.14, uv2_x=0.0, max_h=max_h)
        if i % 2 == 0:
            b.add_sculpted_organ(Vector((0, 0, 0.03)) + d * 0.08, 0.006, 0.006, 0.014, flute_freq=5, flute_amp=0.2, taper_top=0.45, seed=i, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "rust_comb_bark_moss" / f"stage{stage}.glb")


def build_siphon_bulb_air_vine(stage: int):
    rng = random.Random(506 + stage)
    b = MeshBuilder(f"siphon_bulb_air_vine_s{stage}")
    loops = 3 if stage == 1 else 5
    max_h = 0.35
    for l in range(loops):
        ang = (l / loops) * math.tau + rng.uniform(-0.2, 0.2)
        pts = [Vector((math.cos(ang) * 0.24 * t, math.sin(ang) * 0.24 * t, 0.04 + 0.12 * math.sin(t * math.pi))) for t in (0.0, 0.33, 0.66, 1.0)]
        b.add_tube(pts, [0.007, 0.006, 0.005, 0.004], sides=5, uv2_x=1.0, max_h=max_h)
        b.add_sculpted_organ(pts[1], 0.020, 0.020, 0.036, flute_freq=8, flute_amp=0.18, taper_top=0.45, taper_bot=0.25, seed=l + 2, uv2_x=2.0, max_h=max_h)
        b.add_textured_card(pts[2], Vector((math.cos(ang + 0.7), math.sin(ang + 0.7), 0.2)), Vector((0, 0, 1)), 0.11, 0.045, long_segs=5, across_segs=2, camber=0.08, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "siphon_bulb_air_vine" / f"stage{stage}.glb")


# ----------------------------------------------------------------------
# Stratum 6: Aquatic Flora
# ----------------------------------------------------------------------
def build_pebble_clasp_river_pod(stage: int):
    b = MeshBuilder(f"pebble_clasp_river_pod_s{stage}")
    max_h = 0.22
    b.add_sculpted_organ(Vector((0, 0, 0.02)), 0.055, 0.045, 0.024, flute_freq=6, flute_amp=0.18, seed=1, uv2_x=1.0, max_h=max_h)
    fronds = 5 if stage == 1 else 10
    for i in range(fronds):
        ang = (i / fronds) * math.tau * 0.4 - 0.6
        d = Vector((math.cos(ang), math.sin(ang), 0.25)).normalized()
        b.add_textured_card(Vector((0, 0, 0.02)), d, Vector((0, 0, 1)), 0.16 if stage == 1 else 0.26, 0.042, long_segs=6, across_segs=3, camber=0.08, droop=0.05, uv2_x=0.0, max_h=max_h)
    b.add_sculpted_organ(Vector((0.02, 0.0, 0.06)), 0.018, 0.014, 0.026, flute_freq=4, flute_amp=0.20, taper_top=0.4, seed=2, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "pebble_clasp_river_pod" / f"stage{stage}.glb")


def build_bubble_comb_creek_moss(stage: int):
    rng = random.Random(602 + stage)
    b = MeshBuilder(f"bubble_comb_creek_moss_s{stage}")
    plumes = 6 if stage == 1 else 12
    max_h = 0.24
    for i in range(plumes):
        ang = (i / plumes) * math.tau + rng.uniform(-0.2, 0.2)
        d = Vector((math.cos(ang), math.sin(ang), 0.55)).normalized()
        L = 0.14 if stage == 1 else 0.22
        b.add_textured_card(Vector((0, 0, 0.01)), d, Vector((0, 0, 1)), L, 0.036, long_segs=6, across_segs=2, camber=0.10, uv2_x=0.0, max_h=max_h)
        b.add_sculpted_organ(d * (L * 0.75) + Vector((0, 0, 0.01)), 0.011, 0.011, 0.012, flute_freq=5, flute_amp=0.14, seed=i, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "bubble_comb_creek_moss" / f"stage{stage}.glb")


def build_lantern_bladder_wort(stage: int):
    rng = random.Random(603 + stage)
    b = MeshBuilder(f"lantern_bladder_wort_s{stage}")
    stems = 4 if stage == 1 else 8
    max_h = 0.28
    for i in range(stems):
        ang = (i / stems) * math.tau + rng.uniform(-0.2, 0.2)
        d = Vector((math.cos(ang) * 0.6, math.sin(ang) * 0.6, 1.0)).normalized()
        L = 0.16 if stage == 1 else 0.26
        b.add_tube([Vector((0, 0, 0)), d * L], [0.006, 0.003], sides=5, uv2_x=1.0, max_h=max_h)
        b.add_textured_card(d * (L * 0.35), d, Vector((0, 0, 1)), L * 0.65, 0.042, long_segs=6, across_segs=2, camber=0.06, uv2_x=0.0, max_h=max_h)
        b.add_sculpted_organ(d * (L * 0.7), 0.016, 0.016, 0.024, flute_freq=6, flute_amp=0.20, taper_top=0.45, seed=i, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "lantern_bladder_wort" / f"stage{stage}.glb")


def build_chimney_spore_bog_lotus(stage: int):
    b = MeshBuilder(f"chimney_spore_bog_lotus_s{stage}")
    pads = 4 if stage == 1 else 8
    max_h = 0.42
    for i in range(pads):
        ang = (i / pads) * math.tau
        rad = 0.09 if stage == 1 else 0.16
        c = Vector((math.cos(ang) * rad, math.sin(ang) * rad, 0.14))
        b.add_tube([Vector((0, 0, 0)), c], [0.008, 0.006], sides=5, uv2_x=1.0, max_h=max_h)
        b.add_disc(c, 0.075 if stage == 1 else 0.11, 0.0, segs=14, cup=0.012, uv2_x=0.0, max_h=max_h)
    ch = 0.26 if stage == 1 else 0.40
    b.add_tube([Vector((0, 0, 0)), Vector((0, 0, ch))], [0.016, 0.012], sides=7, uv2_x=1.0, max_h=max_h)
    b.add_sculpted_organ(Vector((0, 0, ch + 0.02)), 0.030, 0.030, 0.048, flute_freq=8, flute_amp=0.22, taper_top=0.35, taper_bot=-0.2, seed=7, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "chimney_spore_bog_lotus" / f"stage{stage}.glb")


def build_silt_curtain_horn_alga(stage: int):
    rng = random.Random(605 + stage)
    b = MeshBuilder(f"silt_curtain_horn_alga_s{stage}")
    fronds = 7 if stage == 1 else 15
    max_h = 0.34
    for i in range(fronds):
        ang = (i / fronds) * math.tau + rng.uniform(-0.2, 0.2)
        d = Vector((math.cos(ang) * 0.45, math.sin(ang) * 0.45, 1.0)).normalized()
        b.add_textured_card(Vector((0, 0, 0.01)), d, Vector((0, 0, 1)), 0.18 if stage == 1 else 0.30, 0.035, long_segs=7, across_segs=3, camber=0.10, droop=0.05, uv2_x=0.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "silt_curtain_horn_alga" / f"stage{stage}.glb")


# ----------------------------------------------------------------------
# Utility Fauna (Watertight, Connected, Distinct Silhouettes)
# ----------------------------------------------------------------------
def build_glass_edge_aerator():
    b = MeshBuilder("glass_edge_aerator")
    # Closed segmented curved amphipod body (10 rings, closed ends)
    pts = [Vector((0, -0.32 + i * 0.075, 0.10 + 0.065 * math.sin(i * 0.42))) for i in range(10)]
    rads = [0.025, 0.065, 0.095, 0.110, 0.105, 0.092, 0.075, 0.055, 0.038, 0.018]
    b.add_tube(pts, rads, sides=10, uv2_x=0.0, max_h=0.35, closed=True)
    # Connected dorsal gill-fins along the ridge
    for i in range(2, 8):
        p = pts[i]
        b.add_textured_card(p + Vector((0, 0, rads[i] * 0.7)), Vector((0, 0.3, 1.0)), Vector((1, 0, 0)), 0.08, 0.025, long_segs=3, across_segs=2, camber=0.02, droop=0.0, uv2_x=2.0, max_h=0.35)
    # Connected antennae anchored inside pts[1]
    for k in (-1, 1):
        p0 = pts[1] + Vector((k * 0.025, -0.02, 0.01))
        p1 = p0 + Vector((k * 0.08, -0.14, 0.05))
        p2 = p1 + Vector((k * 0.06, -0.12, 0.02))
        b.add_tube([p0, p1, p2], [0.014, 0.008, 0.003], sides=6, uv2_x=1.0, max_h=0.35, closed=True)
    # Tail uropod fan anchored inside pts[-1]
    for k in (-1, 1):
        b.add_tube([pts[-2], pts[-1] + Vector((k * 0.06, 0.10, -0.02))], [0.020, 0.006], sides=5, uv2_x=1.0, max_h=0.35, closed=True)
    b.finish_and_export(OUT_DIR / "glass_edge_aerator" / "model.glb")


def build_caddis_masonry_shredder():
    b = MeshBuilder("caddis_masonry_shredder")
    # Closed tapered cylindrical stone-masonry case
    case_pts = [Vector((0, -0.16 + i * 0.08, 0.11)) for i in range(6)]
    case_rads = [0.11, 0.12, 0.115, 0.10, 0.082, 0.045]
    b.add_tube(case_pts, case_rads, sides=10, uv2_x=0.0, max_h=0.35, closed=True)
    # Stone-masonry armor nodules embedded on case surface
    for i in range(1, 5):
        for k in range(5):
            ang = k * (math.tau / 5.0) + i * 0.5
            p = case_pts[i] + Vector((math.cos(ang) * case_rads[i] * 0.85, 0, math.sin(ang) * case_rads[i] * 0.85))
            b.add_sculpted_organ(p, 0.042, 0.048, 0.036, flute_freq=4, flute_amp=0.22, seed=i * 7 + k, uv2_x=0.0, max_h=0.35)
    # Connected thorax & head emerging from front of case (y = -0.16 -> -0.32)
    b.add_tube([Vector((0, -0.12, 0.10)), Vector((0, -0.24, 0.09)), Vector((0, -0.33, 0.08))], [0.085, 0.075, 0.052], sides=8, uv2_x=1.0, max_h=0.35, closed=True)
    # 6 jointed legs rooted directly into thorax
    for side in (-1, 1):
        for leg in range(3):
            y = -0.18 - leg * 0.045
            p0 = Vector((side * 0.055, y, 0.085))
            p1 = Vector((side * 0.16, y - 0.03, 0.11))
            p2 = Vector((side * 0.20, y - 0.05, 0.005))
            b.add_tube([p0, p1, p2], [0.016, 0.011, 0.006], sides=5, uv2_x=1.0, max_h=0.35, closed=True)
    b.finish_and_export(OUT_DIR / "caddis_masonry_shredder" / "model.glb")


def build_lichen_fringe_grazer():
    b = MeshBuilder("lichen_fringe_grazer")
    # Undulating slug/nudibranch body
    pts = [Vector((0, -0.24 + i * 0.09, 0.055 + 0.015 * math.sin(i * 0.8))) for i in range(7)]
    rads = [0.04, 0.085, 0.105, 0.110, 0.095, 0.070, 0.030]
    b.add_tube(pts, rads, sides=10, uv2_x=0.0, max_h=0.25, closed=True)
    # Fringed dorsal cerata/lichen flaps along both flanks
    for side in (-1, 1):
        for i in range(1, 6):
            p = pts[i] + Vector((side * rads[i] * 0.65, 0, 0.02))
            b.add_textured_card(p, Vector((side * 0.8, 0.15, 0.75)).normalized(), Vector((0, 0, 1)), 0.11, 0.040, long_segs=4, across_segs=2, camber=0.10, droop=0.15, uv2_x=2.0, max_h=0.25)
    b.finish_and_export(OUT_DIR / "lichen_fringe_grazer" / "model.glb")


def build_spore_mite_courier():
    b = MeshBuilder("spore_mite_courier")
    # Connected abdomen + cephalothorax
    b.add_sculpted_organ(Vector((0, 0.06, 0.12)), 0.15, 0.19, 0.12, flute_freq=6, flute_amp=0.08, seed=1, uv2_x=0.0, max_h=0.30)
    b.add_sculpted_organ(Vector((0, -0.14, 0.10)), 0.09, 0.10, 0.08, flute_freq=4, flute_amp=0.06, seed=2, uv2_x=1.0, max_h=0.30)
    for side in (-1, 1):
        for leg in range(4):
            y = -0.12 + leg * 0.065
            p0 = Vector((side * 0.075, y, 0.095))
            p1 = Vector((side * 0.23, y - 0.02, 0.14))
            p2 = Vector((side * 0.27, y - 0.03, 0.005))
            b.add_tube([p0, p1, p2], [0.015, 0.011, 0.006], sides=5, uv2_x=1.0, max_h=0.30, closed=True)
    b.finish_and_export(OUT_DIR / "spore_mite_courier" / "model.glb")


def build_cup_skimmer_amphipod():
    b = MeshBuilder("cup_skimmer_amphipod")
    # Flat wide concave boat-shaped carapace
    pts = [Vector((0, -0.26 + i * 0.10, 0.08)) for i in range(6)]
    b.add_tube(pts, [0.06, 0.14, 0.18, 0.17, 0.12, 0.04], sides=10, uv2_x=0.0, max_h=0.25, closed=True)
    for side in (-1, 1):
        for oar in range(3):
            y = -0.12 + oar * 0.11
            p0 = Vector((side * 0.12, y, 0.075))
            p1 = Vector((side * 0.30, y - 0.04, 0.05))
            p2 = Vector((side * 0.38, y + 0.06, 0.015))
            b.add_tube([p0, p1, p2], [0.018, 0.014, 0.006], sides=5, uv2_x=1.0, max_h=0.25, closed=True)
    b.finish_and_export(OUT_DIR / "cup_skimmer_amphipod" / "model.glb")


def build_snorkel_silt_grazer():
    b = MeshBuilder("snorkel_silt_grazer")
    # Coiled/ribbed mud-snail shell + foot + connected upright breathing snorkel
    b.add_sculpted_organ(Vector((0, 0.02, 0.13)), 0.15, 0.18, 0.13, flute_freq=9, flute_amp=0.14, taper_top=0.35, seed=5, uv2_x=0.0, max_h=0.45)
    b.add_tube([Vector((0, -0.18, 0.035)), Vector((0, 0.16, 0.035))], [0.08, 0.06], sides=8, uv2_x=1.0, max_h=0.45, closed=True)
    b.add_tube([Vector((0, -0.10, 0.12)), Vector((0, -0.16, 0.28)), Vector((0, -0.15, 0.42))], [0.026, 0.021, 0.018], sides=8, uv2_x=2.0, max_h=0.45, closed=True)
    b.finish_and_export(OUT_DIR / "snorkel_silt_grazer" / "model.glb")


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
    print(f"Built {len(FLORA_BUILDERS) * 2} flora GLBs and 6 fauna GLBs.")


if __name__ == "__main__":
    main()
