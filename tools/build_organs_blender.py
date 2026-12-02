import json
import math
import struct
from pathlib import Path
import bpy
import bmesh
from mathutils import Vector, noise

ROOT = Path(__file__).resolve().parent.parent
LAYOUT_PATH = ROOT / "data" / "vivarium_layout.json"
OUT_ORGANS = ROOT / "src" / "RenderClient" / "assets" / "models" / "organs"
OUT_FAUNA = ROOT / "src" / "RenderClient" / "assets" / "models" / "fauna"
OUT_HARDSCAPE = ROOT / "src" / "RenderClient" / "assets" / "models" / "hardscape"

for d in (OUT_ORGANS, OUT_FAUNA, OUT_HARDSCAPE):
    d.mkdir(parents=True, exist_ok=True)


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


def save_vat_and_thickness(name: str, stage_positions: list[list[Vector]]):
    num_verts = len(stage_positions[0])
    num_stages = len(stage_positions)

    flat_floats = []
    vmin = [1e9, 1e9, 1e9]
    vmax = [-1e9, -1e9, -1e9]
    for s in range(num_stages):
        for v in range(num_verts):
            p = stage_positions[s][v]
            gx, gy, gz = p.x, p.z, -p.y
            flat_floats.extend((gx, gy, gz))
            vmin[0] = min(vmin[0], gx); vmin[1] = min(vmin[1], gy); vmin[2] = min(vmin[2], gz)
            vmax[0] = max(vmax[0], gx); vmax[1] = max(vmax[1], gy); vmax[2] = max(vmax[2], gz)

    (OUT_ORGANS / f"{name}_vat_pos.bin").write_bytes(struct.pack(f"<{len(flat_floats)}f", *flat_floats))
    meta = {"width": num_verts, "height": num_stages, "format": "Rgbf", "min": vmin, "max": vmax}
    (OUT_ORGANS / f"{name}_vat_meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")

    tex_size = 64
    img = bpy.data.images.new(f"{name}_thickness", width=tex_size, height=tex_size, alpha=False)
    pixels = [0.0] * (tex_size * tex_size * 4)
    for y in range(tex_size):
        v = y / (tex_size - 1)
        for x in range(tex_size):
            u = x / (tex_size - 1)
            center_dist = abs(u - 0.5) * 2.0
            midrib = math.exp(-center_dist * center_dist * 30.0) * (1.0 - v * 0.35)
            vein_phase = abs(math.sin((v * 8.5 - center_dist * 3.4) * math.pi))
            sec_vein = math.pow(max(0.0, 1.0 - vein_phase * 3.8), 2.0) * (1.0 - center_dist * 0.65)
            vein_mask = min(1.0, midrib + sec_vein * 0.7)
            thickness = min(1.0, 0.14 + 0.38 * (1.0 - v) + 0.40 * vein_mask)
            idx = (y * tex_size + x) * 4
            pixels[idx] = thickness
            pixels[idx + 1] = vein_mask
            pixels[idx + 2] = max(0.0, 1.0 - center_dist)
            pixels[idx + 3] = 1.0
    img.pixels = pixels
    img.filepath_raw = str(OUT_ORGANS / f"{name}_thickness.png")
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def build_multi_part_organ(name: str, part_specs: list):
    """
    Combines multiple quad-grid parts (identical vertex order across 4 stages) into one organ GLB + VAT.
    Each part_spec = (cols, rows, pos_fn(stage, u, v), closed_u: bool)
    """
    clear_scene()
    stage_positions = [[] for _ in range(4)]
    uv1 = []
    uv_tip_t = []
    faces = []
    vert_offset = 0

    for cols, rows, pos_fn, closed_u in part_specs:
        for s in range(4):
            for r in range(rows):
                v = r / max(1, rows - 1)
                for c in range(cols):
                    u = c / max(1, cols - 1)
                    stage_positions[s].append(pos_fn(s, u, v))
                    if s == 0:
                        uv1.append((u, v))
                        uv_tip_t.append(v)

        for r in range(rows - 1):
            for c in range(cols - 1):
                a = vert_offset + r * cols + c
                b = a + 1
                d = vert_offset + (r + 1) * cols + c
                e = d + 1
                faces.append((a, b, e, d))
        vert_offset += cols * rows

    num_verts = len(stage_positions[0])
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([stage_positions[2][i] for i in range(num_verts)], [], faces)
    for p in mesh.polygons:
        p.use_smooth = True
    mesh.update()

    uv_layer1 = mesh.uv_layers.new(name="UVMap")
    uv_layer2 = mesh.uv_layers.new(name="GrowthUV")
    for poly in mesh.polygons:
        for li in poly.loop_indices:
            vid = mesh.loops[li].vertex_index
            uv_layer1.data[li].uv = uv1[vid]
            uv_layer2.data[li].uv = ((vid + 0.5) / num_verts, uv_tip_t[vid])

    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    export_glb(obj, OUT_ORGANS / f"{name}.glb")
    save_vat_and_thickness(name, stage_positions)
    print(f"Built refined organ '{name}' ({num_verts} verts, 4 VAT stages)")


