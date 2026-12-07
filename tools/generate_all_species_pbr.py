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


def tileable_worley(seed: int, cells: int = 12, jitter: float = 0.85) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Fast periodic 2D Worley cellular field returning (f1, f2-f1 edge, cell_id_val) in 0..1."""
    rng = np.random.default_rng(seed)
    pts_x = (np.arange(cells, dtype=np.float32)[None, :] + 0.5 + (rng.random((cells, cells)).astype(np.float32) - 0.5) * jitter) % cells
    pts_y = (np.arange(cells, dtype=np.float32)[:, None] + 0.5 + (rng.random((cells, cells)).astype(np.float32) - 0.5) * jitter) % cells
    cell_vals = rng.random((cells, cells)).astype(np.float32)

    lin = np.linspace(0.0, cells, SIZE, endpoint=False, dtype=np.float32)
    gx, gy = np.meshgrid(lin, lin)
    ix = np.floor(gx).astype(np.int32)
    iy = np.floor(gy).astype(np.int32)

    f1 = np.full((SIZE, SIZE), 1e9, dtype=np.float32)
    f2 = np.full((SIZE, SIZE), 1e9, dtype=np.float32)
    cid = np.zeros((SIZE, SIZE), dtype=np.float32)

    for dy in (-1, 0, 1):
        ny = (iy + dy) % cells
        for dx in (-1, 0, 1):
            nx = (ix + dx) % cells
            px = pts_x[ny, nx]
            py = pts_y[ny, nx]
            ddx = gx - px
            ddx -= cells * np.round(ddx / cells)
            ddy = gy - py
            ddy -= cells * np.round(ddy / cells)
            d2 = ddx * ddx + ddy * ddy
            closer1 = d2 < f1
            closer2 = (~closer1) & (d2 < f2)
            f2 = np.where(closer1, f1, np.where(closer2, d2, f2))
            f1 = np.where(closer1, d2, f1)
            cid = np.where(closer1, cell_vals[ny, nx], cid)

    d1 = np.sqrt(f1)
    d2 = np.sqrt(f2)
    edge = np.clip((d2 - d1) * 1.4, 0.0, 1.0)
    return np.clip(d1, 0.0, 1.0), edge, cid


def tileable_fbm(seed: int, octaves: int = 5, base_freq: int = 6) -> np.ndarray:
    """Periodic tileable fBM noise using wrap-padded bicubic upsampling."""
    rng = np.random.default_rng(seed)
    acc = np.zeros((SIZE, SIZE), dtype=np.float32)
    amp = 0.5
    norm = 0.0
    for i in range(octaves):
        grid = max(4, base_freq * (2 ** i))
        low = rng.random((grid, grid), dtype=np.float32)
        # Pad by 2 cells periodically so bicubic resize has zero seams
        pad = np.pad(low, ((2, 2), (2, 2)), mode="wrap")
        im = Image.fromarray((pad * 255.0).astype(np.uint8), mode="L")
        up_sz = int(round(SIZE * (grid + 4) / grid))
        up = np.asarray(im.resize((up_sz, up_sz), Image.Resampling.BICUBIC), dtype=np.float32) / 255.0
        off = int(round(SIZE * 2 / grid))
        crop = up[off : off + SIZE, off : off + SIZE]
        if crop.shape != (SIZE, SIZE):
            crop = np.asarray(Image.fromarray((crop * 255.0).astype(np.uint8)).resize((SIZE, SIZE), Image.Resampling.BILINEAR), dtype=np.float32) / 255.0
        acc += crop * amp
        norm += amp
        amp *= 0.5
    return acc / max(1e-6, norm)


def main() -> None:
    import sys

    only_ids: set[str] | None = None
    for i, arg in enumerate(sys.argv[1:], start=1):
        if arg == "--only" and i < len(sys.argv) - 1:
            only_ids = {s.strip() for s in sys.argv[i + 1].split(",") if s.strip()}
        elif arg.startswith("--only="):
            only_ids = {s.strip() for s in arg.split("=", 1)[1].split(",") if s.strip()}

    def should_gen(sid: str) -> bool:
        if sid in WAVE1_PRESERVE:
            return False
        if only_ids is not None:
            return sid in only_ids
        return True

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
        if not should_gen(sid):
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

        # Expanded 24 cutout species (shrubs, mid-canopy, dense groundcovers)
        ("tiered_pagoda_dogwood", (0.16, 0.34, 0.20), (0.76, 0.80, 0.64), 0.66, 1.25, 0.65, 0.0, 0.0, 11.0, 0.0, 0.0, 0.44, 0.44),
        ("wax_lantern_kalmia", (0.19, 0.36, 0.18), (0.44, 0.52, 0.26), 0.48, 1.35, 0.55, 0.0, 0.0, 12.0, 0.0, 0.0, 0.36, 0.48),
        ("copper_scale_tea_bush", (0.42, 0.21, 0.13), (0.32, 0.36, 0.18), 0.52, 1.30, 0.60, 20.0, 0.03, 14.0, 0.0, 0.0, 0.34, 0.46),
        ("brook_tassel_willowwort", (0.25, 0.42, 0.26), (0.58, 0.66, 0.38), 0.26, 1.55, 0.45, 18.0, 0.015, 18.0, 0.0, 0.0, 0.42, 0.50),
        ("fenestrate_rib_aralia", (0.14, 0.34, 0.17), (0.34, 0.50, 0.24), 0.84, 1.10, 0.75, 12.0, 0.03, 12.0, 7.0, 0.14, 0.44, 0.46),
        ("resin_needle_krummholz", (0.17, 0.31, 0.21), (0.36, 0.44, 0.28), 0.24, 1.65, 0.35, 26.0, 0.06, 22.0, 0.0, 0.0, 0.40, 0.38),
        ("cinder_plume_bottlebrush", (0.28, 0.37, 0.27), (0.52, 0.56, 0.40), 0.26, 1.60, 0.40, 22.0, 0.04, 20.0, 0.0, 0.0, 0.52, 0.36),
        ("peat_wing_myrtle", (0.22, 0.37, 0.30), (0.46, 0.54, 0.42), 0.46, 1.35, 0.55, 14.0, 0.025, 13.0, 0.0, 0.0, 0.42, 0.44),
        ("shuttlecock_plume_fern", (0.18, 0.41, 0.16), (0.36, 0.48, 0.22), 0.50, 1.40, 0.50, 22.0, 0.09, 18.0, 14.0, 0.15, 0.44, 0.48),
        ("ribbed_drum_hosta", (0.16, 0.35, 0.29), (0.54, 0.66, 0.28), 0.82, 1.10, 0.75, 0.0, 0.0, 14.0, 0.0, 0.0, 0.38, 0.50),
        ("mottled_parasol_mandrake", (0.22, 0.36, 0.17), (0.48, 0.42, 0.24), 0.84, 1.00, 0.80, 0.0, 0.0, 11.0, 8.0, 0.11, 0.42, 0.48),
        ("mist_feather_spire_forb", (0.22, 0.31, 0.16), (0.46, 0.48, 0.26), 0.62, 1.25, 0.65, 20.0, 0.05, 15.0, 6.0, 0.08, 0.48, 0.44),
        ("slate_sabre_flag", (0.24, 0.38, 0.37), (0.46, 0.56, 0.52), 0.22, 1.70, 0.40, 0.0, 0.0, 20.0, 0.0, 0.0, 0.40, 0.46),
        ("whorl_plume_mare_tail", (0.27, 0.48, 0.20), (0.48, 0.62, 0.30), 0.28, 1.50, 0.45, 26.0, 0.07, 22.0, 0.0, 0.0, 0.48, 0.44),
        ("flint_dagger_rosette", (0.32, 0.42, 0.42), (0.54, 0.56, 0.48), 0.28, 1.75, 0.40, 16.0, 0.015, 16.0, 0.0, 0.0, 0.36, 0.34),
        ("jade_shamrock_sorrel_mat", (0.18, 0.43, 0.20), (0.44, 0.18, 0.26), 0.82, 0.90, 0.85, 0.0, 0.0, 10.0, 6.0, 0.18, 0.42, 0.52),
        ("creeping_garnet_cotoneaster", (0.16, 0.28, 0.16), (0.36, 0.42, 0.22), 0.72, 1.15, 0.70, 0.0, 0.0, 10.0, 0.0, 0.0, 0.34, 0.44),
        ("peacock_scale_spikemoss", (0.12, 0.38, 0.32), (0.24, 0.52, 0.36), 0.48, 1.35, 0.50, 24.0, 0.08, 18.0, 10.0, 0.10, 0.36, 0.54),
        ("copper_rim_pennywort_mat", (0.25, 0.44, 0.20), (0.56, 0.30, 0.16), 0.88, 0.85, 0.90, 12.0, 0.02, 10.0, 0.0, 0.0, 0.30, 0.60),
        ("frost_vein_deadnettle_patch", (0.24, 0.36, 0.22), (0.72, 0.78, 0.70), 0.74, 1.15, 0.75, 16.0, 0.035, 13.0, 0.0, 0.0, 0.52, 0.42),
        ("black_wire_maidenhair_patch", (0.26, 0.48, 0.21), (0.46, 0.62, 0.30), 0.78, 0.95, 0.80, 14.0, 0.04, 14.0, 6.0, 0.10, 0.40, 0.56),
        ("velvet_lobelia_trail_mat", (0.16, 0.34, 0.18), (0.34, 0.46, 0.26), 0.68, 1.10, 0.72, 14.0, 0.03, 12.0, 5.0, 0.06, 0.40, 0.50),
        ("silver_awn_meadow_sward", (0.30, 0.42, 0.31), (0.64, 0.64, 0.48), 0.18, 1.75, 0.35, 0.0, 0.0, 20.0, 0.0, 0.0, 0.52, 0.40),
        ("fen_pearl_cranberry_weave", (0.22, 0.35, 0.20), (0.46, 0.32, 0.24), 0.68, 1.15, 0.70, 0.0, 0.0, 11.0, 0.0, 0.0, 0.36, 0.48),
    ]
    for idx, (sid, bcol, vcol, asp, tt, bt, sf, sa, vf, lf, la, rgh_val, sss_val) in enumerate(cutout_specs):
        if not should_gen(sid):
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
    # 2b. Whimsical / Alien Cutout Botanical Flora (5 Species)
    # ------------------------------------------------------------------
    t_uv = 1.0 - v
    cx_uv = (u - 0.5) * 2.0

    def _lobe_sdf(px: np.ndarray, py: np.ndarray, x0: float, y0: float, ang: float, length: float, width: float, teeth_freq: float = 0.0) -> tuple[np.ndarray, np.ndarray]:
        ca, sa = math.cos(ang), math.sin(ang)
        dx = px - x0
        dy = py - y0
        s = (dx * ca + dy * sa) / max(1e-4, length)
        lat = np.abs(-dx * sa + dy * ca)
        in_s = np.clip(s, 0.0, 1.0)
        profile = width * np.sin(in_s * math.pi * 0.85) ** 0.72 * (1.0 - 0.82 * (in_s ** 1.45))
        if teeth_freq > 0.0:
            profile *= 1.0 + 0.16 * np.sin(in_s * teeth_freq * math.pi) * np.sin(in_s * math.pi)
        valid = (s >= -0.02) & (s <= 1.02)
        mask = np.where(valid, (profile - lat) / max(1e-4, width * 0.14), -2.0)
        spine = np.exp(-((lat / max(1e-4, width * 0.14)) ** 2)) * np.clip(1.0 - in_s * 0.72, 0.0, 1.0) * np.where(valid & (s >= 0.0), 1.0, 0.0)
        return mask, spine

    if should_gen("gnarl_loom_drupebrush"):
        n_fine = fbm_noise(2901, 5)
        n_broad = fbm_noise(2902, 4)
        # 7 sharply angular oak/maple-like alien lobes radiating from lower-mid blade + jagged apex
        lobe_defs = [
            (0.0, 0.16, 1.5708, 0.80, 0.22, 6.0),   # central elongated jagged apex
            (0.0, 0.22, 1.5708 - 0.56, 0.62, 0.18, 5.0),  # upper right
            (0.0, 0.22, 1.5708 + 0.56, 0.62, 0.18, 5.0),  # upper left
            (0.0, 0.16, 1.5708 - 1.08, 0.68, 0.19, 5.0),  # wide mid right
            (0.0, 0.16, 1.5708 + 1.08, 0.68, 0.19, 5.0),  # wide mid left
            (0.0, 0.12, 1.5708 - 1.72, 0.40, 0.13, 3.0),  # basal spur right
            (0.0, 0.12, 1.5708 + 1.72, 0.40, 0.13, 3.0),  # basal spur left
        ]
        sdf = np.full_like(t_uv, -2.0)
        vein_spine = np.zeros_like(t_uv)
        for x0, y0, ang, ln, wd, tf in lobe_defs:
            m, sp = _lobe_sdf(cx_uv, t_uv, x0, y0, ang, ln, wd, tf)
            sdf = np.maximum(sdf, m)
            vein_spine = np.maximum(vein_spine, sp)
        # Tapered basal petiole junction
        base_stem = np.where((t_uv >= 0.02) & (t_uv <= 0.22), (0.065 - np.abs(cx_uv)) / 0.025, -2.0)
        sdf = np.maximum(sdf, base_stem)
        alpha = np.clip(sdf * 2.4 + 0.5, 0.0, 1.0)
        alpha *= np.clip(t_uv * 28.0, 0.0, 1.0) * np.clip((1.0 - t_uv) * 24.0, 0.0, 1.0)

        # Bright velvety green lamina + bold deep purple central & primary-lobe vein stripe
        midrib_core = np.exp(-((cx_uv * 24.0) ** 2)) * np.clip(1.0 - t_uv * 0.45, 0.0, 1.0) * np.clip(t_uv * 16.0, 0.0, 1.0)
        purple_vein = np.clip(np.maximum(midrib_core * 1.15, vein_spine * 0.92), 0.0, 1.0)
        purple_halo = np.clip(purple_vein ** 0.55, 0.0, 1.0)

        velvet_green = np.array([0.22, 0.66, 0.14], dtype=np.float32) * (0.88 + 0.28 * n_broad[..., None])
        lime_shift = np.array([0.34, 0.78, 0.19], dtype=np.float32)
        lamina = velvet_green * (1.0 - 0.35 * n_fine[..., None]) + lime_shift * (0.35 * n_fine[..., None])
        lamina += (moss_alb - 0.5) * 0.12
        deep_purple = np.array([0.22, 0.03, 0.34], dtype=np.float32)
        soft_purple = np.array([0.36, 0.09, 0.48], dtype=np.float32)
        alb = lamina * (1.0 - purple_halo[..., None] * 0.65) + soft_purple * (purple_halo[..., None] * 0.65)
        alb = alb * (1.0 - purple_vein[..., None] * 0.85) + deep_purple * (purple_vein[..., None] * 0.85)
        h = purple_vein * 0.72 + n_fine * 0.28
        nrm = combine_normals(moss_nrm * 0.35, height_to_normal(h, 3.4), 0.80)
        rgh = np.clip(0.86 + (n_fine - 0.5) * 0.10 - purple_vein * 0.06, 0.72, 0.96)
        ao = np.clip(0.66 + 0.34 * (1.0 - purple_vein * 0.35), 0.38, 1.0)
        thick = np.clip(0.46 * (1.0 - purple_vein * 0.55), 0.12, 0.92)
        save_pbr_set("gnarl_loom_drupebrush", np.clip(alb, 0.02, 0.95), nrm, rgh, ao, thick, alpha=alpha, metallic=0.0)

    if should_gen("jaw_spindle_candelabra"):
        n_fine = fbm_noise(2911, 5)
        # Asymmetric sickle-curved narrow dagger blade with fierce bone-ivory sawtooth margins
        bend = 0.24 * np.sin(t_uv * math.pi * 0.92)
        cx_s = cx_uv - bend
        w = 0.32 * np.maximum(np.sin(np.clip(t_uv, 0.0, 1.0) * math.pi), 0.0) ** 0.55 * (1.0 - 0.68 * (t_uv ** 1.5))
        teeth = 0.055 * (0.5 + 0.5 * np.sin(t_uv * 16.0 * math.tau)) * np.sin(t_uv * math.pi)
        w_eff = np.maximum(w + teeth, 0.014 * (1.0 - t_uv))
        dist = np.abs(cx_s) / np.maximum(w_eff, 1e-4)
        alpha = np.clip((1.0 - dist) * 14.0, 0.0, 1.0) * np.clip(t_uv * 28.0, 0.0, 1.0) * np.clip((1.0 - t_uv) * 24.0, 0.0, 1.0)
        keel = np.exp(-((cx_s * 18.0) ** 2)) * (1.0 - 0.35 * t_uv)
        rim_teeth = np.clip((dist - 0.74) * 3.8, 0.0, 1.0) * alpha
        teal = np.array([0.10, 0.24, 0.27], dtype=np.float32) * (0.85 + 0.30 * n_fine[..., None])
        bone = np.array([0.84, 0.82, 0.74], dtype=np.float32)
        alb = teal * (1.0 - np.maximum(keel, rim_teeth * 0.85)[..., None] * 0.78) + bone * (np.maximum(keel, rim_teeth * 0.85)[..., None] * 0.78)
        h = keel * 0.65 + n_fine * 0.35
        nrm = combine_normals(moss_nrm * 0.35, height_to_normal(h, 3.0), 0.75)
        rgh = np.clip(0.46 + (n_fine - 0.5) * 0.16, 0.22, 0.88)
        ao = np.clip(0.65 + 0.35 * (1.0 - keel * 0.3), 0.35, 1.0)
        thick = np.clip(0.38 * (1.0 - keel * 0.6), 0.10, 0.88)
        save_pbr_set("jaw_spindle_candelabra", np.clip(alb, 0.02, 0.95), nrm, rgh, ao, thick, alpha=alpha, metallic=0.0)

    if should_gen("hook_comb_velvet_fern"):
        n_fine = fbm_noise(2921, 5)
        n_broad = fbm_noise(2922, 4)
        # Asymmetrical one-sided comb frond: long curved pinna teeth on cx > 0, narrow notched flange on cx < 0
        env = np.maximum(np.sin(np.clip(t_uv, 0.0, 1.0) * math.pi), 0.0) ** 0.62 * (1.0 - 0.45 * (t_uv ** 1.6))
        comb_teeth = 0.52 * env * (0.35 + 0.65 * np.maximum(0.0, np.sin(t_uv * 18.0 * math.pi)))
        right_edge = 0.14 * env + comb_teeth
        left_edge = -0.14 * env - 0.06 * env * (0.5 + 0.5 * np.sin(t_uv * 18.0 * math.pi))
        alpha_r = np.clip((right_edge - cx_uv) * 18.0, 0.0, 1.0)
        alpha_l = np.clip((cx_uv - left_edge) * 18.0, 0.0, 1.0)
        alpha = alpha_r * alpha_l * np.clip(t_uv * 28.0, 0.0, 1.0) * np.clip((1.0 - t_uv) * 22.0, 0.0, 1.0)
        midrib = np.exp(-((cx_uv * 20.0) ** 2))
        bruise = np.clip((0.5 + 0.5 * np.sin(t_uv * 9.0 * math.pi + n_broad * 3.0) - 0.55) * 2.5, 0.0, 1.0)
        verd = np.array([0.24, 0.50, 0.28], dtype=np.float32) * (0.85 + 0.30 * n_fine[..., None])
        plum = np.array([0.16, 0.07, 0.21], dtype=np.float32)
        alb = verd * (1.0 - bruise[..., None] * 0.65) + plum * (bruise[..., None] * 0.65)
        alb = alb * (1.0 - midrib[..., None] * 0.40) + np.array([0.42, 0.56, 0.26], dtype=np.float32) * (midrib[..., None] * 0.40)
        h = midrib * 0.60 + n_fine * 0.40
        nrm = combine_normals(moss_nrm * 0.35, height_to_normal(h, 2.8), 0.75)
        rgh = np.clip(0.76 + (n_fine - 0.5) * 0.12, 0.55, 0.94)
        ao = np.clip(0.64 + 0.36 * (1.0 - bruise * 0.3), 0.35, 1.0)
        thick = np.clip(0.45 * (1.0 - midrib * 0.5), 0.12, 0.90)
        save_pbr_set("hook_comb_velvet_fern", np.clip(alb, 0.02, 0.94), nrm, rgh, ao, thick, alpha=alpha, metallic=0.0)

    if should_gen("goblet_snare_rush"):
        n_fine = fbm_noise(2931, 4)
        alpha, vein_h, midrib = leaf_card_alpha_and_veins(u, v, 0.24, 1.65, 0.38, 0.0, 0.0, 20.0, 0.0, 0.0, n_fine)
        stripe = np.exp(-(((np.abs(cx_uv) - 0.055) * 26.0) ** 2)) + midrib * 0.8
        stripe = np.clip(stripe, 0.0, 1.0)
        olive_bronze = np.array([0.22, 0.28, 0.14], dtype=np.float32) * (0.86 + 0.28 * n_fine[..., None])
        sulfur = np.array([0.76, 0.80, 0.28], dtype=np.float32)
        alb = olive_bronze * (1.0 - stripe[..., None] * 0.75) + sulfur * (stripe[..., None] * 0.75)
        h = vein_h * 0.60 + n_fine * 0.40
        nrm = combine_normals(moss_nrm * 0.35, height_to_normal(h, 2.6), 0.70)
        rgh = np.clip(0.38 + (n_fine - 0.5) * 0.16, 0.18, 0.85)
        ao = np.clip(0.66 + 0.34 * (1.0 - vein_h * 0.3), 0.38, 1.0)
        thick = np.clip(0.42 * (1.0 - midrib * 0.5), 0.12, 0.88)
        save_pbr_set("goblet_snare_rush", np.clip(alb, 0.02, 0.94), nrm, rgh, ao, thick, alpha=alpha, metallic=0.0)

    if should_gen("velvet_spur_knucklewort"):
        n_fine = fbm_noise(2941, 5)
        n_broad = fbm_noise(2942, 4)
        # 5-pointed jagged splayed star/hand-lobed ground leaf
        lobe_defs = [
            (0.0, 0.18, 1.5708, 0.76, 0.22, 5.0),
            (0.0, 0.18, 1.5708 - 0.68, 0.66, 0.19, 4.0),
            (0.0, 0.18, 1.5708 + 0.68, 0.66, 0.19, 4.0),
            (0.0, 0.15, 1.5708 - 1.38, 0.52, 0.16, 3.0),
            (0.0, 0.15, 1.5708 + 1.38, 0.52, 0.16, 3.0),
        ]
        sdf = np.full_like(t_uv, -2.0)
        vein_spine = np.zeros_like(t_uv)
        for x0, y0, ang, ln, wd, tf in lobe_defs:
            m, sp = _lobe_sdf(cx_uv, t_uv, x0, y0, ang, ln, wd, tf)
            sdf = np.maximum(sdf, m)
            vein_spine = np.maximum(vein_spine, sp)
        base_stem = np.where((t_uv >= 0.02) & (t_uv <= 0.22), (0.075 - np.abs(cx_uv)) / 0.025, -2.0)
        sdf = np.maximum(sdf, base_stem)
        alpha = np.clip(sdf * 2.4 + 0.5, 0.0, 1.0) * np.clip(t_uv * 28.0, 0.0, 1.0) * np.clip((1.0 - t_uv) * 24.0, 0.0, 1.0)
        midrib_core = np.exp(-((cx_uv * 22.0) ** 2)) * np.clip(1.0 - t_uv * 0.45, 0.0, 1.0) * np.clip(t_uv * 16.0, 0.0, 1.0)
        lichen_vein = np.clip(np.maximum(midrib_core, vein_spine * 0.90), 0.0, 1.0)

        plum_char = np.array([0.20, 0.10, 0.24], dtype=np.float32) * (0.85 + 0.30 * n_broad[..., None])
        lichen_grn = np.array([0.42, 0.82, 0.24], dtype=np.float32)
        alb = plum_char * (1.0 - lichen_vein[..., None] * 0.88) + lichen_grn * (lichen_vein[..., None] * 0.88)
        alb += (moss_alb - 0.5) * 0.10
        h = lichen_vein * 0.70 + n_fine * 0.30
        nrm = combine_normals(moss_nrm * 0.35, height_to_normal(h, 3.2), 0.80)
        rgh = np.clip(0.88 + (n_fine - 0.5) * 0.08, 0.75, 0.96)
        ao = np.clip(0.62 + 0.38 * (1.0 - lichen_vein * 0.25), 0.35, 1.0)
        thick = np.clip(0.48 * (1.0 - lichen_vein * 0.45), 0.14, 0.92)
        save_pbr_set("velvet_spur_knucklewort", np.clip(alb, 0.02, 0.95), nrm, rgh, ao, thick, alpha=alpha, metallic=0.0)

    # ------------------------------------------------------------------
    # 3. Tileable / Sculptural Flora (clean procedural fungi, lichens, mosses, succulents)
    # ------------------------------------------------------------------
    # Clean procedural organic fungal textures (ZERO humus_albedo.jpg dirt/leaves!)
    fungal_specs = [
        # tallow_bell_stalk: creamy waxy tallow flesh with subtle dark umber-ochre gill striations & mottling
        ("tallow_bell_stalk", "tallow"),
        # pitcher_cowl_fungus: mottled warm ochre-umber striated funnel flesh with velvety micro-pores
        ("pitcher_cowl_fungus", "pitcher"),
        # lattice_veil_stinkhorn: pitted olive-sepia gleba & pale spongy flesh with cellular pits
        ("lattice_veil_stinkhorn", "stinkhorn"),
        # strata_pillar_prototaxite: stratified ochre-umber growth rings & longitudinal mycelial fibers
        ("strata_pillar_prototaxite", "prototaxite"),
    ]
    for idx, (sid, fmode) in enumerate(fungal_specs):
        if not should_gen(sid):
            continue
        n_broad = tileable_fbm(3100 + idx * 17, octaves=5, base_freq=5)
        n_fine = tileable_fbm(3200 + idx * 17, octaves=5, base_freq=18)
        w_f1, w_edge, w_cid = tileable_worley(3300 + idx * 17, cells=18 if fmode == "stinkhorn" else 14, jitter=0.90)
        w2_f1, _, _ = tileable_worley(3400 + idx * 17, cells=36, jitter=0.85)

        if fmode == "tallow":
            # Creamy waxy tallow cap/gills with subtle radial organic striations and warm sepia speckles
            warp = (n_broad - 0.5) * 0.14 + (n_fine - 0.5) * 0.04
            rad_striation = 0.5 + 0.5 * np.sin((u * 18.0 + warp * 8.0) * math.tau)
            gill_grooves = np.clip(rad_striation * 0.65 + n_fine * 0.35, 0.0, 1.0)
            fleck = np.clip((w2_f1 - 0.55) * 3.2, 0.0, 1.0) * (0.4 + 0.6 * n_broad)
            cream = np.array([0.84, 0.78, 0.65], dtype=np.float32)
            amber_wash = np.array([0.62, 0.49, 0.33], dtype=np.float32)
            dark_umber = np.array([0.26, 0.19, 0.13], dtype=np.float32)
            alb = cream * (0.86 + 0.22 * n_broad[..., None])
            alb = alb * (1.0 - 0.38 * (1.0 - gill_grooves[..., None])) + amber_wash * (0.38 * (1.0 - gill_grooves[..., None]))
            alb = alb * (1.0 - fleck[..., None] * 0.55) + dark_umber * (fleck[..., None] * 0.55)
            h = gill_grooves * 0.45 + n_fine * 0.35 + (1.0 - fleck) * 0.20
            nrm = height_to_normal(h, 2.8)
            rgh = np.clip(0.30 + 0.18 * (1.0 - gill_grooves) + 0.12 * n_fine, 0.18, 0.78)
            ao = np.clip(0.58 + 0.42 * h, 0.35, 1.0)
            thick = np.clip(0.45 + 0.35 * gill_grooves, 0.15, 0.90)
        elif fmode == "pitcher":
            # Mottled warm ochre-umber striated funnel flesh (no dirt/dandelions!)
            warp = (n_broad - 0.5) * 0.22
            striate = 0.5 + 0.5 * np.sin((u * 12.0 + warp * 6.0 + n_fine * 1.2) * math.tau)
            blister = np.clip(1.0 - w_f1 * 1.4, 0.0, 1.0)
            ochre = np.array([0.64, 0.44, 0.26], dtype=np.float32)
            sienna = np.array([0.42, 0.26, 0.15], dtype=np.float32)
            pale_rim = np.array([0.78, 0.66, 0.48], dtype=np.float32)
            alb = ochre * (0.80 + 0.32 * n_broad[..., None])
            alb = alb * (1.0 - 0.48 * (1.0 - striate[..., None])) + sienna * (0.48 * (1.0 - striate[..., None]))
            alb = alb * (1.0 - blister[..., None] * 0.25) + pale_rim * (blister[..., None] * 0.25)
            alb *= 0.88 + 0.24 * n_fine[..., None]
            h = striate * 0.42 + n_fine * 0.33 + blister * 0.25
            nrm = height_to_normal(h, 3.2)
            rgh = np.clip(0.46 + 0.22 * (1.0 - n_broad) - 0.10 * blister, 0.26, 0.88)
            ao = np.clip(0.52 + 0.48 * h, 0.30, 1.0)
            thick = np.clip(0.42 + 0.35 * n_broad, 0.15, 0.88)
        elif fmode == "prototaxite":
            # Heavily domain-warped weathered umber-clay & rock/bark rind (ZERO regular zebra stripes!)
            warp = (n_broad - 0.5) * 2.8 + (n_fine - 0.5) * 0.9
            strata_wavy = 0.5 + 0.5 * np.sin((v * 5.5 + warp) * math.tau)
            fibers = 0.5 + 0.5 * np.sin((u * 26.0 + n_broad * 3.5 + n_fine * 1.4) * math.tau)
            pores = np.clip(w2_f1 * 1.35, 0.0, 1.0)

            rock_lum = np.mean(rock_alb, axis=-1, keepdims=True)
            bark_lum = np.mean(bark_alb, axis=-1, keepdims=True)
            weathered_clay = np.array([0.44, 0.35, 0.25], dtype=np.float32) * (0.72 + 0.56 * bark_lum)
            dark_umber = np.array([0.20, 0.16, 0.12], dtype=np.float32) * (0.80 + 0.40 * rock_lum)
            ash_lichen = np.array([0.56, 0.54, 0.44], dtype=np.float32) * (0.80 + 0.38 * rock_lum)

            crevice = np.clip((1.0 - strata_wavy) ** 2.2, 0.0, 1.0) * 0.45
            alb = weathered_clay * (0.88 + 0.22 * n_broad[..., None])
            alb = alb * (1.0 - crevice[..., None]) + dark_umber * crevice[..., None]
            lichen_patch = np.clip((n_broad - 0.58) * 2.6, 0.0, 1.0) * 0.42
            alb = alb * (1.0 - lichen_patch[..., None]) + ash_lichen * lichen_patch[..., None]
            alb *= 0.90 + 0.12 * fibers[..., None] + 0.08 * pores[..., None]

            h = np.squeeze(bark_lum) * 0.45 + strata_wavy * 0.22 + fibers * 0.18 + pores * 0.15
            nrm = combine_normals(bark_nrm * 0.55, combine_normals(rock_nrm * 0.35, height_to_normal(h, 3.2), 0.70), 0.65)
            rgh = np.clip(0.64 + 0.20 * (1.0 - strata_wavy) + 0.12 * n_fine, 0.52, 0.92)
            ao = np.clip(0.45 + 0.55 * h - crevice * 0.20, 0.25, 1.0)
            thick = np.clip(0.16 + 0.18 * lichen_patch + 0.08 * pores, 0.12, 0.42)
        else:
            # lattice_veil_stinkhorn: pitted olive-sepia gleba & pale spongy flesh
            pit = np.clip(w_f1 * 1.35, 0.0, 1.0) ** 1.3
            ridge = np.clip(1.0 - w_edge * 1.8, 0.0, 1.0)
            gleba = np.array([0.34, 0.33, 0.20], dtype=np.float32)
            sepia = np.array([0.22, 0.19, 0.13], dtype=np.float32)
            spongy = np.array([0.76, 0.68, 0.56], dtype=np.float32)
            alb = gleba * (0.85 + 0.30 * n_broad[..., None])
            alb = alb * (1.0 - (1.0 - pit[..., None]) * 0.45) + sepia * ((1.0 - pit[..., None]) * 0.45)
            alb = alb * (1.0 - ridge[..., None] * 0.42) + spongy * (ridge[..., None] * 0.42)
            alb *= 0.90 + 0.20 * n_fine[..., None]
            h = ridge * 0.55 + pit * 0.25 + n_fine * 0.20
            nrm = height_to_normal(h, 3.8)
            rgh = np.clip(0.32 + 0.28 * ridge + 0.14 * n_fine, 0.16, 0.86)
            ao = np.clip(0.42 + 0.58 * h, 0.24, 1.0)
            thick = np.clip(0.38 + 0.32 * ridge, 0.12, 0.85)
        save_pbr_set(sid, np.clip(alb, 0.03, 0.94), nrm, rgh, ao, thick, alpha=None, metallic=0.0)

    tileable_flora = [
        # id, cc0_src, tint, accent, pattern_mode, rgh_bias, sss
        ("chalk_plate_shelf_cluster", rock_alb, (0.86, 0.83, 0.76), (0.50, 0.54, 0.41), "shelf_bands", 0.72, 0.28),
        ("pebble_toe_succulent", rock_alb, (0.48, 0.54, 0.40), (0.68, 0.44, 0.35), "cells", 0.42, 0.56),
        ("turgor_bladder_lichen", moss_alb, (0.50, 0.60, 0.45), (0.74, 0.78, 0.64), "cells", 0.46, 0.58),
        ("glass_bead_mist_lichen", moss_alb, (0.56, 0.65, 0.58), (0.82, 0.90, 0.88), "cells", 0.28, 0.72),
        ("rust_comb_bark_moss", moss_alb, (0.58, 0.34, 0.18), (0.34, 0.46, 0.23), "moss_tufts", 0.74, 0.34),
        ("amber_antler_clavaria", rock_alb, (0.84, 0.56, 0.18), (0.88, 0.80, 0.62), "cells", 0.40, 0.50),
        ("sunstone_thyme_cushion", moss_alb, (0.38, 0.46, 0.28), (0.76, 0.52, 0.46), "moss_tufts", 0.62, 0.30),
        ("ruby_bead_stonecrop_mat", rock_alb, (0.40, 0.52, 0.24), (0.68, 0.20, 0.22), "cells", 0.32, 0.58),
        ("emerald_velvet_bolster_moss", moss_alb, (0.20, 0.52, 0.20), (0.46, 0.62, 0.26), "moss_tufts", 0.68, 0.32),
    ]
    for idx, (sid, cc_alb, tint, acc, mode, rbias, sss_val) in enumerate(tileable_flora):
        if not should_gen(sid):
            continue
        noise = tileable_fbm(3500 + idx * 13, octaves=5, base_freq=6)
        fine_n = tileable_fbm(3600 + idx * 13, octaves=4, base_freq=18)
        wf1, wedge, wcid = tileable_worley(3700 + idx * 13, cells=16, jitter=0.9)
        if mode == "shelf_bands":
            # Organic wavy growth zones (v = radial from bark to margin), not hard concentric bullseye
            pat = 0.5 + 0.5 * np.sin((v * 5.0 + noise * 1.4 + fine_n * 0.35) * math.tau)
            pat = np.clip(pat * 0.70 + (1.0 - wf1) * 0.30, 0.0, 1.0)
        elif mode == "moss_tufts":
            # Organic clustered rusty-olive moss tufts (no horizontal zebra stripes!)
            pat = np.clip((1.0 - wf1 * 1.15) * 0.55 + noise * 0.45, 0.0, 1.0)
        else:
            pat = np.clip((1.0 - wf1 * 1.1) * 0.50 + noise * 0.35 + wcid * 0.15, 0.0, 1.0)

        alb = cc_alb * np.array(tint, dtype=np.float32) * (0.80 + 0.42 * noise[..., None])
        alb = alb * (1.0 - pat[..., None] * 0.42) + np.array(acc, dtype=np.float32) * (pat[..., None] * 0.42)
        h = pat * 0.52 + fine_n * 0.33 + noise * 0.15
        base_n = rock_nrm if cc_alb is rock_alb else (moss_nrm if cc_alb is moss_alb else humus_nrm)
        nrm = combine_normals(base_n * 0.45, height_to_normal(h, 3.2), 0.72)
        rgh = np.clip(rbias + (noise - 0.5) * 0.18 - pat * 0.10, 0.16, 0.94)
        ao = np.clip(0.55 + 0.45 * h, 0.30, 1.0)
        thick = np.clip(sss_val * (0.65 + 0.35 * pat), 0.12, 0.92)
        save_pbr_set(sid, np.clip(alb, 0.03, 0.94), nrm, rgh, ao, thick, alpha=None, metallic=0.0)

    # ------------------------------------------------------------------
    # 3b. Prehistoric / Primordial Flora — Photogrammetry-Blended Cutouts & Rinds
    # ------------------------------------------------------------------
    if should_gen("fork_cup_cooksonia"):
        n_broad = tileable_fbm(5101, octaves=5, base_freq=5)
        n_fine = tileable_fbm(5102, octaves=5, base_freq=18)
        striae = 0.5 + 0.5 * np.sin((u * 22.0 + n_broad * 1.8) * math.tau)
        bog_olive = np.array([0.20, 0.32, 0.16], dtype=np.float32) * (0.84 + 0.28 * n_broad[..., None])
        pale_rib = np.array([0.36, 0.46, 0.24], dtype=np.float32)
        alb = bog_olive * (1.0 - striae[..., None] * 0.28) + pale_rib * (striae[..., None] * 0.28)
        alb += (moss_alb - 0.5) * 0.18
        h = striae * 0.45 + n_fine * 0.35 + n_broad * 0.20
        nrm = combine_normals(moss_nrm * 0.45, height_to_normal(h, 2.8), 0.72)
        rgh = np.clip(0.44 + (moss_rgh - 0.5) * 0.18 + 0.10 * n_fine, 0.28, 0.78)
        ao = np.clip(0.58 + 0.42 * h, 0.32, 1.0)
        thick = np.clip(0.42 + 0.24 * striae, 0.18, 0.80)
        save_pbr_set("fork_cup_cooksonia", np.clip(alb, 0.03, 0.94), nrm, rgh, ao, thick, alpha=None, metallic=0.0)

    # Standard botanical leaf/frond/blade cutouts for Cycadeoidea, Pleuromeia, Sigillaria
    prehistoric_cutouts = [
        ("barrel_cone_cycadeoidea", (0.17, 0.30, 0.16), (0.34, 0.42, 0.22), 0.52, 1.30, 0.55, 20.0, 0.08, 16.0, 14.0, 0.14, 0.38, 0.36),
        ("corm_club_pleuromeia", (0.24, 0.34, 0.22), (0.44, 0.48, 0.32), 0.24, 1.80, 0.38, 0.0, 0.0, 18.0, 0.0, 0.0, 0.40, 0.38),
        ("diamond_pole_sigillaria", (0.20, 0.33, 0.17), (0.38, 0.46, 0.24), 0.17, 1.85, 0.35, 0.0, 0.0, 20.0, 0.0, 0.0, 0.44, 0.40),
    ]
    for idx, (sid, bcol, vcol, asp, tt, bt, sf, sa, vf, lf, la, rgh_val, sss_val) in enumerate(prehistoric_cutouts):
        if not should_gen(sid):
            continue
        noise = fbm_noise(5200 + idx, 4)
        alpha, vein_h, midrib = leaf_card_alpha_and_veins(u, v, asp, tt, bt, sf, sa, vf, lf, la, noise)
        micro = (moss_alb - 0.5) * 0.22 + (noise[..., None] - 0.5) * 0.16
        alb = np.array(bcol, dtype=np.float32) * (1.0 - vein_h[..., None] * 0.55) + np.array(vcol, dtype=np.float32) * (vein_h[..., None] * 0.65) + micro
        h = vein_h * 0.65 + noise * 0.35
        nrm = combine_normals(moss_nrm * 0.45, height_to_normal(h, 3.0), 0.75)
        rgh = np.clip(rgh_val + (moss_rgh - 0.5) * 0.18 - midrib * 0.08, 0.18, 0.92)
        ao = np.clip(0.65 + 0.35 * (1.0 - vein_h * 0.4), 0.35, 1.0)
        thick = np.clip(sss_val * (1.0 - midrib * 0.65), 0.08, 0.90)
        save_pbr_set(sid, np.clip(alb, 0.03, 0.94), nrm, rgh, ao, thick, alpha=alpha, metallic=0.0)

    def _seg_dist(px: np.ndarray, py: np.ndarray, x0: float, y0: float, x1: float, y1: float) -> tuple[np.ndarray, np.ndarray]:
        vx, vy = x1 - x0, y1 - y0
        l2 = max(1e-6, vx * vx + vy * vy)
        t_s = np.clip(((px - x0) * vx + (py - y0) * vy) / l2, 0.0, 1.0)
        dx = px - (x0 + t_s * vx)
        dy = py - (y0 + t_s * vy)
        return np.sqrt(dx * dx + dy * dy), t_s

    if should_gen("whisk_crown_wattieza"):
        n_fine = fbm_noise(5211, 5)
        n_broad = fbm_noise(5212, 4)
        # Multi-forked dichotomous leafless whisk-spray cutout radiating up from base petiole (cx_uv=0, t_uv=0)
        segs = [
            (0.0, 0.02, 0.0, 0.24, 0.034, 0.026),
            # Left & right primary forks
            (0.0, 0.24, -0.22, 0.48, 0.024, 0.017),
            (0.0, 0.24, 0.22, 0.48, 0.024, 0.017),
            (0.0, 0.24, 0.02, 0.54, 0.022, 0.016),
            # Secondary & tertiary dichotomous sprays
            (-0.22, 0.48, -0.46, 0.72, 0.016, 0.009),
            (-0.22, 0.48, -0.18, 0.78, 0.016, 0.009),
            (0.22, 0.48, 0.46, 0.72, 0.016, 0.009),
            (0.22, 0.48, 0.18, 0.78, 0.016, 0.009),
            (0.02, 0.54, -0.10, 0.84, 0.015, 0.008),
            (0.02, 0.54, 0.14, 0.84, 0.015, 0.008),
            # Fine terminal whisklets
            (-0.46, 0.72, -0.64, 0.90, 0.009, 0.004),
            (-0.46, 0.72, -0.38, 0.94, 0.009, 0.004),
            (-0.18, 0.78, -0.28, 0.96, 0.009, 0.004),
            (-0.18, 0.78, -0.08, 0.96, 0.009, 0.004),
            (0.18, 0.78, 0.08, 0.96, 0.009, 0.004),
            (0.18, 0.78, 0.28, 0.96, 0.009, 0.004),
            (0.46, 0.72, 0.38, 0.94, 0.009, 0.004),
            (0.46, 0.72, 0.64, 0.90, 0.009, 0.004),
            (-0.10, 0.84, -0.15, 0.98, 0.008, 0.004),
            (0.14, 0.84, 0.18, 0.98, 0.008, 0.004),
        ]
        sdf = np.full_like(t_uv, -1.0)
        ridge = np.zeros_like(t_uv)
        for x0, y0, x1, y1, r0, r1 in segs:
            d, ts = _seg_dist(cx_uv, t_uv, x0, y0, x1, y1)
            r_loc = r0 * (1.0 - ts) + r1 * ts
            sdf = np.maximum(sdf, (r_loc - d) / np.maximum(1e-4, r_loc * 0.35))
            ridge = np.maximum(ridge, np.clip(1.0 - d / np.maximum(1e-4, r_loc), 0.0, 1.0))
        alpha = np.clip(sdf * 2.2 + 0.5, 0.0, 1.0) * np.clip(t_uv * 28.0, 0.0, 1.0)
        olive_stem = np.array([0.24, 0.34, 0.17], dtype=np.float32) * (0.85 + 0.28 * n_broad[..., None])
        ochre_tip = np.array([0.44, 0.40, 0.22], dtype=np.float32)
        alb = olive_stem * (1.0 - t_uv[..., None] * 0.45) + ochre_tip * (t_uv[..., None] * 0.45)
        alb += (moss_alb - 0.5) * 0.20 + (n_fine[..., None] - 0.5) * 0.12
        h = ridge * 0.70 + n_fine * 0.30
        nrm = combine_normals(moss_nrm * 0.40, height_to_normal(h, 3.2), 0.75)
        rgh = np.clip(0.52 + (moss_rgh - 0.5) * 0.18, 0.28, 0.88)
        ao = np.clip(0.55 + 0.45 * ridge, 0.30, 1.0)
        thick = np.clip(0.32 + 0.28 * (1.0 - t_uv), 0.12, 0.75)
        save_pbr_set("whisk_crown_wattieza", np.clip(alb, 0.03, 0.94), nrm, rgh, ao, thick, alpha=alpha, metallic=0.0)

    if should_gen("scale_fang_asteroxylon"):
        n_fine = fbm_noise(5221, 5)
        n_broad = fbm_noise(5222, 4)
        # Densely shingled spiky clubmoss enation-fringe cutout along central axis
        env = np.maximum(np.sin(np.clip(t_uv, 0.0, 1.0) * math.pi), 0.0) ** 0.48 * (1.0 - 0.35 * (t_uv ** 1.6))
        teeth = 0.46 * env * (0.30 + 0.70 * np.maximum(0.0, np.sin((t_uv * 22.0 - np.abs(cx_uv) * 1.4) * math.pi)))
        half_w = 0.16 * env + teeth
        alpha = np.clip((half_w - np.abs(cx_uv)) * 18.0, 0.0, 1.0) * np.clip(t_uv * 28.0, 0.0, 1.0) * np.clip((1.0 - t_uv) * 22.0, 0.0, 1.0)
        midrib = np.exp(-((cx_uv * 16.0) ** 2))
        deep_moss = np.array([0.16, 0.32, 0.15], dtype=np.float32) * (0.85 + 0.28 * n_broad[..., None])
        tip_sage = np.array([0.32, 0.44, 0.20], dtype=np.float32)
        tip_mask = np.clip((np.abs(cx_uv) / np.maximum(half_w, 1e-4) - 0.55) * 2.2, 0.0, 1.0)
        alb = deep_moss * (1.0 - tip_mask[..., None] * 0.50) + tip_sage * (tip_mask[..., None] * 0.50)
        alb += (moss_alb - 0.5) * 0.22 + (n_fine[..., None] - 0.5) * 0.12
        h = midrib * 0.45 + (1.0 - tip_mask) * 0.30 + n_fine * 0.25
        nrm = combine_normals(moss_nrm * 0.45, height_to_normal(h, 3.2), 0.75)
        rgh = np.clip(0.46 + (moss_rgh - 0.5) * 0.18, 0.24, 0.86)
        ao = np.clip(0.55 + 0.45 * h, 0.30, 1.0)
        thick = np.clip(0.36 + 0.25 * tip_mask, 0.12, 0.82)
        save_pbr_set("scale_fang_asteroxylon", np.clip(alb, 0.03, 0.94), nrm, rgh, ao, thick, alpha=alpha, metallic=0.0)

    if should_gen("quilt_frond_charnia"):
        n_fine = fbm_noise(5231, 5)
        n_broad = fbm_noise(5232, 4)
        # Organic ruffled Ediacaran Charnia frond cutout with diagonal glide-reflection quilted lobes
        bend = 0.06 * np.sin(t_uv * math.pi * 1.6) + (n_broad - 0.5) * 0.06
        cx_b = cx_uv - bend
        env = np.maximum(np.sin(np.clip(t_uv, 0.0, 1.0) * math.pi), 0.0) ** 0.58 * (1.0 - 0.38 * (t_uv ** 1.5))
        phase_shift = np.where(cx_b >= 0.0, 0.5, 0.0)
        half_w_est = np.maximum(0.08, 0.58 * env)
        lat_n = np.abs(cx_b) / half_w_est
        chevron = t_uv * 11.0 - lat_n * 1.35 + phase_shift + (n_broad - 0.5) * 0.55
        lobe_wave = np.abs(np.sin(chevron * math.pi)) ** 0.70
        ruffle = 0.09 * env * lobe_wave
        w_eff = 0.52 * env + ruffle
        alpha = np.clip((w_eff - np.abs(cx_b)) * 16.0, 0.0, 1.0) * np.clip(t_uv * 28.0, 0.0, 1.0) * np.clip((1.0 - t_uv) * 24.0, 0.0, 1.0)

        mid_zig = np.exp(-(((cx_b - 0.02 * np.sin(t_uv * 11.0 * math.tau)) * 22.0) ** 2))
        quilt = np.clip(lobe_wave * (0.82 + 0.18 * n_fine) * (1.0 - mid_zig * 0.42), 0.0, 1.0)
        aq_teal = np.array([0.14, 0.28, 0.24], dtype=np.float32) * (0.84 + 0.32 * n_broad[..., None])
        ochre_rib = np.array([0.38, 0.36, 0.19], dtype=np.float32)
        slate_groove = np.array([0.07, 0.11, 0.10], dtype=np.float32)
        alb = slate_groove * (1.0 - quilt[..., None]) + aq_teal * quilt[..., None]
        alb = alb * (1.0 - (quilt[..., None] ** 2) * 0.36) + ochre_rib * ((quilt[..., None] ** 2) * 0.36)
        alb += (moss_alb - 0.5) * 0.16
        h = quilt * 0.68 + n_fine * 0.32
        nrm = combine_normals(humus_nrm * 0.38, height_to_normal(h, 3.2), 0.74)
        rgh = np.clip(0.28 + 0.18 * (1.0 - quilt) + 0.10 * n_fine, 0.16, 0.65)
        ao = np.clip(0.45 + 0.55 * quilt, 0.25, 1.0)
        thick = np.clip(0.68 - quilt * 0.32, 0.18, 0.88)
        save_pbr_set("quilt_frond_charnia", np.clip(alb, 0.03, 0.94), nrm, rgh, ao, thick, alpha=alpha, metallic=0.0)

    # ------------------------------------------------------------------
    # 4. All 7 Utility Fauna (organic mottled chitin, pebbled mineral mosaic, lichen-flecked skin — ZERO zebra bars!)
    # ------------------------------------------------------------------
    fauna_specs = [
        # id, base_tint, accent_tint, speckle_tint, pattern, rgh_bias, met
        ("pebble_back_shredder", (0.36, 0.31, 0.25), (0.56, 0.50, 0.41), (0.20, 0.18, 0.15), "pebbled_chitin", 0.52, 0.0),
        ("glass_edge_aerator", (0.34, 0.45, 0.42), (0.58, 0.70, 0.66), (0.20, 0.27, 0.26), "mottled_chitin", 0.24, 0.06),
        ("lichen_fringe_grazer", (0.36, 0.44, 0.30), (0.60, 0.67, 0.48), (0.22, 0.28, 0.18), "lichen_skin", 0.62, 0.0),
        ("spore_mite_courier", (0.54, 0.32, 0.17), (0.80, 0.56, 0.26), (0.26, 0.14, 0.08), "granule_chitin", 0.34, 0.04),
        ("cup_skimmer_amphipod", (0.30, 0.40, 0.38), (0.54, 0.64, 0.58), (0.18, 0.24, 0.22), "mottled_chitin", 0.22, 0.06),
        ("caddis_masonry_shredder", (0.40, 0.35, 0.29), (0.62, 0.55, 0.45), (0.23, 0.20, 0.16), "mineral_mosaic", 0.76, 0.0),
        ("snorkel_silt_grazer", (0.33, 0.29, 0.23), (0.52, 0.47, 0.37), (0.18, 0.16, 0.13), "mottled_shell", 0.38, 0.0),
    ]
    for idx, (sid, btint, atint, stint, mode, rbias, met) in enumerate(fauna_specs):
        if only_ids is not None and sid not in only_ids:
            continue
        n_broad = tileable_fbm(4100 + idx * 19, octaves=5, base_freq=5)
        n_fine = tileable_fbm(4200 + idx * 19, octaves=5, base_freq=18)
        wf1, wedge, wcid = tileable_worley(4300 + idx * 19, cells=14 if mode == "mineral_mosaic" else 18, jitter=0.92)
        wf2, _, wcid2 = tileable_worley(4400 + idx * 19, cells=32, jitter=0.90)

        base_c = np.array(btint, dtype=np.float32)
        acc_c = np.array(atint, dtype=np.float32)
        spk_c = np.array(stint, dtype=np.float32)

        if mode == "mineral_mosaic":
            # Distinct organic Voronoi stone/grit plates cemented with dark silk mortar
            mortar = np.clip(1.0 - wedge * 2.6, 0.0, 1.0)
            grain = (rock_alb - 0.5) * 0.24
            alb = base_c * (0.72 + 0.52 * wcid[..., None]) + acc_c * (0.28 * wcid2[..., None]) + grain
            alb = alb * (1.0 - mortar[..., None] * 0.62) + spk_c * (mortar[..., None] * 0.62)
            h = np.clip((1.0 - mortar) * (0.55 + 0.30 * wcid) + n_fine * 0.15, 0.0, 1.0)
            base_n = rock_nrm * 0.45
        elif mode == "pebbled_chitin":
            # Organic nodular carapace plates with micro-pebble bumps and mottled chitin
            nodule = np.clip(1.0 - wf1 * 1.35, 0.0, 1.0) ** 1.4
            speck = np.clip(1.0 - wf2 * 1.6, 0.0, 1.0)
            alb = base_c * (0.80 + 0.36 * n_broad[..., None])
            alb = alb * (1.0 - nodule[..., None] * 0.45) + acc_c * (nodule[..., None] * 0.45)
            alb = alb * (1.0 - speck[..., None] * 0.30) + spk_c * (speck[..., None] * 0.30)
            h = nodule * 0.55 + n_fine * 0.30 + n_broad * 0.15
            base_n = rock_nrm * 0.35
        elif mode == "lichen_skin":
            # Soft mottled lichen-flecked mantle skin
            patch = np.clip((n_broad - 0.35) * 1.8, 0.0, 1.0)
            fleck = np.clip(1.0 - wf2 * 1.5, 0.0, 1.0)
            alb = base_c * (0.82 + 0.34 * n_fine[..., None])
            alb = alb * (1.0 - patch[..., None] * 0.55) + acc_c * (patch[..., None] * 0.55)
            alb = alb * (1.0 - fleck[..., None] * 0.32) + spk_c * (fleck[..., None] * 0.32)
            h = patch * 0.40 + n_fine * 0.40 + (1.0 - wf1) * 0.20
            base_n = moss_nrm * 0.40
        elif mode == "granule_chitin":
            # Glossy speckled mite cuticle with amber spore-dusting granules
            gran = np.clip(1.0 - wf2 * 1.55, 0.0, 1.0)
            mottle = np.clip(n_broad * 1.2 - 0.1, 0.0, 1.0)
            alb = base_c * (0.78 + 0.42 * mottle[..., None])
            alb = alb * (1.0 - gran[..., None] * 0.48) + acc_c * (gran[..., None] * 0.48)
            alb = alb * (1.0 - (1.0 - mottle[..., None]) * 0.28) + spk_c * ((1.0 - mottle[..., None]) * 0.28)
            h = gran * 0.45 + n_fine * 0.35 + n_broad * 0.20
            base_n = rock_nrm * 0.22
        elif mode == "mottled_shell":
            # Organic speckled aquatic snail shell & fleshy mottled mantle (no zebra stripes!)
            swirl = np.clip(0.5 + 0.5 * np.sin((n_broad * 3.5 + u * 2.0 + v * 1.5) * math.tau), 0.0, 1.0)
            freckle = np.clip(1.0 - wf2 * 1.6, 0.0, 1.0)
            alb = base_c * (0.82 + 0.32 * n_broad[..., None])
            alb = alb * (1.0 - swirl[..., None] * 0.32) + acc_c * (swirl[..., None] * 0.32)
            alb = alb * (1.0 - freckle[..., None] * 0.35) + spk_c * (freckle[..., None] * 0.35)
            h = n_fine * 0.45 + swirl * 0.30 + (1.0 - wf1) * 0.25
            base_n = rock_nrm * 0.25
        else:
            # mottled_chitin: translucent-looking dappled aquatic crustacean/aerator chitin (zero zebra bars)
            dapple = np.clip((n_broad * 0.65 + (1.0 - wf1) * 0.35 - 0.25) * 1.6, 0.0, 1.0)
            speck = np.clip(1.0 - wf2 * 1.65, 0.0, 1.0)
            alb = base_c * (0.82 + 0.34 * n_broad[..., None])
            alb = alb * (1.0 - dapple[..., None] * 0.45) + acc_c * (dapple[..., None] * 0.45)
            alb = alb * (1.0 - speck[..., None] * 0.30) + spk_c * (speck[..., None] * 0.30)
            h = dapple * 0.38 + n_fine * 0.42 + speck * 0.20
            base_n = rock_nrm * 0.20

        nrm = combine_normals(base_n, height_to_normal(h, 3.0), 0.72)
        rgh = np.clip(rbias + (n_broad - 0.5) * 0.16 + (0.5 - h) * 0.14, 0.14, 0.92)
        ao = np.clip(0.55 + 0.45 * h, 0.32, 1.0)
        thick = np.full_like(ao, 0.25)
        save_pbr_set(sid, np.clip(alb, 0.03, 0.94), nrm, rgh, ao, thick, alpha=None, metallic=met)

    print("Generated PBR texture sets for all remaining species.")


if __name__ == "__main__":
    main()
