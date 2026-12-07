"""
Generates 512x512 PBR texture sets (albedo.png, normal.png, orm_thickness.png)
for all 14 crustacean fauna species under src/RenderClient/assets/species/<id>/.
"""

from pathlib import Path
import numpy as np
from PIL import Image

REPO_ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = REPO_ROOT / "src" / "RenderClient" / "assets" / "species"
SIZE = 512


def _hash2(ix: np.ndarray, iy: np.ndarray, seed: int) -> np.ndarray:
    n = (ix * 374761393 + iy * 668265263 + seed * 1442695041) & 0xFFFFFFFF
    n = ((n ^ (n >> 13)) * 1274126177) & 0xFFFFFFFF
    return ((n ^ (n >> 16)) & 0xFFFFFF) / float(0xFFFFFF)


def tileable_value_noise(seed: int, freq: int, size: int = SIZE) -> np.ndarray:
    coords = np.linspace(0.0, float(freq), size, endpoint=False)
    gx, gy = np.meshgrid(coords, coords)
    ix = np.floor(gx).astype(np.int64)
    iy = np.floor(gy).astype(np.int64)
    fx = gx - ix
    fy = gy - iy
    ux = fx * fx * (3.0 - 2.0 * fx)
    uy = fy * fy * (3.0 - 2.0 * fy)

    ix0 = ix % freq
    iy0 = iy % freq
    ix1 = (ix + 1) % freq
    iy1 = (iy + 1) % freq

    v00 = _hash2(ix0, iy0, seed)
    v10 = _hash2(ix1, iy0, seed)
    v01 = _hash2(ix0, iy1, seed)
    v11 = _hash2(ix1, iy1, seed)
    nx0 = v00 * (1.0 - ux) + v10 * ux
    nx1 = v01 * (1.0 - ux) + v11 * ux
    return (nx0 * (1.0 - uy) + nx1 * uy).astype(np.float32)


def tileable_fbm(seed: int, octaves: int = 5, base_freq: int = 6) -> np.ndarray:
    acc = np.zeros((SIZE, SIZE), dtype=np.float32)
    amp = 0.5
    norm = 0.0
    freq = base_freq
    for o in range(octaves):
        acc += amp * tileable_value_noise(seed + o * 31, freq)
        norm += amp
        amp *= 0.5
        freq *= 2
    return np.clip(acc / max(1e-6, norm), 0.0, 1.0)


def tileable_worley(seed: int, cells: int = 16, jitter: float = 0.88):
    rng = np.random.default_rng(seed)
    px = (np.arange(cells)[:, None] + 0.5 + (rng.random((cells, cells)) - 0.5) * jitter) / cells
    py = (np.arange(cells)[None, :] + 0.5 + (rng.random((cells, cells)) - 0.5) * jitter) / cells
    cid = rng.random((cells, cells)).astype(np.float32)

    u = np.linspace(0.0, 1.0, SIZE, endpoint=False)
    gx, gy = np.meshgrid(u, u)
    cx = np.floor(gx * cells).astype(np.int64)
    cy = np.floor(gy * cells).astype(np.int64)

    d1 = np.full((SIZE, SIZE), 1e6, dtype=np.float32)
    d2 = np.full((SIZE, SIZE), 1e6, dtype=np.float32)
    best_id = np.zeros((SIZE, SIZE), dtype=np.float32)

    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            nx = (cx + dx) % cells
            ny = (cy + dy) % cells
            fx = px[nx, ny]
            fy = py[nx, ny]
            ddx = np.abs(gx - fx)
            ddy = np.abs(gy - fy)
            ddx = np.minimum(ddx, 1.0 - ddx)
            ddy = np.minimum(ddy, 1.0 - ddy)
            dist = np.sqrt(ddx * ddx + ddy * ddy) * cells
            m1 = dist < d1
            d2 = np.where(m1, d1, np.minimum(d2, dist))
            d1 = np.where(m1, dist, d1)
            best_id = np.where(m1, cid[nx, ny], best_id)

    edge = np.clip(d2 - d1, 0.0, 1.0)
    return np.clip(d1, 0.0, 1.0), edge, best_id


