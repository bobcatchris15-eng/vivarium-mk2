import math
import random
from pathlib import Path
import bpy
import bmesh
from mathutils import Vector

ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "src" / "RenderClient" / "assets" / "species"
OUT_DIR.mkdir(parents=True, exist_ok=True)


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

    def add_tube(self, pts: list[Vector], radii: list[float], sides: int = 6, uv2_x: float = 1.0, max_h: float = 1.0):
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
            tip_t = max(0.0, min(1.0, p.z / max(0.15, max_h)))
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
    ):
        d = direction.normalized()
        side = d.cross(up_hint)
        if side.length < 1e-5:
            side = d.cross(Vector((1.0, 0.0, 0.0)))
        side.normalize()
        up = side.cross(d).normalized()
        if up.dot(up_hint) < 0:
            up = -up

        # Apply axial roll around d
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
            for c in range(cols):
                u = c / across_segs
                x_norm = (u - 0.5) * 2.0
                v_fold = midrib_fold * half_width * w_scale * abs(x_norm) * math.sin(math.pi * v * 0.9 + 0.1)
                pos = center + side_r * (x_norm * half_width * w_scale) + up_r * v_fold
                tip_t = max(0.0, min(1.0, pos.z / max(0.15, max_h)))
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

    def add_ovoid(self, center: Vector, rx: float, ry: float, rz: float, uv2_x: float = 2.0, max_h: float = 1.0):
        start_idx = len(self.verts)
        stacks, slices = 8, 10
        for i in range(stacks + 1):
            phi = math.pi * i / stacks
            v = 1.0 - (i / stacks)
            for j in range(slices + 1):
                u = j / slices
                th = math.tau * u
                pos = center + Vector((
                    math.sin(phi) * math.cos(th) * rx,
                    math.sin(phi) * math.sin(th) * ry,
                    math.cos(phi) * rz,
                ))
                tip_t = max(0.0, min(1.0, pos.z / max(0.15, max_h)))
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

    def finish_and_export(self, out_path: Path):
        clear_scene()
        mesh = bpy.data.meshes.new(self.name)
        mesh.from_pydata(self.verts, [], self.faces)
        for p in mesh.polygons:
            p.use_smooth = True
        mesh.update()

        uv_layer1 = mesh.uv_layers.new(name="UVMap")
        uv_layer2 = mesh.uv_layers.new(name="GrowthUV")
        for poly in mesh.polygons:
            for li in poly.loop_indices:
                vid = mesh.loops[li].vertex_index
                uv_layer1.data[li].uv = self.uv1[vid]
                uv_layer2.data[li].uv = self.uv2[vid]

        obj = bpy.data.objects.new(self.name, mesh)
        bpy.context.collection.objects.link(obj)
        export_glb(obj, out_path)
        print(f"Exported {out_path.parent.name}/{out_path.name}: {len(self.verts)} verts, {len(self.faces)} quads")


def build_silt_umbrella_fern(stage: int):
    rng = random.Random(1100 + stage)
    b = MeshBuilder(f"silt_umbrella_fern_s{stage}")
    frond_count = 4 if stage == 1 else 9
    frond_len = 0.36 if stage == 1 else 0.58
    max_h = 0.55

    # Fibrous rhizome crown base
    b.add_ovoid(Vector((0.0, 0.0, 0.025)), 0.045, 0.045, 0.04, uv2_x=1.0, max_h=max_h)

    # Coiled fiddleheads in center
    for f in range(2):
        ang = f * math.pi + 0.4
        pts = []
        rads = []
        for k in range(8):
            t = k / 7.0
            r_out = 0.03 * t + 0.02 * math.sin(t * math.pi * 1.5)
            z = 0.03 + 0.16 * t + 0.025 * math.cos(t * math.pi * 2.0)
            pts.append(Vector((math.cos(ang) * r_out, math.sin(ang) * r_out, z)))
            rads.append(0.012 * (1.0 - 0.55 * t))
        b.add_tube(pts, rads, sides=5, uv2_x=1.0, max_h=max_h)

    for i in range(frond_count):
        ang = (i / frond_count) * math.tau + rng.uniform(-0.15, 0.15)
        pitch = rng.uniform(0.62, 0.92) if stage == 1 else rng.uniform(0.42, 0.78)
        d = Vector((math.cos(ang) * math.cos(pitch), math.sin(ang) * math.cos(pitch), math.sin(pitch)))
        l = frond_len * rng.uniform(0.85, 1.12)
        b.add_textured_card(
            base=Vector((math.cos(ang) * 0.015, math.sin(ang) * 0.015, 0.03)),
            direction=d,
            up_hint=Vector((0.0, 0.0, 1.0)),
            length=l,
            half_width=l * 0.34,
            long_segs=10,
            across_segs=4,
            camber=0.18,
            midrib_fold=-0.16,  # V-gutter inward channel
            droop=0.28,
            roll=rng.uniform(-0.14, 0.14),
            uv2_x=0.0,
            max_h=max_h,
        )
    b.finish_and_export(OUT_DIR / "silt_umbrella_fern" / f"stage{stage}.glb")


