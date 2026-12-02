import json
import math
import os
import struct
from pathlib import Path
import bpy
import bmesh
from mathutils import Vector, Matrix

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


def save_vat_and_thickness(name: str, stage_positions: list[list[Vector]], uv_tip_t: list[float], thickness_vals: list[float]):
    """
    Saves a 32-bit float RGB raw binary VAT (width = num_verts, height = num_stages)
    plus metadata JSON so Godot C# loads it with Image.Format.Rgbaf and filter_nearest.
    Also saves a 64x64 procedural venation/thickness PNG for BACKLIGHT SSS.
    """
    num_verts = len(stage_positions[0])
    num_stages = len(stage_positions)

    # Convert Blender Z-up to Godot Y-up: (x, y, z)_godot = (x, z, -y)_blender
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

    bin_path = OUT_ORGANS / f"{name}_vat_pos.bin"
    bin_path.write_bytes(struct.pack(f"<{len(flat_floats)}f", *flat_floats))

    meta = {
        "width": num_verts,
        "height": num_stages,
        "format": "Rgbaf",
        "min": vmin,
        "max": vmax,
    }
    (OUT_ORGANS / f"{name}_vat_meta.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")

    # Generate a 64x64 venation & thickness texture using Blender's image API
    tex_size = 64
    img = bpy.data.images.new(f"{name}_thickness", width=tex_size, height=tex_size, alpha=False)
    pixels = [0.0] * (tex_size * tex_size * 4)
    for y in range(tex_size):
        v = y / (tex_size - 1)
        for x in range(tex_size):
            u = x / (tex_size - 1)
            center_dist = abs(u - 0.5) * 2.0
            midrib = math.exp(-center_dist * center_dist * 28.0) * (1.0 - v * 0.4)
            # Secondary diagonal veins
            vein_phase = abs(math.sin((v * 7.5 - center_dist * 3.2) * math.pi))
            sec_vein = math.pow(max(0.0, 1.0 - vein_phase * 3.5), 2.0) * (1.0 - center_dist * 0.7)
            vein_mask = min(1.0, midrib + sec_vein * 0.65)
            # Thickness: thicker at base & midrib, thin & translucent at lamina margins
            thickness = min(1.0, 0.18 + 0.42 * (1.0 - v) + 0.35 * vein_mask)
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


def build_grid_organ(name: str, cols: int, rows: int, pos_fn):
    """
    Creates a clean quad-grid organ mesh with identical vertex order across 4 morph stages.
    Base mesh is Stage 2 (Mature) so bounds are accurate; UV2 = ((vid+0.5)/N, base_to_tip_t).
    """
    clear_scene()
    num_verts = cols * rows
    stage_positions = [[] for _ in range(4)]
    uv1 = []
    uv_tip_t = []

    for s in range(4):
        for r in range(rows):
            v = r / max(1, rows - 1)
            for c in range(cols):
                u = c / max(1, cols - 1)
                p = pos_fn(s, u, v)
                stage_positions[s].append(p)
                if s == 0:
                    uv1.append((u, v))
                    uv_tip_t.append(v)

    mesh = bpy.data.meshes.new(name)
    verts = [stage_positions[2][i] for i in range(num_verts)]
    faces = []
    for r in range(rows - 1):
        for c in range(cols - 1):
            a = r * cols + c
            b = a + 1
            d = (r + 1) * cols + c
            e = d + 1
            faces.append((a, b, e, d))

    mesh.from_pydata(verts, [], faces)
    for p in mesh.polygons:
        p.use_smooth = True
    mesh.update()

    # Assign UV1 (surface) and UV2 (vid_norm, base_to_tip_t)
    uv_layer1 = mesh.uv_layers.new(name="UVMap")
    uv_layer2 = mesh.uv_layers.new(name="GrowthUV")
    for poly in mesh.polygons:
        for loop_idx in poly.loop_indices:
            vid = mesh.loops[loop_idx].vertex_index
            uv_layer1.data[loop_idx].uv = uv1[vid]
            uv_layer2.data[loop_idx].uv = ((vid + 0.5) / num_verts, uv_tip_t[vid])

    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    export_glb(obj, OUT_ORGANS / f"{name}.glb")
    save_vat_and_thickness(name, stage_positions, uv_tip_t, uv_tip_t)
    print(f"Built organ '{name}' ({num_verts} verts, 4 VAT stages)")


