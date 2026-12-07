import os
import re
import sys
import time
from pathlib import Path
import numpy as np
from PIL import Image
from scipy import ndimage

ROOT = Path(__file__).resolve().parent.parent
PLATES_DIR = ROOT / "organrebuild_plates"
SPECIES_DIR = ROOT / "src" / "RenderClient" / "assets" / "species"
STEMS_DIR = ROOT / "src" / "RenderClient" / "assets" / "textures" / "stems"
ROCKS_DIR = ROOT / "src" / "RenderClient" / "assets" / "textures" / "rocks"


def compute_normal_and_orm(
    rgb_f: np.ndarray,
    alpha_f: np.ndarray | None = None,
    normal_strength: float = 2.6,
    base_rough: float = 0.52,
    thickness_bias: float = 0.45,
    aspect_ratio: float = 1.0,
):
    lum = 0.2126 * rgb_f[..., 0] + 0.7152 * rgb_f[..., 1] + 0.0722 * rgb_f[..., 2]
    lum_n = ndimage.gaussian_filter(lum, sigma=0.8) if aspect_ratio < 0.45 else lum
    blur_low = ndimage.gaussian_filter(lum_n, sigma=6.0)
    detail = (lum_n - blur_low) * 0.75 + lum_n * 0.25
    gx_damp = max(0.35, aspect_ratio / 0.45) if aspect_ratio < 0.45 else 1.0
    gx = ndimage.sobel(detail, axis=1) * normal_strength * gx_damp
    gy = ndimage.sobel(detail, axis=0) * normal_strength
    # Godot OpenGL tangent-space normal (+X right, +Y up -> invert image Y gradient)
    nx = -gx
    ny = gy
    nz = np.ones_like(nx)
    norm_len = np.sqrt(nx * nx + ny * ny + nz * nz) + 1e-8
    nx /= norm_len
    ny /= norm_len
    nz /= norm_len
    normal_u8 = np.stack(
        [
            np.clip((nx * 0.5 + 0.5) * 255.0, 0, 255),
            np.clip((ny * 0.5 + 0.5) * 255.0, 0, 255),
            np.clip((nz * 0.5 + 0.5) * 255.0, 0, 255),
        ],
        axis=-1,
    ).astype(np.uint8)

    p85 = float(np.percentile(lum, 85))
    ao = np.clip(0.58 + 0.42 * np.clip(lum / max(0.15, p85), 0.0, 1.0), 0.35, 1.0)
    rough = np.clip(base_rough + (0.5 - lum) * 0.28, 0.22, 0.94)
    thick = np.clip(thickness_bias + 0.45 * (1.0 - lum), 0.12, 0.95)
    special = alpha_f if alpha_f is not None else np.clip((lum - 0.55) * 2.5, 0.0, 1.0)

    orm_u8 = np.stack(
        [
            (ao * 255.0).astype(np.uint8),
            (rough * 255.0).astype(np.uint8),
            (thick * 255.0).astype(np.uint8),
            (np.clip(special, 0.0, 1.0) * 255.0).astype(np.uint8),
        ],
        axis=-1,
    )
    return normal_u8, orm_u8