def build_bladder_gourd_shrub(stage: int):
    rng = random.Random(2200 + stage)
    b = MeshBuilder(f"bladder_gourd_shrub_s{stage}")
    max_h = 1.45

    # Gnarled woody rootstock & flared buttress roots
    b.add_tube([Vector((0, 0, -0.02)), Vector((0, 0, 0.14 if stage == 1 else 0.24))], [0.048 if stage == 2 else 0.028, 0.032 if stage == 2 else 0.018], sides=8, uv2_x=1.0, max_h=max_h)
    for r in range(4):
        ra = (r / 4.0) * math.tau + rng.uniform(-0.2, 0.2)
        b.add_tube(
            [Vector((0, 0, 0.08)), Vector((math.cos(ra) * 0.10, math.sin(ra) * 0.10, 0.03)), Vector((math.cos(ra) * 0.20, math.sin(ra) * 0.20, 0.002))],
            [0.024 if stage == 2 else 0.014, 0.014, 0.004],
            sides=6,
            uv2_x=1.0,
            max_h=max_h,
        )

    stems = 3 if stage == 1 else 6
    for s in range(stems):
        a = (s / stems) * math.tau + rng.uniform(-0.25, 0.25)
        h = (0.52 if stage == 1 else 1.28) * rng.uniform(0.82, 1.12)
        pts = [
            Vector((0.0, 0.0, 0.06)),
            Vector((math.cos(a) * 0.10, math.sin(a) * 0.10, h * 0.28)),
            Vector((math.cos(a + 0.18) * 0.20, math.sin(a + 0.18) * 0.20, h * 0.56)),
            Vector((math.cos(a - 0.08) * 0.28, math.sin(a - 0.08) * 0.28, h * 0.80)),
            Vector((math.cos(a + 0.05) * 0.34, math.sin(a + 0.05) * 0.34, h)),
        ]
        b.add_tube(pts, [0.034 if stage == 2 else 0.018, 0.024, 0.017, 0.011, 0.005], sides=8, uv2_x=1.0, max_h=max_h)

        # Lateral twigs + tertiary shoots
        twigs = 4 if stage == 1 else 8
        for tw in range(twigs):
            t_frac = 0.22 + 0.74 * (tw / max(1, twigs - 1))
            idx = min(3, int(t_frac * 4))
            origin = pts[idx].lerp(pts[idx + 1], t_frac * 4 - idx)
            ta = a + (1 if tw % 2 == 0 else -1) * rng.uniform(0.55, 1.35)
            tl = rng.uniform(0.20, 0.40) * (0.65 if stage == 1 else 1.0)
            t_mid = origin + Vector((math.cos(ta) * tl * 0.52, math.sin(ta) * tl * 0.52, tl * 0.24))
            t_end = origin + Vector((math.cos(ta) * tl, math.sin(ta) * tl, tl * rng.uniform(0.15, 0.52)))
            b.add_tube([origin, t_mid, t_end], [0.011, 0.007, 0.003], sides=6, uv2_x=1.0, max_h=max_h)

            # Dense veined shrub leaves along twig
            n_leaves = 3 if stage == 1 else 5
            for lf in range(n_leaves):
                lf_pos = origin.lerp(t_end, 0.22 + 0.74 * (lf / max(1, n_leaves - 1)))
                la = ta + rng.uniform(-0.95, 0.95)
                ldir = Vector((math.cos(la), math.sin(la), rng.uniform(-0.18, 0.42))).normalized()
                llen = rng.uniform(0.12, 0.20)
                b.add_textured_card(
                    base=lf_pos,
                    direction=ldir,
                    up_hint=Vector((0.0, 0.0, 1.0)),
                    length=llen,
                    half_width=llen * 0.50,
                    long_segs=5,
                    across_segs=3,
                    camber=0.10,
                    midrib_fold=0.12,
                    droop=0.15,
                    roll=rng.uniform(-0.35, 0.35),
                    uv2_x=0.0,
                    max_h=max_h,
                )

            # Inflated translucent seed bladders in stage 2
            if stage == 2 and tw % 2 == 1:
                pod_center = t_end - Vector((0.0, 0.0, 0.065))
                b.add_tube([t_end, pod_center + Vector((0, 0, 0.045))], [0.0025, 0.0018], sides=4, uv2_x=1.0, max_h=max_h)
                b.add_ovoid(pod_center, rx=0.042, ry=0.042, rz=0.062, uv2_x=2.0, max_h=max_h)

    b.finish_and_export(OUT_DIR / "bladder_gourd_shrub" / f"stage{stage}.glb")