# --- 4 Modular Organ Morph Functions (Blender Z-up, units in meters: 1.0 = 1m, scaled in Godot by 0.01*scale_cm) ---
# Author at unit ~1.0m scale so ScaleCm * 0.01 maps cleanly!

def frond_pos(stage: int, u: float, v: float) -> Vector:
    # Asymmetric ribbed frond: coiled bud -> unrolling -> mature veined blade -> curled dry
    s = (u - 0.5) * 2.0  # -1..1 across width
    profile = math.sin(v * math.pi) * (0.45 + 0.15 * math.sin(v * 9.0))
    if stage == 0:  # Coiled circinate bud
        angle = v * math.pi * 2.4
        r = 0.18 * (1.0 - 0.55 * v)
        x = s * 0.08 * (1.0 - v * 0.5)
        y = r * math.sin(angle)
        z = 0.15 + r * (1.0 - math.cos(angle)) + v * 0.12
        return Vector((x, y, z))
    elif stage == 1:  # Unfurling
        curl = max(0.0, v - 0.55) * 2.2
        x = s * profile * 0.45
        y = v * 0.65 - 0.15 * math.sin(curl * math.pi)
        z = 0.25 * math.sin(v * math.pi * 0.8) + 0.06 * abs(s)
        return Vector((x, y, z))
    elif stage == 2:  # Mature broad frond with midrib channel
        x = s * profile * 0.68 + 0.05 * math.sin(v * 4.0)
        y = v * 1.05
        z = 0.16 * math.sin(v * math.pi) - 0.08 * (1.0 - abs(s)) + 0.03 * math.cos(s * 3.0)
        return Vector((x, y, z))
    else:  # Senescent inward curl & droop
        x = s * profile * 0.36
        y = v * 0.82
        z = -0.22 * v * v + 0.14 * (s * s)
        return Vector((x, y, z))


def pitcher_pos(stage: int, u: float, v: float) -> Vector:
    # Cylindrical urn wrapped via u in [0..1]
    ang = u * math.pi * 2.0
    if stage == 0:
        r = 0.12 * math.sin(v * math.pi * 0.9 + 0.1)
        h = v * 0.32
    elif stage == 1:
        r = (0.14 + 0.14 * math.sin(v * math.pi)) * (1.0 - 0.2 * v)
        h = v * 0.68
    elif stage == 2:
        # Bulging mottled urn with flared peristome rim near v=0.85
        belly = 0.28 * math.sin(v * math.pi * 0.85)
        rim = 0.12 * math.exp(-((v - 0.88) ** 2) / 0.01)
        r = 0.08 + belly + rim
        h = v * 1.0
    else:
        # Slumped senescent pitcher
        belly = 0.22 * math.sin(v * math.pi * 0.85) * (0.7 + 0.3 * math.cos(ang * 2.0))
        r = 0.06 + belly
        h = v * 0.72
    bend_y = 0.15 * math.sin(v * math.pi) if stage >= 2 else 0.0
    return Vector((r * math.cos(ang), r * math.sin(ang) + bend_y, h))


def moss_tuft_pos(stage: int, u: float, v: float) -> Vector:
    # Multi-shoot bryophyte tuft fanned radially
    s = (u - 0.5) * 2.0
    fan = s * 0.35 * (0.2 + 0.8 * v)
    if stage == 0:
        return Vector((fan * 0.3, s * 0.05, v * 0.22))
    elif stage == 1:
        return Vector((fan * 0.7, 0.12 * v * v, v * 0.55))
    elif stage == 2:
        return Vector((fan, 0.18 * math.sin(v * math.pi) + 0.05 * math.cos(s * 6.0), v * 0.88))
    else:
        return Vector((fan * 0.85, 0.14 * v, v * 0.78))


