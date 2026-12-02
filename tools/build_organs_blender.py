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
    clear_scene()
    stage_positions = [[] for _ in range(4)]
    uv1, uv_tip_t, faces = [], [], []
    vert_offset = 0

    for cols, rows, pos_fn in part_specs:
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
    print(f"Built VAT organ '{name}' ({num_verts} verts)")


# --- Organ Morph Generators (18 Families) ---

def frond_climber_pos(stage: int, u: float, v: float) -> Vector:
    s = (u - 0.5) * 2.0
    petiole = math.exp(-((v - 0.08) ** 2) / 0.008) * 0.04
    lamina = math.sin(max(0.0, (v - 0.10) / 0.90) * math.pi) ** 0.72
    width = (petiole + lamina * 0.60 * (1.0 + 0.08 * math.sin(v * 26.0))) * (1.0 - 0.35 * (v ** 3))
    if stage == 0:
        ang = v * math.pi * 2.8; r = 0.16 * (1.0 - 0.62 * v)
        return Vector((s * width * 0.15, r * math.sin(ang), 0.12 + r * (1.0 - math.cos(ang)) + v * 0.10))
    if stage == 1:
        curl_t = max(0.0, v - 0.52) * 2.1
        return Vector((s * width * 0.62, v * 0.68 - 0.14 * math.sin(curl_t * math.pi), 0.22 * math.sin(v * math.pi * 0.85) + 0.05 * abs(s)))
    if stage == 2:
        return Vector((s * width + 0.06 * math.sin(v * 3.8), v * 1.12, 0.20 * math.sin(v * math.pi * 0.92) - 0.18 * max(0.0, v - 0.72) - 0.055 * (1.0 - abs(s)) * lamina))
    return Vector((s * width * 0.42 + 0.04 * math.sin(v * 9.0), v * 0.86, -0.24 * (v ** 1.8) + 0.15 * (s * s)))


def frond_fern_pos(stage: int, u: float, v: float) -> Vector:
    # Bipinnate deeply serrated fern frond
    s = (u - 0.5) * 2.0
    pinnae = 0.38 + 0.62 * abs(math.sin(v * math.pi * 9.0))
    taper = math.sin(max(0.0, (v - 0.08) / 0.92) * math.pi) ** 0.65
    w = taper * pinnae * 0.55
    if stage == 0:  # Fiddlehead crozier
        ang = v * math.pi * 3.2; r = 0.18 * (1.0 - 0.65 * v)
        return Vector((s * w * 0.14, r * math.sin(ang), 0.14 + r * (1.0 - math.cos(ang)) + v * 0.12))
    if stage == 1:
        return Vector((s * w * 0.65, v * 0.78, 0.26 * math.sin(v * math.pi * 0.8)))
    if stage == 2:
        return Vector((s * w, v * 1.18, 0.24 * math.sin(v * math.pi * 0.85) - 0.22 * max(0.0, v - 0.68)))
    return Vector((s * w * 0.45, v * 0.90, -0.28 * v * v + 0.12 * s * s))


def blade_sedge_pos(stage: int, u: float, v: float) -> Vector:
    s = (u - 0.5) * 2.0
    grow = [0.22, 0.62, 1.0, 0.88][stage]
    w = 0.11 * (1.0 - v * 0.75) * grow
    arch = 0.22 * (v ** 1.7) * grow if stage >= 2 else 0.05 * v
    droop = -0.35 * (v ** 2.2) if stage == 3 else 0.0
    return Vector((s * w, arch, v * 1.25 * grow + droop + 0.02 * (1.0 - abs(s))))


def make_rosette_petal_fn(azim: float, scale: float):
    def fn(stage: int, u: float, v: float) -> Vector:
        s = (u - 0.5) * 2.0
        open_ang = [0.25, 0.65, 1.05, 0.85][stage]
        w = 0.22 * math.sin(v * math.pi * 0.9) * scale
        r = (0.06 + v * 0.52 * math.sin(open_ang)) * scale
        z = (0.05 + v * 0.45 * math.cos(open_ang) + 0.04 * (s * s)) * scale
        cx, cy = r * math.cos(azim), r * math.sin(azim)
        return Vector((cx - math.sin(azim) * s * w, cy + math.cos(azim) * s * w, max(0.0, z)))
    return fn