def build_cleft_ear_herb(stage: int):
    rng = random.Random(3300 + stage)
    b = MeshBuilder(f"cleft_ear_herb_s{stage}")
    leaves = 4 if stage == 1 else 9
    max_h = 0.18
    for i in range(leaves):
        ang = (i / leaves) * math.tau + rng.uniform(-0.22, 0.22)
        l = (0.09 if stage == 1 else 0.14) * rng.uniform(0.82, 1.18)
        h = rng.uniform(0.05, 0.12)
        pet_top = Vector((math.cos(ang) * l * 0.35, math.sin(ang) * l * 0.35, h))
        b.add_tube([Vector((0, 0, 0)), pet_top * 0.5 + Vector((0, 0, 0.02)), pet_top], [0.004, 0.003, 0.002], sides=4, uv2_x=1.0, max_h=max_h)
        ldir = Vector((math.cos(ang), math.sin(ang), rng.uniform(-0.12, 0.18))).normalized()
        b.add_textured_card(
            base=pet_top,
            direction=ldir,
            up_hint=Vector((0.0, 0.0, 1.0)),
            length=l,
            half_width=l * 0.55,
            long_segs=5,
            across_segs=4,
            camber=0.08,
            midrib_fold=0.10,
            droop=0.16,
            roll=rng.uniform(-0.18, 0.18),
            uv2_x=0.0,
            max_h=max_h,
        )
    if stage == 2:
        for f in range(3):
            fa = f * 2.1 + 0.5
            b.add_ovoid(Vector((math.cos(fa) * 0.05, math.sin(fa) * 0.05, 0.032)), 0.015, 0.015, 0.022, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "cleft_ear_herb" / f"stage{stage}.glb")