# --- 1. Resin-Strangler Frond (13x20 ribbed arched blade with petiole & acuminate drip-tip) ---
def frond_pos(stage: int, u: float, v: float) -> Vector:
    s = (u - 0.5) * 2.0  # -1..1
    # Slender petiole (v < 0.16), broad asymmetric lamina, acuminate drip-tip (v -> 1)
    petiole = math.exp(-((v - 0.08) ** 2) / 0.008) * 0.04
    lamina = math.sin(max(0.0, (v - 0.10) / 0.90) * math.pi) ** 0.72
    scallop = 1.0 + 0.08 * math.sin(v * 28.0)
    width = (petiole + lamina * 0.62 * scallop) * (1.0 - 0.35 * (v ** 3))
    rib_crease = 0.035 * math.sin(abs(s) * 14.0) * lamina

    if stage == 0:  # Tight circinate vernation spiral bud
        ang = v * math.pi * 2.8
        r = 0.16 * (1.0 - 0.62 * v)
        return Vector((s * width * 0.15, r * math.sin(ang), 0.12 + r * (1.0 - math.cos(ang)) + v * 0.10))
    elif stage == 1:  # Graceful unrolling
        curl_t = max(0.0, v - 0.52) * 2.1
        return Vector((
            s * width * 0.62,
            v * 0.68 - 0.14 * math.sin(curl_t * math.pi),
            0.22 * math.sin(v * math.pi * 0.85) + 0.05 * abs(s)
        ))
    elif stage == 2:  # Mature arched veined frond with midrib channel & drip-tip
        arch_z = 0.20 * math.sin(v * math.pi * 0.92) - 0.18 * max(0.0, v - 0.72)
        midrib_v = -0.055 * (1.0 - abs(s)) * lamina
        asym = 0.06 * math.sin(v * 3.8)
        return Vector((s * width + asym, v * 1.12, arch_z + midrib_v + rib_crease))
    else:  # Crinkled curled senescent leaf
        return Vector((
            s * width * 0.42 + 0.04 * math.sin(v * 9.0),
            v * 0.86,
            -0.24 * (v ** 1.8) + 0.15 * (s * s) + 0.03 * math.sin(v * 14.0)
        ))