def broadleaf_pos(stage: int, u: float, v: float) -> Vector:
    s = (u - 0.5) * 2.0
    grow = [0.20, 0.60, 1.0, 0.85][stage]
    w = 0.48 * math.sin(max(0.0, (v - 0.1) / 0.9) * math.pi) ** 0.7 * grow
    fold = (1.0 - grow) * 0.28 * abs(s)
    curl = -0.18 * (v ** 2) + 0.14 * s * s if stage == 3 else 0.0
    return Vector((s * w, v * 0.92 * grow, 0.12 * math.sin(v * math.pi) * grow + fold + curl))


def make_needle_fn(azim: float, tilt: float):
    def fn(stage: int, u: float, v: float) -> Vector:
        s = (u - 0.5) * 2.0
        grow = [0.28, 0.65, 1.0, 0.90][stage]
        r = v * 0.42 * math.sin(tilt) * grow
        z = v * 0.48 * math.cos(tilt) * grow
        w = 0.04 * (1.0 - v * 0.8)
        return Vector((r * math.cos(azim) - math.sin(azim) * s * w, r * math.sin(azim) + math.cos(azim) * s * w, z))
    return fn


def aquatic_ribbon_pos(stage: int, u: float, v: float) -> Vector:
    s = (u - 0.5) * 2.0
    grow = [0.22, 0.60, 1.0, 0.82][stage]
    w = 0.14 * math.sin(v * math.pi * 0.92) * grow
    wave = 0.09 * math.sin(v * 7.5) * grow
    return Vector((s * w + wave, 0.04 * math.cos(v * 5.0), v * 1.15 * grow))


def aquatic_pad_pos(stage: int, u: float, v: float) -> Vector:
    ang = u * math.pi * 1.85  # notched lily-pad silhouette
    grow = [0.18, 0.58, 1.0, 0.86][stage]
    r = (0.04 + v * 0.48) * grow
    curl = 0.08 * (v ** 2) if stage in (0, 3) else 0.015 * math.sin(ang * 5.0) * v
    return Vector((r * math.cos(ang), r * math.sin(ang), 0.02 + curl))


def forb_bell_pos(stage: int, u: float, v: float) -> Vector:
    ang = u * math.pi * 2.0
    grow = [0.20, 0.58, 1.0, 0.78][stage]
    flared = 0.14 * (v ** 1.4) + 0.09 * math.exp(-((v - 0.9) ** 2) / 0.02)
    r = (0.04 + flared * (1.0 + 0.12 * math.cos(ang * 5.0))) * grow
    return Vector((r * math.cos(ang), r * math.sin(ang) + 0.12 * math.sin(v * math.pi), v * 0.85 * grow))


def make_moss_shoot_fn(azim: float, lean: float, length: float, phase: float):
    def fn(stage: int, u: float, v: float) -> Vector:
        s = (u - 0.5) * 2.0
        grow = [0.22, 0.58, 1.0, 0.92][stage]
        leaflet = (0.08 + 0.14 * math.sin(v * math.pi)) * (1.0 + 0.25 * math.sin(v * 22.0 + phase))
        r_out = (0.04 + lean * (v ** 1.25)) * length * grow
        z = (0.02 + (1.0 - lean * 0.38) * v * 0.85) * length * grow
        return Vector((r_out * math.cos(azim) - math.sin(azim) * s * leaflet * grow,
                       r_out * math.sin(azim) + math.cos(azim) * s * leaflet * grow, z))
    return fn


def make_trailing_weft_fn(offset_x: float, phase: float):
    def fn(stage: int, u: float, v: float) -> Vector:
        s = (u - 0.5) * 2.0
        grow = [0.20, 0.55, 1.0, 0.90][stage]
        w = 0.10 * (1.0 + 0.35 * math.sin(v * 18.0 + phase)) * (1.0 - 0.4 * v) * grow
        return Vector((offset_x + s * w, v * 0.35 * grow, -v * 0.85 * grow + 0.12))
    return fn


