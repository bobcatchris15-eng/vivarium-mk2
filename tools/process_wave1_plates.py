import os
from pathlib import Path
import numpy as np
from PIL import Image
from scipy import ndimage

ROOT = Path(__file__).resolve().parent.parent
FLOW_DIR = ROOT / "src" / "RenderClient" / "assets" / "flow_plates" / "wave1"
OUT_DIR = ROOT / "src" / "RenderClient" / "assets" / "species"
OUT_DIR.mkdir(parents=True, exist_ok=True)


def compute_normal_and_orm(rgb_f: np.ndarray, alpha_f: np.ndarray | None = None,
                           normal_strength: float = 2.6, base_rough: float = 0.52,
                           thickness_bias: float = 0.45):
    lum = 0.2126 * rgb_f[..., 0] + 0.7152 * rgb_f[..., 1] + 0.0722 * rgb_f[..., 2]
    # Multi-scale height from luminance + local detail
    blur_low = ndimage.gaussian_filter(lum, sigma=6.0)
    detail = (lum - blur_low) * 0.75 + lum * 0.25
    gx = ndimage.sobel(detail, axis=1) * normal_strength
    gy = ndimage.sobel(detail, axis=0) * normal_strength
    # Godot OpenGL tangent-space normal (+X right, +Y up -> invert image Y gradient)
    nx = -gx
    ny = gy
    nz = np.ones_like(nx)
    norm_len = np.sqrt(nx * nx + ny * ny + nz * nz) + 1e-8
    nx /= norm_len
    ny /= norm_len
    nz /= norm_len
    normal_u8 = np.stack([
        np.clip((nx * 0.5 + 0.5) * 255.0, 0, 255),
        np.clip((ny * 0.5 + 0.5) * 255.0, 0, 255),
        np.clip((nz * 0.5 + 0.5) * 255.0, 0, 255),
    ], axis=-1).astype(np.uint8)

    ao = np.clip(0.58 + 0.42 * np.clip(lum / max(0.15, np.percentile(lum, 85)), 0.0, 1.0), 0.35, 1.0)
    rough = np.clip(base_rough + (0.5 - lum) * 0.28, 0.22, 0.94)
    # Thin laminae glow brighter where luminance is higher (veins/lamina)
    thick = np.clip(thickness_bias + 0.45 * (1.0 - lum), 0.12, 0.95)
    special = alpha_f if alpha_f is not None else np.clip((lum - 0.55) * 2.5, 0.0, 1.0)

    orm_u8 = np.stack([
        (ao * 255.0).astype(np.uint8),
        (rough * 255.0).astype(np.uint8),
        (thick * 255.0).astype(np.uint8),
        (np.clip(special, 0.0, 1.0) * 255.0).astype(np.uint8),
    ], axis=-1)
    return normal_u8, orm_u8


