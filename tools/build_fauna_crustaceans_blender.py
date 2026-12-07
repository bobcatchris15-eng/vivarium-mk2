"""
Blender 5.2 Procedural Crustacean Fauna Asset Builder for Vivarium Mk 2.
Builds 14 anatomical crustacean species GLBs into src/RenderClient/assets/species/<id>/model.glb.

Coordinate convention:
  - Blender -Y = anterior (head/rostrum), +Y = posterior (telson/uropods), +Z = dorsal, z=0 = ground.
  - Exported with export_yup=True so glTF +Z is forward and +Y is up (matching GrowthBridge.cs).

Vertex COLOR_0 (linear RGBA):
  - R: Crease / sternal / inter-tergite AO (0.22 .. 1.0)
  - G: Material region tag:
       0.05 = glossy dark obsidian compound eye cornea
       0.25 = iridescent / translucent accent (shrimp fans, mantis armor, fiddler claw, amber frill)
       0.55 = primary calcified carapace / tergite plates
       0.80 = articulated legs, antennae, cheliped stalks
       0.95 = matte calcareous shell / mineral crest
  - B: Speckle / mottle mask (0.0 .. 1.0)
  - A: Per-plate / per-appendage ID (0.0 .. 1.0)
"""

import math
import os
import random
import time
from pathlib import Path

import bmesh
import bpy
from mathutils import Matrix, Vector

REPO_ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = REPO_ROOT / "src" / "RenderClient" / "assets" / "species"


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


def clamp01(x: float) -> float:
    return 0.0 if x < 0.0 else (1.0 if x > 1.0 else x)


def sub_id(seed: int) -> float:
    return ((seed * 37 + 13) % 97) / 96.0


