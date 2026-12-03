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
):
    return {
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
            "max_rate_mm_per_day": 6.8 if growth_mode == "thigmotropic_liana" else 4.2,
            "pipe_exponent": 2.15,
            "lignification_days": 8.0,
            "phototropism_weight": 0.55,
            "thigmotropism_weight": 0.85 if growth_mode == "thigmotropic_liana" else 0.15,
            "mineral_crust_rate": 0.25 if sid == "calcifying_drip_moss" else 0.0,
            "apical_dominance": 0.65,
            "branch_probability": 0.48 if growth_mode == "thigmotropic_liana" else 0.35,
            "internode_length_cm": 1.1 if growth_mode == "thigmotropic_liana" else 1.6,
            "light_compensation_point": par_rng[0] * 0.8,
            "crowding_limit": 2.6,
            "spread_interval_days": 9.0,
            "spread_radius_cm": 8.5,
            "propagules_per_spread": 2,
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
        make_flora("calcifying_drip_moss", "Calcifying Drip-Moss", "moss", "moss_lichen", "bryophyte_crust", "Plush emerald cushions precipitating chalky calcium crusts along creek splash zones.", [0.15, 0.85], [0.65, 1.0], 0.45, 2.0, ["rock", "gravel", "soil"], "surface_colony", "moss_cushion_feathery", 1.6, [0.16, 0.44, 0.16], [0.82, 0.84, 0.78], 0.72, 0.25),
        make_flora("turgor_bladder_lichen", "Turgor Bladder-Lichen", "lichen", "moss_lichen", "epiphyte_lichen", "Foliose gray-olive lichen inflating translucent water blisters during misting.", [0.08, 0.65], [0.40, 0.95], 0.22, 0.0, ["wood", "rock", "soil"], "surface_colony", "lichen_blister_rosette", 1.5, [0.32, 0.38, 0.26], [0.52, 0.56, 0.44], 0.54, 0.45),
        make_flora("beard_skein_epiphyte", "Beard-Skein Epiphyte", "plant", "moss_lichen", "epiphyte_drape", "Hanging greenish-gray fibrous atmospheric curtains with dew-catching cup-bracts.", [0.20, 0.80], [0.55, 1.0], 0.35, 0.0, ["wood", "rock"], "fspm_vascular", "moss_trailing_weft", 2.0, [0.34, 0.42, 0.30], [0.52, 0.56, 0.48], 0.68, 0.20),
        make_flora("tank_cradle_rosette", "Tank-Cradle Rosette", "plant", "terrestrial", "epiphyte_tank", "Aerial rust-and-olive leaf rosette holding a tannin-stained micro-pond.", [0.40, 0.95], [0.35, 0.95], 0.20, 0.0, ["wood", "rock", "soil"], "fspm_vascular", "rosette_cup_succulent", 2.2, [0.36, 0.34, 0.16], [0.54, 0.24, 0.14], 0.36, 0.60),
        make_flora("pulsing_mycelial_vein_slime", "Pulsing Mycelial Vein-Slime", "slime", "decomposer", "slime_mold", "Slowly pulsing amber-ochre plasmodial protoplasmic web foraging fallen litter.", [0.0, 0.50], [0.55, 1.0], 0.38, 4.0, ["soil", "wood", "humus"], "physarum_network", "lichen_crustose_patch", 1.6, [0.68, 0.42, 0.08], [0.85, 0.58, 0.14], 0.16, 0.85),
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
