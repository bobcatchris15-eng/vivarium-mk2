import math
import random
from pathlib import Path
import bpy
from mathutils import Vector

ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "src" / "RenderClient" / "assets" / "models" / "pilot"
OUT_DIR.mkdir(parents=True, exist_ok=True)


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def export_glb(obj, filepath: Path):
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


class SprigMeshBuilder:
    def __init__(self, name: str):
        self.name = name
        self.verts: list[Vector] = []
        self.faces: list[tuple[int, int, int, int]] = []
        self.uv1: list[tuple[float, float]] = []
        self.uv2: list[tuple[float, float]] = []

    def add_tube(self, pts: list[Vector], radii: list[float], sides: int = 5, uv2_x: float = 1.0):
        n_pts = len(pts)
        start_idx = len(self.verts)
        max_dist = max(1e-4, max(p.length for p in pts))
        for i in range(n_pts):
            p = pts[i]
            if i == 0:
                tan = (pts[1] - pts[0]).normalized()
            elif i == n_pts - 1:
                tan = (pts[-1] - pts[-2]).normalized()
            else:
                tan = (pts[i + 1] - pts[i - 1]).normalized()
            if tan.length < 1e-6:
                tan = Vector((0.0, -1.0, 0.0))
            ref = Vector((0.0, 0.0, 1.0)) if abs(tan.z) < 0.92 else Vector((1.0, 0.0, 0.0))
            u_ax = ref.cross(tan).normalized()
            v_ax = tan.cross(u_ax).normalized()
            r = radii[i]
            v_coord = i / max(1, n_pts - 1)
            tip_t = min(1.0, p.length / max(0.85, max_dist))
            for s in range(sides):
                ang = (s / sides) * math.tau
                pos = p + (u_ax * math.cos(ang) + v_ax * math.sin(ang)) * r
                self.verts.append(pos)
                self.uv1.append((s / sides, v_coord))
                self.uv2.append((uv2_x, tip_t * 0.65))
        for i in range(n_pts - 1):
            for s in range(sides):
                s_next = (s + 1) % sides
                a = start_idx + i * sides + s
                b = start_idx + i * sides + s_next
                c = start_idx + (i + 1) * sides + s_next
                d = start_idx + (i + 1) * sides + s
                self.faces.append((a, b, c, d))

    def add_blade(
        self,
        base: Vector,
        direction: Vector,
        up_hint: Vector,
        length: float,
        half_width: float,
        long_segs: int = 3,
        across_segs: int = 2,
        camber: float = 0.14,
        midrib_fold: float = 0.14,
        droop: float = 0.10,
        outline: str = "ovate",
        uv2_x: float = 0.0,
        max_reach: float = 1.0,
    ):
        d = direction.normalized()
        side = d.cross(up_hint)
        if side.length < 1e-5:
            side = d.cross(Vector((1.0, 0.0, 0.0)))
        side.normalize()
        up = side.cross(d).normalized()
        if up.dot(up_hint) < 0:
            up = -up

        start_idx = len(self.verts)
        cols = across_segs + 1
        rows = long_segs + 1

        for r in range(rows):
            v = r / long_segs
            if outline == "needle":
                env = max(0.15, math.sin(math.pi * (0.08 + 0.88 * v)) ** 0.55) * (1.0 - 0.35 * (v ** 3))
            elif outline == "lanceolate":
                env = math.sin(math.pi * (0.04 + 0.94 * v)) ** 0.72 * (1.0 - 0.32 * v)
            elif outline == "cordate":
                env = math.sin(math.pi * (0.02 + 0.96 * v)) ** 0.55 * (1.15 - 0.30 * v)
            else:  # ovate
                env = math.sin(math.pi * (0.03 + 0.95 * v)) ** 0.68

            arch = camber * length * math.sin(math.pi * v) - droop * length * (v * v)
            center = base + d * (length * v) + up * arch

            for c in range(cols):
                u = c / across_segs
                x_norm = (u - 0.5) * 2.0  # -1..1
                v_fold = midrib_fold * half_width * abs(x_norm) * math.sin(math.pi * v)
                cup = 0.05 * half_width * (x_norm * x_norm) * math.sin(math.pi * v)
                pos = center + side * (x_norm * half_width * env) + up * (v_fold - cup)
                tip_t = min(1.0, pos.length / max(0.5, max_reach))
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

    def add_cone(self, center: Vector, rx: float, ry: float, rz: float):
        # Small ovoid 6x5 cone accent (UV2.x = 0.5)
        start_idx = len(self.verts)
        stacks, slices = 4, 6
        for i in range(stacks + 1):
            phi = math.pi * i / stacks
            v = i / stacks
            for j in range(slices):
                theta = math.tau * j / slices
                x = math.sin(phi) * math.cos(theta) * rx
                y = math.sin(phi) * math.sin(theta) * ry
                z = math.cos(phi) * rz
                pos = center + Vector((x, y, z))
                self.verts.append(pos)
                self.uv1.append((j / slices, v))
                self.uv2.append((0.5, min(1.0, pos.length)))
        for i in range(stacks):
            for j in range(slices):
                jn = (j + 1) % slices
                a = start_idx + i * slices + j
                b = start_idx + i * slices + jn
                c = start_idx + (i + 1) * slices + jn
                d = start_idx + (i + 1) * slices + j
                self.faces.append((a, b, c, d))

    def finish_and_export(self):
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
        tri_count = sum(max(1, len(p.vertices) - 2) for p in mesh.polygons)
        out_path = OUT_DIR / f"{self.name}.glb"
        export_glb(obj, out_path)
        print(f"Built '{self.name}': {len(self.verts)} verts, {tri_count} tris -> {out_path.name}")