class CrustaceanMesh:
    """High-detail crustacean bmesh builder with per-vertex linear COLOR_0 and clean UVs."""

    def __init__(self, name: str):
        self.name = name
        self.verts: list[Vector] = []
        self.faces: list[tuple[int, ...]] = []
        self.uvs: list[tuple[float, float]] = []
        self.cols: list[tuple[float, float, float, float]] = []

    def push_v(
        self,
        pos: Vector,
        uv: tuple[float, float],
        ao: float = 0.95,
        tag: float = 0.55,
        speck: float = 0.5,
        part_id: float = 0.5,
    ) -> int:
        idx = len(self.verts)
        self.verts.append(pos)
        self.uvs.append(uv)
        self.cols.append((clamp01(ao), clamp01(tag), clamp01(speck), clamp01(part_id)))
        return idx

    def add_lofted_tube(
        self,
        pts: list[Vector],
        radii: list[float] | list[tuple[float, float]],
        sides: int = 10,
        tag: float = 0.80,
        speck: float = 0.45,
        part_id: float = 0.5,
        ao_start: float = 0.35,
        ao_mid: float = 0.94,
        ao_end: float = 0.80,
        cap_start: bool = True,
        cap_end: bool = True,
        uv_scale: float = 2.0,
    ):
        """Lofted elliptical/circular tube along 3D spine with smooth dome pole caps."""
        n = len(pts)
        if n < 2:
            return
        ring_starts = []
        arc = 0.0
        prev_up = Vector((0, 0, 1))

        for i in range(n):
            p = pts[i]
            if i > 0:
                arc += (p - pts[i - 1]).length
            if i == 0:
                tang = (pts[1] - pts[0]).normalized()
            elif i == n - 1:
                tang = (pts[-1] - pts[-2]).normalized()
            else:
                tang = (pts[i + 1] - pts[i - 1]).normalized()
            if tang.length < 1e-6:
                tang = Vector((0, 1, 0))

            if abs(tang.dot(prev_up)) > 0.94:
                prev_up = Vector((1, 0, 0)) if abs(tang.x) < 0.8 else Vector((0, 1, 0))
            right = tang.cross(prev_up).normalized()
            up = right.cross(tang).normalized()
            prev_up = up

            r_val = radii[i]
            if isinstance(r_val, tuple):
                rx, rz = r_val
            else:
                rx = rz = r_val

            t_frac = i / (n - 1)
            if t_frac < 0.25:
                ao = ao_start + (ao_mid - ao_start) * (t_frac / 0.25)
            else:
                ao = ao_mid + (ao_end - ao_mid) * ((t_frac - 0.25) / 0.75)

            r_start = len(self.verts)
            ring_starts.append(r_start)
            for s in range(sides):
                ang = (s / sides) * math.tau
                ca, sa = math.cos(ang), math.sin(ang)
                pos = p + right * (ca * rx) + up * (sa * rz)
                u = 0.5 + 0.45 * math.sin(ang * 0.5)
                v = arc * uv_scale
                self.push_v(pos, (u, v), ao=ao, tag=tag, speck=speck, part_id=part_id)

        for i in range(n - 1):
            r0 = ring_starts[i]
            r1 = ring_starts[i + 1]
            for s in range(sides):
                sn = (s + 1) % sides
                self.faces.append((r0 + s, r0 + sn, r1 + sn, r1 + s))

        if cap_start:
            t0 = (pts[1] - pts[0]).normalized()
            rx0 = radii[0][0] if isinstance(radii[0], tuple) else radii[0]
            c0 = self.push_v(pts[0] - t0 * (rx0 * 0.35), (0.5, 0.0), ao=ao_start, tag=tag, speck=speck, part_id=part_id)
            r0 = ring_starts[0]
            for s in range(sides):
                sn = (s + 1) % sides
                self.faces.append((c0, r0 + sn, r0 + s))

        if cap_end:
            t1 = (pts[-1] - pts[-2]).normalized()
            rx1 = radii[-1][0] if isinstance(radii[-1], tuple) else radii[-1]
            c1 = self.push_v(pts[-1] + t1 * (rx1 * 0.45), (0.5, arc * uv_scale), ao=ao_end, tag=tag, speck=speck, part_id=part_id)
            r1 = ring_starts[-1]
            for s in range(sides):
                sn = (s + 1) % sides
                self.faces.append((r1 + s, r1 + sn, c1))

    def add_ellipsoid(
        self,
        center: Vector,
        rx: float,
        ry: float,
        rz: float,
        stacks: int = 8,
        slices: int = 14,
        rot: Matrix | None = None,
        tag: float = 0.55,
        speck: float = 0.5,
        part_id: float = 0.5,
        base_ao: float = 0.92,
        flatten_ventral: float = 0.85,
        noise_amp: float = 0.0,
        seed: int = 1,
    ):
        """Smooth UV-mapped ellipsoid with optional ventral flattening & organic micro-sculpture."""
        rng = random.Random(seed)
        ring_starts = []
        for i in range(1, stacks):
            phi = (i / stacks) * math.pi  # 0 (top +Z) -> pi (bottom -Z)
            sp, cp = math.sin(phi), math.cos(phi)
            r_start = len(self.verts)
            ring_starts.append(r_start)
            for s in range(slices):
                theta = (s / slices) * math.tau
                ct, st = math.cos(theta), math.sin(theta)
                n_jit = 1.0 + (rng.uniform(-noise_amp, noise_amp) if noise_amp > 0.0 else 0.0)
                z_scale = rz * (flatten_ventral if cp < 0.0 else 1.0)
                local = Vector((ct * sp * rx * n_jit, st * sp * ry * n_jit, cp * z_scale * n_jit))
                if rot is not None:
                    local = rot @ local
                pos = center + local
                ao = base_ao * (0.68 if cp < -0.3 else 1.0)
                u = 0.5 + 0.45 * math.sin(theta * 0.5)
                v = i / stacks
                self.push_v(pos, (u, v), ao=ao, tag=tag, speck=speck, part_id=part_id)

        top_l = Vector((0, 0, rz))
        bot_l = Vector((0, 0, -rz * flatten_ventral))
        if rot is not None:
            top_l = rot @ top_l
            bot_l = rot @ bot_l
        top_v = self.push_v(center + top_l, (0.5, 0.0), ao=base_ao, tag=tag, speck=speck, part_id=part_id)
        bot_v = self.push_v(center + bot_l, (0.5, 1.0), ao=base_ao * 0.65, tag=tag, speck=speck, part_id=part_id)

        # Top cap
        r_first = ring_starts[0]
        for s in range(slices):
            sn = (s + 1) % slices
            self.faces.append((top_v, r_first + s, r_first + sn))
        # Mid quads
        for i in range(len(ring_starts) - 1):
            r0 = ring_starts[i]
            r1 = ring_starts[i + 1]
            for s in range(slices):
                sn = (s + 1) % slices
                self.faces.append((r0 + s, r1 + s, r1 + sn, r0 + sn))
        # Bottom cap
        r_last = ring_starts[-1]
        for s in range(slices):
            sn = (s + 1) % slices
            self.faces.append((r_last + s, bot_v, r_last + sn))

    def add_tergite_plate(
        self,
        center: Vector,
        half_w: float,
        length: float,
        height: float,
        arch_pitch: float = 0.0,
        flare_skirt: float = 0.025,
        keel_height: float = 0.0,
        thick: float = 0.014,
        tag: float = 0.55,
        part_id: float = 0.5,
        speck: float = 0.65,
        arch_segs: int = 11,
        len_segs: int = 4,
    ):
        """
        Overlapping dorsal crustacean tergite plate with curved arch, flared epimeral skirts,
        beveled posterior overlapping lip, and recessed inter-tergite crease AO.
        """
        rot = Matrix.Rotation(arch_pitch, 3, "X")
        top_grid = []
        bot_grid = []

        for j in range(len_segs):
            v_frac = j / (len_segs - 1)  # 0=anterior (tucked under prev), 1=posterior (overlapping next)
            y_off = (v_frac - 0.5) * length
            tuck_z = -0.008 * (1.0 - v_frac)
            lip_flare = 0.006 * max(0.0, v_frac - 0.6)
            w_scale = 0.92 + 0.10 * v_frac
            ao_edge = 0.34 if j == 0 else (0.98 if j == 1 else (0.90 if j == 2 else 0.72))

            row_top = []
            row_bot = []
            for i in range(arch_segs):
                u_frac = i / (arch_segs - 1)  # 0=left skirt, 0.5=midline, 1=right skirt
                ang = (u_frac - 0.5) * math.pi  # -pi/2 .. +pi/2
                sx = math.sin(ang) * half_w * w_scale
                # Flared epimeral skirt at lateral edges
                edge_f = abs(u_frac - 0.5) * 2.0
                sx += math.copysign(flare_skirt * (edge_f ** 2.2), sx) if abs(sx) > 1e-4 else 0.0
                sz = math.cos(ang) * height + tuck_z + lip_flare
                if keel_height > 0.0:
                    sz += keel_height * max(0.0, 1.0 - (edge_f * 2.6)) ** 2

                p_top = center + rot @ Vector((sx, y_off, sz))
                p_bot = center + rot @ Vector((sx * 0.94, y_off, sz - thick))

                uv = (u_frac, v_frac)
                row_top.append(self.push_v(p_top, uv, ao=ao_edge, tag=tag, speck=speck, part_id=part_id))
                row_bot.append(self.push_v(p_bot, uv, ao=ao_edge * 0.45, tag=tag, speck=0.15, part_id=part_id))
            top_grid.append(row_top)
            bot_grid.append(row_bot)

        for j in range(len_segs - 1):
            for i in range(arch_segs - 1):
                self.faces.append((top_grid[j][i], top_grid[j + 1][i], top_grid[j + 1][i + 1], top_grid[j][i + 1]))
                self.faces.append((bot_grid[j][i], bot_grid[j][i + 1], bot_grid[j + 1][i + 1], bot_grid[j + 1][i]))

        # Stitch anterior, posterior, and lateral rims so plate is solid & watertight
        for i in range(arch_segs - 1):
            self.faces.append((top_grid[0][i], top_grid[0][i + 1], bot_grid[0][i + 1], bot_grid[0][i]))
            self.faces.append((top_grid[-1][i], bot_grid[-1][i], bot_grid[-1][i + 1], top_grid[-1][i + 1]))
        for j in range(len_segs - 1):
            self.faces.append((top_grid[j][0], bot_grid[j][0], bot_grid[j + 1][0], top_grid[j + 1][0]))
            self.faces.append((top_grid[j][-1], top_grid[j + 1][-1], bot_grid[j + 1][-1], bot_grid[j][-1]))

    def add_carapace_shield(
        self,
        center: Vector,
        half_w: float,
        length: float,
        height: float,
        rostrum_len: float = 0.04,
        posterior_taper: float = 0.78,
        cervical_dip: float = 0.012,
        lateral_spines: int = 0,
        tag: float = 0.55,
        part_id: float = 0.4,
        speck: float = 0.6,
    ):
        """Sculpted decapod/notostracan cephalothorax carapace with rostrum, branchial lobes, and cervical groove."""
        len_segs = 8
        arch_segs = 13
        grid_t = []
        grid_b = []

        for j in range(len_segs):
            vf = j / (len_segs - 1)  # 0 = anterior rostrum, 1 = posterior margin
            y_off = (vf - 0.5) * length
            if vf < 0.14:
                w_prof = 0.25 + 0.55 * (vf / 0.14)
                y_off -= rostrum_len * (1.0 - vf / 0.14)
            elif vf < 0.55:
                w_prof = 0.80 + 0.25 * math.sin((vf - 0.14) / 0.41 * math.pi * 0.65)
            else:
                w_prof = 1.0 - (1.0 - posterior_taper) * ((vf - 0.55) / 0.45)

            # Cervical groove around vf = 0.42
            groove = cervical_dip * math.exp(-((vf - 0.42) / 0.08) ** 2)
            dome_z = math.sin(min(1.0, vf * 1.15) * math.pi * 0.82) * height - groove
            ao_v = 0.48 if abs(vf - 0.42) < 0.07 else 0.96

            row_t = []
            row_b = []
            for i in range(arch_segs):
                uf = i / (arch_segs - 1)
                ang = (uf - 0.5) * math.pi
                sx = math.sin(ang) * half_w * w_prof
                sz = math.cos(ang) * dome_z
                if vf < 0.12 and abs(uf - 0.5) < 0.15:
                    sz += 0.008  # Slight rostral keel
                row_t.append(self.push_v(center + Vector((sx, y_off, sz)), (uf, vf), ao=ao_v, tag=tag, speck=speck, part_id=part_id))
                row_b.append(self.push_v(center + Vector((sx * 0.90, y_off, max(-0.01, sz * 0.45 - 0.018))), (uf, vf), ao=0.32, tag=tag, speck=0.15, part_id=part_id))
            grid_t.append(row_t)
            grid_b.append(row_b)

        for j in range(len_segs - 1):
            for i in range(arch_segs - 1):
                self.faces.append((grid_t[j][i], grid_t[j + 1][i], grid_t[j + 1][i + 1], grid_t[j][i + 1]))
                self.faces.append((grid_b[j][i], grid_b[j][i + 1], grid_b[j + 1][i + 1], grid_b[j + 1][i]))
        for i in range(arch_segs - 1):
            self.faces.append((grid_t[0][i], grid_t[0][i + 1], grid_b[0][i + 1], grid_b[0][i]))
            self.faces.append((grid_t[-1][i], grid_b[-1][i], grid_b[-1][i + 1], grid_t[-1][i + 1]))
        for j in range(len_segs - 1):
            self.faces.append((grid_t[j][0], grid_b[j][0], grid_b[j + 1][0], grid_t[j + 1][0]))
            self.faces.append((grid_t[j][-1], grid_t[j + 1][-1], grid_b[j + 1][-1], grid_b[j][-1]))

        if lateral_spines > 0:
            for k in range(lateral_spines):
                yf = 0.22 + (k / max(1, lateral_spines - 1)) * 0.45
                yy = center.y + (yf - 0.5) * length
                for sgn in (-1, 1):
                    p0 = Vector((sgn * half_w * 0.92, yy, center.z + height * 0.15))
                    p1 = p0 + Vector((sgn * 0.024, -0.018, 0.008))
                    self.add_lofted_tube([p0, p1], [0.012, 0.002], sides=5, tag=tag, speck=0.2, part_id=part_id + 0.1)

    def add_compound_eye(
        self,
        socket: Vector,
        cornea_pos: Vector,
        cornea_r: float = 0.016,
        stalk_r: float = 0.008,
        part_id: float = 0.15,
    ):
        """Stalked or sessile compound eye with glossy obsidian cornea (G=0.05)."""
        if (cornea_pos - socket).length > cornea_r * 0.6:
            self.add_lofted_tube(
                [socket, (socket + cornea_pos) * 0.5, cornea_pos],
                [stalk_r * 1.1, stalk_r * 0.85, stalk_r * 0.95],
                sides=6,
                tag=0.80,
                speck=0.1,
                part_id=part_id,
                ao_start=0.25,
                ao_mid=0.85,
                ao_end=0.70,
            )
        self.add_ellipsoid(
            cornea_pos,
            cornea_r,
            cornea_r * 1.08,
            cornea_r,
            stacks=6,
            slices=10,
            tag=0.05,
            speck=0.0,
            part_id=0.05,
            base_ao=1.0,
            flatten_ventral=1.0,
        )

    def add_crustacean_leg(
        self,
        coxa: Vector,
        merus: Vector,
        carpus: Vector,
        propodus: Vector,
        dactylus: Vector,
        r_base: float = 0.014,
        tag: float = 0.80,
        part_id: float = 0.65,
    ):
        """5-segment articulated pereiopod (coxa -> merus -> carpus -> propodus -> dactylus)."""
        # Sternal coxa socket collar
        self.add_ellipsoid(coxa, r_base * 1.4, r_base * 1.4, r_base * 1.1, stacks=4, slices=8, tag=tag, speck=0.2, part_id=part_id, base_ao=0.28)
        self.add_lofted_tube(
            [coxa, merus, carpus, propodus, dactylus],
            [r_base * 1.15, r_base * 0.95, r_base * 0.78, r_base * 0.52, max(0.0025, r_base * 0.22)],
            sides=7,
            tag=tag,
            speck=0.35,
            part_id=part_id,
            ao_start=0.26,
            ao_mid=0.92,
            ao_end=0.72,
        )

    def add_cheliped(
        self,
        shoulder: Vector,
        elbow: Vector,
        wrist: Vector,
        palm_center: Vector,
        palm_rx: float,
        palm_ry: float,
        palm_rz: float,
        finger_dir: Vector,
        finger_len: float,
        tag_arm: float = 0.80,
        tag_claw: float = 0.55,
        part_id: float = 0.72,
    ):
        """Articulated crustacean cheliped: arm segments + bulbous palm + fixed pollex + curved dactylus pincer."""
        self.add_lofted_tube(
            [shoulder, elbow, wrist, palm_center],
            [palm_rx * 0.45, palm_rx * 0.55, palm_rx * 0.62, palm_rx * 0.75],
            sides=8,
            tag=tag_arm,
            speck=0.3,
            part_id=part_id,
            ao_start=0.26,
            ao_mid=0.90,
            ao_end=0.85,
        )
        fdir = finger_dir.normalized()
        yaw = math.atan2(-fdir.x, fdir.y)
        rot = Matrix.Rotation(yaw, 3, "Z")
        self.add_ellipsoid(
            palm_center,
            palm_rx,
            palm_ry,
            palm_rz,
            stacks=7,
            slices=12,
            rot=rot,
            tag=tag_claw,
            speck=0.45,
            part_id=part_id + 0.08,
            base_ao=0.95,
            flatten_ventral=0.90,
        )
        # Fixed lower finger (pollex) & curved upper finger (dactylus)
        f_base = palm_center + fdir * (palm_ry * 0.78)
        up = Vector((0, 0, 1))
        pollex_pts = [
            f_base - up * (palm_rz * 0.25),
            f_base + fdir * (finger_len * 0.55) - up * (palm_rz * 0.16),
            f_base + fdir * finger_len + up * (palm_rz * 0.04),
        ]
        dactyl_pts = [
            f_base + up * (palm_rz * 0.30),
            f_base + fdir * (finger_len * 0.52) + up * (palm_rz * 0.28),
            f_base + fdir * (finger_len * 0.96) + up * (palm_rz * 0.08),
        ]
        fr = max(0.008, palm_rx * 0.36)
        self.add_lofted_tube(pollex_pts, [fr, fr * 0.62, fr * 0.18], sides=6, tag=tag_claw, speck=0.25, part_id=part_id + 0.12, ao_start=0.70, ao_mid=0.95, ao_end=0.82)
        self.add_lofted_tube(dactyl_pts, [fr * 0.95, fr * 0.58, fr * 0.16], sides=6, tag=tag_claw, speck=0.25, part_id=part_id + 0.15, ao_start=0.70, ao_mid=0.95, ao_end=0.82)

    def add_antenna(
        self,
        pts: list[Vector],
        r_base: float = 0.010,
        tag: float = 0.80,
        part_id: float = 0.88,
    ):
        n = len(pts)
        radii = [max(0.0018, r_base * ((1.0 - i / max(1, n - 1)) ** 0.85)) for i in range(n)]
        self.add_lofted_tube(pts, radii, sides=5, tag=tag, speck=0.2, part_id=part_id, ao_start=0.30, ao_mid=0.90, ao_end=0.80)

    def add_tail_fan(
        self,
        base: Vector,
        fan_len: float = 0.10,
        fan_w: float = 0.075,
        pitch: float = -0.15,
        tag: float = 0.25,
        part_id: float = 0.82,
    ):
        """Central telson + 2 pairs of overlapping fanned uropod blades."""
        # Central telson
        self.add_tergite_plate(
            base + Vector((0, fan_len * 0.45, 0)),
            half_w=fan_w * 0.26,
            length=fan_len * 0.95,
            height=0.012,
            arch_pitch=pitch,
            flare_skirt=0.0,
            thick=0.008,
            tag=tag,
            part_id=part_id,
            arch_segs=7,
            len_segs=3,
        )
        # Left & right endopod + exopod fan blades
        for sgn in (-1, 1):
            for idx, (ang_z, sc) in enumerate(((0.35, 0.85), (0.72, 0.95))):
                dx = sgn * math.sin(ang_z) * fan_len * 0.55
                dy = math.cos(ang_z) * fan_len * 0.50
                c = base + Vector((dx, dy, -0.004 * (idx + 1)))
                rot = Matrix.Rotation(-sgn * ang_z, 3, "Z") @ Matrix.Rotation(pitch, 3, "X")
                self.add_ellipsoid(
                    c,
                    fan_w * 0.24 * sc,
                    fan_len * 0.46 * sc,
                    0.007,
                    stacks=4,
                    slices=8,
                    rot=rot,
                    tag=tag,
                    speck=0.3,
                    part_id=part_id + 0.04 * (idx + 1),
                    base_ao=0.88,
                    flatten_ventral=1.0,
                )

    def add_spiral_turret_shell(self, apex: Vector, aperture_center: Vector):
        """3.5-whorl logarithmic-spiral calcareous turret shell with ribbed sutures for Pebble-Turret Hermit."""
        whorls = 3.2
        steps = 44
        sides = 14
        ring_starts = []
        for k in range(steps):
            t = k / (steps - 1)  # 0=apex, 1=aperture
            theta = t * whorls * math.tau
            r_tube = 0.008 + 0.095 * (t ** 1.45)
            r_helix = 0.004 + 0.078 * (t ** 1.25)
            # Axis slopes from posterior-up apex toward anterior-down aperture
            axis_p = apex.lerp(aperture_center, t)
            ca, sa = math.cos(theta), math.sin(theta)
            rad_dir = Vector((ca, sa * 0.35, sa * 0.94)).normalized()
            tang = Vector((-sa, 0.25, ca * 0.94)).normalized()
            nrm = tang.cross(rad_dir).normalized()
            c_ring = axis_p + rad_dir * r_helix

            r_start = len(self.verts)
            ring_starts.append(r_start)
            rib = 1.0 + 0.08 * math.sin(theta * 6.0)
            for s in range(sides):
                phi = (s / sides) * math.tau
                cp, sp = math.cos(phi), math.sin(phi)
                pos = c_ring + (rad_dir * cp + nrm * sp) * (r_tube * rib)
                ao = 0.32 if cp < -0.55 else 0.94
                self.push_v(pos, (s / sides, t * 4.0), ao=ao, tag=0.95, speck=0.80, part_id=0.15 + 0.7 * t)

        for k in range(steps - 1):
            r0 = ring_starts[k]
            r1 = ring_starts[k + 1]
            for s in range(sides):
                sn = (s + 1) % sides
                self.faces.append((r0 + s, r0 + sn, r1 + sn, r1 + s))

        # Cap apex
        c0 = self.push_v(apex, (0.5, 0.0), ao=0.75, tag=0.95, speck=0.8, part_id=0.15)
        for s in range(sides):
            sn = (s + 1) % sides
            self.faces.append((c0, ring_starts[0] + sn, ring_starts[0] + s))

    def finish_and_export(self, out_path: Path):
        clear_scene()
        mesh = bpy.data.meshes.new(self.name)
        mesh.from_pydata(self.verts, [], self.faces)
        for p in mesh.polygons:
            p.use_smooth = True
        mesh.update()

        uv1 = mesh.uv_layers.new(name="UVMap")
        col_attr = mesh.color_attributes.new(name="Col", type="FLOAT_COLOR", domain="CORNER")
        mesh.color_attributes.active_color_index = 0

        for poly in mesh.polygons:
            for li in poly.loop_indices:
                vid = mesh.loops[li].vertex_index
                uv1.data[li].uv = self.uvs[vid]
                col_attr.data[li].color = self.cols[vid]

        obj = bpy.data.objects.new(self.name, mesh)
        bpy.context.collection.objects.link(obj)
        export_glb(obj, out_path)
        print(f"  Exported {self.name}: {len(self.verts)} verts, {len(self.faces)} faces -> {out_path.name}")


