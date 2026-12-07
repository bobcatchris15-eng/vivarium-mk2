import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "data" / "species"
OUT_DIR.mkdir(parents=True, exist_ok=True)


def make_flora(
    sid: str,
    name: str,
    archetype: str,
    group: str,
    guild: str,
    role: str,
    par_rng: list[float],
    moist_rng: list[float],
    hard_min_moist: float,
    max_water_cm: float,
    substrates: list[str],
    growth_mode: str,
    arch_id: str,
    scale_cm: float,
    c1: list[float],
    c2: list[float],
    rough: float = 0.50,
    clearcoat: float = 0.35,
    spread_interval_days: float = 9.0,
    propagules_per_spread: int = 2,
):
    doc = {
        "species_id": sid,
        "display_name": name,
        "archetype": archetype,
        "placement_group": group,
        "guild": guild,
        "role": role,
        "niche_envelope": {
            "par_light_range": par_rng,
            "moisture_range": moist_rng,
            "hard_min_moisture": hard_min_moist,
            "max_water_depth_cm": max_water_cm,
            "min_suitability": 0.14,
            "temp_c_range": [8.0, 32.0],
            "substrate_affinity": substrates,
            "refuse_substrates": [] if "water" in substrates else ["water"],
        },
        "morphogenesis": {
            "growth_mode": growth_mode,
            "max_rate_mm_per_day": 8.0 if growth_mode == "thigmotropic_liana" else 4.2,
            "pipe_exponent": 2.15,
            "lignification_days": 8.0,
            "phototropism_weight": 0.55,
            "thigmotropism_weight": 0.85 if growth_mode == "thigmotropic_liana" else 0.15,
            "mineral_crust_rate": 0.25 if sid == "calcifying_drip_moss" else 0.0,
            "apical_dominance": 0.65,
            "branch_probability": 0.48 if growth_mode == "thigmotropic_liana" else 0.35,
            "internode_length_cm": 2.8 if growth_mode == "thigmotropic_liana" else 1.6,
            "light_compensation_point": par_rng[0] * 0.8,
            "crowding_limit": 2.6,
            "spread_interval_days": spread_interval_days,
            "spread_radius_cm": 8.5,
            "propagules_per_spread": propagules_per_spread,
        },
        "organs": {
            "archetype_id": arch_id,
            "archetype_mesh": f"organs/{arch_id}.glb",
            "morph_stages": ["bud", "unfurl", "mature", "senescent"],
            "lifespan_days": 180.0,
            "organ_scale_cm": scale_cm,
            "litter_n_ratio": 0.06,
            "litter_ca_ratio": 0.04,
        },
        "optical": {
            "color": c1,
            "color2": c2,
            "color_variance": 0.06,
            "cab": 46.0,
            "car": 8.5,
            "thickness_lamina_mm": 0.18,
            "roughness_front": rough,
            "roughness_wax": max(0.15, rough - 0.18),
            "clearcoat": clearcoat,
            "trichome": 0.18,
        },
    }

    # Contrasting ecological tuning. These are deliberately guild-separated, never averaged.
    par_mid = (par_rng[0] + par_rng[1]) * 0.5
    moist_mid = (moist_rng[0] + moist_rng[1]) * 0.5
    is_fungus = archetype == "fungus" or growth_mode == "modular_stalk"
    is_aquatic = growth_mode == "aquatic_vascular" or "aquatic" in guild or "floating" in guild or "submerged" in guild

    n_fixers = {
        "jade_shamrock_sorrel_mat": 0.022,
        "sunstone_thyme_cushion": 0.018,
        "silt_cress_creeper": 0.020,
        "fen_pearl_cranberry_weave": 0.019,
        "copper_rim_pennywort_mat": 0.021,
        "pebble_clasp_river_pod": 0.024,
    }
    climbers = {
        "thigmotropic_resin_strangler": (0.95, 5.5),
        "siphon_bulb_air_vine": (0.92, 5.2),
        "velvet_lobelia_trail_mat": (0.85, 5.0),
        "wire_stitch_runner": (0.88, 5.0),
        "creeping_garnet_cotoneaster": (0.86, 5.0),
    }
    gap_jump_species = {
        "bladder_gourd_shrub", "cinder_plume_bottlebrush", "soot_velvet_giant_forb",
        "hump_leaf_bramble", "silver_awn_meadow_sward", "bristle_mat_turf",
        "flint_dagger_rosette", "jaw_spindle_candelabra", "wax_lantern_kalmia",
        "copper_scale_tea_bush",
    }
    mist_pulse_species = {
        "silt_umbrella_fern", "shuttlecock_plume_fern", "hook_comb_velvet_fern",
        "black_wire_maidenhair_patch", "beard_skein_epiphyte", "tank_cradle_rosette",
        "peacock_scale_spikemoss", "emerald_velvet_bolster_moss", "calcifying_drip_moss",
        "rust_comb_bark_moss", "dew_lens_puddle_violet",
    }

    is_n_fixer = sid in n_fixers
    is_climber = growth_mode == "thigmotropic_liana" or sid in climbers
    is_ground = guild.startswith("groundcover_") or "runner" in guild or "creeper" in guild or "mat" in guild
    is_shade = par_rng[1] < 0.70
    is_arid = hard_min_moist < 0.18

    thigmo_w, thigmo_detect = climbers.get(sid, (0.35 if "epiphyte" in guild else 0.0, 3.5))
    germ_cue = (
        "LitterHotspot" if is_fungus else
        "MistPulse" if sid in mist_pulse_species else
        "CanopyGapParJump" if sid in gap_jump_species else
        "Steady"
    )

    doc["habit"] = (
        "FruitingMycelium" if is_fungus else
        "AquaticVascular" if is_aquatic else
        "RosetteCrown" if "rosette" in guild or "fern" in guild else
        "BranchingVascular"
    )
    doc["tropisms"] = {
        "phototropism": 0.0 if is_fungus else (0.80 if par_mid > 0.65 else 0.45 if is_shade else 0.62),
        "crowd_avoidance": 0.85 if "rosette" in guild or "fern" in guild else (0.60 if is_fungus else 0.45),
        "hydrotropism": 0.70 if is_aquatic or moist_rng[0] > 0.55 else (0.40 if not is_arid else 0.15),
        "nitrotropism": 0.05 if is_n_fixer else (0.35 if moist_mid > 0.55 else 0.15),
        "gravitropism": 0.90 if is_fungus else (0.05 if is_ground else 0.25),
        "thigmotropism": thigmo_w,
        "thigmo_detect_cm": thigmo_detect,
        "facultative_climber": is_climber,
        "prostrate_when_unsupported": is_ground or is_climber,
    }
    doc["spatial"] = {
        "self_avoidance": 0.85 if "rosette" in guild or "fern" in guild else (0.80 if is_fungus else 0.45 if is_ground else 0.55),
        "neighbor_shyness": 0.90 if "rosette" in guild or "fern" in guild else (0.75 if is_fungus else 0.65),
        "avoid_layers": ["Foliage", "WoodyStem"] if is_shade else (["Fruiting", "WoodyStem"] if is_fungus else ["Foliage"]),
        "climb_layers": ["WoodyStem"] if is_climber else [],
        "leaf_thickness_cm": 1.0 if is_fungus else (0.45 if is_shade else 0.25 if is_ground else 0.35),
        "can_intertwine": not is_shade and not is_fungus,
    }
    doc["economy"] = {
        "shade_strategy": "Saprotrophic" if is_fungus else ("BroadenHorizontal" if is_shade else ("AvoidEtiolate" if par_mid > 0.55 else "Tolerate")),
        "germination_cue": germ_cue,
        "light_compensation_point": 0.0 if is_fungus else round(max(0.02, par_rng[0] * 0.45), 3),
        "optimal_par": round(par_mid, 3),
        "vpd_sensitivity": 0.35 if sid == "strata_pillar_prototaxite" else (0.85 if moist_rng[0] > 0.55 else (0.30 if is_arid else 0.45)),
        "maintenance_exponent": 1.05 if is_fungus else (1.18 if "shrub" in guild or "liana" in guild else 1.12),
        "max_lifespan_days": 240.0 if sid == "strata_pillar_prototaxite" else (16.0 if sid == "lattice_veil_stinkhorn" else (45.0 if is_fungus else (300.0 if "cycad" in guild else (110.0 if is_ground else (240.0 if is_shade else 210.0))))),
        "transplant_reserve_days": 6.0 if is_fungus else (14.0 if is_ground else 18.0),
        "root_radius_cm": 6.0 if is_fungus or is_aquatic else (4.5 if is_ground else 5.0),
        "nitrogen_uptake_rate": 0.0 if (is_fungus or is_n_fixer) else (0.016 if "shrub" in guild or "liana" in guild else 0.012),
        "nitrogen_fixation_rate": n_fixers.get(sid, 0.0),
        "nitrogen_fix_cap": 0.55,
        "min_germination_nitrogen": 0.0 if is_fungus else (0.02 if is_n_fixer else (0.14 if par_mid > 0.55 else 0.12)),
        "max_germination_lad": 1.5 if is_fungus else (0.85 if is_shade else 0.60),
        "litter_fuel_affinity": 1.0 if is_fungus else 0.0,
    }

    # Literal calibration anchors from the rearchitecture spec.
    anchors = {
        "jade_shamrock_sorrel_mat": {
            "habit": "BranchingVascular",
            "tropisms": { "phototropism": 0.45, "crowd_avoidance": 0.55, "hydrotropism": 0.40, "nitrotropism": 0.05, "gravitropism": 0.05, "thigmotropism": 0.0, "facultative_climber": False, "prostrate_when_unsupported": True },
            "spatial": { "self_avoidance": 0.35, "neighbor_shyness": 0.45, "avoid_layers": ["Foliage", "GroundMat"], "climb_layers": [], "leaf_thickness_cm": 0.25, "can_intertwine": True },
            "economy": { "shade_strategy": "AvoidEtiolate", "germination_cue": "Steady", "light_compensation_point": 0.14, "optimal_par": 0.55, "vpd_sensitivity": 0.35, "maintenance_exponent": 1.12, "max_lifespan_days": 110.0, "transplant_reserve_days": 14.0, "root_radius_cm": 4.5, "nitrogen_uptake_rate": 0.0, "nitrogen_fixation_rate": 0.022, "nitrogen_fix_cap": 0.55, "min_germination_nitrogen": 0.02, "max_germination_lad": 0.45, "litter_fuel_affinity": 0.0 },
        },
        "thigmotropic_resin_strangler": {
            "habit": "BranchingVascular",
            "tropisms": { "phototropism": 0.80, "crowd_avoidance": 0.45, "hydrotropism": 0.30, "nitrotropism": 0.35, "gravitropism": 0.15, "thigmotropism": 0.95, "thigmo_detect_cm": 5.5, "facultative_climber": True, "prostrate_when_unsupported": True },
            "spatial": { "self_avoidance": 0.55, "neighbor_shyness": 0.65, "avoid_layers": ["Foliage"], "climb_layers": ["WoodyStem"], "leaf_thickness_cm": 0.35, "can_intertwine": True },
            "economy": { "shade_strategy": "AvoidEtiolate", "germination_cue": "Steady", "light_compensation_point": 0.16, "optimal_par": 0.72, "vpd_sensitivity": 0.30, "maintenance_exponent": 1.18, "max_lifespan_days": 210.0, "transplant_reserve_days": 18.0, "root_radius_cm": 5.0, "nitrogen_uptake_rate": 0.016, "nitrogen_fixation_rate": 0.0, "nitrogen_fix_cap": 0.55, "min_germination_nitrogen": 0.14, "max_germination_lad": 0.60, "litter_fuel_affinity": 0.0 },
        },
        "silt_umbrella_fern": {
            "habit": "RosetteCrown",
            "tropisms": { "phototropism": 0.50, "crowd_avoidance": 0.85, "hydrotropism": 0.45, "nitrotropism": 0.20, "gravitropism": 0.35, "thigmotropism": 0.0, "facultative_climber": False, "prostrate_when_unsupported": False },
            "spatial": { "self_avoidance": 0.85, "neighbor_shyness": 0.90, "avoid_layers": ["Foliage", "WoodyStem"], "climb_layers": [], "leaf_thickness_cm": 0.45, "can_intertwine": False },
            "economy": { "shade_strategy": "BroadenHorizontal", "germination_cue": "MistPulse", "light_compensation_point": 0.05, "optimal_par": 0.30, "vpd_sensitivity": 0.80, "maintenance_exponent": 1.15, "max_lifespan_days": 240.0, "transplant_reserve_days": 18.0, "root_radius_cm": 5.5, "nitrogen_uptake_rate": 0.012, "nitrogen_fixation_rate": 0.0, "nitrogen_fix_cap": 0.55, "min_germination_nitrogen": 0.12, "max_germination_lad": 0.85, "litter_fuel_affinity": 0.0 },
        },
        "lattice_veil_stinkhorn": {
            "habit": "FruitingMycelium",
            "tropisms": { "phototropism": 0.0, "crowd_avoidance": 0.60, "hydrotropism": 0.70, "nitrotropism": 0.0, "gravitropism": 0.90, "thigmotropism": 0.0, "facultative_climber": False, "prostrate_when_unsupported": False },
            "spatial": { "self_avoidance": 0.80, "neighbor_shyness": 0.75, "avoid_layers": ["Fruiting", "WoodyStem"], "climb_layers": [], "leaf_thickness_cm": 1.0, "can_intertwine": False },
            "economy": { "shade_strategy": "Saprotrophic", "germination_cue": "LitterHotspot", "light_compensation_point": 0.0, "optimal_par": 0.10, "vpd_sensitivity": 0.85, "maintenance_exponent": 1.05, "max_lifespan_days": 16.0, "transplant_reserve_days": 6.0, "root_radius_cm": 6.0, "nitrogen_uptake_rate": 0.0, "nitrogen_fixation_rate": 0.0, "nitrogen_fix_cap": 0.55, "min_germination_nitrogen": 0.0, "max_germination_lad": 1.5, "litter_fuel_affinity": 1.0 },
        },
        "cinder_plume_bottlebrush": {
            "economy": { "shade_strategy": "AvoidEtiolate", "germination_cue": "Steady", "light_compensation_point": 0.20, "optimal_par": 0.72, "vpd_sensitivity": 0.35, "maintenance_exponent": 1.22, "max_lifespan_days": 210.0, "transplant_reserve_days": 18.0, "root_radius_cm": 4.5, "nitrogen_uptake_rate": 0.018, "nitrogen_fixation_rate": 0.0, "nitrogen_fix_cap": 0.55, "min_germination_nitrogen": 0.16, "max_germination_lad": 0.55, "litter_fuel_affinity": 0.0 },
        },
    }
    if sid in anchors:
        doc.update(anchors[sid])
    return doc