def eval_pts(pts: list[Vector], t: float) -> Vector:
    scaled = max(0.0, min(1.0, t)) * (len(pts) - 1)
    i = min(len(pts) - 2, int(scaled))
    return pts[i].lerp(pts[i + 1], scaled - i)


def build_hemlock_sprig():
    rng = random.Random(101)
    b = SprigMeshBuilder("pilot_sprig_conifer_hemlock")
    main_pts = [
        Vector((0.0, 0.0, 0.0)),
        Vector((0.02, -0.32, 0.04)),
        Vector((-0.01, -0.66, 0.03)),
        Vector((0.01, -0.96, -0.04)),
    ]
    b.add_tube(main_pts, [0.013, 0.010, 0.006, 0.0025], sides=5)

    # Two lateral feathery forklets
    forks = [
        [eval_pts(main_pts, 0.30), Vector((0.18, -0.48, 0.02)), Vector((0.36, -0.72, -0.03))],
        [eval_pts(main_pts, 0.45), Vector((-0.19, -0.62, 0.02)), Vector((-0.34, -0.84, -0.02))],
    ]
    for fpts in forks:
        b.add_tube(fpts, [0.007, 0.0045, 0.002], sides=4)

    all_twigs = [(main_pts, 18, 0.16), (forks[0], 9, 0.13), (forks[1], 9, 0.13)]
    for tpts, pairs, nlen in all_twigs:
        for i in range(pairs):
            t = 0.08 + 0.88 * (i / max(1, pairs - 1))
            base = eval_pts(tpts, t)
            tan = (eval_pts(tpts, min(1.0, t + 0.06)) - eval_pts(tpts, max(0.0, t - 0.06))).normalized()
            side = tan.cross(Vector((0.0, 0.0, 1.0))).normalized()
            for sign in (-1.0, 1.0):
                ndir = (tan * 0.58 + side * (sign * 0.82) + Vector((0.0, 0.0, rng.uniform(-0.14, 0.18)))).normalized()
                l = nlen * (0.72 + 0.35 * math.sin(t * math.pi)) * rng.uniform(0.85, 1.15)
                b.add_blade(
                    base=base,
                    direction=ndir,
                    up_hint=Vector((0.0, 0.0, 1.0)),
                    length=l,
                    half_width=l * 0.22,
                    long_segs=2,
                    across_segs=2,
                    camber=0.14,
                    midrib_fold=0.12,
                    droop=0.12,
                    outline="needle",
                    max_reach=1.05,
                )
    b.finish_and_export()