# ==============================================================================
# 14 CRUSTACEAN SPECIES BUILDERS
# ==============================================================================

def build_shale_pill_isopod():
    """Domed 7-tergite pillbug (Armadillidium/Cubaris) with scalloped epimera & tucked antennae."""
    m = CrustaceanMesh("shale_pill_isopod")
    # Cephalon (head shield) tucked cleanly under first tergite
    m.add_ellipsoid(Vector((0, -0.225, 0.066)), 0.122, 0.082, 0.074, stacks=7, slices=14, tag=0.55, part_id=0.12)
    # 7 overlapping pereon tergite plates
    widths = [0.155, 0.185, 0.198, 0.200, 0.192, 0.175, 0.148]
    heights = [0.092, 0.112, 0.122, 0.124, 0.118, 0.104, 0.088]
    for i in range(7):
        y = -0.18 + i * 0.062
        z = 0.052 + 0.014 * math.sin((i / 6.0) * math.pi)
        m.add_tergite_plate(
            Vector((0, y, z)),
            half_w=widths[i],
            length=0.078,
            height=heights[i],
            arch_pitch=-0.12 if i < 2 else (0.14 if i > 4 else 0.0),
            flare_skirt=0.016,
            thick=0.014,
            tag=0.55,
            part_id=0.22 + i * 0.08,
        )
    # Pleon + rounded telson dome
    for i in range(3):
        y = 0.23 + i * 0.038
        w = 0.122 - i * 0.024
        h = 0.072 - i * 0.016
        m.add_tergite_plate(Vector((0, y, 0.044 - i * 0.008)), half_w=w, length=0.052, height=h, arch_pitch=0.25, flare_skirt=0.008, thick=0.012, tag=0.55, part_id=0.82 + i * 0.05)

    for sgn in (-1, 1):
        # Sessile lateral compound eyes
        m.add_compound_eye(Vector((sgn * 0.088, -0.245, 0.076)), Vector((sgn * 0.098, -0.252, 0.080)), cornea_r=0.014)
        # Elbowed geniculate isopod antennae
        a0 = Vector((sgn * 0.045, -0.285, 0.052))
        m.add_antenna([a0, a0 + Vector((sgn * 0.048, -0.055, 0.010)), a0 + Vector((sgn * 0.095, -0.025, -0.018))], r_base=0.011)
        # 6 pairs of short sturdy ventral walking legs
        for lg in range(6):
            yy = -0.16 + lg * 0.064
            xw = widths[lg] * 0.62
            m.add_crustacean_leg(
                Vector((sgn * xw * 0.72, yy, 0.042)),
                Vector((sgn * (xw + 0.025), yy, 0.048)),
                Vector((sgn * (xw + 0.052), yy, 0.062)),
                Vector((sgn * (xw + 0.065), yy, 0.025)),
                Vector((sgn * (xw + 0.068), yy, 0.0)),
                r_base=0.011,
                part_id=0.4 + lg * 0.05,
            )
    m.finish_and_export(OUT_DIR / "shale_pill_isopod" / "model.glb")