def make_fauna(
    sid: str,
    name: str,
    medium: str,
    uclass: str,
    mesh_id: str,
    col: list[float],
    scale_cm: float,
    speed: float,
    moist_rng: list[float],
    par_rng: list[float],
    min_depth_cm: float,
    shred: float,
    aero: float = 0.0,
    prune: float = 0.0,
    spores: int = 0,
):
    return {
        "species_id": sid,
        "display_name": name,
        "medium": medium,
        "utility_class": uclass,
        "archetype_mesh": f"fauna/{mesh_id}.glb",
        "mesh_id": mesh_id,
        "color": col,
        "body_scale_cm": scale_cm,
        "speed_cm_per_sec": speed,
        "preferred_moisture": moist_rng,
        "preferred_par": par_rng,
        "min_water_depth_cm": min_depth_cm,
        "hunger_rate_per_day": 0.25,
        "litter_shred_rate_per_day": shred,
        "n_release_efficiency": 0.78,
        "aeration_boost": aero,
        "prune_rate_per_day": prune,
        "spore_carry_capacity": spores,
    }


def main():
    for old in OUT_DIR.glob("*.json"):
        old.unlink()

    flora = [
        # Stratum 2: Understory (8)
        make_flora("knuckle_cane_reed", "Knuckle-Cane Reed", "plant", "waterside_aquatic", "understory_reed", "Segmented wet-margin culm with swollen water-storing knuckle joints.", [0.40, 1.0], [0.65, 1.0], 0.45, 4.0, ["soil", "gravel"], "fspm_vascular", "blade_strap_sedge", 2.8, [0.32, 0.44, 0.24], [0.52, 0.48, 0.26], 0.48, 0.35),
        make_flora("bladder_gourd_shrub", "Bladder-Gourd Shrub", "plant", "woody", "understory_shrub", "Gnarled woody understory shrub hung with inflated translucent seed bladders.", [0.25, 0.85], [0.35, 0.85], 0.20, 0.0, ["soil", "humus"], "fspm_vascular", "canopy_broadleaf_simple", 3.2, [0.26, 0.38, 0.16], [0.55, 0.44, 0.18], 0.52, 0.40),
        make_flora("soot_velvet_giant_forb", "Soot-Velvet Giant Forb", "plant", "terrestrial", "understory_forb", "Massive crinkled charcoal-emerald elephant-ear leaves with silver trichome fuzz.", [0.45, 0.95], [0.45, 0.85], 0.25, 0.0, ["soil", "humus"], "fspm_vascular", "canopy_broadleaf_simple", 4.0, [0.16, 0.24, 0.15], [0.32, 0.28, 0.18], 0.68, 0.15),
        make_flora("tallow_bell_stalk", "Tallow-Bell Stalk", "fungus", "decomposer", "understory_fungus", "Waxy pale-ochre perforated skirt-cap macro-fungus dripping spore-slime.", [0.02, 0.35], [0.55, 1.0], 0.35, 0.0, ["soil", "wood", "humus"], "modular_stalk", "fungus_cap_parasol", 3.0, [0.76, 0.68, 0.48], [0.28, 0.22, 0.14], 0.42, 0.55),
        make_flora("thigmotropic_resin_strangler", "Thigmotropic Resin-Strangler", "plant", "woody", "liana", "Bark-hugging woody climber exuding tacky amber resin beads.", [0.20, 0.90], [0.40, 0.95], 0.22, 0.0, ["wood", "rock", "soil"], "thigmotropic_liana", "frond_ribbed_climber", 2.6, [0.20, 0.38, 0.14], [0.58, 0.38, 0.12], 0.44, 0.50),
        make_flora("bell_rung_cane_horsetail", "Bell-Rung Cane-Horsetail", "plant", "waterside_aquatic", "understory_reed", "Deep blue-green fluted vertical spears ringed with copper collar-bells.", [0.25, 0.90], [0.70, 1.0], 0.50, 6.0, ["soil", "gravel"], "fspm_vascular", "blade_strap_sedge", 2.6, [0.16, 0.36, 0.28], [0.54, 0.36, 0.18], 0.46, 0.30),
        make_flora("sponge_gall_elderbrush", "Sponge-Gall Elderbrush", "plant", "woody", "understory_shrub", "Corky-stemmed nurse shrub with perforated olive-tan breathing galls.", [0.25, 0.80], [0.40, 0.90], 0.22, 0.0, ["soil", "humus"], "fspm_vascular", "canopy_broadleaf_simple", 3.0, [0.34, 0.44, 0.18], [0.48, 0.42, 0.22], 0.56, 0.30),
        make_flora("lattice_veil_stinkhorn", "Lattice-Veil Stinkhorn", "fungus", "decomposer", "understory_fungus", "Salmon-and-ivory lace cage macro-fungus triggered by heavy misting.", [0.02, 0.35], [0.60, 1.0], 0.40, 0.0, ["soil", "wood", "humus"], "modular_stalk", "fungus_cap_parasol", 2.8, [0.82, 0.52, 0.44], [0.26, 0.28, 0.16], 0.58, 0.20),

        # Stratum 3: Microcanopy (8)
        make_flora("silt_umbrella_fern", "Silt-Umbrella Fern", "plant", "terrestrial", "microcanopy_fern", "Leathery deep-green frond rosette with central rain-gutters and bronze spore chevrons.", [0.15, 0.72], [0.45, 0.95], 0.25, 0.5, ["soil", "humus", "gravel"], "fspm_vascular", "frond_bipinnate_fern", 2.8, [0.18, 0.36, 0.14], [0.48, 0.32, 0.14], 0.46, 0.42),
        make_flora("hump_leaf_bramble", "Hump-Leaf Bramble", "plant", "woody", "microcanopy_shrub", "Sprawling gap colonizer with mottled dull-bronze blistered leaves and burr-fruits.", [0.45, 1.0], [0.25, 0.75], 0.15, 0.0, ["soil", "gravel"], "fspm_vascular", "canopy_broadleaf_simple", 2.4, [0.32, 0.28, 0.16], [0.46, 0.36, 0.18], 0.54, 0.35),
        make_flora("pitcher_cowl_fungus", "Pitcher-Cowl Fungus", "fungus", "decomposer", "microcanopy_fungus", "Carnivorous/saprophytic mottled ochre-and-burgundy digestive urns.", [0.04, 0.40], [0.50, 1.0], 0.30, 0.0, ["wood", "soil", "humus"], "modular_stalk", "fungus_pitcher_urn", 2.2, [0.54, 0.32, 0.16], [0.38, 0.14, 0.16], 0.42, 0.50),
        make_flora("pelt_shield_forb", "Pelt-Shield Forb", "plant", "terrestrial", "microcanopy_forb", "Ultra-low-light parasol plates with pale-pink underside veins and guttation tips.", [0.04, 0.38], [0.45, 0.95], 0.25, 0.0, ["soil", "humus"], "fspm_vascular", "canopy_broadleaf_simple", 2.5, [0.16, 0.30, 0.16], [0.56, 0.32, 0.36], 0.40, 0.55),
        make_flora("rattle_sedge_tussock", "Rattle-Sedge Tussock", "plant", "waterside_aquatic", "microcanopy_sedge", "Fountain-forming blue-gray sedge with papery cocoon-like seed husks.", [0.30, 0.95], [0.55, 1.0], 0.35, 3.0, ["soil", "gravel"], "fspm_vascular", "blade_strap_sedge", 2.2, [0.24, 0.36, 0.34], [0.52, 0.44, 0.28], 0.58, 0.20),
        make_flora("bellows_frond_cycad", "Bellows-Frond Cycad", "plant", "terrestrial", "microcanopy_cycad", "Drought-tolerant armored caudex with accordion-pleated jade-and-slate fronds.", [0.50, 1.0], [0.12, 0.65], 0.08, 0.0, ["soil", "gravel", "rock"], "fspm_vascular", "frond_bipinnate_fern", 2.4, [0.18, 0.34, 0.26], [0.48, 0.38, 0.18], 0.44, 0.45),
        make_flora("wax_bead_umbrella_sedge", "Wax-Bead Umbrella-Sedge", "plant", "waterside_aquatic", "microcanopy_sedge", "Shallow-pool sedge topped with cartwheel bracts weighted by pearl-like waxy seed-beads.", [0.30, 0.95], [0.70, 1.0], 0.50, 5.0, ["soil", "gravel"], "fspm_vascular", "blade_strap_sedge", 2.2, [0.22, 0.40, 0.20], [0.78, 0.76, 0.68], 0.45, 0.45),
        make_flora("chalk_plate_shelf_cluster", "Chalk-Plate Shelf-Cluster", "fungus", "decomposer", "microcanopy_fungus", "Cantilevered porcelain-gray and burnt-umber leathery bracket fungus shelves.", [0.02, 0.40], [0.50, 0.95], 0.30, 0.0, ["wood", "soil"], "modular_stalk", "fungus_shelf_bracket", 2.0, [0.68, 0.66, 0.60], [0.42, 0.24, 0.14], 0.62, 0.20),

        # Stratum 4: Groundcover (8)
        make_flora("cleft_ear_herb", "Cleft-Ear Herb", "plant", "terrestrial", "groundcover_herb", "Low shade rosette with thick heart-shaped asymmetrical notched olive leaves.", [0.08, 0.55], [0.40, 0.90], 0.20, 0.0, ["soil", "humus"], "fspm_vascular", "rosette_cup_succulent", 1.8, [0.22, 0.34, 0.16], [0.34, 0.20, 0.24], 0.58, 0.25),
        make_flora("wire_stitch_runner", "Wire-Stitch Runner", "plant", "terrestrial", "groundcover_creeper", "Copper-tinted stolons with swollen pale nodes and paired waxy mottled leaves.", [0.35, 1.0], [0.25, 0.85], 0.14, 0.0, ["soil", "gravel"], "fspm_vascular", "frond_ribbed_climber", 1.6, [0.20, 0.32, 0.14], [0.52, 0.30, 0.16], 0.38, 0.55),
        make_flora("bristle_mat_turf", "Bristle-Mat Turf", "plant", "terrestrial", "groundcover_turf", "Springy olive-ochre tuft grass studded with mist-trapping translucent hairs.", [0.50, 1.0], [0.15, 0.70], 0.10, 0.0, ["soil", "gravel"], "fspm_vascular", "blade_strap_sedge", 1.4, [0.34, 0.42, 0.18], [0.56, 0.48, 0.24], 0.62, 0.20),
        make_flora("litter_tongue_sedge", "Litter-Tongue Sedge", "plant", "terrestrial", "groundcover_sedge", "Broad ribbon-like dark green blades with pale stripes punching through leaf litter.", [0.10, 0.60], [0.35, 0.90], 0.20, 0.0, ["soil", "humus"], "fspm_vascular", "blade_strap_sedge", 1.8, [0.14, 0.32, 0.14], [0.42, 0.48, 0.32], 0.50, 0.30),
        make_flora("silt_cress_creeper", "Silt-Cress Creeper", "plant", "waterside_aquatic", "groundcover_riparian", "Amphibious succulent jade mat flushing ruddy bronze in flowing creek margins.", [0.25, 0.95], [0.75, 1.0], 0.55, 4.0, ["soil", "gravel"], "fspm_vascular", "rosette_cup_succulent", 1.5, [0.24, 0.42, 0.22], [0.52, 0.26, 0.16], 0.34, 0.60),
        make_flora("dew_lens_puddle_violet", "Dew-Lens Puddle-Violet", "plant", "terrestrial", "groundcover_herb", "Ultra-low-light rosette studded with clear dome-like lens blisters.", [0.03, 0.35], [0.55, 1.0], 0.35, 0.5, ["soil", "humus"], "fspm_vascular", "rosette_cup_succulent", 1.5, [0.14, 0.32, 0.22], [0.28, 0.48, 0.38], 0.28, 0.75),
        make_flora("pebble_toe_succulent", "Pebble-Toe Succulent", "plant", "terrestrial", "groundcover_succulent", "Stubby mottled slate-gray fleshy toes with translucent window tips.", [0.55, 1.0], [0.05, 0.55], 0.04, 0.0, ["gravel", "rock", "soil"], "fspm_vascular", "rosette_cup_succulent", 1.4, [0.36, 0.38, 0.34], [0.58, 0.62, 0.48], 0.36, 0.50),
        make_flora("spore_quill_lawn_rush", "Spore-Quill Lawn-Rush", "plant", "waterside_aquatic", "groundcover_rush", "Wiry cylindrical emerald quills with corkscrew tips and bronze-black seed-beads.", [0.35, 0.95], [0.50, 1.0], 0.30, 2.0, ["soil", "gravel"], "fspm_vascular", "blade_strap_sedge", 1.6, [0.16, 0.42, 0.20], [0.22, 0.18, 0.14], 0.46, 0.35),

        # Stratum 5: Mosses, Lichens, Slime Molds & Epiphytes (8)
        make_flora("calcifying_drip_moss", "Calcifying Drip-Moss", "moss", "moss_lichen", "bryophyte_crust", "Plush emerald cushions precipitating chalky calcium crusts along creek splash zones.", [0.02, 1.05], [0.46, 1.0], 0.44, 2.0, ["rock", "gravel", "soil"], "surface_colony", "moss_cushion_feathery", 1.6, [0.16, 0.44, 0.16], [0.82, 0.84, 0.78], 0.72, 0.25),
        make_flora("turgor_bladder_lichen", "Turgor Bladder-Lichen", "lichen", "moss_lichen", "epiphyte_lichen", "Foliose gray-olive lichen inflating translucent water blisters during misting.", [0.04, 1.05], [0.40, 0.95], 0.22, 0.0, ["wood", "rock", "soil"], "surface_colony", "lichen_blister_rosette", 1.5, [0.32, 0.38, 0.26], [0.52, 0.56, 0.44], 0.54, 0.45),
        make_flora("beard_skein_epiphyte", "Beard-Skein Epiphyte", "plant", "moss_lichen", "epiphyte_drape", "Hanging greenish-gray fibrous atmospheric curtains with dew-catching cup-bracts.", [0.20, 0.80], [0.55, 1.0], 0.35, 0.0, ["wood", "rock"], "fspm_vascular", "moss_trailing_weft", 2.0, [0.34, 0.42, 0.30], [0.52, 0.56, 0.48], 0.68, 0.20),
        make_flora("tank_cradle_rosette", "Tank-Cradle Rosette", "plant", "terrestrial", "epiphyte_tank", "Aerial rust-and-olive leaf rosette holding a tannin-stained micro-pond.", [0.40, 0.95], [0.35, 0.95], 0.20, 0.0, ["wood", "rock", "soil"], "fspm_vascular", "rosette_cup_succulent", 2.2, [0.36, 0.34, 0.16], [0.54, 0.24, 0.14], 0.36, 0.60),
        make_flora("glass_bead_mist_lichen", "Glass-Bead Mist-Lichen", "lichen", "moss_lichen", "epiphyte_lichen", "Pale-mint crustose thallus sprouting goblet-stalks tipped with scarlet spore beads.", [0.40, 1.0], [0.20, 0.80], 0.12, 0.0, ["rock", "wood"], "surface_colony", "lichen_fruticose_antler", 1.4, [0.48, 0.64, 0.52], [0.78, 0.22, 0.12], 0.50, 0.40),
        make_flora("rust_comb_bark_moss", "Rust-Comb Bark-Moss", "moss", "moss_lichen", "bryophyte_bark", "Feathered copper-and-emerald fronds shingled along vertical trunk drip-lines.", [0.10, 0.65], [0.50, 1.0], 0.30, 0.0, ["wood", "rock"], "surface_colony", "moss_trailing_weft", 1.5, [0.22, 0.40, 0.16], [0.52, 0.28, 0.14], 0.56, 0.35),
        make_flora("siphon_bulb_air_vine", "Siphon-Bulb Air-Vine", "plant", "terrestrial", "epiphyte_vine", "Wiry silver-green runner dotted with swollen translucent teardrop water-bulbs.", [0.30, 0.90], [0.35, 0.90], 0.20, 0.0, ["wood", "rock", "soil"], "thigmotropic_liana", "frond_ribbed_climber", 1.6, [0.36, 0.48, 0.38], [0.62, 0.72, 0.58], 0.32, 0.65),

        # Stratum 6: Fully Aquatic Flora (7)
        make_flora("ribbon_vein_current_weed", "Ribbon-Vein Current-Weed", "plant", "waterside_aquatic", "aquatic_flowing", "Undulating dark-olive translucent ribbons crossed by pale ladder-veins in flowing creeks.", [0.20, 0.90], [0.85, 1.0], 0.75, 16.0, ["water", "gravel", "soil"], "aquatic_vascular", "aquatic_submerged_ribbon", 2.4, [0.22, 0.36, 0.12], [0.56, 0.64, 0.34], 0.28, 0.65),
        make_flora("pebble_clasp_river_pod", "Pebble-Clasp River-Pod", "plant", "waterside_aquatic", "aquatic_flowing", "Dark-plum suction-footed crust-lobes hugging riffle stones with crimson spore-stalks.", [0.25, 0.90], [0.85, 1.0], 0.75, 12.0, ["water", "rock", "gravel"], "aquatic_vascular", "lichen_crustose_patch", 1.6, [0.26, 0.14, 0.22], [0.68, 0.18, 0.22], 0.36, 0.55),
        make_flora("bubble_comb_creek_moss", "Bubble-Comb Creek-Moss", "moss", "waterside_aquatic", "aquatic_flowing", "Feathery submerged emerald plumes accumulating silvery oxygen pearls along frond tips.", [0.20, 0.85], [0.85, 1.0], 0.75, 14.0, ["water", "gravel", "rock"], "aquatic_vascular", "moss_cushion_feathery", 1.8, [0.14, 0.46, 0.22], [0.76, 0.88, 0.86], 0.32, 0.60),
        make_flora("lantern_bladder_wort", "Lantern-Bladder Wort", "plant", "waterside_aquatic", "aquatic_standing", "Fine bronze-green submerged filaments studded with amber ovoid suction bladders.", [0.15, 0.80], [0.85, 1.0], 0.75, 22.0, ["water", "soil"], "aquatic_vascular", "aquatic_submerged_ribbon", 1.8, [0.34, 0.36, 0.16], [0.68, 0.44, 0.14], 0.34, 0.55),
        make_flora("coin_pelt_floating_mat", "Coin-Pelt Floating Mat", "plant", "waterside_aquatic", "aquatic_floating", "Waxy mottled bronze-and-jade scalloped floating coin-leaves with dangling purple water roots.", [0.30, 1.0], [0.85, 1.0], 0.75, 22.0, ["water", "soil"], "aquatic_vascular", "aquatic_floating_pad", 2.0, [0.24, 0.40, 0.18], [0.54, 0.36, 0.18], 0.30, 0.70),
        make_flora("chimney_spore_bog_lotus", "Chimney-Spore Bog-Lotus", "plant", "waterside_aquatic", "aquatic_standing", "Cupped olive-maroon floating pads with a raised central chimney rim.", [0.30, 0.95], [0.85, 1.0], 0.75, 22.0, ["water", "soil"], "aquatic_vascular", "aquatic_floating_pad", 2.6, [0.28, 0.34, 0.16], [0.46, 0.20, 0.18], 0.38, 0.55),
        make_flora("silt_curtain_horn_alga", "Silt-Curtain Horn-Alga", "plant", "waterside_aquatic", "aquatic_standing", "Branching underwater whorls of chalky blue-green translucent needles in mineral pools.", [0.20, 0.85], [0.85, 1.0], 0.75, 20.0, ["water", "soil", "gravel"], "aquatic_vascular", "canopy_needle_tuft", 2.2, [0.24, 0.46, 0.42], [0.58, 0.66, 0.62], 0.40, 0.45),

        # Expanded Shrubs (8)
        make_flora("tiered_pagoda_dogwood", "Tiered Pagoda-Bough", "plant", "woody", "understory_shrub", "Horizontal pagoda-tiered shade shrub with cream-edged jade leaves and crimson drupe clusters.", [0.12, 0.75], [0.38, 0.90], 0.20, 0.0, ["soil", "humus"], "fspm_vascular", "canopy_broadleaf_simple", 3.4, [0.16, 0.34, 0.20], [0.78, 0.82, 0.68], 0.46, 0.38),
        make_flora("wax_lantern_kalmia", "Wax-Lantern Heath-Shrub", "plant", "woody", "understory_shrub", "Gnarled ericaceous shrub hung with fluted porcelain-coral and chartreuse bell-lanterns.", [0.25, 0.90], [0.30, 0.85], 0.18, 0.0, ["soil", "humus", "peat"], "fspm_vascular", "canopy_broadleaf_simple", 3.1, [0.20, 0.36, 0.18], [0.86, 0.56, 0.58], 0.40, 0.48),
        make_flora("copper_scale_tea_bush", "Copper-Scale Tea-Bush", "plant", "woody", "microcanopy_shrub", "Dense twiggy mid-canopy shrub mound with glossy bronze-crimson and olive serrated foliage.", [0.35, 1.0], [0.22, 0.80], 0.14, 0.0, ["soil", "gravel", "humus"], "fspm_vascular", "canopy_broadleaf_simple", 2.7, [0.46, 0.22, 0.14], [0.34, 0.38, 0.18], 0.36, 0.52),
        make_flora("brook_tassel_willowwort", "Brook-Tassel Willowwort", "plant", "woody", "riparian_shrub", "Arching streamside shrub with narrow silver-backed willow blades and hanging chartreuse catkin tassels.", [0.25, 0.95], [0.55, 1.0], 0.38, 1.8, ["soil", "gravel"], "fspm_vascular", "canopy_broadleaf_simple", 3.2, [0.28, 0.44, 0.30], [0.66, 0.72, 0.36], 0.44, 0.40),
        make_flora("fenestrate_rib_aralia", "Fenestrate Rib-Aralia", "plant", "woody", "understory_shrub", "Sculptural cloud-forest shrub bearing broad deeply-lobed palmate emerald leaves on ringed woody canes.", [0.08, 0.65], [0.45, 0.95], 0.26, 0.0, ["soil", "humus"], "fspm_vascular", "canopy_broadleaf_simple", 3.5, [0.14, 0.36, 0.18], [0.32, 0.48, 0.24], 0.48, 0.36),
        make_flora("resin_needle_krummholz", "Resin-Needle Krummholz", "plant", "woody", "microcanopy_shrub", "Wind-sculpted prostrate-to-mounded evergreen needle shrub studded with amber resin cones.", [0.40, 1.0], [0.08, 0.68], 0.05, 0.0, ["rock", "gravel", "soil"], "fspm_vascular", "canopy_needle_tuft", 2.6, [0.18, 0.32, 0.22], [0.58, 0.36, 0.16], 0.42, 0.45),
        make_flora("cinder_plume_bottlebrush", "Cinder-Plume Bottlebrush", "plant", "woody", "microcanopy_shrub", "Multi-stemmed drought-hardy shrub with grey-sage leaves and upright russet-amber bottlebrush flower spikes.", [0.45, 1.0], [0.10, 0.70], 0.06, 0.0, ["soil", "gravel", "rock"], "fspm_vascular", "canopy_needle_tuft", 2.8, [0.30, 0.38, 0.28], [0.78, 0.32, 0.14], 0.54, 0.28),
        make_flora("peat_wing_myrtle", "Peat-Wing Bog-Myrtle", "plant", "woody", "riparian_shrub", "Aromatic cork-winged wetland thicket shrub bearing blue-olive foliage and waxy pearl nutlets.", [0.25, 0.92], [0.58, 1.0], 0.40, 2.2, ["peat", "soil", "gravel"], "fspm_vascular", "canopy_broadleaf_simple", 2.8, [0.24, 0.38, 0.32], [0.72, 0.74, 0.66], 0.46, 0.38),

        # Expanded Mid-Canopy & Micro-Understory Perennials (8)
        make_flora("shuttlecock_plume_fern", "Shuttlecock Plume-Fern", "plant", "terrestrial", "microcanopy_fern", "Vase-shaped crown of arching emerald plumes encircling upright cinnamon spore-fronds.", [0.08, 0.65], [0.42, 0.95], 0.24, 0.4, ["soil", "humus"], "fspm_vascular", "frond_bipinnate_fern", 3.0, [0.20, 0.44, 0.16], [0.48, 0.26, 0.12], 0.46, 0.38),
        make_flora("ribbed_drum_hosta", "Ribbed Drum-Leaf", "plant", "terrestrial", "microcanopy_forb", "Broad overlapping shade mound of deeply corrugated blue-jade and chartreuse-rimmed leaves.", [0.05, 0.55], [0.40, 0.92], 0.22, 0.0, ["soil", "humus"], "fspm_vascular", "canopy_broadleaf_simple", 2.9, [0.16, 0.36, 0.30], [0.54, 0.66, 0.28], 0.42, 0.46),
        make_flora("mottled_parasol_mandrake", "Mottled Parasol-Root", "plant", "terrestrial", "microcanopy_forb", "Clonal woodland umbrella-leaf colony sheltering nodding waxy ivory bells beneath mottled canopies.", [0.04, 0.48], [0.42, 0.92], 0.24, 0.0, ["soil", "humus", "wood"], "fspm_vascular", "forb_bell_inflorescence", 2.6, [0.24, 0.38, 0.18], [0.84, 0.80, 0.68], 0.44, 0.42),
        make_flora("mist_feather_spire_forb", "Mist-Feather Spire-Forb", "plant", "terrestrial", "microcanopy_forb", "Compound bronze-green serrated foliage mound crowned with airy coral-cream feathery panicles.", [0.15, 0.78], [0.45, 0.96], 0.26, 0.5, ["soil", "humus", "gravel"], "fspm_vascular", "forb_bell_inflorescence", 2.7, [0.24, 0.32, 0.16], [0.84, 0.58, 0.52], 0.50, 0.30),
        make_flora("slate_sabre_flag", "Slate-Sabre Creek-Flag", "plant", "waterside_aquatic", "microcanopy_sedge", "Equitant fans of glaucous sword-shaped iris blades and mottled plum-ochre seed capsules.", [0.25, 0.95], [0.60, 1.0], 0.42, 3.5, ["soil", "gravel", "peat"], "fspm_vascular", "blade_strap_sedge", 2.7, [0.24, 0.38, 0.38], [0.48, 0.28, 0.44], 0.44, 0.40),
        make_flora("whorl_plume_mare_tail", "Whorl-Plume Mare's-Tail", "plant", "waterside_aquatic", "microcanopy_fern", "Soft billowy cloud of tiered lime-green whorled horsetail shoots filling damp mid-understory gaps.", [0.18, 0.85], [0.55, 1.0], 0.35, 2.0, ["soil", "gravel", "peat"], "fspm_vascular", "canopy_needle_tuft", 2.6, [0.30, 0.52, 0.22], [0.46, 0.38, 0.20], 0.52, 0.28),
        make_flora("flint_dagger_rosette", "Flint-Dagger Rosette", "plant", "terrestrial", "microcanopy_succulent", "Architectural canyon rosette of rigid glaucous-blue spine-tipped succulent daggers.", [0.50, 1.0], [0.05, 0.55], 0.04, 0.0, ["rock", "gravel", "soil"], "fspm_vascular", "rosette_cup_succulent", 2.5, [0.34, 0.44, 0.44], [0.58, 0.32, 0.22], 0.38, 0.48),
        make_flora("amber_antler_clavaria", "Amber-Antler Coral-Fungus", "fungus", "decomposer", "microcanopy_fungus", "Branching saffron-amber and ivory coral fungus tufts decomposing shaded forest-floor humus.", [0.02, 0.45], [0.45, 0.98], 0.28, 0.0, ["humus", "wood", "soil"], "modular_stalk", "fungus_coral_club", 2.2, [0.84, 0.56, 0.16], [0.88, 0.82, 0.66], 0.42, 0.35),

        # Expanded Dense Groundcover & Soil-Smothering Carpet Species (12)
        make_flora("jade_shamrock_sorrel_mat", "Jade-Shamrock Sorrel-Mat", "plant", "terrestrial", "groundcover_carpet", "Dense woodland shamrock carpet of overlapping emerald-and-burgundy trifoliate leaves with pale bells.", [0.05, 0.65], [0.35, 0.92], 0.18, 0.0, ["soil", "humus"], "fspm_vascular", "rosette_cup_succulent", 2.0, [0.18, 0.44, 0.20], [0.44, 0.18, 0.26], 0.46, 0.36),
        make_flora("creeping_garnet_cotoneaster", "Creeping Garnet-Mat", "plant", "woody", "groundcover_woody_mat", "Prostrate herringbone woody groundcover mat shingled with tiny glossy dark leaves and garnet berries.", [0.30, 1.0], [0.12, 0.78], 0.08, 0.0, ["soil", "gravel", "rock"], "fspm_vascular", "canopy_broadleaf_simple", 2.2, [0.16, 0.28, 0.16], [0.74, 0.18, 0.16], 0.38, 0.52),
        make_flora("peacock_scale_spikemoss", "Peacock-Scale Spikemoss", "moss", "moss_lichen", "groundcover_carpet", "Iridescent blue-emerald feathered spikemoss carpet smothering bare woodland and cloud-forest soil.", [0.04, 0.58], [0.45, 0.98], 0.26, 0.5, ["soil", "humus", "rock"], "fspm_vascular", "moss_trailing_weft", 2.0, [0.12, 0.38, 0.32], [0.24, 0.52, 0.36], 0.40, 0.46),
        make_flora("copper_rim_pennywort_mat", "Copper-Rim Pennywort", "plant", "waterside_aquatic", "groundcover_riparian", "Dense creeping carpet of glossy peltate coin-leaves rimmed in warm copper along damp banks.", [0.15, 0.90], [0.52, 1.0], 0.34, 2.5, ["soil", "gravel", "peat"], "fspm_vascular", "aquatic_floating_pad", 1.9, [0.26, 0.46, 0.20], [0.56, 0.30, 0.16], 0.32, 0.62),
        make_flora("frost_vein_deadnettle_patch", "Frost-Vein Ground-Nettle", "plant", "terrestrial", "groundcover_carpet", "Lush mounded patch of silver-frosted heart leaves and whorled dusky-plum flower hoods.", [0.12, 0.80], [0.28, 0.86], 0.16, 0.0, ["soil", "humus"], "fspm_vascular", "forb_bell_inflorescence", 2.0, [0.38, 0.48, 0.36], [0.52, 0.28, 0.44], 0.54, 0.28),
        make_flora("black_wire_maidenhair_patch", "Black-Wire Maidenhair", "plant", "terrestrial", "groundcover_fern_mat", "Multi-crown patch of delicate fan-shaped chartreuse pinnae floating on glossy black wire stipes.", [0.05, 0.55], [0.45, 0.96], 0.26, 0.4, ["soil", "humus", "rock"], "fspm_vascular", "frond_bipinnate_fern", 2.1, [0.28, 0.50, 0.22], [0.12, 0.10, 0.10], 0.44, 0.40),
        make_flora("sunstone_thyme_cushion", "Sunstone Thyme-Cushion", "plant", "terrestrial", "groundcover_carpet", "Tight aromatic sunlit cushion-carpet of tiny grey-olive leaves dusted with rose-ochre florets.", [0.45, 1.0], [0.06, 0.62], 0.05, 0.0, ["gravel", "rock", "soil"], "fspm_vascular", "moss_cushion_feathery", 2.0, [0.30, 0.38, 0.24], [0.78, 0.52, 0.46], 0.60, 0.22),
        make_flora("velvet_lobelia_trail_mat", "Velvet-Lobe Trail-Mat", "plant", "terrestrial", "groundcover_creeper", "Weaving multi-stolon mat of dark-emerald lobed leaves clothing sloped banks and root bays.", [0.10, 0.75], [0.32, 0.90], 0.18, 0.0, ["soil", "humus", "gravel"], "fspm_vascular", "frond_ribbed_climber", 2.0, [0.16, 0.34, 0.18], [0.36, 0.44, 0.68], 0.42, 0.44),
        make_flora("silver_awn_meadow_sward", "Silver-Awn Meadow-Sward", "plant", "terrestrial", "groundcover_turf", "Wide multi-tussock grassy sward of arching blue-olive fescue blades and pale-silver awns.", [0.40, 1.0], [0.08, 0.72], 0.06, 0.0, ["soil", "gravel", "rock"], "fspm_vascular", "blade_strap_sedge", 2.1, [0.32, 0.44, 0.34], [0.72, 0.68, 0.52], 0.56, 0.22),
        make_flora("ruby_bead_stonecrop_mat", "Ruby-Bead Stonecrop-Mat", "plant", "terrestrial", "groundcover_succulent", "Sprawling succulent stonecrop mat of fleshy lime-and-ruby beaded stems hugging dry soil and rock.", [0.48, 1.0], [0.04, 0.58], 0.04, 0.0, ["rock", "gravel", "soil"], "fspm_vascular", "rosette_cup_succulent", 1.9, [0.38, 0.48, 0.22], [0.68, 0.20, 0.22], 0.34, 0.56),
        make_flora("fen_pearl_cranberry_weave", "Fen-Pearl Bog-Weave", "plant", "waterside_aquatic", "groundcover_riparian", "Wiry wetland vine-mat weaving across damp peat and creek silt with translucent rose-ivory bog pearls.", [0.20, 0.92], [0.58, 1.0], 0.40, 2.5, ["peat", "soil", "gravel"], "fspm_vascular", "frond_ribbed_climber", 2.0, [0.22, 0.36, 0.20], [0.82, 0.58, 0.62], 0.38, 0.50),
        make_flora("emerald_velvet_bolster_moss", "Emerald-Velvet Bolster-Moss", "moss", "moss_lichen", "groundcover_moss_mat", "Broad multi-pillow deep woodland bolster-moss colony bridging shaded forest soil and roots.", [0.04, 0.62], [0.42, 0.98], 0.24, 0.6, ["soil", "humus", "wood", "rock"], "fspm_vascular", "moss_cushion_feathery", 2.1, [0.12, 0.42, 0.14], [0.46, 0.58, 0.24], 0.68, 0.18),

        # Fantastical / Unconventional Oddities (13)
        make_flora("gnarl_loom_drupebrush", "Gnarl-Loom Drupebrush", "plant", "woody", "understory_shrub", "Self-folding gnarled shrub with velvety purple-veined sharply-lobed leaves and gleaming yellow drupes dangling under dusty hairy flowers.", [0.18, 0.88], [0.28, 0.82], 0.16, 0.0, ["soil", "humus"], "fspm_vascular", "canopy_broadleaf_simple", 3.3, [0.24, 0.66, 0.16], [0.96, 0.80, 0.08], 0.86, 0.0, spread_interval_days=16.0, propagules_per_spread=1),
        make_flora("jaw_spindle_candelabra", "Jaw-Spindle Candelabra", "plant", "woody", "understory_shrub", "Angular zig-zagging candelabra shrub with bone-serrated teal sickle leaves and split chalky husks gaping over vermilion seed-stones.", [0.40, 1.0], [0.12, 0.68], 0.08, 0.0, ["soil", "gravel", "rock"], "fspm_vascular", "forb_bell_inflorescence", 3.0, [0.12, 0.25, 0.27], [0.92, 0.22, 0.05], 0.46, 0.32, spread_interval_days=16.0, propagules_per_spread=1),
        make_flora("hook_comb_velvet_fern", "Hook-Comb Spleenfrond", "plant", "terrestrial", "microcanopy_fern", "Hunched shade fern with inward-curled one-sided comb fronds, soot-ochre spore tassels, and glistening lime nectar beads.", [0.04, 0.45], [0.42, 0.95], 0.24, 0.4, ["soil", "humus", "wood"], "fspm_vascular", "frond_bipinnate_fern", 2.7, [0.24, 0.48, 0.28], [0.76, 0.92, 0.24], 0.72, 0.08, spread_interval_days=16.0, propagules_per_spread=1),
        make_flora("goblet_snare_rush", "Goblet-Snare Bogpipe", "plant", "waterside_aquatic", "microcanopy_sedge", "Helical bog-pipes with sulfur-striped basal blades and bristle-fringed hooded goblets housing acid-lime lure beads.", [0.22, 0.92], [0.58, 1.0], 0.38, 3.0, ["soil", "gravel", "peat"], "fspm_vascular", "blade_strap_sedge", 2.6, [0.24, 0.30, 0.16], [0.68, 0.90, 0.14], 0.38, 0.45, spread_interval_days=16.0, propagules_per_spread=1),
        make_flora("velvet_spur_knucklewort", "Velvet-Spur Knucklewort", "plant", "terrestrial", "groundcover_herb", "Velvety plum-charcoal hand-lobed rosette with electric lichen-green veins and elbowed stalks bearing dusty bur-blossoms over violet knuckle-berries.", [0.06, 0.62], [0.32, 0.88], 0.18, 0.0, ["soil", "humus"], "fspm_vascular", "rosette_cup_succulent", 2.1, [0.22, 0.12, 0.24], [0.58, 0.24, 0.78], 0.86, 0.0, spread_interval_days=16.0, propagules_per_spread=1),
        make_flora("strata_pillar_prototaxite", "Strata-Pillar Prototaxite", "fungus", "decomposer", "understory_fungus", "Towering prehistoric cylindrical fungal monolith ringed by stratified ochre-umber growth terraces, weeping amber guttation beads beneath a dusty cratered spore-vent.", [0.03, 0.55], [0.42, 0.96], 0.24, 0.0, ["soil", "humus", "wood"], "modular_stalk", "fungus_coral_club", 3.4, [0.56, 0.42, 0.27], [0.86, 0.42, 0.06], 0.62, 0.18, spread_interval_days=18.0, propagules_per_spread=1),

        # Prehistoric / Primordial Wave (7)
        make_flora("fork_cup_cooksonia", "Fork-Cup Cooksonia", "plant", "waterside_aquatic", "groundcover_riparian", "Leafless Silurian bog-edge tuft of dichotomous Y-forking jade-olive stems tipped with golden-ochre trumpet sporangia.", [0.20, 0.95], [0.56, 1.0], 0.36, 2.5, ["peat", "soil", "gravel"], "fspm_vascular", "blade_strap_sedge", 2.0, [0.28, 0.46, 0.24], [0.84, 0.62, 0.14], 0.42, 0.44, spread_interval_days=16.0, propagules_per_spread=1),
        make_flora("scale_fang_asteroxylon", "Scale-Fang Asteroxylon", "plant", "terrestrial", "microcanopy_fern", "Arching Devonian fleshy club-stems densely shingled in overlapping emerald-olive proto-leaf scales with vermilion-amber kidney sporangia.", [0.05, 0.58], [0.44, 0.96], 0.26, 0.4, ["humus", "soil", "wood"], "fspm_vascular", "frond_bipinnate_fern", 2.6, [0.22, 0.44, 0.20], [0.88, 0.34, 0.08], 0.52, 0.28, spread_interval_days=16.0, propagules_per_spread=1),
        make_flora("whisk_crown_wattieza", "Whisk-Crown Wattieza", "plant", "woody", "understory_shrub", "Towering Devonian bottle-palm monolith with bulbous fluted fibrous trunk and a fountain crown of leafless forked whisk-branchlets.", [0.12, 0.80], [0.34, 0.88], 0.18, 0.0, ["soil", "humus"], "fspm_vascular", "canopy_broadleaf_simple", 3.4, [0.42, 0.34, 0.20], [0.76, 0.56, 0.18], 0.68, 0.14, spread_interval_days=16.0, propagules_per_spread=1),
        make_flora("diamond_pole_sigillaria", "Diamond-Pole Sigillaria", "plant", "woody", "understory_shrub", "Carboniferous scale-tree pole patterned in vertical rows of hexagonal olive leaf-cushions, crowned by a shaggy needle mop-top and pendulous spore cones.", [0.32, 1.0], [0.24, 0.82], 0.14, 0.0, ["soil", "humus", "gravel"], "fspm_vascular", "canopy_broadleaf_simple", 3.4, [0.26, 0.44, 0.18], [0.82, 0.54, 0.16], 0.58, 0.22, spread_interval_days=16.0, propagules_per_spread=1),
        make_flora("corm_club_pleuromeia", "Corm-Club Pleuromeia", "plant", "terrestrial", "microcanopy_forb", "Early Triassic unbranched scar-studded succulent column on a 4-lobed bulbous corm, topped by a stiff strap-leaf collar and oversized pineapple strobilus.", [0.42, 1.0], [0.08, 0.65], 0.06, 0.0, ["soil", "gravel", "rock"], "fspm_vascular", "forb_bell_inflorescence", 2.8, [0.40, 0.44, 0.24], [0.84, 0.46, 0.12], 0.54, 0.24, spread_interval_days=16.0, propagules_per_spread=1),
        make_flora("barrel_cone_cycadeoidea", "Barrel-Cone Cycadeoidea", "plant", "terrestrial", "microcanopy_cycad", "Squat armored Mesozoic barrel-trunk crowned by stiff pinnate fronds with artichoke-like flower cones bursting directly from its sides.", [0.42, 1.0], [0.08, 0.65], 0.06, 0.0, ["soil", "gravel", "rock"], "fspm_vascular", "frond_pinnate_cycad", 2.9, [0.32, 0.26, 0.16], [0.88, 0.24, 0.10], 0.60, 0.18, spread_interval_days=16.0, propagules_per_spread=1),
        make_flora("quilt_frond_charnia", "Quilt-Frond Charnia", "aquatic", "waterside_aquatic", "aquatic_submerged", "Submerged Precambrian Ediacaran zig-zag quilted frond anchored by a discoid holdfast, flanked by flat ribbed oval cushion-discs.", [0.08, 0.85], [0.90, 1.0], 0.85, 18.0, ["water", "soil", "peat", "gravel"], "aquatic_vascular", "aquatic_submerged_ribbon", 2.4, [0.18, 0.44, 0.42], [0.76, 0.56, 0.26], 0.28, 0.62, spread_interval_days=16.0, propagules_per_spread=1),
    ]

    fauna = [
        make_fauna("pebble_back_shredder", "Pebble-Back Shredder", "terrestrial", "litter_shredder", "fauna_shredder", [0.34, 0.30, 0.24], 1.6, 0.55, [0.35, 0.90], [0.05, 0.70], 0.0, 0.45, spores=1),
        make_fauna("glass_edge_aerator", "Glass-Edge Aerator", "terrestrial", "soil_bioturbator", "fauna_burrower", [0.48, 0.40, 0.32], 1.8, 0.35, [0.40, 0.95], [0.0, 0.50], 0.0, 0.20, aero=0.35),
        make_fauna("lichen_fringe_grazer", "Lichen-Fringe Grazer", "terrestrial", "canopy_pruner_courier", "fauna_bark_grazer", [0.38, 0.44, 0.34], 1.5, 0.50, [0.35, 0.95], [0.15, 0.85], 0.0, 0.15, prune=0.25, spores=3),
        make_fauna("spore_mite_courier", "Spore-Mite Courier", "terrestrial", "spore_disperser", "fauna_hopper", [0.56, 0.38, 0.16], 1.1, 0.75, [0.30, 0.95], [0.05, 0.75], 0.0, 0.10, spores=5),
        make_fauna("cup_skimmer_amphipod", "Cup-Skimmer Amphipod", "aquatic", "aquatic_grazer_detritivore", "fauna_aquatic_swimmer", [0.58, 0.62, 0.64], 1.2, 0.85, [0.80, 1.0], [0.05, 0.85], 0.3, 0.30),
        make_fauna("caddis_masonry_shredder", "Caddis-Masonry Shredder", "aquatic", "aquatic_grazer_detritivore", "fauna_aquatic_crawler", [0.32, 0.28, 0.24], 1.7, 0.45, [0.80, 1.0], [0.10, 0.90], 0.3, 0.45),
        make_fauna("snorkel_silt_grazer", "Snorkel-Silt Grazer", "aquatic", "aquatic_grazer_detritivore", "fauna_aquatic_crawler", [0.36, 0.32, 0.22], 1.6, 0.30, [0.80, 1.0], [0.10, 0.85], 0.4, 0.35, aero=0.25),
    ]

    for fl in flora:
        (OUT_DIR / f"flora_{fl['species_id']}.json").write_text(json.dumps(fl, indent=2), encoding="utf-8")
    for fa in fauna:
        (OUT_DIR / f"fauna_{fa['species_id']}.json").write_text(json.dumps(fa, indent=2), encoding="utf-8")

    print(f"Generated {len(flora)} flora + {len(fauna)} fauna JSONs in {OUT_DIR}")


if __name__ == "__main__":
    main()