def make_seamless_square(img: Image.Image, size: int = 1024, blend_frac: float = 0.16) -> np.ndarray:
    w, h = img.size
    side = min(w, h)
    left = (w - side) // 2
    top = (h - side) // 2
    crop = img.crop((left, top, left + side, top + side)).resize((size, size), Image.Resampling.LANCZOS)
    arr = np.asarray(crop, dtype=np.float32) / 255.0

    m = max(16, int(size * blend_frac))
    roll_x = np.roll(arr, size // 2, axis=1)
    edge_x = np.zeros((1, size, 1), dtype=np.float32)
    edge_x[0, :m, 0] = np.linspace(0.5, 0.0, m)
    edge_x[0, -m:, 0] = np.linspace(0.0, 0.5, m)
    out = arr * (1.0 - edge_x) + roll_x * edge_x

    roll_y = np.roll(out, size // 2, axis=0)
    edge_y = np.zeros((size, 1, 1), dtype=np.float32)
    edge_y[:m, 0, 0] = np.linspace(0.5, 0.0, m)
    edge_y[-m:, 0, 0] = np.linspace(0.0, 0.5, m)
    out = out * (1.0 - edge_y) + roll_y * edge_y
    return np.clip(out, 0.0, 1.0)


SPECIES_ALBEDO_GRADE: dict[str, tuple[float, float, float, float]] = {
    # Tier 1
    "flint_dagger_rosette": (1.12, 1.08, 0.94, 0.0),
    "hook_comb_velvet_fern": (0.72, 1.22, 1.16, 0.045),
    # Tier 2
    "brook_tassel_willowwort": (1.36, 1.38, 0.72, 0.0),
    "cinder_plume_bottlebrush": (1.44, 1.32, 0.64, 0.0),
    "peat_wing_myrtle": (1.38, 1.38, 0.66, 0.0),
    "black_wire_maidenhair_patch": (1.32, 1.42, 0.68, 0.0),
    "wax_lantern_kalmia": (1.45, 1.36, 0.60, 0.0),
    "whorl_plume_mare_tail": (1.36, 1.34, 0.68, 0.0),
    "bubble_comb_creek_moss": (0.74, 1.24, 1.18, 0.04),
    "rattle_sedge_tussock": (1.22, 1.36, 0.80, 0.0),
    "litter_tongue_sedge": (1.08, 1.32, 0.92, 0.01),
    "silt_curtain_horn_alga": (0.80, 1.26, 1.14, 0.03),
    "pebble_clasp_river_pod": (0.88, 1.28, 1.08, 0.02),
    "glass_bead_mist_lichen": (1.12, 1.18, 0.92, 0.0),
    "velvet_lobelia_trail_mat": (0.92, 1.38, 1.15, 0.02),
    "fen_pearl_cranberry_weave": (1.24, 1.34, 0.82, 0.0),
    # Tier 3
    "bellows_frond_cycad": (1.18, 1.22, 0.86, 0.0),
    "coin_pelt_floating_mat": (1.08, 1.20, 0.94, 0.0),
    "copper_rim_pennywort_mat": (1.24, 1.28, 0.80, 0.0),
    "jade_shamrock_sorrel_mat": (1.18, 1.24, 0.86, 0.0),
    "knuckle_cane_reed": (1.18, 1.26, 0.86, 0.0),
    "mist_feather_spire_forb": (1.24, 1.28, 0.78, 0.0),
    "resin_needle_krummholz": (1.30, 1.32, 0.72, 0.0),
}

SPECIES_NORMAL_STRENGTH: dict[str, float] = {
    "tank_cradle_rosette": 1.5,
    "peat_wing_myrtle": 3.0,
    "litter_tongue_sedge": 3.0,
    "cleft_ear_herb": 3.0,
}


def apply_species_grade(rgb_f: np.ndarray, species_id: str) -> np.ndarray:
    grade = SPECIES_ALBEDO_GRADE.get(species_id)
    if grade is None:
        return rgb_f
    gamma, sat_mult, val_mult, shadow_lift = grade
    out = np.clip(rgb_f, 0.0, 1.0)
    if shadow_lift > 0.0:
        out = out * (1.0 - shadow_lift) + shadow_lift
    if abs(gamma - 1.0) > 1e-4:
        out = np.power(np.clip(out, 1e-5, 1.0), gamma)
    if abs(sat_mult - 1.0) > 1e-4:
        lum = 0.2126 * out[..., 0] + 0.7152 * out[..., 1] + 0.0722 * out[..., 2]
        out = lum[..., None] + (out - lum[..., None]) * sat_mult
    if abs(val_mult - 1.0) > 1e-4:
        out = out * val_mult
    return np.clip(out, 0.0, 1.0).astype(np.float32)


def key_and_crop_organ_floodfill(
    img: Image.Image,
    size: int = 1024,
    pad_frac: float = 0.03,
    normal_strength: float = 2.4,
    base_rough: float = 0.52,
    thickness_bias: float = 0.35,
    allow_interior_holes: bool = False,
    species_id: str = "",
):
    arr = np.asarray(img.convert("RGB"), dtype=np.float32) / 255.0
    h, w, _ = arr.shape

    patches = np.concatenate(
        [
            arr[:24, :24].reshape(-1, 3),
            arr[:24, -24:].reshape(-1, 3),
            arr[-24:, :24].reshape(-1, 3),
            arr[-24:, -24:].reshape(-1, 3),
        ],
        axis=0,
    )
    bg_col = np.median(patches, axis=0)

    diff = np.linalg.norm(arr - bg_col[None, None, :], axis=-1)
    chroma = np.max(arr, axis=-1) - np.min(arr, axis=-1)
    lum = 0.2126 * arr[..., 0] + 0.7152 * arr[..., 1] + 0.0722 * arr[..., 2]
    bg_lum = float(0.2126 * bg_col[0] + 0.7152 * bg_col[1] + 0.0722 * bg_col[2])

    mean_l = ndimage.uniform_filter(lum, size=7)
    mean_l2 = ndimage.uniform_filter(lum * lum, size=7)
    local_std = np.sqrt(np.maximum(mean_l2 - mean_l * mean_l, 0.0))

    # Outer border flood-fill catches flat neutral gray background + smooth neutral drop shadows
    if species_id == "flint_dagger_rosette":
        bg_cand = (diff < 0.035) & (chroma < 0.022) & (local_std < 0.010)
    else:
        bg_cand = ((diff < 0.055) & (chroma < 0.030) & (local_std < 0.016)) | (
            (local_std < 0.012) & (chroma < 0.028) & (lum >= bg_lum * 0.52) & (lum <= bg_lum + 0.05)
        )

    seed = np.zeros((h, w), dtype=bool)
    seed[0, :] = True
    seed[-1, :] = True
    seed[:, 0] = True
    seed[:, -1] = True
    seed &= bg_cand

    bg_mask = ndimage.binary_propagation(seed, mask=bg_cand)
    if allow_interior_holes:
        flat_gray_hole = (local_std < 0.014) & (chroma < 0.034) & (lum >= bg_lum * 0.55) & (lum <= bg_lum + 0.05)
        bg_mask = bg_mask | flat_gray_hole
    bg_mask = ndimage.binary_dilation(bg_mask, iterations=1)
    fg = ~bg_mask

    labeled, num = ndimage.label(fg)
    if num > 0:
        counts = np.bincount(labeled.ravel())
        min_area = max(48, int(h * w * 0.0008))
        keep = counts >= min_area
        keep[0] = False
        fg = keep[labeled]

    fg_pct = 100.0 * float(fg.sum()) / float(h * w)
    assert 0.5 < fg_pct < 96.0, f"Unexpected foreground coverage: {fg_pct:.2f}%"

    ys, xs = np.where(fg)
    y0, y1 = int(ys.min()), int(ys.max()) + 1
    x0, x1 = int(xs.min()), int(xs.max()) + 1
    bw = x1 - x0
    bh = y1 - y0
    pad_x = int(bw * pad_frac)
    pad_y = int(bh * pad_frac)
    x0 = max(0, x0 - pad_x)
    x1 = min(w, x1 + pad_x)
    y0 = max(0, y0 - pad_y)
    y1 = min(h, y1 + pad_y)

    sub_rgb = arr[y0:y1, x0:x1]
    sub_fg = fg[y0:y1, x0:x1].astype(np.float32)

    alpha_img = Image.fromarray((sub_fg * 255.0).astype(np.uint8)).resize((size, size), Image.Resampling.BILINEAR)
    rgb_img = Image.fromarray((sub_rgb * 255.0).astype(np.uint8)).resize((size, size), Image.Resampling.LANCZOS)

    rgb_res = np.asarray(rgb_img, dtype=np.float32) / 255.0
    alpha_res = np.asarray(alpha_img, dtype=np.float32) / 255.0
    solid_mask = alpha_res > 0.35

    if not np.all(solid_mask):
        _, indices = ndimage.distance_transform_edt(~solid_mask, return_indices=True)
        rgb_dilated = rgb_res[indices[0], indices[1]]
    else:
        rgb_dilated = rgb_res

    if species_id:
        rgb_dilated = apply_species_grade(rgb_dilated, species_id)
        normal_strength = SPECIES_NORMAL_STRENGTH.get(species_id, normal_strength)

    aspect_ratio = float(bw) / max(1.0, float(bh))
    rgba_u8 = np.dstack(
        [
            np.clip(rgb_dilated * 255.0, 0, 255).astype(np.uint8),
            np.clip(alpha_res * 255.0, 0, 255).astype(np.uint8),
        ]
    )
    nrm, orm = compute_normal_and_orm(
        rgb_dilated,
        alpha_f=alpha_res,
        normal_strength=normal_strength,
        base_rough=base_rough,
        thickness_bias=thickness_bias,
        aspect_ratio=aspect_ratio,
    )
    return rgba_u8, nrm, orm, fg_pct


def strip_plate_name(filename: str) -> str:
    return re.sub(r"\.[a-zA-Z]+_[0-9a-fA-F]+\.[a-zA-Z]+$", "", filename)


def save_png(img: Image.Image, path: Path):
    tmp = path.with_suffix(".tmp.png")
    for attempt in range(3):
        try:
            img.save(tmp, format="PNG")
            os.replace(tmp, path)
            return
        except OSError:
            if attempt == 2:
                raise
            time.sleep(0.15)


def save_albedo_nrm_rough(out_dir: Path, prefix: str, arr: np.ndarray, nrm: np.ndarray, orm: np.ndarray):
    out_dir.mkdir(parents=True, exist_ok=True)
    save_png(Image.fromarray((arr * 255.0).astype(np.uint8)), out_dir / f"{prefix}_albedo.png")
    save_png(Image.fromarray(nrm), out_dir / f"{prefix}_normal.png")
    save_png(Image.fromarray(orm[..., 1]), out_dir / f"{prefix}_roughness.png")


def save_species_cutout(out_dir: Path, prefix: str, rgba: np.ndarray, nrm: np.ndarray, orm: np.ndarray):
    out_dir.mkdir(parents=True, exist_ok=True)
    save_png(Image.fromarray(rgba), out_dir / f"{prefix}albedo_alpha.png")
    save_png(Image.fromarray(nrm), out_dir / f"{prefix}normal.png")
    save_png(Image.fromarray(orm), out_dir / f"{prefix}orm_thickness.png")


def main():
    if not PLATES_DIR.exists():
        raise FileNotFoundError(f"Missing {PLATES_DIR}")

    stems_count = 0
    rocks_count = 0
    tiles_count = 0
    leaves_count = 0
    organs_count = 0
    warnings: list[str] = []

    leaf_species: set[str] = set()
    organ_outputs: dict[str, tuple[np.ndarray, np.ndarray, np.ndarray]] = {}

    hole_species = {
        "silver_awn_meadow_sward",
        "lattice_veil_stinkhorn",
        "fenestrate_rib_aralia",
        "rattle_sedge_tussock",
        "bristle_mat_turf",
        "black_wire_maidenhair_patch",
        "silt_umbrella_fern",
        "hook_comb_velvet_fern",
        "shuttlecock_plume_fern",
        "whorl_plume_mare_tail",
        "silt_curtain_horn_alga",
        "velvet_lobelia_trail_mat",
    }
    only_filter = None
    if "--only" in sys.argv:
        idx = sys.argv.index("--only")
        if idx + 1 < len(sys.argv):
            only_filter = {s.strip() for s in sys.argv[idx + 1].split(",") if s.strip()}

    all_files = sorted(PLATES_DIR.rglob("*.jpg"))
    for p in all_files:
        folder = p.parent.name
        base = strip_plate_name(p.name)
        if only_filter is not None and not any(tok in base for tok in only_filter):
            continue

        if folder == "Part 0 — Stem & Bark Plates":
            img = Image.open(p).convert("RGB")
            arr = make_seamless_square(img, size=1024)
            nrm, orm = compute_normal_and_orm(arr, normal_strength=2.8, base_rough=0.72)
            save_albedo_nrm_rough(STEMS_DIR, base, arr, nrm, orm)
            stems_count += 1
            print(f"[Stem] {base}")
        elif folder == "Rock and CLiff PBR":
            img = Image.open(p).convert("RGB")
            arr = make_seamless_square(img, size=1024)
            nrm, orm = compute_normal_and_orm(arr, normal_strength=3.0, base_rough=0.76)
            save_albedo_nrm_rough(ROCKS_DIR, base, arr, nrm, orm)
            rocks_count += 1
            print(f"[Rock] {base}")
        elif base.endswith("_tile"):
            sid = base[: -len("_tile")]
            img = Image.open(p).convert("RGB")
            arr = make_seamless_square(img, size=1024)
            arr = apply_species_grade(arr, sid)
            nrm_str = SPECIES_NORMAL_STRENGTH.get(sid, 2.8)
            nrm, orm = compute_normal_and_orm(arr, normal_strength=nrm_str, base_rough=0.80)
            sp_out = SPECIES_DIR / sid
            sp_out.mkdir(parents=True, exist_ok=True)
            save_png(Image.fromarray((arr * 255.0).astype(np.uint8)), sp_out / "albedo.png")
            save_png(Image.fromarray(nrm), sp_out / "normal.png")
            save_png(Image.fromarray(orm), sp_out / "orm_thickness.png")
            tiles_count += 1
            print(f"[Tile] {sid}")
        elif base.endswith("_leaf"):
            sid = base[: -len("_leaf")]
            img = Image.open(p)
            rgba, nrm, orm, fg_pct = key_and_crop_organ_floodfill(
                img, base_rough=0.50, allow_interior_holes=(sid in hole_species), species_id=sid
            )
            save_species_cutout(SPECIES_DIR / sid, "", rgba, nrm, orm)
            leaf_species.add(sid)
            leaves_count += 1
            if fg_pct < 5.0 or fg_pct > 90.0:
                warnings.append(f"{base}: fg_pct={fg_pct:.2f}%")
            print(f"[Leaf] {sid} (fg={fg_pct:.1f}%)")
        elif base.endswith("_organ"):
            sid = base[: -len("_organ")]
            img = Image.open(p)
            rgba, nrm, orm, fg_pct = key_and_crop_organ_floodfill(
                img, base_rough=0.46, thickness_bias=0.30, allow_interior_holes=(sid in hole_species), species_id=sid
            )
            save_species_cutout(SPECIES_DIR / sid, "organ_", rgba, nrm, orm)
            organ_outputs[sid] = (rgba, nrm, orm)
            organs_count += 1
            if fg_pct < 5.0 or fg_pct > 90.0:
                warnings.append(f"{base}: fg_pct={fg_pct:.2f}%")
            print(f"[Organ] {sid} (fg={fg_pct:.1f}%)")
        else:
            raise ValueError(f"Unrecognized plate role for {p}")

    organ_only_count = 0
    for sid, (rgba, nrm, orm) in sorted(organ_outputs.items()):
        if sid not in leaf_species:
            save_species_cutout(SPECIES_DIR / sid, "", rgba, nrm, orm)
            organ_only_count += 1
            print(f"[OrganPrimary] {sid} -> albedo_alpha.png")

    total = stems_count + rocks_count + tiles_count + leaves_count + organs_count
    print(
        f"DONE: total={total} (stems={stems_count}, rocks={rocks_count}, "
        f"tiles={tiles_count}, leaves={leaves_count}, organs={organs_count}, "
        f"organ_only_primary={organ_only_count})"
    )
    if warnings:
        print("WARNINGS:")
        for w in warnings:
            print(f"  - {w}")


if __name__ == "__main__":
    main()