def build_amber_frill_sowbug():
    """Wide flattened Porcellio-style sowbug with flared epimeral skirts, dorsal keels, and uropod styli."""
    m = CrustaceanMesh("amber_frill_sowbug")
    m.add_ellipsoid(Vector((0, -0.23, 0.048)), 0.122, 0.078, 0.048, stacks=6, slices=14, tag=0.55, part_id=0.10)
    widths = [0.175, 0.215, 0.232, 0.235, 0.220, 0.195, 0.162]
    for i in range(7):
        y = -0.18 + i * 0.062
        m.add_tergite_plate(
            Vector((0, y, 0.042)),
            half_w=widths[i],
            length=0.076,
            height=0.062 - abs(i - 3) * 0.004,
            arch_pitch=0.05 if i > 4 else 0.0,
            flare_skirt=0.052,
            keel_height=0.012,
            thick=0.010,
            tag=0.25 if i % 2 == 0 else 0.55,
            part_id=0.20 + i * 0.08,
        )
    for i in range(3):
        m.add_tergite_plate(Vector((0, 0.23 + i * 0.036, 0.036 - i * 0.005)), half_w=0.125 - i * 0.026, length=0.048, height=0.042 - i * 0.008, flare_skirt=0.025, tag=0.25, part_id=0.80 + i * 0.05)

    for sgn in (-1, 1):
        m.add_compound_eye(Vector((sgn * 0.082, -0.255, 0.056)), Vector((sgn * 0.092, -0.262, 0.060)), cornea_r=0.013)
        a0 = Vector((sgn * 0.042, -0.295, 0.040))
        m.add_antenna([a0, a0 + Vector((sgn * 0.065, -0.075, 0.018)), a0 + Vector((sgn * 0.135, -0.135, 0.004)), a0 + Vector((sgn * 0.185, -0.175, -0.012))], r_base=0.010)
        # Rear styliform uropods
        u0 = Vector((sgn * 0.038, 0.315, 0.026))
        m.add_antenna([u0, u0 + Vector((sgn * 0.028, 0.065, 0.010)), u0 + Vector((sgn * 0.045, 0.125, 0.004))], r_base=0.012, tag=0.25)
        for lg in range(6):
            yy = -0.16 + lg * 0.064
            xw = widths[lg] * 0.68
            m.add_crustacean_leg(
                Vector((sgn * xw * 0.65, yy, 0.032)),
                Vector((sgn * (xw + 0.028), yy, 0.036)),
                Vector((sgn * (xw + 0.065), yy - 0.01, 0.052)),
                Vector((sgn * (xw + 0.085), yy - 0.015, 0.022)),
                Vector((sgn * (xw + 0.092), yy - 0.018, 0.0)),
                r_base=0.011,
                part_id=0.45 + lg * 0.05,
            )
    m.finish_and_export(OUT_DIR / "amber_frill_sowbug" / "model.glb")