# --- 2. Pitcher-Fungus Urn (Main fluted pitcher + hood + 2 satellite shelf-brackets) ---
def make_pitcher_body_fn(scale: float, tilt_x: float, tilt_y: float, rot_z: float):
    def fn(stage: int, u: float, v: float) -> Vector:
        ang = u * math.pi * 2.0 + rot_z
        flute = 1.0 + 0.06 * math.cos(ang * 7.0)
        if stage == 0:
            r = 0.11 * math.sin(v * math.pi * 0.88 + 0.12)
            h = v * 0.28
        elif stage == 1:
            r = (0.12 + 0.14 * math.sin(v * math.pi)) * flute
            h = v * 0.64
        elif stage == 2:
            belly = 0.24 * math.sin(v * math.pi * 0.84)
            neck = -0.05 * math.exp(-((v - 0.72) ** 2) / 0.015)
            collar = 0.13 * math.exp(-((v - 0.88) ** 2) / 0.008)
            hood = 0.12 * max(0.0, v - 0.88) * 8.0 * (0.5 + 0.5 * math.cos(ang))
            r = (0.06 + belly + neck + collar + hood * 0.4) * flute
            h = v * 0.96 - (0.08 * max(0.0, v - 0.92) * 8.0)
        else:
            belly = 0.19 * math.sin(v * math.pi * 0.84) * (0.72 + 0.28 * math.cos(ang * 3.0))
            r = (0.05 + belly) * flute
            h = v * 0.68
        bend = 0.16 * math.sin(v * math.pi * 0.9) if stage >= 2 else 0.04 * v
        return Vector((
            (r * math.cos(ang) + tilt_x * v + bend) * scale,
            (r * math.sin(ang) + tilt_y * v) * scale,
            h * scale
        ))
    return fn


def make_shelf_bracket_fn(angle_offset: float, height_z: float, size: float):
    def fn(stage: int, u: float, v: float) -> Vector:
        s = (u - 0.5) * 2.0
        grow = [0.15, 0.55, 1.0, 0.82][stage]
        rad = (0.06 + v * 0.34 * math.sin(u * math.pi)) * size * grow
        ang = angle_offset + s * 1.15
        z = height_z + 0.04 * math.sin(v * math.pi) * size - (0.05 * v if stage == 3 else 0.0)
        return Vector((rad * math.cos(ang), rad * math.sin(ang), z))
    return fn


# --- 3. Drip-Moss Cushion (10 curved multi-segment feathery shoots radiating from core) ---
def make_moss_shoot_fn(azim: float, lean: float, length: float, phase: float):
    def fn(stage: int, u: float, v: float) -> Vector:
        s = (u - 0.5) * 2.0
        grow = [0.22, 0.58, 1.0, 0.92][stage]
        leaflet = (0.08 + 0.14 * math.sin(v * math.pi)) * (1.0 + 0.25 * math.sin(v * 22.0 + phase))
        r_out = (0.04 + lean * (v ** 1.25)) * length * grow
        z = (0.02 + (1.0 - lean * 0.38) * v * 0.85) * length * grow
        cx = r_out * math.cos(azim)
        cy = r_out * math.sin(azim)
        # Tangent perpendicular to azimuth for leaflet width
        px = -math.sin(azim) * s * leaflet * grow
        py = math.cos(azim) * s * leaflet * grow
        return Vector((cx + px, cy + py, z))
    return fn


# --- 4. Bladder-Lichen Rosette (5 clustered asymmetrical bulbous water-blisters) ---
def make_blister_fn(ox: float, oy: float, rad_scale: float, h_scale: float, phase: float):
    def fn(stage: int, u: float, v: float) -> Vector:
        ang = u * math.pi * 2.0
        r_base = math.sin(v * math.pi * 0.92)
        ruffle = 1.0 + 0.16 * math.cos(ang * 4.0 + phase) + 0.08 * math.sin(ang * 7.0)
        if stage == 0:
            r, h = 0.14 * r_base * ruffle, 0.04 * math.sin(v * math.pi)
        elif stage == 1:
            r, h = 0.24 * r_base * ruffle, 0.18 * math.sin(v * math.pi)
        elif stage == 2:
            r = 0.32 * r_base * ruffle
            h = 0.36 * (math.sin(v * math.pi) ** 0.75)
        else:
            r = 0.28 * r_base * ruffle
            h = 0.09 * math.sin(v * math.pi) - 0.06 * math.sin(v * math.pi * 2.0)
        return Vector((ox + r * math.cos(ang) * rad_scale, oy + r * math.sin(ang) * rad_scale, max(0.0, h * h_scale)))
    return fn