def make_blister_fn(ox: float, oy: float, rad_scale: float, h_scale: float, phase: float):
    def fn(stage: int, u: float, v: float) -> Vector:
        ang = u * math.pi * 2.0
        r_base = math.sin(v * math.pi * 0.92)
        ruffle = 1.0 + 0.16 * math.cos(ang * 4.0 + phase)
        r = [0.14, 0.24, 0.32, 0.28][stage] * r_base * ruffle
        h = [0.04, 0.18, 0.36, 0.09][stage] * (math.sin(v * math.pi) ** 0.78)
        return Vector((ox + r * math.cos(ang) * rad_scale, oy + r * math.sin(ang) * rad_scale, max(0.0, h * h_scale)))
    return fn


def make_antler_tine_fn(azim: float, fork_ang: float, scale: float):
    def fn(stage: int, u: float, v: float) -> Vector:
        s = (u - 0.5) * 2.0
        grow = [0.22, 0.60, 1.0, 0.92][stage]
        w = 0.075 * (1.0 - 0.6 * v) * grow * scale
        r = (0.04 + v * 0.38 * math.sin(fork_ang) + 0.08 * math.sin(v * 7.0)) * grow * scale
        z = v * 0.68 * math.cos(fork_ang) * grow * scale
        return Vector((r * math.cos(azim) - math.sin(azim) * s * w, r * math.sin(azim) + math.cos(azim) * s * w, z))
    return fn


def crustose_patch_pos(stage: int, u: float, v: float) -> Vector:
    ang = u * math.pi * 2.0
    grow = [0.25, 0.62, 1.0, 0.95][stage]
    r = (0.05 + v * 0.45 * (1.0 + 0.22 * math.cos(ang * 5.0))) * grow
    h = 0.05 * math.sin(v * math.pi) * grow + 0.02 * math.sin(ang * 7.0) * v
    return Vector((r * math.cos(ang), r * math.sin(ang), max(0.0, h)))


def make_pitcher_body_fn(scale: float, tilt_x: float):
    def fn(stage: int, u: float, v: float) -> Vector:
        ang = u * math.pi * 2.0
        flute = 1.0 + 0.06 * math.cos(ang * 7.0)
        if stage == 0: r, h = 0.11 * math.sin(v * math.pi * 0.88 + 0.12), v * 0.28
        elif stage == 1: r, h = (0.12 + 0.14 * math.sin(v * math.pi)) * flute, v * 0.64
        elif stage == 2:
            belly = 0.24 * math.sin(v * math.pi * 0.84)
            collar = 0.13 * math.exp(-((v - 0.88) ** 2) / 0.008)
            r = (0.06 + belly + collar) * flute
            h = v * 0.96
        else:
            r, h = (0.05 + 0.19 * math.sin(v * math.pi * 0.84)) * flute, v * 0.68
        bend = 0.15 * math.sin(v * math.pi * 0.9) if stage >= 2 else 0.03 * v
        return Vector(((r * math.cos(ang) + tilt_x * v + bend) * scale, r * math.sin(ang) * scale, h * scale))
    return fn


def make_shelf_bracket_fn(angle_offset: float, height_z: float, size: float):
    def fn(stage: int, u: float, v: float) -> Vector:
        s = (u - 0.5) * 2.0
        grow = [0.15, 0.55, 1.0, 0.82][stage]
        rad = (0.06 + v * 0.42 * math.sin(u * math.pi)) * size * grow
        ang = angle_offset + s * 1.2
        z = height_z + 0.04 * math.sin(v * math.pi) * size - (0.05 * v if stage == 3 else 0.0)
        return Vector((rad * math.cos(ang), rad * math.sin(ang), z))
    return fn


def cap_parasol_pos(stage: int, u: float, v: float) -> Vector:
    ang = u * math.pi * 2.0
    if v < 0.45:  # Stalk
        vt = v / 0.45
        r = 0.065 * (1.0 - 0.25 * vt) * [0.5, 0.85, 1.0, 0.9][stage]
        h = vt * 0.62 * [0.3, 0.7, 1.0, 0.85][stage]
    else:  # Flared cap
        vc = (v - 0.45) / 0.55
        cap_open = [0.12, 0.28, 0.44, 0.38][stage]
        r = (0.05 + cap_open * math.sin(vc * math.pi * 0.65)) * (1.0 + 0.06 * math.cos(ang * 9.0))
        h = (0.62 * [0.3, 0.7, 1.0, 0.85][stage]) + 0.14 * math.sin(vc * math.pi) - (0.12 * vc if stage >= 2 else 0.0)
    return Vector((r * math.cos(ang), r * math.sin(ang), max(0.0, h)))