def build_cinder_crest_slater():
    """Arid spiny/crested Hemilepistus-style slater with prominent dorsal ridge-crests."""
    m = CrustaceanMesh("cinder_crest_slater")
    m.add_ellipsoid(Vector((0, -0.225, 0.060)), 0.112, 0.078, 0.060, stacks=6, slices=14, tag=0.95, part_id=0.10)
    widths = [0.135, 0.162, 0.174, 0.174, 0.165, 0.148, 0.124]
    for i in range(7):
        y = -0.18 + i * 0.060
        m.add_tergite_plate(
            Vector((0, y, 0.055)),
            half_w=widths[i],
            length=0.072,
            height=0.088,
            flare_skirt=0.018,
            keel_height=0.034,
            thick=0.012,
            tag=0.95 if i % 2 == 0 else 0.55,
            part_id=0.20 + i * 0.08,
        )
        # Paired dorsal mineral tubercles/crests
        for sgn in (-1, 1):
            p0 = Vector((sgn * widths[i] * 0.42, y, 0.112))
            m.add_lofted_tube([p0, p0 + Vector((sgn * 0.014, 0.015, 0.034))], [0.016, 0.004], sides=6, tag=0.95, part_id=0.3 + i * 0.06)
    for i in range(3):
        m.add_tergite_plate(Vector((0, 0.22 + i * 0.034, 0.046 - i * 0.006)), half_w=0.105 - i * 0.022, length=0.044, height=0.056 - i * 0.010, keel_height=0.018, tag=0.55, part_id=0.82 + i * 0.05)

    for sgn in (-1, 1):
        m.add_compound_eye(Vector((sgn * 0.078, -0.245, 0.072)), Vector((sgn * 0.088, -0.252, 0.076)), cornea_r=0.014)
        a0 = Vector((sgn * 0.038, -0.285, 0.054))
        m.add_antenna([a0, a0 + Vector((sgn * 0.055, -0.065, 0.022)), a0 + Vector((sgn * 0.105, -0.115, 0.002))], r_base=0.011)
        for lg in range(6):
            yy = -0.16 + lg * 0.060
            xw = widths[lg] * 0.65
            m.add_crustacean_leg(
                Vector((sgn * xw * 0.7, yy, 0.048)),
                Vector((sgn * (xw + 0.025), yy, 0.055)),
                Vector((sgn * (xw + 0.060), yy, 0.074)),
                Vector((sgn * (xw + 0.082), yy, 0.032)),
                Vector((sgn * (xw + 0.088), yy, 0.0)),
                r_base=0.012,
                part_id=0.45 + lg * 0.05,
            )
    m.finish_and_export(OUT_DIR / "cinder_crest_slater" / "model.glb")


def build_chimney_clay_craylet():
    """Burrowing dwarf crayfish (Engaeus) with stout digging chelipeds, carapace shield, and tail fan."""
    m = CrustaceanMesh("chimney_clay_craylet")
    m.add_carapace_shield(Vector((0, -0.10, 0.062)), half_w=0.118, length=0.28, height=0.108, rostrum_len=0.055, posterior_taper=0.82, lateral_spines=2, tag=0.55, part_id=0.25)
    # 5 segmented pleon abdominal plates curving downward
    for i in range(5):
        y = 0.05 + i * 0.048
        z = 0.068 - i * 0.008
        m.add_tergite_plate(Vector((0, y, z)), half_w=0.095 - i * 0.010, length=0.058, height=0.062 - i * 0.006, arch_pitch=0.18 + i * 0.05, flare_skirt=0.010, tag=0.55, part_id=0.45 + i * 0.07)
    m.add_tail_fan(Vector((0, 0.275, 0.030)), fan_len=0.095, fan_w=0.082, pitch=-0.12, tag=0.25, part_id=0.85)

    for sgn in (-1, 1):
        m.add_compound_eye(Vector((sgn * 0.032, -0.235, 0.096)), Vector((sgn * 0.048, -0.268, 0.110)), cornea_r=0.016)
        a0 = Vector((sgn * 0.025, -0.255, 0.078))
        m.add_antenna([a0, a0 + Vector((sgn * 0.085, -0.095, 0.024)), a0 + Vector((sgn * 0.185, -0.155, -0.010)), a0 + Vector((sgn * 0.245, -0.175, -0.028))], r_base=0.011)
        # Stout burrowing chelipeds
        m.add_cheliped(
            Vector((sgn * 0.082, -0.18, 0.062)),
            Vector((sgn * 0.145, -0.22, 0.068)),
            Vector((sgn * 0.165, -0.27, 0.058)),
            Vector((sgn * 0.135, -0.34, 0.052)),
            palm_rx=0.044,
            palm_ry=0.065,
            palm_rz=0.034,
            finger_dir=Vector((-sgn * 0.22, -1.0, -0.08)),
            finger_len=0.078,
            tag_claw=0.55,
            part_id=0.70 + sgn * 0.04,
        )
        # 4 pairs of walking legs
        for lg in range(4):
            yy = -0.11 + lg * 0.048
            m.add_crustacean_leg(
                Vector((sgn * 0.092, yy, 0.058)),
                Vector((sgn * 0.142, yy - 0.01, 0.068)),
                Vector((sgn * 0.195, yy - 0.018, 0.088)),
                Vector((sgn * 0.228, yy - 0.022, 0.040)),
                Vector((sgn * 0.242, yy - 0.024, 0.0)),
                r_base=0.013,
                part_id=0.50 + lg * 0.06,
            )
    m.finish_and_export(OUT_DIR / "chimney_clay_craylet" / "model.glb")


def build_lantern_fiddler_crab():
    """Fiddler crab (Uca) with one oversized pearlescent signaling claw, tiny feeding claw, and periscope eyes."""
    m = CrustaceanMesh("lantern_fiddler_crab")
    # Trapezoidal brachyuran crab carapace
    m.add_carapace_shield(Vector((0, 0.0, 0.074)), half_w=0.148, length=0.22, height=0.095, rostrum_len=0.015, posterior_taper=0.72, cervical_dip=0.008, lateral_spines=1, tag=0.55, part_id=0.30)
    # Tucked ventral pleon flap
    m.add_ellipsoid(Vector((0, 0.06, 0.052)), 0.078, 0.065, 0.032, stacks=5, slices=10, tag=0.55, part_id=0.40)

    # Periscope stalked eyes
    for sgn in (-1, 1):
        m.add_compound_eye(Vector((sgn * 0.034, -0.095, 0.110)), Vector((sgn * 0.042, -0.110, 0.168)), cornea_r=0.017, stalk_r=0.007)

    # Oversized right signaling claw (+X side, pearlescent accent tag=0.25)
    m.add_cheliped(
        Vector((0.115, -0.065, 0.068)),
        Vector((0.205, -0.105, 0.088)),
        Vector((0.235, -0.165, 0.098)),
        Vector((0.175, -0.235, 0.105)),
        palm_rx=0.068,
        palm_ry=0.108,
        palm_rz=0.062,
        finger_dir=Vector((-0.55, -0.82, 0.05)),
        finger_len=0.135,
        tag_arm=0.25,
        tag_claw=0.25,
        part_id=0.90,
    )
    # Tiny left feeding pincer (-X side)
    m.add_cheliped(
        Vector((-0.115, -0.065, 0.065)),
        Vector((-0.165, -0.115, 0.060)),
        Vector((-0.155, -0.165, 0.048)),
        Vector((-0.115, -0.195, 0.042)),
        palm_rx=0.022,
        palm_ry=0.032,
        palm_rz=0.018,
        finger_dir=Vector((0.35, -0.92, -0.12)),
        finger_len=0.042,
        tag_claw=0.80,
        part_id=0.75,
    )
    # 4 pairs of laterally splayed crab walking legs
    for sgn in (-1, 1):
        for lg in range(4):
            yy = -0.035 + lg * 0.044
            ang_back = lg * 0.035
            m.add_crustacean_leg(
                Vector((sgn * 0.125, yy, 0.066)),
                Vector((sgn * 0.195, yy + ang_back * 0.3, 0.088)),
                Vector((sgn * 0.258, yy + ang_back * 0.6, 0.115)),
                Vector((sgn * 0.295, yy + ang_back * 0.9, 0.055)),
                Vector((sgn * 0.312, yy + ang_back, 0.0)),
                r_base=0.014,
                part_id=0.50 + lg * 0.06,
            )
    m.finish_and_export(OUT_DIR / "lantern_fiddler_crab" / "model.glb")