def build_wire_stitch_runner(stage: int):
    rng = random.Random(4400 + stage)
    b = MeshBuilder(f"wire_stitch_runner_s{stage}")
    runners = 2 if stage == 1 else 4
    max_h = 0.12
    for r in range(runners):
        ang = (r / runners) * math.tau + rng.uniform(-0.2, 0.2)
        nodes = 5 if stage == 1 else 9
        pts = [Vector((0.0, 0.0, 0.008))]
        rads = [0.0055]
        for n in range(1, nodes + 1):
            t = n / nodes
            a_step = ang + math.sin(n * 0.9 + r) * 0.28
            dist = n * 0.048
            pts.append(Vector((math.cos(a_step) * dist, math.sin(a_step) * dist, 0.012 + 0.005 * math.sin(n * 0.7))))
            rads.append(max(0.0014, 0.0055 * (1.0 - 0.74 * t)))
        b.add_tube(pts, rads, sides=6, uv2_x=1.0, max_h=max_h)

        for n in range(2, len(pts) - 1, 2):
            node_p = pts[n]
            b.add_ovoid(node_p, 0.007, 0.007, 0.006, uv2_x=1.0, max_h=max_h)
            tan = (pts[n] - pts[n - 1]).normalized()
            side = Vector((-tan.y, tan.x, 0.0)).normalized()
            for sign in (-1.0, 1.0):
                ldir = (side * sign + tan * 0.25 + Vector((0, 0, 0.22))).normalized()
                b.add_textured_card(
                    base=node_p + side * (sign * 0.008) + Vector((0, 0, 0.004)),
                    direction=ldir,
                    up_hint=Vector((0.0, 0.0, 1.0)),
                    length=0.052,
                    half_width=0.026,
                    long_segs=4,
                    across_segs=3,
                    camber=0.08,
                    midrib_fold=0.10,
                    droop=0.10,
                    uv2_x=0.0,
                    max_h=max_h,
                )
    b.finish_and_export(OUT_DIR / "wire_stitch_runner" / f"stage{stage}.glb")


def build_calcifying_drip_moss(stage: int):
    rng = random.Random(5500 + stage)
    b = MeshBuilder(f"calcifying_drip_moss_s{stage}")
    domes = 3 if stage == 1 else 7
    max_h = 0.12
    for d in range(domes):
        rad = (0.065 if d == 0 else rng.uniform(0.035, 0.060)) * (0.72 if stage == 1 else 1.0)
        ox = 0.0 if d == 0 else math.cos(d * 1.1) * rad * 1.4
        oy = 0.0 if d == 0 else math.sin(d * 1.1) * rad * 1.4
        # Hemispherical moss cushion dome mapped smoothly to seamless Flow moss texture
        start_idx = len(b.verts)
        stacks, slices = 6, 12
        for i in range(stacks + 1):
            phi = (math.pi * 0.5) * (i / stacks)
            for j in range(slices + 1):
                th = math.tau * (j / slices)
                r_ring = math.sin(phi) * rad
                px = ox + math.cos(th) * r_ring
                py = oy + math.sin(th) * r_ring
                pz = math.cos(phi) * rad * 0.55
                b.verts.append(Vector((px, py, pz)))
                b.uv1.append((px * 4.5 + 0.5, py * 4.5 + 0.5))
                b.uv2.append((0.0, min(1.0, pz / max_h)))
        cols = slices + 1
        for i in range(stacks):
            for j in range(slices):
                a = start_idx + i * cols + j
                c = a + cols
                b.faces.append((a, a + 1, c + 1, c))
    b.finish_and_export(OUT_DIR / "calcifying_drip_moss" / f"stage{stage}.glb")


def build_pulsing_mycelial_slime(stage: int):
    rng = random.Random(6600 + stage)
    b = MeshBuilder(f"pulsing_mycelial_vein_slime_s{stage}")
    branches = 5 if stage == 1 else 9
    max_h = 0.05
    for k in range(branches):
        ang = (k / branches) * math.tau + rng.uniform(-0.2, 0.2)
        segs = 5 if stage == 1 else 8
        pts = [Vector((0.0, 0.0, 0.008))]
        rads = [0.014]
        for s in range(1, segs + 1):
            t = s / segs
            ang += rng.uniform(-0.35, 0.35)
            d = t * (0.16 if stage == 1 else 0.28)
            pts.append(Vector((math.cos(ang) * d, math.sin(ang) * d, 0.007)))
            rads.append(0.013 * (1.0 - 0.72 * t))
        b.add_tube(pts, rads, sides=5, uv2_x=2.0, max_h=max_h)
    b.finish_and_export(OUT_DIR / "pulsing_mycelial_vein_slime" / f"stage{stage}.glb")