def make_coral_club_fn(azim: float, lean: float, scale: float):
    def fn(stage: int, u: float, v: float) -> Vector:
        ang = u * math.pi * 2.0
        grow = [0.20, 0.58, 1.0, 0.86][stage]
        r = (0.04 + 0.04 * math.sin(v * math.pi * 0.85)) * (1.0 - 0.3 * v) * grow
        cx = v * lean * math.cos(azim) * grow * scale
        cy = v * lean * math.sin(azim) * grow * scale
        cz = v * 0.78 * grow * scale
        return Vector((cx + r * math.cos(ang), cy + r * math.sin(ang), cz))
    return fn


def build_all_18_organs():
    build_multi_part_organ("frond_ribbed_climber", [(13, 20, frond_climber_pos)])
    build_multi_part_organ("frond_bipinnate_fern", [(13, 22, frond_fern_pos)])
    build_multi_part_organ("blade_strap_sedge", [(5, 14, blade_sedge_pos)])
    build_multi_part_organ("rosette_cup_succulent", [(7, 10, make_rosette_petal_fn(k * math.pi * 2.0 / 7.0, 0.85 + 0.2 * (k % 2))) for k in range(7)])
    build_multi_part_organ("canopy_broadleaf_simple", [(9, 14, broadleaf_pos)])
    build_multi_part_organ("canopy_needle_tuft", [(4, 8, make_needle_fn(k * math.pi * 2.0 / 9.0, 0.45 + 0.3 * (k % 3))) for k in range(9)])
    build_multi_part_organ("aquatic_submerged_ribbon", [(5, 16, aquatic_ribbon_pos)])
    build_multi_part_organ("aquatic_floating_pad", [(16, 8, aquatic_pad_pos)])
    build_multi_part_organ("forb_bell_inflorescence", [(12, 12, forb_bell_pos)])
    build_multi_part_organ("moss_cushion_feathery", [(5, 8, make_moss_shoot_fn(k * math.pi * 2.0 / 10.0, 0.3 + 0.3 * (k % 3) / 2.0, 0.8 + 0.25 * (k % 2), k * 1.1)) for k in range(10)])
    build_multi_part_organ("moss_trailing_weft", [(5, 12, make_trailing_weft_fn((k - 2) * 0.14, k * 1.4)) for k in range(5)])
    blister_specs = [(0.0, 0.0, 1.0, 1.0, 0.0), (0.24, 0.12, 0.75, 0.82, 1.2), (-0.22, 0.16, 0.68, 0.74, 2.5), (0.10, -0.24, 0.62, 0.68, 3.8), (-0.18, -0.18, 0.55, 0.60, 5.1)]
    build_multi_part_organ("lichen_blister_rosette", [(12, 7, make_blister_fn(*sp)) for sp in blister_specs])
    build_multi_part_organ("lichen_fruticose_antler", [(5, 10, make_antler_tine_fn(k * math.pi * 2.0 / 6.0, 0.38 + 0.25 * (k % 2), 0.9)) for k in range(6)])
    build_multi_part_organ("lichen_crustose_patch", [(16, 7, crustose_patch_pos)])
    build_multi_part_organ("fungus_pitcher_urn", [(16, 16, make_pitcher_body_fn(1.0, 0.06)), (8, 6, make_shelf_bracket_fn(0.8, 0.18, 0.85)), (8, 6, make_shelf_bracket_fn(-1.3, 0.30, 0.65))])
    build_multi_part_organ("fungus_shelf_bracket", [(10, 8, make_shelf_bracket_fn(0.0, 0.04, 1.1)), (10, 8, make_shelf_bracket_fn(0.5, 0.16, 0.85)), (10, 8, make_shelf_bracket_fn(-0.4, 0.26, 0.68))])
    build_multi_part_organ("fungus_cap_parasol", [(14, 16, cap_parasol_pos)])
    build_multi_part_organ("fungus_coral_club", [(8, 10, make_coral_club_fn(k * math.pi * 2.0 / 5.0, 0.16 + 0.08 * (k % 2), 0.85 + 0.15 * (k % 3))) for k in range(5)])

    # Curled fallen leaf litter
    clear_scene()
    cols, rows = 9, 14
    verts, uvs, faces = [], [], []
    for r in range(rows):
        v = r / (rows - 1)
        for c in range(cols):
            u = c / (cols - 1); s = (u - 0.5) * 2.0; w = math.sin(v * math.pi) * 0.42
            verts.append(Vector((s * w + 0.06 * math.sin(v * 5.0), (v - 0.5) * 1.05, 0.14 * s * s + 0.08 * math.sin(v * math.pi * 1.5) + 0.03)))
            uvs.append((u, v))
    for r in range(rows - 1):
        for c in range(cols - 1):
            a = r * cols + c; faces.append((a, a + 1, a + cols + 1, a + cols))
    lmesh = bpy.data.meshes.new("fallen_leaf_litter"); lmesh.from_pydata(verts, [], faces)
    for p in lmesh.polygons: p.use_smooth = True
    lmesh.update()
    uv_l = lmesh.uv_layers.new(name="UVMap")
    for poly in lmesh.polygons:
        for li in poly.loop_indices: uv_l.data[li].uv = uvs[lmesh.loops[li].vertex_index]
    lobj = bpy.data.objects.new("fallen_leaf_litter", lmesh); bpy.context.collection.objects.link(lobj)
    export_glb(lobj, OUT_ORGANS / "fallen_leaf_litter.glb")