def build_all_organs():
    # 1. Resin-Strangler Frond
    build_multi_part_organ("resin_strangler_frond", [(13, 20, frond_pos, False)])

    # 2. Pitcher-Fungus Urn + 2 satellite shelf-brackets
    pitcher_parts = [
        (16, 16, make_pitcher_body_fn(1.0, 0.06, 0.03, 0.0), True),
        (8, 6, make_shelf_bracket_fn(0.8, 0.18, 0.85), False),
        (8, 6, make_shelf_bracket_fn(-1.3, 0.30, 0.65), False),
    ]
    build_multi_part_organ("pitcher_fungus_urn", pitcher_parts)

    # 3. Drip-Moss Cushion (10 curved feathery shoots)
    moss_parts = []
    for k in range(10):
        az = (k / 10.0) * math.pi * 2.0 + (k % 2) * 0.18
        lean = 0.28 + 0.35 * ((k * 37) % 10) / 10.0
        length = 0.72 + 0.35 * ((k * 53) % 10) / 10.0
        moss_parts.append((5, 8, make_moss_shoot_fn(az, lean, length, k * 1.1), False))
    build_multi_part_organ("drip_moss_tuft", moss_parts)

    # 4. Bladder-Lichen Rosette (5 asymmetrical blisters)
    blister_specs = [
        (0.0, 0.0, 1.0, 1.0, 0.0),
        (0.24, 0.12, 0.75, 0.82, 1.2),
        (-0.22, 0.16, 0.68, 0.74, 2.5),
        (0.10, -0.24, 0.62, 0.68, 3.8),
        (-0.18, -0.18, 0.55, 0.60, 5.1),
    ]
    build_multi_part_organ("bladder_lichen_blister", [(12, 7, make_blister_fn(*sp), True) for sp in blister_specs])

    # 5. Fallen Curled Leaf Litter
    clear_scene()
    cols, rows = 9, 14
    verts, uvs, faces = [], [], []
    for r in range(rows):
        v = r / (rows - 1)
        for c in range(cols):
            u = c / (cols - 1)
            s = (u - 0.5) * 2.0
            w = math.sin(v * math.pi) * 0.42
            x = s * w + 0.06 * math.sin(v * 5.0)
            y = (v - 0.5) * 1.05
            z = 0.14 * (s * s) + 0.08 * math.sin(v * math.pi * 1.5) + 0.03
            verts.append(Vector((x, y, z)))
            uvs.append((u, v))
    for r in range(rows - 1):
        for c in range(cols - 1):
            a = r * cols + c
            faces.append((a, a + 1, a + cols + 1, a + cols))
    lmesh = bpy.data.meshes.new("fallen_leaf_litter")
    lmesh.from_pydata(verts, [], faces)
    for p in lmesh.polygons: p.use_smooth = True
    lmesh.update()
    uv_l = lmesh.uv_layers.new(name="UVMap")
    for poly in lmesh.polygons:
        for li in poly.loop_indices:
            uv_l.data[li].uv = uvs[lmesh.loops[li].vertex_index]
    lobj = bpy.data.objects.new("fallen_leaf_litter", lmesh)
    bpy.context.collection.objects.link(lobj)
    export_glb(lobj, OUT_ORGANS / "fallen_leaf_litter.glb")
    print("Built fallen_leaf_litter.glb.")


