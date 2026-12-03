"""
Generate 1024x1024 PBR texture sets (albedo / albedo_alpha, normal, orm_thickness)
for all remaining species in the 53-species Vivarium Mk 2 catalog, blending CC0
photogrammetry micro-detail (bark, moss, rock, humus) with species-specific
botanical, fungal, aquatic, and chitinous anatomy.

Preserves the 9 existing Wave 1 Flow 2K PBR sets untouched.
"""

from __future__ import annotations

import math
from pathlib import Path
import numpy as np
from PIL import Image, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
TEX_DIR = ROOT / "src" / "RenderClient" / "assets" / "textures"
OUT_DIR = ROOT / "src" / "RenderClient" / "assets" / "species"
SIZE = 1024

WAVE1_PRESERVE = {
    "bellow_bark_anchorwood",
    "chalk_knuckle_ironbough",
    "calcifying_drip_moss",
    "silt_umbrella_fern",
    "bladder_gourd_shrub",
    "cleft_ear_herb",
    "coin_pelt_floating_mat",
    "ribbon_vein_current_weed",
    "wire_stitch_runner",
}


def load_cc0_map(name: str) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    alb = Image.open(TEX_DIR / f"{name}_albedo.jpg").convert("RGB").resize((SIZE, SIZE), Image.Resampling.BICUBIC)
    nrm = Image.open(TEX_DIR / f"{name}_normal.jpg").convert("RGB").resize((SIZE, SIZE), Image.Resampling.BICUBIC)
    rgh = Image.open(TEX_DIR / f"{name}_roughness.jpg").convert("L").resize((SIZE, SIZE), Image.Resampling.BICUBIC)
    return (
        np.asarray(alb, dtype=np.float32) / 255.0,
        np.asarray(nrm, dtype=np.float32) / 255.0 * 2.0 - 1.0,
        np.asarray(rgh, dtype=np.float32) / 255.0,
    )


def fbm_noise(seed: int, octaves: int = 4) -> np.ndarray:
    rng = np.random.default_rng(seed)
    acc = np.zeros((SIZE, SIZE), dtype=np.float32)
    amp = 0.5
    norm = 0.0
    for i in range(octaves):
        grid = max(4, 8 * (2 ** i))
        low = rng.random((grid, grid), dtype=np.float32)
        im = Image.fromarray((low * 255.0).astype(np.uint8), mode="L").resize((SIZE, SIZE), Image.Resampling.BICUBIC)
        acc += (np.asarray(im, dtype=np.float32) / 255.0) * amp
        norm += amp
        amp *= 0.5
    return acc / max(1e-6, norm)


def height_to_normal(height: np.ndarray, strength: float = 3.2) -> np.ndarray:
    dy, dx = np.gradient(height * strength)
    nx = -dx
    ny = -dy
    nz = np.ones_like(height)
    inv_len = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz + 1e-8)
    return np.stack([nx * inv_len, ny * inv_len, nz * inv_len], axis=-1)


def combine_normals(n1: np.ndarray, n2: np.ndarray, weight2: float = 0.55) -> np.ndarray:
    n = n1 + n2 * weight2
    inv_len = 1.0 / np.sqrt(np.sum(n * n, axis=-1, keepdims=True) + 1e-8)
    return n * inv_len


def make_uv_grid() -> tuple[np.ndarray, np.ndarray]:
    lin = np.linspace(0.0, 1.0, SIZE, dtype=np.float32)
    u, v = np.meshgrid(lin, lin)
    return u, v


