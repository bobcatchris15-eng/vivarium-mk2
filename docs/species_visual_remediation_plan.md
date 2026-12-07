# Vivarium Mk 2 — Species Visual Remediation Plan

Based on the 71-species `--lookdev-grown` visual audit, this plan addresses all 43 Tier 1–3 flora species while keeping all 28 Tier 4 species untouched via `--only` targeted processing.

## Wave 0 — Systemic Pipeline Fixes
1. **`tools/clean_plate_cutouts.py`**: Restrict interior grey-pocket removal to an explicit `INTERIOR_HOLE_SPECIES` whitelist (ferns, lacy veils, open grass tufts, fenestrated leaves). Protect fine upper awns on `silver_awn_meadow_sward`. Add `--only` CLI filtering.
2. **`tools/process_organrebuild_plates.py`**: Add aspect-ratio-aware luminance pre-smoothing and horizontal Sobel damping in `compute_normal_and_orm()` to prevent plaid/grid normal artifacts on narrow blades (`tank_cradle_rosette`). Add `SPECIES_ALBEDO_GRADE` `(gamma, sat_mult, val_mult, shadow_lift)` and per-species `normal_strength` overrides.
3. **`src/RenderClient/scripts/VivariumController.cs`**: Add `--lookdev-only=<csv>` filter, elevate `beard_skein_epiphyte` onto a lookdev bark snag above the pedestal, tighten ground-mat framing in `StepLookdevGrown`, and wire per-species PBR shader parameters (`leaf_albedo_tint`, `stem_color`, `secondary_color`, `secondary_roughness`, `leaf_velvet`, `cuticle_clearcoat`, `roughness_scale`, `specular_strength`, `backlight_strength`).
4. **`src/RenderClient/assets/shaders/species_pbr_flora.gdshader`**: Add subtle vertical translucency/color breakup on non-textured specialized organs and lift clear refractive droplet caustics so mist/bubble beads read as clear water rather than dark marbles.

## Wave 1 — Tier 1 Critical Reworks (5 Species)
- `flint_dagger_rosette`, `beard_skein_epiphyte`, `tank_cradle_rosette`, `silver_awn_meadow_sward`, `hook_comb_velvet_fern`.

## Wave 2 — Tier 2 Moderate Issues (19 Species)
- **Chalky foliage (6):** `brook_tassel_willowwort`, `cinder_plume_bottlebrush`, `peat_wing_myrtle`, `black_wire_maidenhair_patch`, `wax_lantern_kalmia`, `whorl_plume_mare_tail`.
- **Specialized organs (5):** `lattice_veil_stinkhorn`, `chalk_plate_shelf_cluster`, `pebble_toe_succulent`, `glass_bead_mist_lichen`, `velvet_spur_knucklewort`.
- **Dark/low-contrast aquatic & sedge (5):** `bubble_comb_creek_moss`, `rattle_sedge_tussock`, `litter_tongue_sedge`, `silt_curtain_horn_alga`, `pebble_clasp_river_pod`.
- **Sparse groundcover mats (3):** `velvet_lobelia_trail_mat`, `fen_pearl_cranberry_weave`, `wire_stitch_runner`.

## Wave 3 — Tier 3 Minor Polish (19 Species)
- **Leaf curvature & surface (8):** `bellows_frond_cycad`, `cleft_ear_herb`, `coin_pelt_floating_mat`, `copper_rim_pennywort_mat`, `dew_lens_puddle_violet`, `frost_vein_deadnettle_patch`, `hump_leaf_bramble`, `jade_shamrock_sorrel_mat`.
- **Silhouette, stem curvature & density (8):** `amber_antler_clavaria`, `bell_rung_cane_horsetail`, `bristle_mat_turf`, `fenestrate_rib_aralia`, `goblet_snare_rush`, `mottled_parasol_mandrake`, `peacock_scale_spikemoss`, `silt_cress_creeper`.
- **Subtle albedo refinement (3):** `knuckle_cane_reed`, `mist_feather_spire_forb`, `resin_needle_krummholz`.

## Wave 4 — Tier 4 Guardrails (28 Species)
- Untouched; all scripts invoked strictly with `--only` for modified species.