def build_fauna_meshes():
    # 1. Pebble-Back Shredder: segmented carapace + encrusted pebble nodules
    clear_scene()
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=3, radius=0.5)
    for v in bm.verts:
        t = v.co.y * 2.0  # -1..1 front-back
        v.co.x *= 0.82 * (1.0 - 0.22 * t * t)
        v.co.y *= 1.32
        v.co.z = max(0.0, v.co.z * 0.52 + 0.14)
        # Dorsal tergite ridges + glued sand grains
        if v.co.z > 0.18:
            seg = 0.04 * abs(math.sin(v.co.y * 12.0))
            pebble = 0.065 * max(0.0, noise.noise(v.co * 5.5))
            v.co.z += seg + pebble
    mesh = bpy.data.meshes.new("pebble_back_shredder")
    bm.to_mesh(mesh); bm.free()
    for p in mesh.polygons: p.use_smooth = True
    obj = bpy.data.objects.new("pebble_back_shredder", mesh)
    bpy.context.collection.objects.link(obj)
    export_glb(obj, OUT_FAUNA / "pebble_back_shredder.glb")

    # 2. Glass-Edge Aerator: sinuous segmented wedge-head annelid
    clear_scene()
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=14, v_segments=16, radius=0.42)
    for v in bm.verts:
        t = v.co.y / 0.42  # -1..1
        v.co.y *= 2.5
        taper = 0.55 + 0.45 * math.cos(t * 1.2)
        annuli = 1.0 + 0.14 * math.sin(v.co.y * 18.0)
        v.co.x = v.co.x * 0.52 * taper * annuli + 0.08 * math.sin(t * 2.4)
        v.co.z = v.co.z * 0.42 * taper * annuli
    mesh = bpy.data.meshes.new("glass_edge_aerator")
    bm.to_mesh(mesh); bm.free()
    for p in mesh.polygons: p.use_smooth = True
    obj = bpy.data.objects.new("glass_edge_aerator", mesh)
    bpy.context.collection.objects.link(obj)
    export_glb(obj, OUT_FAUNA / "glass_edge_aerator.glb")

    # 3. Lichen-Fringe Grazer: ruffled mantle skirt + sensory palps
    clear_scene()
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=3, radius=0.48)
    for v in bm.verts:
        v.co.x *= 0.92
        v.co.y *= 1.42
        ruffle = 0.05 * math.sin(math.atan2(v.co.y, v.co.x) * 9.0) if v.co.z < 0.08 else 0.0
        v.co.x += ruffle
        v.co.z = max(0.0, v.co.z * 0.36 + 0.06)
    mesh = bpy.data.meshes.new("lichen_fringe_grazer")
    bm.to_mesh(mesh); bm.free()
    for p in mesh.polygons: p.use_smooth = True
    obj = bpy.data.objects.new("lichen_fringe_grazer", mesh)
    bpy.context.collection.objects.link(obj)
    export_glb(obj, OUT_FAUNA / "lichen_fringe_grazer.glb")
    print("Built refined utility fauna GLBs.")


def eval_terrain_cm(x_cm: float, z_cm: float) -> float:
    u = x_cm / 60.0
    v = z_cm / 60.0
    base_humus = (
        9.2
        + 2.4 * math.sin(u * 2.4 + 0.4) * math.cos(v * 2.1 - 0.3)
        + 1.3 * math.exp(-((u - 0.18) ** 2 + (v - 0.78) ** 2) * 12.0) * 3.5
        + 1.1 * math.exp(-((u - 0.82) ** 2 + (v - 0.22) ** 2) * 10.0) * 3.0
    )
    creek_z = 14.0 + 32.0 * u + 5.5 * math.sin(u * 5.2)
    dist_creek = abs(z_cm - creek_z)
    creek_carve = 6.2 * math.exp(-(dist_creek ** 2) / (2.0 * 5.8 * 5.8))
    dx_p = x_cm - 33.0
    dz_p = z_cm - 32.0
    pool_carve = 3.2 * math.exp(-(dx_p ** 2 + dz_p ** 2) / (2.0 * 7.5 * 7.5))
    return max(2.2, min(16.5, base_humus - creek_carve - pool_carve))


def eval_catmull_rom(pts: list[Vector], t: float) -> Vector:
    n = len(pts) - 1
    scaled = max(0.0, min(n - 1e-5, t * n))
    i = int(scaled)
    f = scaled - i
    p0 = pts[max(0, i - 1)]
    p1 = pts[i]
    p2 = pts[min(n, i + 1)]
    p3 = pts[min(n, i + 2)]
    f2 = f * f
    f3 = f2 * f
    return 0.5 * (
        (2.0 * p1)
        + (-p0 + p2) * f
        + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * f2
        + (-p0 + 3.0 * p1 - 3.0 * p2 + p3) * f3
    )