def build_spruce_sprig():
    rng = random.Random(202)
    b = SprigMeshBuilder("pilot_sprig_conifer_spruce")
    main_pts = [
        Vector((0.0, 0.0, 0.0)),
        Vector((0.0, -0.34, 0.05)),
        Vector((0.01, -0.68, 0.08)),
        Vector((0.0, -0.96, 0.05)),
    ]
    b.add_tube(main_pts, [0.015, 0.011, 0.007, 0.003], sides=5)
    forks = [
        [eval_pts(main_pts, 0.36), Vector((0.16, -0.52, 0.07)), Vector((0.30, -0.74, 0.06))],
        [eval_pts(main_pts, 0.42), Vector((-0.16, -0.56, 0.07)), Vector((-0.30, -0.78, 0.05))],
    ]
    for fpts in forks:
        b.add_tube(fpts, [0.008, 0.005, 0.002], sides=4)

    # Hanging spruce cone accent
    b.add_cone(Vector((0.04, -0.22, -0.05)), rx=0.026, ry=0.026, rz=0.055)

    for tpts, count, nlen in [(main_pts, 26, 0.14), (forks[0], 12, 0.11), (forks[1], 12, 0.11)]:
        for i in range(count):
            t = 0.08 + 0.88 * (i / max(1, count - 1))
            base = eval_pts(tpts, t)
            tan = (eval_pts(tpts, min(1.0, t + 0.06)) - eval_pts(tpts, max(0.0, t - 0.06))).normalized()
            side = tan.cross(Vector((0.0, 0.0, 1.0))).normalized()
            up = side.cross(tan).normalized()
            ang = i * 2.39996 + rng.uniform(-0.2, 0.2)
            radial = (side * math.cos(ang) + up * (0.45 + 0.55 * math.sin(ang))).normalized()
            ndir = (tan * 0.68 + radial * 0.74).normalized()
            l = nlen * (0.78 + 0.28 * math.sin(t * math.pi)) * rng.uniform(0.85, 1.12)
            b.add_blade(
                base=base,
                direction=ndir,
                up_hint=up,
                length=l,
                half_width=l * 0.15,
                long_segs=2,
                across_segs=2,
                camber=0.08,
                midrib_fold=0.18,
                droop=0.04,
                outline="needle",
                max_reach=1.0,
            )
    b.finish_and_export()


def build_broadleaf_sprig():
    rng = random.Random(303)
    b = SprigMeshBuilder("pilot_sprig_broadleaf")
    main_pts = [
        Vector((0.0, 0.0, 0.0)),
        Vector((0.02, -0.28, 0.05)),
        Vector((-0.02, -0.58, 0.07)),
        Vector((0.01, -0.88, 0.04)),
    ]
    b.add_tube(main_pts, [0.014, 0.010, 0.006, 0.0025], sides=5)
    forks = [
        [eval_pts(main_pts, 0.34), Vector((0.20, -0.45, 0.07)), Vector((0.36, -0.66, 0.04))],
        [eval_pts(main_pts, 0.52), Vector((-0.21, -0.62, 0.08)), Vector((-0.35, -0.80, 0.05))],
    ]
    for fpts in forks:
        b.add_tube(fpts, [0.008, 0.005, 0.002], sides=4)

    def place_leaf(base: Vector, dir_v: Vector, l: float, w: float):
        up_h = Vector((rng.uniform(-0.18, 0.18), rng.uniform(-0.12, 0.12), 1.0)).normalized()
        b.add_blade(
            base=base,
            direction=dir_v,
            up_hint=up_h,
            length=l,
            half_width=w,
            long_segs=3,
            across_segs=2,
            camber=0.16,
            midrib_fold=0.18,
            droop=0.14,
            outline="ovate",
            max_reach=1.05,
        )

    for i in range(9):
        t = 0.18 + 0.78 * (i / 8.0)
        base = eval_pts(main_pts, t)
        sign = 1.0 if i % 2 == 0 else -1.0
        dir_v = Vector((sign * rng.uniform(0.55, 0.90), -rng.uniform(0.45, 0.80), rng.uniform(0.05, 0.30))).normalized()
        l = rng.uniform(0.22, 0.30) * (1.05 - 0.25 * t)
        place_leaf(base, dir_v, l, l * rng.uniform(0.38, 0.48))

    # Terminal tip leaf
    place_leaf(main_pts[-1], Vector((0.02, -0.95, 0.10)), 0.26, 0.11)

    for fpts in forks:
        for i in range(4):
            t = 0.25 + 0.72 * (i / 3.0)
            base = eval_pts(fpts, t)
            tan = (eval_pts(fpts, min(1.0, t + 0.1)) - eval_pts(fpts, max(0.0, t - 0.1))).normalized()
            side = tan.cross(Vector((0.0, 0.0, 1.0))).normalized()
            sign = 1.0 if i % 2 == 0 else -1.0
            dir_v = (tan * 0.60 + side * (sign * 0.75) + Vector((0.0, 0.0, 0.18))).normalized()
            l = rng.uniform(0.19, 0.26)
            place_leaf(base, dir_v, l, l * 0.42)

    b.finish_and_export()


