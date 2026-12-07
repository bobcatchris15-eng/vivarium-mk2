"""Clean studio-grey plate halos and trapped interior grey webs from cutout flora textures."""

import io
import os
import sys
from pathlib import Path
import numpy as np
from PIL import Image
from scipy import ndimage

from process_organrebuild_plates import compute_normal_and_orm

ROOT = Path(__file__).resolve().parent.parent
SPECIES_DIR = ROOT / "src" / "RenderClient" / "assets" / "species"

INTERIOR_HOLE_SPECIES = {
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


def bleed_rgb_into_transparent(rgb_f: np.ndarray, fg_mask: np.ndarray) -> np.ndarray:
    if fg_mask.all() or not fg_mask.any():
        return rgb_f
    _, indices = ndimage.distance_transform_edt(~fg_mask, return_indices=True)
    out = rgb_f.copy()
    out[~fg_mask] = rgb_f[indices[0][~fg_mask], indices[1][~fg_mask]]
    return out


def save_png(img: Image.Image, path: Path) -> None:
    buf = io.BytesIO()
    img.save(buf, format="PNG")
    data = buf.getvalue()
    tmp = path.with_suffix(".tmp.png")
    tmp.write_bytes(data)
    os.replace(tmp, path)


def clean_cutout_texture(albedo_path: Path) -> tuple[bool, str]:
    species_id = albedo_path.parent.name
    allow_interior_holes = species_id in INTERIOR_HOLE_SPECIES
    is_awn_sward = species_id == "silver_awn_meadow_sward"

    with Image.open(albedo_path) as im:
        arr = np.asarray(im.convert("RGBA"), dtype=np.float32) / 255.0
    rgb = arr[..., :3]
    alpha = arr[..., 3]
    h_img = arr.shape[0]

    fg_orig = alpha >= 0.5
    trans_frac = float((~fg_orig).mean())
    if trans_frac < 0.02:
        return False, "opaque/tileable (<2% transparent)"

    chroma = rgb.max(axis=-1) - rgb.min(axis=-1)
    lum = 0.2126 * rgb[..., 0] + 0.7152 * rgb[..., 1] + 0.0722 * rgb[..., 2]

    # Sample exact studio-grey plate color from 5px inner rim of fg_orig
    rim = fg_orig & (~ndimage.binary_erosion(fg_orig, iterations=5))
    grey_rim = rim & (chroma < 0.035) & (lum > 0.35) & (lum < 0.78)
    if int(grey_rim.sum()) >= 16:
        bg_col = np.median(rgb[grey_rim], axis=0)
    else:
        bg_col = np.array([0.494, 0.494, 0.480], dtype=np.float32)

    bg_lum = float(0.2126 * bg_col[0] + 0.7152 * bg_col[1] + 0.0722 * bg_col[2])
    diff = np.linalg.norm(rgb - bg_col[None, None, :], axis=-1)

    # 1) Exterior halo flood-fill from existing transparent region
    if species_id == "flint_dagger_rosette":
        halo_mask = (diff < 0.050) & (chroma < 0.022)
    else:
        halo_mask = (
            (diff < 0.115)
            & (chroma < 0.042)
            & (lum >= bg_lum - 0.18)
            & (lum <= bg_lum + 0.10)
        )
    if is_awn_sward:
        # Protect fine upper awns in the top 45% of the plate with stricter halo tolerance
        top_zone = np.zeros_like(halo_mask)
        top_zone[: int(h_img * 0.45), :] = True
        strict_awn_halo = (diff < 0.065) & (chroma < 0.024)
        halo_mask = np.where(top_zone, strict_awn_halo, halo_mask)

    ext_seed = ~fg_orig
    ext_bg = ndimage.binary_propagation(ext_seed, mask=ext_seed | halo_mask)

    # 2) Trapped interior grey pockets (area >= 20 px) — only for whitelisted open/lacy species
    if allow_interior_holes:
        core_pocket = (
            fg_orig
            & (~ext_bg)
            & (diff < 0.062)
            & (chroma < 0.026)
            & (lum >= bg_lum - 0.12)
            & (lum <= bg_lum + 0.06)
        )
        if is_awn_sward:
            core_pocket[: int(h_img * 0.45), :] = False
        labeled, num = ndimage.label(core_pocket)
        int_seed = np.zeros_like(core_pocket)
        if num > 0:
            counts = np.bincount(labeled.ravel())
            keep = counts >= 20
            keep[0] = False
            int_seed = keep[labeled]

        if int_seed.any():
            int_bg = ndimage.binary_propagation(int_seed, mask=int_seed | halo_mask)
            bg_total = ext_bg | int_bg
        else:
            bg_total = ext_bg
    else:
        bg_total = ext_bg

    fg_new = fg_orig & (~bg_total)
    note = "cleaned"

    # Safety guard for pale/silver/grey species
    if int(fg_new.sum()) < 0.30 * max(1, int(fg_orig.sum())):
        strict_halo = (diff < 0.065) & (chroma < 0.025)
        ext_bg_strict = ndimage.binary_propagation(ext_seed, mask=ext_seed | strict_halo)
        fg_new = fg_orig & (~ext_bg_strict)
        note = "fallback-strict"

    # 3) 1px grey-fringe trim on boundary pixels that still look neutral studio grey
    boundary = fg_new & (~ndimage.binary_erosion(fg_new, iterations=1))
    fringe = boundary & (diff < 0.16) & (chroma < 0.055)
    fg_new = fg_new & (~fringe)

    # 4) Drop tiny isolated specks (< 16 px); preserve fine awns in top 45% for silver_awn_meadow_sward
    lbl_fg, n_fg = ndimage.label(fg_new)
    if n_fg > 0:
        cnt_fg = np.bincount(lbl_fg.ravel())
        keep_fg = cnt_fg >= 16
        keep_fg[0] = False
        cleaned_fg = keep_fg[lbl_fg]
        if is_awn_sward:
            top_cut = int(h_img * 0.45)
            cleaned_fg[:top_cut, :] = fg_new[:top_cut, :]
        fg_new = cleaned_fg

    # Preserve soft anti-aliased alpha inside fg_new, zero outside
    alpha_new = np.where(fg_new, np.clip(alpha, 0.0, 1.0), 0.0).astype(np.float32)

    # 5) Bleed foreground RGB into transparent pixels so mipmaps never fringe grey
    rgb_clean = bleed_rgb_into_transparent(rgb, fg_new)

    rgba_u8 = np.concatenate(
        [
            (np.clip(rgb_clean, 0.0, 1.0) * 255.0).astype(np.uint8),
            (alpha_new * 255.0).astype(np.uint8)[..., None],
        ],
        axis=-1,
    )
    save_png(Image.fromarray(rgba_u8, mode="RGBA"), albedo_path)

    # 6) Recompute paired normal + orm_thickness
    stem_prefix = albedo_path.name.replace("albedo_alpha.png", "")
    nrm_path = albedo_path.parent / f"{stem_prefix}normal.png"
    orm_path = albedo_path.parent / f"{stem_prefix}orm_thickness.png"
    normal_u8, orm_u8 = compute_normal_and_orm(rgb_clean, alpha_f=alpha_new)
    if nrm_path.exists():
        save_png(Image.fromarray(normal_u8, mode="RGB"), nrm_path)
    if orm_path.exists():
        save_png(Image.fromarray(orm_u8, mode="RGBA"), orm_path)

    removed_pct = 100.0 * float((fg_orig & (~fg_new)).sum()) / max(1, int(fg_orig.sum()))
    return True, f"{note} (trimmed {removed_pct:.1f}% fg)"


def main() -> None:
    only_filter = None
    if "--only" in sys.argv:
        idx = sys.argv.index("--only")
        if idx + 1 < len(sys.argv):
            only_filter = {s.strip() for s in sys.argv[idx + 1].split(",") if s.strip()}

    cleaned = 0
    fallbacks = 0
    skipped = 0
    for p in sorted(SPECIES_DIR.glob("*/*albedo_alpha.png")):
        if only_filter is not None and p.parent.name not in only_filter:
            continue
        ok, msg = clean_cutout_texture(p)
        if ok:
            cleaned += 1
            if msg.startswith("fallback"):
                fallbacks += 1
                print(f"  [FALLBACK] {p.parent.name}/{p.name}: {msg}")
        else:
            skipped += 1
    print(f"Done: cleaned={cleaned}, fallbacks={fallbacks}, skipped={skipped}")


if __name__ == "__main__":
    main()