def build_lichen_mantle_crab():
    """Arboreal vampire/tree crab (Geosesarma/Aratus) with square jade carapace, amber eyes, and climbing claws."""
    m = CrustaceanMesh("lichen_mantle_crab")
    m.add_carapace_shield(Vector((0, 0.0, 0.078)), half_w=0.142, length=0.23, height=0.092, rostrum_len=0.012, posterior_taper=0.88, lateral_spines=2, tag=0.55, part_id=0.35)
    for sgn in (-1, 1):
        m.add_compound_eye(Vector((sgn * 0.068, -0.105, 0.112)), Vector((sgn * 0.092, -0.125, 0.144)), cornea_r=0.018, stalk_r=0.009)
        m.add_cheliped(
            Vector((sgn * 0.115, -0.075, 0.070)),
            Vector((sgn * 0.175, -0.135, 0.078)),
            Vector((sgn * 0.172, -0.195, 0.072)),
            Vector((sgn * 0.128, -0.238, 0.065)),
            palm_rx=0.034,
            palm_ry=0.052,
            palm_rz=0.030,
            finger_dir=Vector((-sgn * 0.40, -0.90, -0.08)),
            finger_len=0.062,
            tag_claw=0.25,
            part_id=0.85,
        )
        # Long hooked arboreal climbing legs
        for lg in range(4):
            yy = -0.030 + lg * 0.045
            ab = (lg - 1.0) * 0.032
            m.add_crustacean_leg(
                Vector((sgn * 0.125, yy, 0.068)),
                Vector((sgn * 0.210, yy + ab * 0.4, 0.098)),
                Vector((sgn * 0.285, yy + ab * 0.8, 0.132)),
                Vector((sgn * 0.328, yy + ab * 1.1, 0.062)),
                Vector((sgn * 0.342, yy + ab * 1.2, 0.0)),
                r_base=0.014,
                part_id=0.55 + lg * 0.06,
            )
    m.finish_and_export(OUT_DIR / "lichen_mantle_crab" / "model.glb")


def build_bark_scale_louse():
    """Slender agile Ligia-style climbing tree-slater with extra-long whip antennae & rear uropods."""
    m = CrustaceanMesh("bark_scale_louse")
    m.add_ellipsoid(Vector((0, -0.225, 0.044)), 0.098, 0.068, 0.044, stacks=6, slices=12, tag=0.55, part_id=0.10)
    widths = [0.115, 0.142, 0.155, 0.156, 0.145, 0.128, 0.105]
    for i in range(7):
        y = -0.18 + i * 0.058
        m.add_tergite_plate(Vector((0, y, 0.040)), half_w=widths[i], length=0.068, height=0.054, flare_skirt=0.022, thick=0.009, tag=0.55, part_id=0.20 + i * 0.08)
    for i in range(4):
        m.add_tergite_plate(Vector((0, 0.21 + i * 0.032, 0.034 - i * 0.004)), half_w=0.088 - i * 0.016, length=0.040, height=0.038 - i * 0.006, flare_skirt=0.010, tag=0.55, part_id=0.80 + i * 0.04)

    for sgn in (-1, 1):
        m.add_compound_eye(Vector((sgn * 0.070, -0.248, 0.052)), Vector((sgn * 0.084, -0.256, 0.056)), cornea_r=0.015)
        # Extra-long sweeping whip antennae
        a0 = Vector((sgn * 0.036, -0.282, 0.040))
        m.add_antenna([a0, a0 + Vector((sgn * 0.075, -0.095, 0.028)), a0 + Vector((sgn * 0.165, -0.185, 0.012)), a0 + Vector((sgn * 0.245, -0.255, -0.008))], r_base=0.009)
        # Long filamentous rear uropods
        u0 = Vector((sgn * 0.032, 0.318, 0.024))
        m.add_antenna([u0, u0 + Vector((sgn * 0.035, 0.085, 0.014)), u0 + Vector((sgn * 0.065, 0.175, 0.005))], r_base=0.010, tag=0.80)
        for lg in range(6):
            yy = -0.16 + lg * 0.058
            xw = widths[lg] * 0.65
            m.add_crustacean_leg(
                Vector((sgn * xw * 0.65, yy, 0.032)),
                Vector((sgn * (xw + 0.025), yy, 0.042)),
                Vector((sgn * (xw + 0.065), yy, 0.062)),
                Vector((sgn * (xw + 0.088), yy, 0.028)),
                Vector((sgn * (xw + 0.096), yy, 0.0)),
                r_base=0.010,
                part_id=0.45 + lg * 0.05,
            )
    m.finish_and_export(OUT_DIR / "bark_scale_louse" / "model.glb")


def build_peat_hopper_scud():
    """Laterally compressed arched landhopper (Arcitalitrus) with huge jumping hind pereiopods."""
    m = CrustaceanMesh("peat_hopper_scud")
    # Arched laterally compressed amphipod segments
    seg_y = [-0.21, -0.15, -0.09, -0.02, 0.05, 0.12, 0.18, 0.23, 0.27]
    seg_z = [0.095, 0.128, 0.152, 0.162, 0.156, 0.138, 0.112, 0.082, 0.056]
    seg_w = [0.048, 0.062, 0.072, 0.074, 0.070, 0.062, 0.050, 0.038, 0.026]
    seg_h = [0.052, 0.068, 0.078, 0.082, 0.076, 0.066, 0.052, 0.038, 0.024]
    seg_p = [-0.45, -0.25, -0.08, 0.05, 0.20, 0.35, 0.52, 0.68, 0.85]
    for i in range(9):
        m.add_tergite_plate(
            Vector((0, seg_y[i], seg_z[i])),
            half_w=seg_w[i],
            length=0.075,
            height=seg_h[i],
            arch_pitch=seg_p[i],
            flare_skirt=0.008,
            keel_height=0.010,
            thick=0.010,
            tag=0.55 if i < 6 else 0.25,
            part_id=0.15 + i * 0.08,
        )

    for sgn in (-1, 1):
        m.add_compound_eye(Vector((sgn * 0.034, -0.225, 0.106)), Vector((sgn * 0.042, -0.235, 0.110)), cornea_r=0.015)
        # Long crimson-tipped second antennae + short antennules
        a0 = Vector((sgn * 0.024, -0.245, 0.095))
        m.add_antenna([a0, a0 + Vector((sgn * 0.055, -0.095, 0.045)), a0 + Vector((sgn * 0.115, -0.185, 0.018))], r_base=0.011, tag=0.25)
        a1 = Vector((sgn * 0.018, -0.250, 0.078))
        m.add_antenna([a1, a1 + Vector((sgn * 0.032, -0.065, -0.010))], r_base=0.007, tag=0.80)
        # Front 3 pairs of delicate walking/grasping legs
        for lg in range(3):
            yy = -0.14 + lg * 0.055
            m.add_crustacean_leg(
                Vector((sgn * 0.042, yy, 0.095)),
                Vector((sgn * 0.072, yy - 0.01, 0.085)),
                Vector((sgn * 0.095, yy - 0.02, 0.065)),
                Vector((sgn * 0.105, yy - 0.025, 0.028)),
                Vector((sgn * 0.108, yy - 0.028, 0.0)),
                r_base=0.009,
                part_id=0.45 + lg * 0.06,
            )
        # Oversized saltatorial (jumping) hind pereiopods!
        for jg in range(2):
            yy = 0.04 + jg * 0.065
            m.add_crustacean_leg(
                Vector((sgn * 0.052, yy, 0.115)),
                Vector((sgn * 0.105, yy + 0.035, 0.175)),
                Vector((sgn * 0.132, yy + 0.085, 0.195)),
                Vector((sgn * 0.125, yy + 0.045, 0.065)),
                Vector((sgn * 0.118, yy + 0.015, 0.0)),
                r_base=0.016,
                tag=0.25,
                part_id=0.75 + jg * 0.08,
            )
    m.finish_and_export(OUT_DIR / "peat_hopper_scud" / "model.glb")