def make_seamless_square(img: Image.Image, size: int = 1024, blend_frac: float = 0.16) -> np.ndarray:
    w, h = img.size
    side = min(w, h)
    left = (w - side) // 2
    top = (h - side) // 2
    crop = img.crop((left, top, left + side, top + side)).resize((size, size), Image.Resampling.LANCZOS)
    arr = np.asarray(crop, dtype=np.float32) / 255.0

    # Toroidal cross-fade along X and Y seams
    m = max(16, int(size * blend_frac))
    out = arr.copy()
    roll_x = np.roll(arr, size // 2, axis=1)
    wx = np.ones((1, size, 1), dtype=np.float32)
    ramp = np.linspace(0.0, 1.0, m, dtype=np.float32)[None, :, None]
    # Blend edges near x=0 and x=size-1 with rolled center
    edge_x = np.zeros((1, size, 1), dtype=np.float32)
    edge_x[0, :m, 0] = np.linspace(0.5, 0.0, m)
    edge_x[0, -m:, 0] = np.linspace(0.0, 0.5, m)
    # Mirror-free smooth cosine blend at borders
    out = arr * (1.0 - edge_x) + roll_x * edge_x

    roll_y = np.roll(out, size // 2, axis=0)
    edge_y = np.zeros((size, 1, 1), dtype=np.float32)
    edge_y[:m, 0, 0] = np.linspace(0.5, 0.0, m)
    edge_y[-m:, 0, 0] = np.linspace(0.0, 0.5, m)
    out = out * (1.0 - edge_y) + roll_y * edge_y
    return np.clip(out, 0.0, 1.0)


def process_tileable(species_id: str, src_name: str, normal_strength: float, base_rough: float):
    src_path = FLOW_DIR / src_name
    img = Image.open(src_path).convert("RGB")
    arr = make_seamless_square(img, 1024)
    nrm, orm = compute_normal_and_orm(arr, normal_strength=normal_strength, base_rough=base_rough)

    out = OUT_DIR / species_id
    out.mkdir(parents=True, exist_ok=True)
    Image.fromarray((arr * 255.0).astype(np.uint8)).save(out / "albedo.png")
    Image.fromarray(nrm).save(out / "normal.png")
    Image.fromarray(orm).save(out / "orm_thickness.png")
    print(f"[Tileable] {species_id} -> albedo.png, normal.png, orm_thickness.png")


def key_and_crop_organ(
    img: Image.Image,
    rotate_ccw_deg: int = 0,
    size: int = 1024,
    pad_frac: float = 0.03,
    chroma_weight: float = 1.6,
    dist_thresh: float = 0.145,
    normal_strength: float = 2.4,
    base_rough: float = 0.52,
    thickness_bias: float = 0.35,
):
    if rotate_ccw_deg != 0:
        img = img.rotate(rotate_ccw_deg, expand=True)

    arr = np.asarray(img.convert("RGB"), dtype=np.float32) / 255.0
    h, w, _ = arr.shape

    # Sample neutral gray background from 4 corners (32x32 patches)
    patches = np.concatenate([
        arr[:24, :24].reshape(-1, 3),
        arr[:24, -24:].reshape(-1, 3),
        arr[-24:, :24].reshape(-1, 3),
        arr[-24:, -24:].reshape(-1, 3),
    ], axis=0)
    bg_col = np.median(patches, axis=0)

    # Background keying: neutral gray & its drop-shadow have very low chroma (< 0.042)
    diff = np.linalg.norm(arr - bg_col[None, None, :], axis=-1)
    chroma = np.max(arr, axis=-1) - np.min(arr, axis=-1)
    lum = 0.2126 * arr[..., 0] + 0.7152 * arr[..., 1] + 0.0722 * arr[..., 2]
    bg_lum = float(0.2126 * bg_col[0] + 0.7152 * bg_col[1] + 0.0722 * bg_col[2])

    is_neutral_shadow = (chroma < 0.052) & (lum <= bg_lum + 0.04)
    score = diff * 0.55 + chroma * chroma_weight
    fg = (score > dist_thresh) & (~is_neutral_shadow)
    # Clean specks and fill interior holes (e.g. pale veins matching gray)
    fg = ndimage.binary_opening(fg, structure=np.ones((3, 3)))
    fg = ndimage.binary_fill_holes(fg)

    # Keep only significant connected components (> 0.5% of image area)
    labeled, num = ndimage.label(fg)
    if num > 0:
        counts = np.bincount(labeled.ravel())
        min_area = max(64, int(h * w * 0.004))
        keep = counts >= min_area
        keep[0] = False
        fg = keep[labeled]

    ys, xs = np.where(fg)
    if len(ys) == 0:
        raise RuntimeError("Foreground mask is empty!")

    y0, y1 = int(ys.min()), int(ys.max()) + 1
    x0, x1 = int(xs.min()), int(xs.max()) + 1
    bw = x1 - x0
    bh = y1 - y0
    pad_x = int(bw * pad_frac)
    pad_y = int(bh * pad_frac)
    x0 = max(0, x0 - pad_x); x1 = min(w, x1 + pad_x)
    y0 = max(0, y0 - pad_y); y1 = min(h, y1 + pad_y)

    sub_rgb = arr[y0:y1, x0:x1]
    sub_fg = fg[y0:y1, x0:x1].astype(np.float32)

    # Soften boundary slightly (1px feather) before resizing
    alpha_img = Image.fromarray((sub_fg * 255.0).astype(np.uint8)).resize((size, size), Image.Resampling.BILINEAR)
    rgb_img = Image.fromarray((sub_rgb * 255.0).astype(np.uint8)).resize((size, size), Image.Resampling.LANCZOS)

    rgb_res = np.asarray(rgb_img, dtype=np.float32) / 255.0
    alpha_res = np.asarray(alpha_img, dtype=np.float32) / 255.0
    solid_mask = alpha_res > 0.35

    # Dilate foreground RGB into transparent pixels using distance_transform_edt (zero gray halos!)
    if not np.all(solid_mask):
        _, indices = ndimage.distance_transform_edt(~solid_mask, return_indices=True)
        rgb_dilated = rgb_res[indices[0], indices[1]]
    else:
        rgb_dilated = rgb_res

    rgba_u8 = np.dstack([
        np.clip(rgb_dilated * 255.0, 0, 255).astype(np.uint8),
        np.clip(alpha_res * 255.0, 0, 255).astype(np.uint8),
    ])
    nrm, orm = compute_normal_and_orm(rgb_dilated, alpha_f=alpha_res, normal_strength=normal_strength,
                                      base_rough=base_rough, thickness_bias=thickness_bias)
    return rgba_u8, nrm, orm


def save_organ(species_id: str, prefix: str, rgba: np.ndarray, nrm: np.ndarray, orm: np.ndarray):
    out = OUT_DIR / species_id
    out.mkdir(parents=True, exist_ok=True)
    Image.fromarray(rgba).save(out / f"{prefix}albedo_alpha.png")
    Image.fromarray(nrm).save(out / f"{prefix}normal.png")
    Image.fromarray(orm).save(out / f"{prefix}orm_thickness.png")
    print(f"[Organ] {species_id}/{prefix}albedo_alpha.png + normal.png + orm_thickness.png")


def main():
    # 1. Tileable bark & moss
    process_tileable("bellow_bark_anchorwood", "bellow_bark_anchorwood.jpg", normal_strength=3.2, base_rough=0.78)
    process_tileable("chalk_knuckle_ironbough", "chalk_knuckle_ironbough.jpg", normal_strength=2.4, base_rough=0.66)
    process_tileable("calcifying_drip_moss", "calcifying_drip_moss.jpg", normal_strength=3.0, base_rough=0.84)

    # 2. Silt-Umbrella Fern (raw is horizontal left->right: rotate +90 deg so base is bottom, tip is top)
    fern_img = Image.open(FLOW_DIR / "silt_umbrella_fern.jpg")
    rgba, nrm, orm = key_and_crop_organ(fern_img, rotate_ccw_deg=90, dist_thresh=0.125, chroma_weight=2.4, base_rough=0.46)
    save_organ("silt_umbrella_fern", "", rgba, nrm, orm)

    # 3. Cleft-Ear Herb (raw petiole is left, tip is right: rotate +90 deg so petiole is bottom)
    cleft_img = Image.open(FLOW_DIR / "cleft_ear_herb.jpg")
    rgba, nrm, orm = key_and_crop_organ(cleft_img, rotate_ccw_deg=90, dist_thresh=0.125, chroma_weight=2.4, base_rough=0.58)
    save_organ("cleft_ear_herb", "", rgba, nrm, orm)

    # 4. Coin-Pelt Floating Mat
    coin_img = Image.open(FLOW_DIR / "coin_pelt_floating_mat.jpg")
    rgba, nrm, orm = key_and_crop_organ(coin_img, rotate_ccw_deg=0, dist_thresh=0.125, chroma_weight=2.4, base_rough=0.34)
    save_organ("coin_pelt_floating_mat", "", rgba, nrm, orm)

    # 5. Ribbon-Vein Current-Weed
    rib_img = Image.open(FLOW_DIR / "ribbon_vein_current_weed.jpg")
    rgba, nrm, orm = key_and_crop_organ(rib_img, rotate_ccw_deg=0, dist_thresh=0.125, chroma_weight=2.4, base_rough=0.28, thickness_bias=0.25)
    save_organ("ribbon_vein_current_weed", "", rgba, nrm, orm)

    # 6. Bladder-Gourd Shrub (split left half = leaf, right half = bladder pod)
    bg_img = Image.open(FLOW_DIR / "bladder_gourd_shrub.jpg")
    bw, bh = bg_img.size
    leaf_half = bg_img.crop((0, 0, bw // 2, bh))
    pod_half = bg_img.crop((bw // 2, 0, bw, bh))
    rgba, nrm, orm = key_and_crop_organ(leaf_half, rotate_ccw_deg=0, dist_thresh=0.125, chroma_weight=2.4, base_rough=0.52)
    save_organ("bladder_gourd_shrub", "", rgba, nrm, orm)
    rgba2, nrm2, orm2 = key_and_crop_organ(pod_half, rotate_ccw_deg=0, dist_thresh=0.125, chroma_weight=2.4, base_rough=0.36, thickness_bias=0.22)
    save_organ("bladder_gourd_shrub", "bladder_", rgba2, nrm2, orm2)

    # 7. Wire-Stitch Runner (crop one clean waxy mottled leaf from upper-center node, base at bottom)
    ws_img = Image.open(FLOW_DIR / "wire_stitch_runner.jpg")
    ww, wh = ws_img.size
    leaf_crop = ws_img.crop((int(ww * 0.308), int(wh * 0.145), int(ww * 0.362), int(wh * 0.255)))
    rgba, nrm, orm = key_and_crop_organ(leaf_crop, rotate_ccw_deg=0, dist_thresh=0.120, chroma_weight=2.4, base_rough=0.38)
    save_organ("wire_stitch_runner", "", rgba, nrm, orm)


if __name__ == "__main__":
    main()