def build_ribbon_vein_current_weed(stage: int):
    rng = random.Random(7700 + stage)
    b = MeshBuilder(f"ribbon_vein_current_weed_s{stage}")
    b.add_ovoid(Vector((0.0, 0.0, 0.012)), 0.032, 0.032, 0.014, uv2_x=1.0, max_h=0.55)
    ribbons = 4 if stage == 1 else 9
    max_h = 0.55
    for i in range(ribbons):
        ang = (i / ribbons) * math.tau + rng.uniform(-0.2, 0.2)
        l = (0.28 if stage == 1 else 0.50) * rng.uniform(0.82, 1.15)
        d = Vector((math.cos(ang) * 0.28, math.sin(ang) * 0.28, 0.96)).normalized()
        b.add_textured_card(
            base=Vector((math.cos(ang) * 0.015, math.sin(ang) * 0.015, 0.01)),
            direction=d,
            up_hint=Vector((math.cos(ang), math.sin(ang), 0.3)).normalized(),
            length=l,
            half_width=l * 0.14,
            long_segs=10,
            across_segs=3,
            camber=0.08,
            midrib_fold=0.06,
            droop=0.14,
            roll=rng.uniform(-0.4, 0.4),
            uv2_x=0.0,
            max_h=max_h,
            tip_taper=0.82,
        )
    b.finish_and_export(OUT_DIR / "ribbon_vein_current_weed" / f"stage{stage}.glb")


def build_coin_pelt_floating_mat(stage: int):
    rng = random.Random(8800 + stage)
    b = MeshBuilder(f"coin_pelt_floating_mat_s{stage}")
    pads = 4 if stage == 1 else 11
    max_h = 0.12
    for i in range(pads):
        r_off = 0.0 if i == 0 else rng.uniform(0.05, 0.18 if stage == 1 else 0.26)
        ang = (i / max(1, pads - 1)) * math.tau + rng.uniform(-0.2, 0.2)
        cx = math.cos(ang) * r_off
        cy = math.sin(ang) * r_off
        pad_r = rng.uniform(0.055, 0.095) * (0.82 if stage == 1 else 1.0)
        pz = 0.17 + (i % 3) * 0.004

        # Slightly cupped floating coin pad mapped 1:1 to coin_pelt_floating_mat/albedo_alpha.png
        start_idx = len(b.verts)
        grid = 6
        for iy in range(grid + 1):
            v = iy / grid
            for ix in range(grid + 1):
                u = ix / grid
                dx = (u - 0.5) * 2.0 * pad_r
                dy = (v - 0.5) * 2.0 * pad_r
                dist_norm = min(1.0, math.sqrt((u - 0.5) ** 2 + (v - 0.5) ** 2) * 2.0)
                cup = 0.008 * (dist_norm ** 2)
                b.verts.append(Vector((cx + dx, cy + dy, pz + cup)))
                b.uv1.append((u, v))
                b.uv2.append((0.0, 0.25))
        cols = grid + 1
        for iy in range(grid):
            for ix in range(grid):
                a = start_idx + iy * cols + ix
                b.faces.append((a, a + 1, a + cols + 1, a + cols))

        # Feathery dangling underwater root threads
        for rt in range(2 if stage == 1 else 3):
            rx = cx + rng.uniform(-pad_r * 0.4, pad_r * 0.4)
            ry = cy + rng.uniform(-pad_r * 0.4, pad_r * 0.4)
            rlen = rng.uniform(0.08, 0.16)
            b.add_tube(
                [Vector((rx, ry, pz)), Vector((rx + 0.01, ry - 0.01, pz - rlen * 0.5)), Vector((rx - 0.01, ry + 0.01, pz - rlen))],
                [0.0028, 0.0018, 0.0008],
                sides=4,
                uv2_x=1.0,
                max_h=max_h,
            )
    b.finish_and_export(OUT_DIR / "coin_pelt_floating_mat" / f"stage{stage}.glb")