def build_pebble_turret_hermit():
    """Land-hermit crab (Coenobita) inside a 3.2-whorl spiral turret shell with shield-operculum claw."""
    m = CrustaceanMesh("pebble_turret_hermit")
    # Calcareous spiral turret shell resting at an angle behind the cephalothorax
    m.add_spiral_turret_shell(apex=Vector((0.065, 0.24, 0.185)), aperture_center=Vector((0.0, -0.02, 0.095)))
    # Exposed anterior cephalothorax emerging from shell aperture
    m.add_carapace_shield(Vector((0, -0.10, 0.082)), half_w=0.078, length=0.14, height=0.065, rostrum_len=0.02, posterior_taper=0.90, tag=0.55, part_id=0.40)

    for sgn in (-1, 1):
        m.add_compound_eye(Vector((sgn * 0.028, -0.165, 0.105)), Vector((sgn * 0.040, -0.205, 0.132)), cornea_r=0.015, stalk_r=0.007)
        a0 = Vector((sgn * 0.018, -0.175, 0.088))
        m.add_antenna([a0, a0 + Vector((sgn * 0.045, -0.075, 0.024)), a0 + Vector((sgn * 0.095, -0.135, 0.008))], r_base=0.008)

    # Large left shield-operculum claw (-X side)
    m.add_cheliped(
        Vector((-0.065, -0.13, 0.078)),
        Vector((-0.115, -0.17, 0.082)),
        Vector((-0.118, -0.22, 0.075)),
        Vector((-0.072, -0.26, 0.068)),
        palm_rx=0.044,
        palm_ry=0.062,
        palm_rz=0.042,
        finger_dir=Vector((0.42, -0.88, -0.12)),
        finger_len=0.068,
        tag_claw=0.25,
        part_id=0.82,
    )
    # Smaller right pincer
    m.add_cheliped(
        Vector((0.065, -0.13, 0.074)),
        Vector((0.105, -0.17, 0.072)),
        Vector((0.102, -0.21, 0.062)),
        Vector((0.068, -0.24, 0.054)),
        palm_rx=0.026,
        palm_ry=0.040,
        palm_rz=0.024,
        finger_dir=Vector((-0.32, -0.92, -0.14)),
        finger_len=0.048,
        tag_claw=0.55,
        part_id=0.74,
    )
    # 2 sturdy visible walking leg pairs emerging from shell mouth
    for sgn in (-1, 1):
        for lg in range(2):
            yy = -0.10 + lg * 0.048
            m.add_crustacean_leg(
                Vector((sgn * 0.068, yy, 0.068)),
                Vector((sgn * 0.132, yy - 0.015, 0.095)),
                Vector((sgn * 0.188, yy - 0.028, 0.112)),
                Vector((sgn * 0.218, yy - 0.035, 0.052)),
                Vector((sgn * 0.228, yy - 0.038, 0.0)),
                r_base=0.015,
                part_id=0.55 + lg * 0.08,
            )
    m.finish_and_export(OUT_DIR / "pebble_turret_hermit" / "model.glb")


def build_glass_fan_shrimp():
    """Translucent caridean filter-shrimp (Atyopsis/Caridina) with rostrum, whip antennae, filter-fans, and tail fan."""
    m = CrustaceanMesh("glass_fan_shrimp")
    m.add_carapace_shield(Vector((0, -0.12, 0.095)), half_w=0.068, length=0.24, height=0.088, rostrum_len=0.085, posterior_taper=0.92, cervical_dip=0.006, tag=0.55, part_id=0.25)
    # Arched 6-segment caridean pleon
    pleon_y = [0.02, 0.075, 0.130, 0.182, 0.232, 0.278]
    pleon_z = [0.102, 0.106, 0.100, 0.088, 0.072, 0.056]
    pleon_p = [0.04, 0.12, 0.22, 0.30, 0.36, 0.42]
    for i in range(6):
        sc = 1.0 - i * 0.10
        m.add_tergite_plate(
            Vector((0, pleon_y[i], pleon_z[i])),
            half_w=0.062 * sc,
            length=0.068,
            height=0.078 * sc,
            arch_pitch=pleon_p[i],
            flare_skirt=0.010,
            thick=0.009,
            tag=0.25 if i % 2 == 1 else 0.55,
            part_id=0.35 + i * 0.08,
        )
    m.add_tail_fan(Vector((0, 0.310, 0.045)), fan_len=0.105, fan_w=0.085, pitch=-0.20, tag=0.25, part_id=0.90)

    for sgn in (-1, 1):
        m.add_compound_eye(Vector((sgn * 0.024, -0.235, 0.112)), Vector((sgn * 0.042, -0.265, 0.126)), cornea_r=0.015)
        # Swept-back long whip antennae
        a0 = Vector((sgn * 0.022, -0.252, 0.098))
        m.add_antenna([a0, a0 + Vector((sgn * 0.095, -0.045, 0.032)), a0 + Vector((sgn * 0.145, 0.125, 0.025)), a0 + Vector((sgn * 0.135, 0.320, 0.010))], r_base=0.008)
        # Short forward antennules
        a1 = Vector((sgn * 0.012, -0.268, 0.104))
        m.add_antenna([a1, a1 + Vector((sgn * 0.025, -0.095, 0.018))], r_base=0.006)
        # Feathered anterior filter-fan baskets (tag=0.25)
        f0 = Vector((sgn * 0.032, -0.220, 0.075))
        for fan_r in (-0.022, 0.0, 0.022):
            m.add_antenna([f0, f0 + Vector((sgn * 0.035 + fan_r * 0.4, -0.065, 0.015 + fan_r * 0.3)), f0 + Vector((sgn * 0.055 + fan_r, -0.115, 0.035 + fan_r * 0.6))], r_base=0.006, tag=0.25)
        # 3 pairs of slender pereiopods
        for lg in range(3):
            yy = -0.14 + lg * 0.052
            m.add_crustacean_leg(
                Vector((sgn * 0.046, yy, 0.072)),
                Vector((sgn * 0.082, yy - 0.012, 0.058)),
                Vector((sgn * 0.108, yy - 0.022, 0.042)),
                Vector((sgn * 0.118, yy - 0.025, 0.018)),
                Vector((sgn * 0.122, yy - 0.028, 0.0)),
                r_base=0.009,
                part_id=0.55 + lg * 0.06,
            )
    m.finish_and_export(OUT_DIR / "glass_fan_shrimp" / "model.glb")


def build_tri_shield_tadpole():
    """Living-fossil Triops tadpole-shrimp: broad horseshoe shield, 3 dorsal eyespots, ringed abdomen, caudal furca."""
    m = CrustaceanMesh("tri_shield_tadpole")
    # Broad horseshoe dorsal carapace shield
    m.add_carapace_shield(Vector((0, -0.10, 0.038)), half_w=0.195, length=0.34, height=0.092, rostrum_len=0.010, posterior_taper=0.88, cervical_dip=0.010, tag=0.55, part_id=0.25)
    # 3 dorsal Triops eyespots (2 compound + 1 central naupliar ocellus)
    m.add_compound_eye(Vector((-0.036, -0.195, 0.092)), Vector((-0.038, -0.198, 0.098)), cornea_r=0.013)
    m.add_compound_eye(Vector((0.036, -0.195, 0.092)), Vector((0.038, -0.198, 0.098)), cornea_r=0.013)
    m.add_compound_eye(Vector((0.0, -0.172, 0.098)), Vector((0.0, -0.172, 0.104)), cornea_r=0.009)

    # Ringed cylindrical abdomen emerging from under posterior shield notch
    for i in range(9):
        y = 0.05 + i * 0.028
        sc = 1.0 - i * 0.065
        m.add_tergite_plate(
            Vector((0, y, 0.042 - i * 0.002)),
            half_w=0.058 * sc,
            length=0.036,
            height=0.048 * sc,
            flare_skirt=0.006,
            thick=0.008,
            tag=0.55,
            part_id=0.45 + i * 0.05,
        )
    # Paired long caudal furca whips + ventral gill-fringe phyllopods
    for sgn in (-1, 1):
        u0 = Vector((sgn * 0.016, 0.285, 0.026))
        m.add_antenna([u0, u0 + Vector((sgn * 0.045, 0.095, 0.012)), u0 + Vector((sgn * 0.095, 0.195, 0.005))], r_base=0.010, tag=0.80)
        for ph in range(7):
            yy = -0.14 + ph * 0.036
            m.add_crustacean_leg(
                Vector((sgn * 0.055, yy, 0.030)),
                Vector((sgn * 0.105, yy + 0.008, 0.022)),
                Vector((sgn * 0.142, yy + 0.016, 0.014)),
                Vector((sgn * 0.155, yy + 0.022, 0.006)),
                Vector((sgn * 0.160, yy + 0.026, 0.0)),
                r_base=0.008,
                tag=0.25,
                part_id=0.65 + ph * 0.04,
            )
    m.finish_and_export(OUT_DIR / "tri_shield_tadpole" / "model.glb")