def lichen_blister_pos(stage: int, u: float, v: float) -> Vector:
    ang = u * math.pi * 2.0
    r_base = math.sin(v * math.pi * 0.92)
    if stage == 0:
        r = 0.22 * r_base
        h = 0.06 * math.sin(v * math.pi)
    elif stage == 1:
        r = 0.34 * r_base
        h = 0.22 * math.sin(v * math.pi)
    elif stage == 2:
        # Turgid translucent water-blister
        r = 0.44 * r_base * (1.0 + 0.12 * math.cos(ang * 3.0))
        h = 0.46 * math.sin(v * math.pi)
    else:
        # Collapsed dimpled spore lobe
        r = 0.38 * r_base
        h = 0.12 * math.sin(v * math.pi) - 0.08 * math.sin(v * math.pi * 2.0)
    return Vector((r * math.cos(ang), r * math.sin(ang), max(0.0, h)))


def build_fauna_meshes():
    # 1. Pebble-Back Shredder (squat carapace + sand-grain bumps)
    clear_scene()
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=2, radius=0.5)
    for v in bm.verts:
        v.co.x *= 0.85
        v.co.y *= 1.25
        v.co.z = max(0.0, v.co.z * 0.55 + 0.15)
        if v.co.z > 0.2:
            v.co.z += 0.06 * math.sin(v.co.x * 14.0) * math.cos(v.co.y * 14.0)
    mesh = bpy.data.meshes.new("pebble_back_shredder")
    bm.to_mesh(mesh); bm.free()
    for p in mesh.polygons: p.use_smooth = True
    obj = bpy.data.objects.new("pebble_back_shredder", mesh)
    bpy.context.collection.objects.link(obj)
    export_glb(obj, OUT_FAUNA / "pebble_back_shredder.glb")

    # 2. Glass-Edge Aerator (segmented wedge-head burrower)
    clear_scene()
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=12, v_segments=10, radius=0.45)
    for v in bm.verts:
        v.co.y *= 2.2
        v.co.x *= 0.55
        v.co.z *= 0.45
        seg = 1.0 + 0.12 * math.sin(v.co.y * 16.0)
        v.co.x *= seg
        v.co.z *= seg
    mesh = bpy.data.meshes.new("glass_edge_aerator")
    bm.to_mesh(mesh); bm.free()
    for p in mesh.polygons: p.use_smooth = True
    obj = bpy.data.objects.new("glass_edge_aerator", mesh)
    bpy.context.collection.objects.link(obj)
    export_glb(obj, OUT_FAUNA / "glass_edge_aerator.glb")

    # 3. Lichen-Fringe Grazer (flat suction-bellied bark-clinger)
    clear_scene()
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=2, radius=0.5)
    for v in bm.verts:
        v.co.x *= 0.95
        v.co.y *= 1.4
        v.co.z = max(0.0, v.co.z * 0.35 + 0.06)
    mesh = bpy.data.meshes.new("lichen_fringe_grazer")
    bm.to_mesh(mesh); bm.free()
    for p in mesh.polygons: p.use_smooth = True
    obj = bpy.data.objects.new("lichen_fringe_grazer", mesh)
    bpy.context.collection.objects.link(obj)
    export_glb(obj, OUT_FAUNA / "lichen_fringe_grazer.glb")
    print("Built 3 utility fauna GLBs.")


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