def build_8_fauna_meshes():
    specs = [
        ("fauna_shredder", lambda v: (v.co.x * 0.82, v.co.y * 1.32, max(0.0, v.co.z * 0.52 + 0.14) + (0.04 * abs(math.sin(v.co.y * 12.0)) + 0.06 * max(0.0, noise.noise(v.co * 5.5)) if v.co.z > 0.18 else 0.0))),
        ("fauna_burrower", lambda v: (v.co.x * 0.52 * (1.0 + 0.14 * math.sin(v.co.y * 18.0)), v.co.y * 2.4, v.co.z * 0.42 * (1.0 + 0.14 * math.sin(v.co.y * 18.0)))),
        ("fauna_bark_grazer", lambda v: (v.co.x * 0.92 + (0.05 * math.sin(math.atan2(v.co.y, v.co.x) * 9.0) if v.co.z < 0.08 else 0.0), v.co.y * 1.42, max(0.0, v.co.z * 0.36 + 0.06))),
        ("fauna_hopper", lambda v: (v.co.x * 0.65, v.co.y * 1.55, max(0.0, v.co.z * 0.65 + 0.22) + (0.08 if v.co.y > 0.15 else 0.0))),
        ("fauna_aquatic_swimmer", lambda v: (v.co.x * 0.38 * (1.0 - max(0.0, -v.co.y) * 0.8), v.co.y * 2.1, v.co.z * 0.45)),
        ("fauna_aquatic_crawler", lambda v: (v.co.x * 1.1, v.co.y * 1.25, max(0.0, v.co.z * 0.40 + 0.08))),
        ("fauna_predator", lambda v: (v.co.x * 0.58 * (1.0 + 0.2 * math.sin(v.co.y * 8.0)), v.co.y * 2.2, max(0.0, v.co.z * 0.48 + 0.14))),
        ("fauna_flier", lambda v: (v.co.x * (2.6 if abs(v.co.x) > 0.18 and v.co.z > 0.0 else 0.45), v.co.y * 1.4, v.co.z * (0.12 if abs(v.co.x) > 0.18 else 0.45) + 0.12)),
    ]
    for fname, fn in specs:
        clear_scene()
        bm = bmesh.new()
        bmesh.ops.create_icosphere(bm, subdivisions=3, radius=0.46)
        for v in bm.verts:
            nx, ny, nz = fn(v)
            v.co = Vector((nx, ny, nz))
        mesh = bpy.data.meshes.new(fname)
        bm.to_mesh(mesh); bm.free()
        for p in mesh.polygons: p.use_smooth = True
        obj = bpy.data.objects.new(fname, mesh)
        bpy.context.collection.objects.link(obj)
        export_glb(obj, OUT_FAUNA / f"{fname}.glb")
    print("Built 8 non-guardian fauna GLBs.")


if __name__ == "__main__":
    build_all_18_organs()
    build_8_fauna_meshes()
    print("All 18 VAT organ families and 8 fauna GLBs built successfully.")