def height_to_normal(h: np.ndarray, strength: float = 2.4) -> np.ndarray:
    gx = (np.roll(h, -1, axis=1) - np.roll(h, 1, axis=1)) * 0.5 * strength
    gy = (np.roll(h, -1, axis=0) - np.roll(h, 1, axis=0)) * 0.5 * strength
    nz = np.ones_like(h)
    inv_len = 1.0 / np.sqrt(gx * gx + gy * gy + nz * nz + 1e-8)
    nx = -gx * inv_len
    ny = -gy * inv_len
    nz = nz * inv_len
    return np.stack([nx * 0.5 + 0.5, ny * 0.5 + 0.5, nz * 0.5 + 0.5], axis=-1).astype(np.float32)


def save_pbr_set(species_id: str, alb: np.ndarray, nrm: np.ndarray, rgh: np.ndarray, ao: np.ndarray, thick: np.ndarray, met: float = 0.0):
    sp_dir = OUT_DIR / species_id
    sp_dir.mkdir(parents=True, exist_ok=True)
    Image.fromarray((np.clip(alb, 0.0, 1.0) * 255.0).astype(np.uint8), mode="RGB").save(sp_dir / "albedo.png")
    Image.fromarray((np.clip(nrm, 0.0, 1.0) * 255.0).astype(np.uint8), mode="RGB").save(sp_dir / "normal.png")
    met_arr = np.full_like(rgh, met)
    orm = np.stack([
        np.clip(ao, 0.0, 1.0),
        np.clip(rgh, 0.0, 1.0),
        np.clip(met_arr, 0.0, 1.0),
        np.clip(thick, 0.0, 1.0),
    ], axis=-1)
    Image.fromarray((orm * 255.0).astype(np.uint8), mode="RGBA").save(sp_dir / "orm_thickness.png")


CRUSTACEAN_SPECS = [
    # id, base, accent, speckle, pattern, roughness_bias, metallic, thickness
    ("shale_pill_isopod", (0.28, 0.31, 0.36), (0.62, 0.54, 0.40), (0.14, 0.16, 0.19), "banded_chitin", 0.42, 0.02, 0.78),
    ("amber_frill_sowbug", (0.44, 0.25, 0.11), (0.76, 0.50, 0.20), (0.20, 0.11, 0.06), "amber_translucent", 0.34, 0.0, 0.42),
    ("cinder_crest_slater", (0.38, 0.23, 0.18), (0.68, 0.56, 0.46), (0.16, 0.12, 0.11), "mineral_crest", 0.56, 0.0, 0.85),
    ("chimney_clay_craylet", (0.48, 0.25, 0.14), (0.28, 0.32, 0.24), (0.18, 0.12, 0.08), "mottled_chitin", 0.36, 0.02, 0.72),
    ("lantern_fiddler_crab", (0.20, 0.24, 0.32), (0.78, 0.64, 0.44), (0.11, 0.13, 0.18), "pearlescent_chitin", 0.32, 0.04, 0.68),
    ("lichen_mantle_crab", (0.24, 0.38, 0.28), (0.62, 0.68, 0.50), (0.14, 0.20, 0.15), "lichen_chitin", 0.46, 0.0, 0.65),
    ("bark_scale_louse", (0.34, 0.30, 0.24), (0.56, 0.52, 0.42), (0.18, 0.15, 0.12), "lichen_chitin", 0.50, 0.0, 0.60),
    ("peat_hopper_scud", (0.48, 0.25, 0.13), (0.74, 0.40, 0.22), (0.22, 0.12, 0.07), "glossy_chitin", 0.28, 0.03, 0.48),
    ("pebble_turret_hermit", (0.38, 0.37, 0.28), (0.62, 0.58, 0.46), (0.20, 0.24, 0.16), "calcareous_shell", 0.72, 0.0, 0.90),
    ("glass_fan_shrimp", (0.34, 0.54, 0.48), (0.72, 0.52, 0.44), (0.18, 0.32, 0.28), "translucent_shrimp", 0.18, 0.02, 0.28),
    ("tri_shield_tadpole", (0.36, 0.34, 0.20), (0.58, 0.52, 0.32), (0.18, 0.16, 0.10), "parchment_chitin", 0.30, 0.0, 0.40),
    ("creek_keel_scud", (0.28, 0.46, 0.48), (0.58, 0.72, 0.72), (0.14, 0.24, 0.26), "translucent_shrimp", 0.20, 0.04, 0.32),
    ("velvet_pincer_crab", (0.36, 0.16, 0.18), (0.54, 0.34, 0.24), (0.16, 0.09, 0.09), "velvet_chitin", 0.54, 0.0, 0.75),
    ("mantis_dart_shrimp", (0.14, 0.46, 0.42), (0.74, 0.42, 0.22), (0.08, 0.20, 0.22), "iridescent_mantis", 0.22, 0.08, 0.55),
]