def build_wave1_fauna():
    # 1. Pebble-Back Shredder (squat pebble-encrusted isopod/beetle carapace + 6 legs + barbels)
    b = MeshBuilder("pebble_back_shredder")
    b.add_ovoid(Vector((0.0, 0.0, 0.20)), 0.34, 0.46, 0.20, uv2_x=1.0, max_h=0.5)
    rng = random.Random(901)
    for _ in range(14):
        px = rng.uniform(-0.20, 0.20)
        py = rng.uniform(-0.28, 0.28)
        b.add_ovoid(Vector((px, py, 0.36 - 0.3 * (px * px + py * py))), rng.uniform(0.05, 0.09), rng.uniform(0.05, 0.09), 0.055, uv2_x=1.0, max_h=0.5)
    for side in (-1.0, 1.0):
        for l in range(3):
            ly = -0.20 + l * 0.20
            b.add_tube([Vector((side * 0.24, ly, 0.14)), Vector((side * 0.42, ly, 0.08)), Vector((side * 0.46, ly, 0.0))], [0.03, 0.022, 0.01], sides=4, uv2_x=1.0)
        b.add_tube([Vector((side * 0.10, -0.42, 0.14)), Vector((side * 0.18, -0.58, 0.10))], [0.018, 0.006], sides=4, uv2_x=1.0)
    b.finish_and_export(OUT_DIR / "pebble_back_shredder" / "model.glb")

    # 2. Lichen-Fringe Grazer (flat suction-bellied bark-clinger with serrated lichen-fringe skirt)
    b = MeshBuilder("lichen_fringe_grazer")
    b.add_ovoid(Vector((0.0, 0.0, 0.12)), 0.42, 0.50, 0.11, uv2_x=1.0, max_h=0.3)
    for k in range(12):
        ang = (k / 12.0) * math.tau
        b.add_ovoid(Vector((math.cos(ang) * 0.40, math.sin(ang) * 0.48, 0.08)), 0.09, 0.06, 0.03, uv2_x=1.0)
    for side in (-1.0, 1.0):
        b.add_tube([Vector((side * 0.12, -0.46, 0.12)), Vector((side * 0.24, -0.64, 0.18))], [0.015, 0.005], sides=4, uv2_x=1.0)
    b.finish_and_export(OUT_DIR / "lichen_fringe_grazer" / "model.glb")

    # 3. Caddis-Masonry Shredder (lumpy pebble-and-shell mosaic case + protruding larval head/legs)
    b = MeshBuilder("caddis_masonry_shredder")
    b.add_tube([Vector((0.0, 0.42, 0.14)), Vector((0.0, 0.0, 0.15)), Vector((0.0, -0.34, 0.14))], [0.11, 0.15, 0.18], sides=8, uv2_x=1.0)
    rng = random.Random(903)
    for _ in range(22):
        ang = rng.uniform(0.0, math.tau)
        py = rng.uniform(-0.30, 0.38)
        rad = 0.14 - 0.08 * py
        b.add_ovoid(Vector((math.cos(ang) * rad, py, 0.14 + math.sin(ang) * rad)), 0.065, 0.075, 0.055, uv2_x=1.0)
    # Larval head + 4 front grasping legs
    b.add_ovoid(Vector((0.0, -0.44, 0.14)), 0.09, 0.11, 0.08, uv2_x=1.0)
    for side in (-1.0, 1.0):
        for l in range(2):
            b.add_tube([Vector((side * 0.08, -0.36 - l * 0.08, 0.12)), Vector((side * 0.22, -0.42 - l * 0.08, 0.02))], [0.02, 0.008], sides=4, uv2_x=1.0)
    b.finish_and_export(OUT_DIR / "caddis_masonry_shredder" / "model.glb")


if __name__ == "__main__":
    for st in (1, 2):
        build_silt_umbrella_fern(st)
        build_bladder_gourd_shrub(st)
        build_cleft_ear_herb(st)
        build_wire_stitch_runner(st)
        build_calcifying_drip_moss(st)
        build_ribbon_vein_current_weed(st)
        build_coin_pelt_floating_mat(st)
    build_wave1_fauna()
    print("All 13 Wave 1 species GLBs exported successfully!")