def leaf_card_alpha_and_veins(
    u: np.ndarray,
    v: np.ndarray,
    aspect: float = 0.42,
    tip_taper: float = 1.35,
    base_taper: float = 0.55,
    serration_freq: float = 0.0,
    serration_amp: float = 0.0,
    vein_freq: float = 14.0,
    lobe_freq: float = 0.0,
    lobe_amp: float = 0.0,
    noise: np.ndarray | None = None,
) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Generate organic botanical blade/leaf alpha mask, vein height, and midrib mask."""
    t = 1.0 - v  # 0 at base (bottom), 1 at tip (top)
    cx = (u - 0.5) * 2.0
    w = aspect * np.maximum(np.sin(np.clip(t, 0.0, 1.0) * math.pi), 0.0) ** base_taper * (1.0 - 0.55 * t ** tip_taper)
    w = np.maximum(w, 0.015 * (1.0 - t))
    if lobe_freq > 0.0:
        w *= 1.0 + lobe_amp * np.sin(t * lobe_freq * math.pi)
    if serration_freq > 0.0:
        w += serration_amp * (0.5 + 0.5 * np.sin(t * serration_freq * math.tau)) * np.sin(t * math.pi)
    if noise is not None:
        w += (noise - 0.5) * 0.035

    dist = np.abs(cx) / np.maximum(w, 1e-4)
    alpha = np.clip((1.0 - dist) * 14.0, 0.0, 1.0)
    alpha *= np.clip(t * 28.0, 0.0, 1.0) * np.clip((1.0 - t) * 22.0, 0.0, 1.0)

    midrib = np.exp(-((cx * 18.0) ** 2)) * (1.0 - 0.4 * t)
    lat_phase = (t * vein_freq - np.abs(cx) * 2.4) * math.pi
    veins = np.exp(-((np.sin(lat_phase)) ** 2) * 18.0) * np.clip(1.0 - dist, 0.0, 1.0)
    vein_h = np.clip(midrib * 0.85 + veins * 0.45, 0.0, 1.0)
    return alpha, vein_h, midrib


def save_pbr_set(
    species_id: str,
    albedo: np.ndarray,
    normal: np.ndarray,
    roughness: np.ndarray,
    ao: np.ndarray,
    thickness: np.ndarray,
    alpha: np.ndarray | None = None,
    metallic: float = 0.0,
) -> None:
    sp_dir = OUT_DIR / species_id
    sp_dir.mkdir(parents=True, exist_ok=True)

    alb_u8 = np.clip(albedo * 255.0, 0, 255).astype(np.uint8)
    if alpha is not None:
        a_u8 = np.clip(alpha * 255.0, 0, 255).astype(np.uint8)
        rgba = np.dstack([alb_u8, a_u8])
        Image.fromarray(rgba, mode="RGBA").save(sp_dir / "albedo_alpha.png", optimize=True)
    else:
        Image.fromarray(alb_u8, mode="RGB").save(sp_dir / "albedo.png", optimize=True)

    nrm_u8 = np.clip((normal * 0.5 + 0.5) * 255.0, 0, 255).astype(np.uint8)
    Image.fromarray(nrm_u8, mode="RGB").save(sp_dir / "normal.png", optimize=True)

    r_u8 = np.clip(roughness * 255.0, 0, 255).astype(np.uint8)
    ao_u8 = np.clip(ao * 255.0, 0, 255).astype(np.uint8)
    m_u8 = np.full_like(r_u8, int(np.clip(metallic * 255.0, 0, 255)))
    t_u8 = np.clip(thickness * 255.0, 0, 255).astype(np.uint8)
    orm = np.dstack([ao_u8, r_u8, m_u8, t_u8])
    Image.fromarray(orm, mode="RGBA").save(sp_dir / "orm_thickness.png", optimize=True)


def main() -> None:
    bark_alb, bark_nrm, bark_rgh = load_cc0_map("bark")
    moss_alb, moss_nrm, moss_rgh = load_cc0_map("moss")
    rock_alb, rock_nrm, rock_rgh = load_cc0_map("rock")
    humus_alb, humus_nrm, humus_rgh = load_cc0_map("humus")

    u, v = make_uv_grid()
    n_macro = fbm_noise(101, 4)
    n_micro = fbm_noise(202, 5)
    n_cells = fbm_noise(303, 3)

    # ------------------------------------------------------------------
    # 1. Remaining 5 Pilot Trees (tileable bark / frond textures)
    # ------------------------------------------------------------------
    pilot_specs = [
        # (id, base_alb, base_nrm, base_rgh, tint, accent, seam_freq, rgh_bias, metallic, bark_peel)
        ("glass_pith_lantern_banyan", bark_alb, bark_nrm, bark_rgh, (0.58, 0.56, 0.50), (0.95, 0.58, 0.14), 6.0, 0.62, 0.0, False),
        ("censer_pod_weeping_alder", bark_alb, bark_nrm, bark_rgh, (0.34, 0.30, 0.24), (0.48, 0.52, 0.30), 10.0, 0.78, 0.0, False),
        ("spindle_flute_cloud_fig", bark_alb, bark_nrm, bark_rgh, (0.56, 0.53, 0.46), (0.82, 0.80, 0.72), 14.0, 0.70, 0.0, False),
        ("copper_peel_shagbark", bark_alb, bark_nrm, bark_rgh, (0.64, 0.31, 0.16), (0.84, 0.48, 0.24), 8.0, 0.48, 0.32, True),
        ("gutter_frond_crown_palm", bark_alb, bark_nrm, bark_rgh, (0.44, 0.37, 0.26), (0.28, 0.40, 0.22), 18.0, 0.75, 0.0, False),
    ]
    for idx, (sid, ba, bn, br, tint, acc, sfreq, rbias, met, peel) in enumerate(pilot_specs):
        if sid in WAVE1_PRESERVE:
            continue
        noise = fbm_noise(1000 + idx, 5)
        fine_n = fbm_noise(1100 + idx, 5)
        # Irregular organic bark crevices driven by CC0 bark + multi-octave fbm (no zebra stripes)
        if sid == "gutter_frond_crown_palm":
            fissure = np.clip(0.5 + 0.5 * np.sin((v * sfreq + noise * 2.2) * math.tau), 0.0, 1.0)
        else:
            fissure = np.clip(0.5 + 0.5 * np.sin((u * (sfreq * 0.5) + noise * 3.1 + fine_n * 1.4) * math.tau), 0.0, 1.0)
        crevice = np.clip((1.0 - fissure) * (1.0 - noise * 0.5), 0.0, 1.0) ** 2.2
        ba_lum = np.mean(ba, axis=-1, keepdims=True)
        alb = ba * np.array(tint, dtype=np.float32) * (1.35 + 0.45 * noise[..., None])
        # Subtle organic accent only in deep fissures or curled inner bark
        alb = alb * (1.0 - crevice[..., None] * 0.34) + np.array(acc, dtype=np.float32) * (crevice[..., None] * 0.28)
        if peel:
            curl = np.clip(np.sin((v * 7.0 + u * 2.5 + noise * 2.4) * math.tau), 0.0, 1.0)
            alb = alb * (0.85 + 0.28 * curl[..., None])
        h = np.squeeze(ba_lum) * 0.65 + fissure * 0.20 + fine_n * 0.15
        nrm = combine_normals(bn, height_to_normal(h, 2.4), 0.35)
        rgh = np.clip(br * 0.68 + rbias * 0.32 - crevice * 0.14, 0.24, 0.96)
        ao = np.clip(0.52 + 0.48 * h - crevice * 0.22, 0.22, 1.0)
        thick = np.clip(0.20 + crevice * 0.65, 0.1, 1.0) if sid == "glass_pith_lantern_banyan" else np.full_like(ao, 0.2)
        save_pbr_set(sid, alb, nrm, rgh, ao, thick, alpha=None, metallic=met)
    import sys
    if "--pilots-only" in sys.argv:
        print("Regenerated 5 Pilot Tree PBR sets.")
        return

    # ------------------------------------------------------------------
    # 2. Cutout Botanical Flora (Strata 2, 3, 4, 5, 6 blades/fronds)
    # ------------------------------------------------------------------
    cutout_specs = [
        # id, base_col, vein_col, aspect, tip_taper, base_taper, serr_f, serr_a, vein_f, lobe_f, lobe_a, rgh, sss
        ("knuckle_cane_reed", (0.29, 0.37, 0.22), (0.48, 0.52, 0.31), 0.28, 1.5, 0.45, 22.0, 0.025, 18.0, 0.0, 0.0, 0.42, 0.48),
        ("soot_velvet_giant_forb", (0.14, 0.20, 0.15), (0.34, 0.28, 0.33), 0.88, 1.1, 0.75, 0.0, 0.0, 12.0, 7.0, 0.08, 0.86, 0.30),
        ("thigmotropic_resin_strangler", (0.24, 0.35, 0.19), (0.54, 0.46, 0.22), 0.64, 1.3, 0.65, 0.0, 0.0, 11.0, 0.0, 0.0, 0.36, 0.52),
        ("bell_rung_cane_horsetail", (0.32, 0.40, 0.24), (0.58, 0.56, 0.42), 0.22, 1.6, 0.35, 14.0, 0.015, 22.0, 0.0, 0.0, 0.54, 0.38),
        ("sponge_gall_elderbrush", (0.25, 0.34, 0.21), (0.42, 0.46, 0.30), 0.62, 1.2, 0.6, 16.0, 0.03, 14.0, 0.0, 0.0, 0.62, 0.42),
        ("hump_leaf_bramble", (0.20, 0.31, 0.18), (0.39, 0.44, 0.25), 0.66, 1.25, 0.65, 18.0, 0.04, 13.0, 0.0, 0.0, 0.50, 0.44),
        ("pelt_shield_forb", (0.21, 0.33, 0.20), (0.48, 0.50, 0.30), 0.92, 0.9, 0.85, 0.0, 0.0, 10.0, 9.0, 0.06, 0.44, 0.56),
        ("rattle_sedge_tussock", (0.34, 0.39, 0.20), (0.55, 0.48, 0.25), 0.18, 1.7, 0.35, 24.0, 0.012, 20.0, 0.0, 0.0, 0.48, 0.42),
        ("bellows_frond_cycad", (0.19, 0.32, 0.19), (0.36, 0.44, 0.24), 0.54, 1.3, 0.55, 18.0, 0.07, 16.0, 12.0, 0.12, 0.38, 0.35),
        ("wax_bead_umbrella_sedge", (0.26, 0.38, 0.23), (0.52, 0.55, 0.38), 0.22, 1.5, 0.4, 0.0, 0.0, 16.0, 0.0, 0.0, 0.34, 0.50),
        ("bristle_mat_turf", (0.28, 0.39, 0.19), (0.46, 0.50, 0.26), 0.24, 1.6, 0.4, 0.0, 0.0, 20.0, 0.0, 0.0, 0.58, 0.45),
        ("litter_tongue_sedge", (0.36, 0.33, 0.18), (0.52, 0.41, 0.22), 0.30, 1.4, 0.5, 0.0, 0.0, 15.0, 0.0, 0.0, 0.52, 0.48),
        ("silt_cress_creeper", (0.24, 0.38, 0.22), (0.40, 0.48, 0.29), 0.72, 1.0, 0.8, 0.0, 0.0, 9.0, 5.0, 0.07, 0.38, 0.55),
        ("dew_lens_puddle_violet", (0.20, 0.31, 0.24), (0.44, 0.50, 0.42), 0.78, 1.0, 0.8, 0.0, 0.0, 10.0, 0.0, 0.0, 0.30, 0.62),
        ("spore_quill_lawn_rush", (0.22, 0.35, 0.20), (0.46, 0.49, 0.29), 0.17, 1.8, 0.35, 0.0, 0.0, 22.0, 0.0, 0.0, 0.42, 0.44),
        ("beard_skein_epiphyte", (0.41, 0.46, 0.34), (0.58, 0.60, 0.48), 0.36, 1.5, 0.4, 20.0, 0.05, 16.0, 0.0, 0.0, 0.74, 0.55),
        ("tank_cradle_rosette", (0.23, 0.38, 0.21), (0.54, 0.38, 0.24), 0.38, 1.4, 0.5, 0.0, 0.0, 14.0, 0.0, 0.0, 0.30, 0.54),
        ("siphon_bulb_air_vine", (0.25, 0.39, 0.25), (0.44, 0.53, 0.36), 0.56, 1.2, 0.65, 0.0, 0.0, 11.0, 0.0, 0.0, 0.34, 0.58),
        ("pebble_clasp_river_pod", (0.22, 0.34, 0.24), (0.39, 0.47, 0.34), 0.50, 1.1, 0.6, 0.0, 0.0, 12.0, 6.0, 0.10, 0.28, 0.62),
        ("bubble_comb_creek_moss", (0.23, 0.42, 0.24), (0.48, 0.62, 0.44), 0.44, 1.2, 0.5, 16.0, 0.05, 18.0, 0.0, 0.0, 0.26, 0.68),
        ("lantern_bladder_wort", (0.27, 0.41, 0.22), (0.50, 0.56, 0.32), 0.46, 1.2, 0.5, 24.0, 0.08, 15.0, 0.0, 0.0, 0.25, 0.72),
        ("chimney_spore_bog_lotus", (0.22, 0.35, 0.23), (0.46, 0.50, 0.33), 0.86, 0.9, 0.85, 0.0, 0.0, 12.0, 0.0, 0.0, 0.36, 0.55),
        ("silt_curtain_horn_alga", (0.21, 0.33, 0.21), (0.38, 0.46, 0.30), 0.34, 1.3, 0.45, 22.0, 0.09, 20.0, 8.0, 0.09, 0.24, 0.70),
    ]
    for idx, (sid, bcol, vcol, asp, tt, bt, sf, sa, vf, lf, la, rgh_val, sss_val) in enumerate(cutout_specs):
        if sid in WAVE1_PRESERVE:
            continue
        noise = fbm_noise(2000 + idx, 4)
        alpha, vein_h, midrib = leaf_card_alpha_and_veins(u, v, asp, tt, bt, sf, sa, vf, lf, la, noise)
        # Blend moss micro-detail into leaf lamina
        micro = (moss_alb - 0.5) * 0.20 + (noise[..., None] - 0.5) * 0.14
        alb = np.array(bcol, dtype=np.float32) * (1.0 - vein_h[..., None] * 0.55) + np.array(vcol, dtype=np.float32) * (vein_h[..., None] * 0.65) + micro
        alb = np.clip(alb, 0.03, 0.95)
        h = vein_h * 0.65 + noise * 0.35
        nrm = combine_normals(moss_nrm * 0.45, height_to_normal(h, 3.0), 0.75)
        rgh = np.clip(rgh_val + (moss_rgh - 0.5) * 0.18 - midrib * 0.08, 0.14, 0.94)
        ao = np.clip(0.65 + 0.35 * (1.0 - vein_h * 0.4), 0.35, 1.0)
        thick = np.clip(sss_val * (1.0 - midrib * 0.65), 0.08, 0.95)
        save_pbr_set(sid, alb, nrm, rgh, ao, thick, alpha=alpha, metallic=0.0)

    # ------------------------------------------------------------------
    # 3. Tileable / Sculptural Flora (fungi, slime, lichens, mosses, succulents)
    # ------------------------------------------------------------------
    tileable_flora = [
        # id, cc0_src, tint, accent, pattern_mode, rgh_bias, sss
        ("tallow_bell_stalk", humus_alb, (0.86, 0.80, 0.66), (0.34, 0.24, 0.16), "gills", 0.32, 0.52),
        ("lattice_veil_stinkhorn", humus_alb, (0.84, 0.46, 0.36), (0.28, 0.24, 0.16), "pores", 0.38, 0.45),
        ("pitcher_cowl_fungus", humus_alb, (0.58, 0.39, 0.26), (0.22, 0.14, 0.10), "gills", 0.34, 0.48),
        ("chalk_plate_shelf_cluster", rock_alb, (0.84, 0.82, 0.75), (0.48, 0.52, 0.40), "rings", 0.72, 0.28),
        ("pebble_toe_succulent", rock_alb, (0.46, 0.52, 0.38), (0.68, 0.42, 0.34), "cells", 0.42, 0.56),
        ("turgor_bladder_lichen", moss_alb, (0.48, 0.58, 0.44), (0.72, 0.76, 0.62), "cells", 0.46, 0.58),
        ("glass_bead_mist_lichen", moss_alb, (0.54, 0.64, 0.56), (0.82, 0.90, 0.88), "cells", 0.28, 0.72),
        ("rust_comb_bark_moss", moss_alb, (0.56, 0.32, 0.16), (0.32, 0.44, 0.22), "combs", 0.74, 0.34),
    ]
    for idx, (sid, cc_alb, tint, acc, mode, rbias, sss_val) in enumerate(tileable_flora):
        if sid in WAVE1_PRESERVE:
            continue
        noise = fbm_noise(3000 + idx, 5)
        if mode == "gills":
            pat = 0.5 + 0.5 * np.sin((u * 32.0 + noise * 0.5) * math.tau)
        elif mode == "rings":
            r = np.sqrt((u - 0.5) ** 2 + (v - 0.5) ** 2)
            pat = 0.5 + 0.5 * np.sin((r * 16.0 + noise * 0.7) * math.tau)
        elif mode == "veins":
            pat = np.exp(-((np.sin((u * 9.0 + noise * 2.2) * math.tau)) ** 2) * 8.0)
        elif mode == "pores":
            pat = 0.5 + 0.5 * np.sin(u * 22.0 * math.tau) * np.sin(v * 22.0 * math.tau)
        elif mode == "combs":
            pat = 0.5 + 0.5 * np.sin((v * 28.0 + noise * 0.8) * math.tau)
        else:
            pat = np.clip(n_cells * 1.4 - 0.2, 0.0, 1.0)

        alb = cc_alb * np.array(tint, dtype=np.float32) * (0.75 + 0.45 * noise[..., None])
        alb = alb * (1.0 - pat[..., None] * 0.45) + np.array(acc, dtype=np.float32) * (pat[..., None] * 0.45)
        h = pat * 0.55 + noise * 0.45
        base_n = rock_nrm if cc_alb is rock_alb else (moss_nrm if cc_alb is moss_alb else humus_nrm)
        nrm = combine_normals(base_n * 0.5, height_to_normal(h, 3.4), 0.75)
        rgh = np.clip(rbias + (noise - 0.5) * 0.18 - pat * 0.12, 0.14, 0.94)
        ao = np.clip(0.55 + 0.45 * h, 0.30, 1.0)
        thick = np.clip(sss_val * (0.65 + 0.35 * pat), 0.12, 0.92)
        save_pbr_set(sid, alb, nrm, rgh, ao, thick, alpha=None, metallic=0.0)

    # ------------------------------------------------------------------
    # 4. All 7 Utility Fauna (chitin / stone-mosaic / lichenous / glossy)
    # ------------------------------------------------------------------
    fauna_specs = [
        # id, base_cc0, tint, accent, pattern, rgh_bias
        ("pebble_back_shredder", rock_alb, (0.44, 0.38, 0.30), (0.62, 0.56, 0.46), "plates", 0.58),
        ("glass_edge_aerator", rock_alb, (0.46, 0.54, 0.52), (0.74, 0.84, 0.82), "ribs", 0.24),
        ("lichen_fringe_grazer", moss_alb, (0.42, 0.50, 0.34), (0.66, 0.72, 0.54), "lichen", 0.64),
        ("spore_mite_courier", humus_alb, (0.58, 0.36, 0.20), (0.86, 0.62, 0.28), "granules", 0.36),
        ("cup_skimmer_amphipod", rock_alb, (0.38, 0.46, 0.44), (0.64, 0.72, 0.66), "ribs", 0.26),
        ("caddis_masonry_shredder", rock_alb, (0.42, 0.36, 0.30), (0.58, 0.50, 0.42), "mosaic", 0.78),
        ("snorkel_silt_grazer", humus_alb, (0.34, 0.30, 0.24), (0.52, 0.48, 0.38), "ribs", 0.40),
    ]
    for idx, (sid, cc_alb, tint, acc, mode, rbias) in enumerate(fauna_specs):
        noise = fbm_noise(4000 + idx, 5)
        if mode == "plates":
            pat = 0.5 + 0.5 * np.sin((v * 10.0 + noise * 0.4) * math.tau)
        elif mode == "ribs":
            pat = 0.5 + 0.5 * np.sin((v * 16.0 + noise * 0.25) * math.tau)
        elif mode == "mosaic":
            pat = np.clip(np.sin(u * 14.0 * math.tau) * np.sin(v * 14.0 * math.tau) * 0.5 + 0.5 + (noise - 0.5) * 0.5, 0.0, 1.0)
        elif mode == "lichen":
            pat = np.clip(n_cells * 1.35 - 0.15, 0.0, 1.0)
        else:
            pat = np.clip(noise * 1.3 - 0.15, 0.0, 1.0)

        alb = cc_alb * np.array(tint, dtype=np.float32) * (0.76 + 0.48 * noise[..., None])
        alb = alb * (1.0 - pat[..., None] * 0.42) + np.array(acc, dtype=np.float32) * (pat[..., None] * 0.42)
        h = pat * 0.6 + noise * 0.4
        base_n = rock_nrm if cc_alb is rock_alb else (moss_nrm if cc_alb is moss_alb else humus_nrm)
        nrm = combine_normals(base_n * 0.55, height_to_normal(h, 3.6), 0.7)
        rgh = np.clip(rbias + (noise - 0.5) * 0.16 - pat * 0.10, 0.16, 0.92)
        ao = np.clip(0.55 + 0.45 * h, 0.32, 1.0)
        thick = np.full_like(ao, 0.25)
        save_pbr_set(sid, alb, nrm, rgh, ao, thick, alpha=None, metallic=0.08 if mode == "ribs" else 0.0)

    print("Generated PBR texture sets for all remaining species.")


if __name__ == "__main__":
    main()