def build_hardscape_meshes():
    layout = json.loads(LAYOUT_PATH.read_text(encoding="utf-8"))

    # 1. Terrain floor (in meters: cm * 0.01, Godot space X=[0..0.6], Z=[0..0.6])
    # In Blender Z-up, export_yup=True maps (x, y, z)_blender -> (x, z, -y)_gltf!
    # So to land at (gx, gy, gz) in Godot, Blender coords are (gx, -gz, gy)!
    clear_scene()
    n = 64
    verts = []
    uvs = []
    faces = []
    for iz in range(n + 1):
        z_cm = (iz / n) * 60.0
        for ix in range(n + 1):
            x_cm = (ix / n) * 60.0
            y_cm = eval_terrain_cm(x_cm, z_cm)
            verts.append(Vector((x_cm * 0.01, -z_cm * 0.01, y_cm * 0.01)))
            uvs.append((ix / n, iz / n))

    for iz in range(n):
        for ix in range(n):
            a = iz * (n + 1) + ix
            b = a + 1
            c = (iz + 1) * (n + 1) + ix
            d = c + 1
            faces.append((a, c, d, b))

    # Add solid soil cross-section skirt down to y=0 around all 4 edges with proper side UVs
    def add_skirt_strip(coords_fn):
        strip_top = []
        strip_bot = []
        for k in range(n + 1):
            x_cm, z_cm, u_coord = coords_fn(k)
            y_cm = eval_terrain_cm(x_cm, z_cm)
            t_idx = len(verts)
            verts.append(Vector((x_cm * 0.01, -z_cm * 0.01, y_cm * 0.01)))
            uvs.append((u_coord, y_cm / 15.0))
            b_idx = len(verts)
            verts.append(Vector((x_cm * 0.01, -z_cm * 0.01, 0.0)))
            uvs.append((u_coord, 0.0))
            strip_top.append(t_idx)
            strip_bot.append(b_idx)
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
    for p in mesh.polygons:
        p.use_smooth = True
    mesh.update()
    uv_layer = mesh.uv_layers.new(name="UVMap")
    for poly in mesh.polygons:
        for li in poly.loop_indices:
            vid = mesh.loops[li].vertex_index
            uv_layer.data[li].uv = uvs[vid]

    obj = bpy.data.objects.new("terrain_floor", mesh)
    bpy.context.collection.objects.link(obj)
    export_glb(obj, OUT_HARDSCAPE / "terrain_floor.glb")

    # 2. Driftwood Arch
    clear_scene()
    pts = [Vector((p[0] * 0.01, -p[2] * 0.01, p[1] * 0.01)) for p in layout["driftwood_arch"]["control_points_cm"]]
    r_base = layout["driftwood_arch"]["base_radius_cm"] * 0.01
    r_tip = layout["driftwood_arch"]["tip_radius_cm"] * 0.01

    curve_data = bpy.data.curves.new("driftwood_curve", type="CURVE")
    curve_data.dimensions = "3D"
    curve_data.resolution_u = 16
    curve_data.bevel_depth = 1.0
    curve_data.bevel_resolution = 6
    spline = curve_data.splines.new("NURBS")
    spline.points.add(len(pts) - 1)
    for i, p in enumerate(pts):
        spline.points[i].co = (p.x, p.y, p.z, 1.0)
        t = i / max(1, len(pts) - 1)
        spline.points[i].radius = r_base + (r_tip - r_base) * t
    spline.use_endpoint_u = True

    dw_obj = bpy.data.objects.new("driftwood_arch", curve_data)
    bpy.context.collection.objects.link(dw_obj)
    bpy.context.view_layer.objects.active = dw_obj
    dw_obj.select_set(True)
    bpy.ops.object.convert(target="MESH")
    export_glb(dw_obj, OUT_HARDSCAPE / "driftwood_arch.glb")

    # 3. River Stones
    clear_scene()
    bm = bmesh.new()
    for st in layout["river_stones"]:
        c = Vector((st["center_cm"][0] * 0.01, -st["center_cm"][2] * 0.01, st["center_cm"][1] * 0.01))
        rad = st["radius_cm"] * 0.01
        flat = st["flatten_y"]
        res = bmesh.ops.create_icosphere(bm, subdivisions=2, radius=rad)
        for v in res["verts"]:
            v.co.z *= flat
            v.co += c
    smesh = bpy.data.meshes.new("river_stones")
    bm.to_mesh(smesh); bm.free()
    for p in smesh.polygons: p.use_smooth = True
    sobj = bpy.data.objects.new("river_stones", smesh)
    bpy.context.collection.objects.link(sobj)
    export_glb(sobj, OUT_HARDSCAPE / "river_stones.glb")
    print("Built hardscape GLBs (terrain_floor, driftwood_arch, river_stones).")


def main():
    build_grid_organ("resin_strangler_frond", cols=9, rows=16, pos_fn=frond_pos)
    build_grid_organ("pitcher_fungus_urn", cols=14, rows=14, pos_fn=pitcher_pos)
    build_grid_organ("drip_moss_tuft", cols=7, rows=10, pos_fn=moss_tuft_pos)
    build_grid_organ("bladder_lichen_blister", cols=12, rows=8, pos_fn=lichen_blister_pos)
    build_fauna_meshes()
    build_hardscape_meshes()
    print("All Blender 5.2 assets built successfully.")


if __name__ == "__main__":
    main()