def build_gnarled_branch_mesh(pts: list[Vector], r_start: float, r_end: float, segs: int, sides: int, flare_ends: bool) -> tuple[list, list, list]:
    verts, uvs, faces = [], [], []
    arc_len = 0.0
    prev_c = eval_catmull_rom(pts, 0.0)

    for i in range(segs + 1):
        t = i / segs
        c = eval_catmull_rom(pts, t)
        if i > 0:
            arc_len += (c - prev_c).length
        prev_c = c

        c_next = eval_catmull_rom(pts, min(1.0, t + 0.02))
        c_prev = eval_catmull_rom(pts, max(0.0, t - 0.02))
        tangent = (c_next - c_prev).normalized()
        ref = Vector((0, 0, 1)) if abs(tangent.z) < 0.9 else Vector((1, 0, 0))
        u_ax = ref.cross(tangent).normalized()
        v_ax = tangent.cross(u_ax).normalized()

        base_r = r_start + (r_end - r_start) * t
        # Flared root buttresses at ends
        if flare_ends:
            buttress = 1.0 + 0.55 * math.exp(-((t / 0.14) ** 2)) + 0.40 * math.exp(-(((1.0 - t) / 0.12) ** 2))
            base_r *= buttress

        for s in range(sides + 1):
            u_frac = s / sides
            ang = u_frac * math.pi * 2.0 + t * 2.8  # gentle helical wood grain twist
            flute = 1.0 + 0.14 * math.sin(ang * 5.0 + t * 6.0) + 0.09 * math.cos(ang * 3.0 - t * 9.0)
            radial_dir = u_ax * math.cos(ang) + v_ax * math.sin(ang)
            n_val = noise.noise(c * 14.0 + radial_dir * 2.5)
            r = base_r * (flute + 0.12 * n_val)
            verts.append(c + radial_dir * r)
            uvs.append((u_frac, arc_len * 3.5))

    ring_stride = sides + 1
    for i in range(segs):
        for s in range(sides):
            a = i * ring_stride + s
            b = a + 1
            c = (i + 1) * ring_stride + s
            d = c + 1
            faces.append((a, b, d, c))
    return verts, uvs, faces