def build_creek_keel_scud():
    """Freshwater Gammarus scud: C-curved laterally compressed body, dorsal keel ridges, antennae, swimming pleopods."""
    m = CrustaceanMesh("creek_keel_scud")
    seg_y = [-0.21, -0.15, -0.09, -0.02, 0.05, 0.12, 0.18, 0.23, 0.27]
    seg_z = [0.095, 0.125, 0.145, 0.152, 0.146, 0.128, 0.102, 0.075, 0.050]
    seg_w = [0.042, 0.055, 0.064, 0.065, 0.060, 0.052, 0.042, 0.032, 0.022]
    seg_h = [0.048, 0.062, 0.072, 0.075, 0.070, 0.060, 0.048, 0.036, 0.024]
    seg_p = [-0.42, -0.22, -0.06, 0.08, 0.22, 0.36, 0.50, 0.65, 0.80]
    for i in range(9):
        m.add_tergite_plate(
            Vector((0, seg_y[i], seg_z[i])),
            half_w=seg_w[i],
            length=0.074,
            height=seg_h[i],
            arch_pitch=seg_p[i],
            flare_skirt=0.006,
            keel_height=0.020 if i >= 4 else 0.006,
            thick=0.009,
            tag=0.25 if i % 2 == 0 else 0.55,
            part_id=0.18 + i * 0.08,
        )
    for sgn in (-1, 1):
        m.add_compound_eye(Vector((sgn * 0.030, -0.225, 0.105)), Vector((sgn * 0.038, -0.232, 0.108)), cornea_r=0.013)
        a0 = Vector((sgn * 0.020, -0.242, 0.094))
        m.add_antenna([a0, a0 + Vector((sgn * 0.055, -0.085, 0.032)), a0 + Vector((sgn * 0.105, -0.155, 0.012))], r_base=0.009)
        a1 = Vector((sgn * 0.015, -0.248, 0.078))
        m.add_antenna([a1, a1 + Vector((sgn * 0.038, -0.065, -0.008))], r_base=0.007)
        # Rear uropod kickers
        u0 = Vector((sgn * 0.016, 0.285, 0.042))
        m.add_antenna([u0, u0 + Vector((sgn * 0.032, 0.068, -0.010))], r_base=0.009, tag=0.25)
        for lg in range(5):
            yy = -0.14 + lg * 0.068
            m.add_crustacean_leg(
                Vector((sgn * 0.042, yy, 0.088)),
                Vector((sgn * 0.078, yy + 0.015, 0.068)),
                Vector((sgn * 0.095, yy + 0.045, 0.048)),
                Vector((sgn * 0.088, yy + 0.075, 0.022)),
                Vector((sgn * 0.082, yy + 0.095, 0.0)),
                r_base=0.010,
                part_id=0.45 + lg * 0.06,
            )
    m.finish_and_export(OUT_DIR / "creek_keel_scud" / "model.glb")


def build_velvet_pincer_crab():
    """Cryptic terrestrial micro-spider crab: compact rounded carapace, long stalking legs, twin serrated pincers."""
    m = CrustaceanMesh("velvet_pincer_crab")
    m.add_carapace_shield(Vector((0, 0.02, 0.088)), half_w=0.118, length=0.21, height=0.088, rostrum_len=0.038, posterior_taper=0.84, lateral_spines=3, tag=0.55, part_id=0.30)
    for sgn in (-1, 1):
        m.add_compound_eye(Vector((sgn * 0.038, -0.095, 0.115)), Vector((sgn * 0.056, -0.120, 0.142)), cornea_r=0.016, stalk_r=0.008)
        m.add_cheliped(
            Vector((sgn * 0.088, -0.065, 0.078)),
            Vector((sgn * 0.155, -0.135, 0.088)),
            Vector((sgn * 0.158, -0.205, 0.078)),
            Vector((sgn * 0.105, -0.255, 0.068)),
            palm_rx=0.030,
            palm_ry=0.052,
            palm_rz=0.026,
            finger_dir=Vector((-sgn * 0.35, -0.92, -0.08)),
            finger_len=0.072,
            tag_claw=0.25,
            part_id=0.85,
        )
        # Long slender spider-crab stalking legs
        for lg in range(4):
            yy = -0.025 + lg * 0.044
            ab = (lg - 1.2) * 0.042
            m.add_crustacean_leg(
                Vector((sgn * 0.102, yy, 0.078)),
                Vector((sgn * 0.215, yy + ab * 0.4, 0.125)),
                Vector((sgn * 0.305, yy + ab * 0.8, 0.158)),
                Vector((sgn * 0.348, yy + ab * 1.1, 0.072)),
                Vector((sgn * 0.365, yy + ab * 1.2, 0.0)),
                r_base=0.012,
                part_id=0.50 + lg * 0.07,
            )
    m.finish_and_export(OUT_DIR / "velvet_pincer_crab" / "model.glb")


def build_mantis_dart_shrimp():
    """Iridescent freshwater micro-mantis shrimp (Stomatopoda): turret eyes, folded raptorial claws, armored tail."""
    m = CrustaceanMesh("mantis_dart_shrimp")
    # Compact anterior cephalothorax
    m.add_carapace_shield(Vector((0, -0.15, 0.095)), half_w=0.075, length=0.18, height=0.078, rostrum_len=0.048, posterior_taper=0.95, tag=0.55, part_id=0.20)
    # 7 broad armored thoracic & abdominal plates
    for i in range(7):
        y = -0.04 + i * 0.050
        w = 0.082 + 0.012 * math.sin((i / 6.0) * math.pi)
        m.add_tergite_plate(
            Vector((0, y, 0.092 - i * 0.004)),
            half_w=w,
            length=0.062,
            height=0.074,
            arch_pitch=0.06,
            flare_skirt=0.014,
            keel_height=0.012,
            thick=0.011,
            tag=0.25 if i % 2 == 0 else 0.55,
            part_id=0.30 + i * 0.08,
        )
    # Armored spiked telson shield & uropods
    m.add_tail_fan(Vector((0, 0.305, 0.058)), fan_len=0.105, fan_w=0.105, pitch=-0.10, tag=0.25, part_id=0.92)

    for sgn in (-1, 1):
        # Independent bilobed turret eyes on forward stalks
        m.add_compound_eye(Vector((sgn * 0.025, -0.245, 0.118)), Vector((sgn * 0.045, -0.278, 0.148)), cornea_r=0.020, stalk_r=0.009)
        a0 = Vector((sgn * 0.020, -0.258, 0.098))
        m.add_antenna([a0, a0 + Vector((sgn * 0.068, -0.085, 0.022)), a0 + Vector((sgn * 0.125, -0.145, 0.005))], r_base=0.009)
        # Folded jackknife raptorial spear-claws beneath anterior thorax!
        r_sh = Vector((sgn * 0.055, -0.18, 0.068))
        r_elbow = Vector((sgn * 0.075, -0.24, 0.052))
        r_knee = Vector((sgn * 0.068, -0.29, 0.085))
        r_tip = Vector((sgn * 0.048, -0.21, 0.028))
        m.add_lofted_tube([r_sh, r_elbow, r_knee, r_tip], [0.018, 0.024, 0.020, 0.005], sides=7, tag=0.25, part_id=0.88)
        # 3 pairs of rear walking legs
        for lg in range(3):
            yy = -0.05 + lg * 0.055
            m.add_crustacean_leg(
                Vector((sgn * 0.058, yy, 0.068)),
                Vector((sgn * 0.095, yy, 0.055)),
                Vector((sgn * 0.125, yy + 0.008, 0.042)),
                Vector((sgn * 0.135, yy + 0.012, 0.018)),
                Vector((sgn * 0.140, yy + 0.015, 0.0)),
                r_base=0.010,
                part_id=0.55 + lg * 0.06,
            )
    m.finish_and_export(OUT_DIR / "mantis_dart_shrimp" / "model.glb")


def main():
    builders = [
        build_shale_pill_isopod,
        build_amber_frill_sowbug,
        build_cinder_crest_slater,
        build_chimney_clay_craylet,
        build_lantern_fiddler_crab,
        build_lichen_mantle_crab,
        build_bark_scale_louse,
        build_peat_hopper_scud,
        build_pebble_turret_hermit,
        build_glass_fan_shrimp,
        build_tri_shield_tadpole,
        build_creek_keel_scud,
        build_velvet_pincer_crab,
        build_mantis_dart_shrimp,
    ]
    print(f"Building {len(builders)} crustacean fauna GLBs...")
    for fn in builders:
        fn()
    print("All 14 crustacean fauna GLBs built successfully.")


if __name__ == "__main__":
    main()