def main():
    for idx, (sid, btint, atint, stint, mode, rbias, met, thick_base) in enumerate(CRUSTACEAN_SPECS):
        n_broad = tileable_fbm(5100 + idx * 23, octaves=5, base_freq=5)
        n_fine = tileable_fbm(5200 + idx * 23, octaves=4, base_freq=20)
        wf1, wedge, wcid = tileable_worley(5300 + idx * 23, cells=16, jitter=0.90)
        wf2, _, _ = tileable_worley(5400 + idx * 23, cells=36, jitter=0.88)

        base_c = np.array(btint, dtype=np.float32)
        acc_c = np.array(atint, dtype=np.float32)
        spk_c = np.array(stint, dtype=np.float32)

        # Micro-pitted crustacean chitin pores
        pores = np.clip(1.0 - wf2 * 1.65, 0.0, 1.0) ** 1.6

        if mode == "calcareous_shell":
            mortar = np.clip(1.0 - wedge * 2.4, 0.0, 1.0)
            alb = base_c * (0.75 + 0.45 * wcid[..., None]) + acc_c * (0.25 * n_broad[..., None])
            alb = alb * (1.0 - mortar[..., None] * 0.50) + spk_c * (mortar[..., None] * 0.50)
            h = np.clip((1.0 - mortar) * 0.65 + n_fine * 0.25 + (1.0 - wf1) * 0.10, 0.0, 1.0)
        elif mode == "banded_chitin":
            band = np.clip((n_broad - 0.38) * 2.2, 0.0, 1.0)
            alb = base_c * (0.85 + 0.25 * n_fine[..., None])
            alb = alb * (1.0 - band[..., None] * 0.55) + acc_c * (band[..., None] * 0.55)
            alb = alb * (1.0 - pores[..., None] * 0.28) + spk_c * (pores[..., None] * 0.28)
            h = 0.72 + n_fine * 0.18 - pores * 0.28
        elif mode in ("translucent_shrimp", "iridescent_mantis"):
            mottle = np.clip((n_broad - 0.30) * 1.9, 0.0, 1.0)
            fleck = np.clip(1.0 - wf1 * 1.45, 0.0, 1.0)
            alb = base_c * (0.86 + 0.28 * n_fine[..., None])
            alb = alb * (1.0 - mottle[..., None] * 0.48) + acc_c * (mottle[..., None] * 0.48)
            alb = alb * (1.0 - fleck[..., None] * 0.25) + spk_c * (fleck[..., None] * 0.25)
            h = 0.78 + n_broad * 0.12 - pores * 0.12
        elif mode == "lichen_chitin":
            patch = np.clip((n_broad - 0.36) * 2.0, 0.0, 1.0)
            nod = np.clip(1.0 - wf1 * 1.35, 0.0, 1.0)
            alb = base_c * (0.82 + 0.30 * n_fine[..., None])
            alb = alb * (1.0 - patch[..., None] * 0.52) + acc_c * (patch[..., None] * 0.52)
            alb = alb * (1.0 - nod[..., None] * 0.22) + spk_c * (nod[..., None] * 0.22)
            h = 0.55 + patch * 0.25 + n_fine * 0.20 - pores * 0.18
        else:
            mottle = np.clip((n_broad - 0.35) * 1.85, 0.0, 1.0)
            alb = base_c * (0.82 + 0.32 * n_fine[..., None])
            alb = alb * (1.0 - mottle[..., None] * 0.45) + acc_c * (mottle[..., None] * 0.45)
            alb = alb * (1.0 - pores[..., None] * 0.26) + spk_c * (pores[..., None] * 0.26)
            h = 0.66 + n_broad * 0.16 + n_fine * 0.12 - pores * 0.24

        nrm = height_to_normal(h, strength=2.2 if mode != "translucent_shrimp" else 1.2)
        rgh = np.clip(rbias + (n_fine - 0.5) * 0.14 + pores * 0.12, 0.12, 0.90)
        ao = np.clip(0.55 + 0.45 * h - pores * 0.20, 0.25, 1.0)
        thick = np.clip(thick_base + (n_broad - 0.5) * 0.18, 0.15, 0.96)
        save_pbr_set(sid, alb, nrm, rgh, ao, thick, met=met)

    print(f"Generated 512x512 PBR sets for {len(CRUSTACEAN_SPECS)} crustacean species.")


if __name__ == "__main__":
    main()