def build_hardscape_meshes():
    layout = json.loads(LAYOUT_PATH.read_text(encoding="utf-8"))

    # 1. Terrain floor with subtle organic micro-relief
    clear_scene()
    n = 64
    verts, uvs, faces = [], [], []
    for iz in range(n + 1):
        z_cm = (iz / n) * 60.0
        for ix in range(n + 1):
            x_cm = (ix / n) * 60.0
            y_cm = eval_terrain_cm(x_cm, z_cm)
            # Subtle organic soil-clump micro-relief away from perimeter
            if 1 < ix < n - 1 and 1 < iz < n - 1:
                y_cm += 0.24 * noise.noise(Vector((x_cm * 0.25, z_cm * 0.25, 1.3)))
            verts.append(Vector((x_cm * 0.01, -z_cm * 0.01, y_cm * 0.01)))
            uvs.append((ix / n, iz / n))

    for iz in range(n):
        for ix in range(n):
            a = iz * (n + 1) + ix
            faces.append((a, a + n + 1, a + n + 2, a + 1))

    def add_skirt_strip(coords_fn):
        strip_top, strip_bot = [], []
        for k in range(n + 1):
            x_cm, z_cm, u_coord = coords_fn(k)
            y_cm = eval_terrain_cm(x_cm, z_cm)
            t_idx = len(verts); verts.append(Vector((x_cm * 0.01, -z_cm * 0.01, y_cm * 0.01))); uvs.append((u_coord, y_cm / 15.0))
            b_idx = len(verts); verts.append(Vector((x_cm * 0.01, -z_cm * 0.01, 0.0))); uvs.append((u_coord, 0.0))
            strip_top.append(t_idx); strip_bot.append(b_idx)
        return strip_top, strip_bot

    ft, fb = add_skirt_strip(lambda k: ((k / n) * 60.0, 60.0, k / n))
    for k in range(n): faces.append((ft[k], fb[k], fb[k + 1], ft[k + 1]))
    bt, bb = add_skirt_strip(lambda k: ((k / n) * 60.0, 0.0, k / n))
    for k in range(n): faces.append((bt[k + 1], bb[k + 1], bb[k], bt[k]))
    lt, lb = add_skirt_strip(lambda k: (0.0, (k / n) * 60.0, k / n))
    for k in range(n): faces.append((lt[k + 1], lb[k + 1], lb[k], lt[k]))
    rt, rb = add_skirt_strip(lambda k: (60.0, (k / n) * 60.0, k / n))
    for k in range(n): faces.append((rt[k], rb[k], rb[k + 1], rt[k + 1]))

    mesh = bpy.data.meshes.new("terrain_floor")
    mesh.from_pydata(verts, [], faces)
    for p in mesh.polygons: p.use_smooth = True
    mesh.update()
    uv_l = mesh.uv_layers.new(name="UVMap")
    for poly in mesh.polygons:
        for li in poly.loop_indices:
            uv_l.data[li].uv = uvs[mesh.loops[li].vertex_index]
    obj = bpy.data.objects.new("terrain_floor", mesh)
    bpy.context.collection.objects.link(obj)
    export_glb(obj, OUT_HARDSCAPE / "terrain_floor.glb")

    # 2. Gnarled Bogwood Arch + 2 Secondary Broken Snags
    clear_scene()
    pts = [Vector((p[0] * 0.01, -p[2] * 0.01, p[1] * 0.01)) for p in layout["driftwood_arch"]["control_points_cm"]]
    r_base = layout["driftwood_arch"]["base_radius_cm"] * 0.01
    r_tip = layout["driftwood_arch"]["tip_radius_cm"] * 0.01

    v_all, uv_all, f_all = build_gnarled_branch_mesh(pts, r_base, r_tip, segs=48, sides=18, flare_ends=True)

    # Secondary snag 1 jutting out near mid-arch
    snag1_pts = [
        eval_catmull_rom(pts, 0.38),
        eval_catmull_rom(pts, 0.38) + Vector((0.02, -0.04, 0.05)),
        eval_catmull_rom(pts, 0.38) + Vector((0.05, -0.09, 0.08)),
    ]
    v1, uv1, f1 = build_gnarled_branch_mesh(snag1_pts, 0.016, 0.004, segs=14, sides=10, flare_ends=False)
    off1 = len(v_all)
    v_all.extend(v1); uv_all.extend(uv1); f_all.extend([(a + off1, b + off1, c + off1, d + off1) for (a, b, c, d) in f1])

    # Secondary snag 2 near right arch
    snag2_pts = [
        eval_catmull_rom(pts, 0.72),
        eval_catmull_rom(pts, 0.72) + Vector((-0.03, 0.04, 0.04)),
        eval_catmull_rom(pts, 0.72) + Vector((-0.06, 0.08, 0.05)),
    ]
    v2, uv2, f2 = build_gnarled_branch_mesh(snag2_pts, 0.014, 0.003, segs=12, sides=10, flare_ends=False)
    off2 = len(v_all)
    v_all.extend(v2); uv_all.extend(uv2); f_all.extend([(a + off2, b + off2, c + off2, d + off2) for (a, b, c, d) in f2])

    dw_mesh = bpy.data.meshes.new("driftwood_arch")
    dw_mesh.from_pydata(v_all, [], f_all)
    for p in dw_mesh.polygons: p.use_smooth = True
    dw_mesh.update()
    dw_uv = dw_mesh.uv_layers.new(name="UVMap")
    for poly in dw_mesh.polygons:
        for li in poly.loop_indices:
            dw_uv.data[li].uv = uv_all[dw_mesh.loops[li].vertex_index]
    dw_obj = bpy.data.objects.new("driftwood_arch", dw_mesh)
    bpy.context.collection.objects.link(dw_obj)
    export_glb(dw_obj, OUT_HARDSCAPE / "driftwood_arch.glb")
    print("Built sculpted terrain_floor and gnarled driftwood_arch.")


def main():
    build_all_organs()
    build_fauna_meshes()
    build_hardscape_meshes()
    print("All refined Blender 5.2 assets built successfully.")


if __name__ == "__main__":
    main()