def build_weeping_sprig():
    rng = random.Random(404)
    b = SprigMeshBuilder("pilot_sprig_weeping")
    # Arch outward along -Y then cascade steeply downward (-Z in Blender -> -Y in Godot)
    main_pts = [
        Vector((0.0, 0.0, 0.0)),
        Vector((0.02, -0.22, 0.04)),
        Vector((-0.01, -0.36, -0.18)),
        Vector((0.02, -0.40, -0.52)),
        Vector((-0.01, -0.42, -0.88)),
    ]
    b.add_tube(main_pts, [0.010, 0.007, 0.005, 0.003, 0.0018], sides=5)

    for i in range(24):
        t = 0.10 + 0.88 * (i / 23.0)
        base = eval_pts(main_pts, t)
        tan = (eval_pts(main_pts, min(1.0, t + 0.06)) - eval_pts(main_pts, max(0.0, t - 0.06))).normalized()
        side = tan.cross(Vector((0.0, 1.0, 0.0)))
        if side.length < 1e-4:
            side = Vector((1.0, 0.0, 0.0))
        side.normalize()
        sign = 1.0 if i % 2 == 0 else -1.0
        dir_v = (tan * 0.72 + side * (sign * 0.55) + Vector((0.0, -0.22, -0.25))).normalized()
        l = rng.uniform(0.18, 0.26)
        b.add_blade(
            base=base,
            direction=dir_v,
            up_hint=Vector((0.0, -1.0, 0.4)).normalized(),
            length=l,
            half_width=l * 0.14,
            long_segs=3,
            across_segs=2,
            camber=0.10,
            midrib_fold=0.14,
            droop=0.16,
            outline="lanceolate",
            max_reach=1.05,
        )
    b.finish_and_export()


def build_rosette_frond_sprig():
    rng = random.Random(505)
    b = SprigMeshBuilder("pilot_sprig_rosette_frond")
    rachis = [
        Vector((0.0, 0.0, 0.0)),
        Vector((0.0, -0.34, 0.08)),
        Vector((0.0, -0.68, 0.06)),
        Vector((0.0, -0.98, -0.06)),
    ]
    b.add_tube(rachis, [0.016, 0.012, 0.007, 0.003], sides=5)

    pairs = 12
    for i in range(pairs):
        t = 0.10 + 0.86 * (i / (pairs - 1))
        base = eval_pts(rachis, t)
        tan = (eval_pts(rachis, min(1.0, t + 0.05)) - eval_pts(rachis, max(0.0, t - 0.05))).normalized()
        side = Vector((1.0, 0.0, 0.0))
        l = 0.30 * (0.38 + 0.72 * math.sin(math.pi * t) ** 0.7) * rng.uniform(0.92, 1.08)
        for sign in (-1.0, 1.0):
            # V-trough upward cant
            dir_v = (tan * 0.38 + side * (sign * 0.86) + Vector((0.0, 0.0, 0.26))).normalized()
            b.add_blade(
                base=base,
                direction=dir_v,
                up_hint=Vector((-sign * 0.22, 0.0, 1.0)).normalized(),
                length=l,
                half_width=l * 0.16,
                long_segs=3,
                across_segs=2,
                camber=0.12,
                midrib_fold=0.22,
                droop=0.10,
                outline="lanceolate",
                max_reach=1.05,
            )
    b.finish_and_export()


if __name__ == "__main__":
    build_hemlock_sprig()
    build_spruce_sprig()
    build_broadleaf_sprig()
    build_weeping_sprig()
    build_rosette_frond_sprig()
