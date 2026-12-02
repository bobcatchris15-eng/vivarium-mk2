import glob
import json
from pathlib import Path

MK1_CONTENT = Path(r"E:\Vivarium\game\content")
ROOT = Path(__file__).resolve().parent.parent
OUT_PRESETS = ROOT / "data" / "presets"
OUT_SPECIES = ROOT / "data" / "species"
OUT_PRESETS.mkdir(parents=True, exist_ok=True)
OUT_SPECIES.mkdir(parents=True, exist_ok=True)

ORGAN_FAMILIES = [
    "frond_ribbed_climber",
    "frond_bipinnate_fern",
    "blade_strap_sedge",
    "rosette_cup_succulent",
    "canopy_broadleaf_simple",
    "canopy_needle_tuft",
    "aquatic_submerged_ribbon",
    "aquatic_floating_pad",
    "forb_bell_inflorescence",
    "moss_cushion_feathery",
    "moss_trailing_weft",
    "lichen_blister_rosette",
    "lichen_fruticose_antler",
    "lichen_crustose_patch",
    "fungus_pitcher_urn",
    "fungus_shelf_bracket",
    "fungus_cap_parasol",
    "fungus_coral_club",
]


def map_flora_organ_family(d: dict) -> str:
    arch = (d.get("archetype") or "plant").lower()
    pg = (d.get("placementGroup") or "").lower()
    vis = d.get("visual") or {}
    shape = (vis.get("shape") or "").lower()
    desc = (d.get("description") or "").lower() + " " + (d.get("role") or "").lower()
    tags = " ".join(d.get("tags") or []).lower()
    hab = d.get("habitat") or {}
    max_wd = float(hab.get("maxWaterDepth", 0) or 0)

    if arch == "moss":
        if "trail" in shape or "weft" in shape or "hang" in desc or "drap" in desc or "mat" in shape:
            return "moss_trailing_weft"
        return "moss_cushion_feathery"

    if arch == "lichen":
        if "crust" in shape or "crust" in d.get("id", ""):
            return "lichen_crustose_patch"
        if "frutic" in shape or "antler" in shape or "beard" in shape or "branch" in desc or "fingers" in d.get("id", ""):
            return "lichen_fruticose_antler"
        return "lichen_blister_rosette"

    if arch == "fungus":
        if "bracket" in shape or "fan" in shape or "shelf" in desc:
            return "fungus_shelf_bracket"
        if "coral" in shape or "club" in shape or "candle" in d.get("id", ""):
            return "fungus_coral_club"
        if "cup" in shape or "urn" in shape or "pitcher" in desc:
            return "fungus_pitcher_urn"
        return "fungus_cap_parasol"

    # Vascular plants (90)
    if pg == "waterside_aquatic" or max_wd > 0.05:
        if "float" in shape or "pad" in shape or "bead" in d.get("id", "") or "coin" in d.get("id", ""):
            return "aquatic_floating_pad"
        if "submerg" in desc or "ribbon" in shape or "pondweed" in shape or max_wd >= 0.35:
            return "aquatic_submerged_ribbon"
        if "reed" in shape or "rush" in shape or "sedge" in shape or "blade" in shape or "grass" in shape:
            return "blade_strap_sedge"

    if "fern" in shape or "bracken" in shape or "frond" in desc:
        return "frond_bipinnate_fern"
    if "vine" in shape or "climb" in desc or "creeping" in shape or "runner" in shape or "strangler" in d.get("id", ""):
        return "frond_ribbed_climber"
    if "needle" in shape or "spike" in shape or "heath" in shape or "needle" in d.get("id", ""):
        return "canopy_needle_tuft"
    if "rosette" in shape or "succulent" in shape or "sundew" in d.get("id", "") or "cup" in shape:
        return "rosette_cup_succulent"
    if "reed" in shape or "grass" in shape or "sedge" in shape or "tuft" in shape or "quill" in d.get("id", ""):
        return "blade_strap_sedge"
    if "bell" in shape or "flower" in shape or "forb" in shape or "spike" in desc or "blossom" in desc:
        return "forb_bell_inflorescence"
    if pg == "woody" or "shrub" in shape or "tree" in shape or "sapling" in shape or "bole" in d.get("id", ""):
        return "canopy_broadleaf_simple"

    return "forb_bell_inflorescence" if float(vis.get("height", 0.3)) < 0.35 else "canopy_broadleaf_simple"


def convert_flora():
    files = sorted(glob.glob(str(MK1_CONTENT / "flora" / "*.json")))
    count = 0
    for fp in files:
        d = json.loads(Path(fp).read_text(encoding="utf-8-sig"))
        fid = d["id"]
        arch = d.get("archetype", "plant")
        pg = d.get("placementGroup", "terrestrial")
        hab = d.get("habitat", {})
        gr = d.get("growth", {})
        sp = d.get("spread", {})
        comp = d.get("competition", {})
        vis = d.get("visual", {})
        leaf = vis.get("leaf", {})
        thick = leaf.get("thickness_mm", {})
        rough = leaf.get("roughness", {})

        family = map_flora_organ_family(d)
        moist_opt = float(hab.get("moisture", {}).get("optimum", 0.55))
        moist_tol = float(hab.get("moisture", {}).get("tolerance", 0.3))
        light_opt = float(hab.get("light", {}).get("optimum", 0.6))
        light_tol = float(hab.get("light", {}).get("tolerance", 0.3))

        growth_mode = "surface_colony" if arch in ("moss", "lichen") else ("modular_stalk" if arch == "fungus" else "fspm_vascular")
        if family in ("aquatic_submerged_ribbon", "aquatic_floating_pad"):
            growth_mode = "aquatic_vascular"

        h_m = float(vis.get("height", 0.35))
        scale_cm = max(1.4, min(9.5, h_m * 11.0))
        internode_cm = max(0.7, min(3.2, h_m * 3.8))

        out = {
            "species_id": fid,
            "display_name": d.get("name", fid),
            "archetype": arch,
            "placement_group": pg,
            "guild": f"{arch}_{pg}",
            "role": d.get("role", ""),
            "niche_envelope": {
                "par_light_range": [round(max(0.0, light_opt - light_tol), 3), round(min(1.2, light_opt + light_tol), 3)],
                "moisture_range": [round(max(0.05, moist_opt - moist_tol), 3), round(min(1.0, moist_opt + moist_tol), 3)],
                "hard_min_moisture": float(hab.get("hardMinMoisture", 0.10) or 0.10),
                "max_water_depth_cm": round(float(hab.get("maxWaterDepth", 0.0) or 0.0) * 40.0, 2),
                "min_suitability": float(hab.get("minSuitability", 0.15) or 0.15),
                "temp_c_range": [10.0, 30.0],
                "substrate_affinity": list((hab.get("substrates") or {"soil": 1.0}).keys()),
                "refuse_substrates": hab.get("refuseSubstrates") or [],
            },
            "morphogenesis": {
                "growth_mode": growth_mode,
                "max_rate_mm_per_day": round(max(1.2, float(gr.get("ratePerDay", 0.2)) * 18.0), 2),
                "pipe_exponent": 2.25 if pg == "woody" else 2.05,
                "lignification_days": 14.0 if pg == "woody" else (4.0 if arch == "plant" else 0.0),
                "phototropism_weight": 0.65 if arch == "plant" else 0.25,
                "thigmotropism_weight": 0.80 if family == "frond_ribbed_climber" else 0.25,
                "mineral_crust_rate": 0.12 if arch in ("moss", "lichen") else 0.0,
                "apical_dominance": 0.62 if pg == "woody" else 0.78,
                "branch_probability": 0.44 if pg == "woody" else (0.28 if arch == "plant" else 0.12),
                "internode_length_cm": round(internode_cm, 2),
                "light_compensation_point": round(max(0.02, light_opt - light_tol * 0.9), 3),
                "crowding_limit": float(comp.get("crowdingLimit", 2.0)),
                "spread_interval_days": float(sp.get("intervalDays", 12.0)),
                "spread_radius_cm": round(float(sp.get("radius", 1.2)) * 12.0, 2),
                "propagules_per_spread": int(sp.get("propagules", 2)),
            },
            "organs": {
                "archetype_id": family,
                "archetype_mesh": f"organs/{family}.glb",
                "morph_stages": ["bud", "unfurl", "mature", "senescent"],
                "lifespan_days": float(gr.get("lifespanDays", 90.0)),
                "organ_scale_cm": round(scale_cm, 2),
                "litter_n_ratio": 0.05 if arch == "plant" else (0.08 if arch == "fungus" else 0.03),
                "litter_ca_ratio": 0.12 if arch in ("moss", "lichen") else 0.04,
            },
            "optical": {
                "color": vis.get("color", [0.22, 0.42, 0.16]),
                "color2": vis.get("color2", [0.46, 0.34, 0.14]),
                "color_variance": float(vis.get("colorVariance", 0.07)),
                "cab": float(leaf.get("cab", 45.0)),
                "car": float(leaf.get("car", 9.0)),
                "thickness_lamina_mm": float(thick.get("lamina", 0.18)),
                "roughness_front": float(rough.get("front", 0.45)),
                "roughness_wax": float(rough.get("wax", 0.25)),
                "clearcoat": 0.72 if family in ("frond_ribbed_climber", "rosette_cup_succulent", "aquatic_floating_pad") else 0.35,
                "trichome": 0.68 if arch == "moss" else 0.15,
            },
        }
        (OUT_SPECIES / f"flora_{fid}.json").write_text(json.dumps(out, indent=2), encoding="utf-8")
        count += 1
    print(f"Generated {count} flora species JSONs.")


def map_fauna_mesh(d: dict) -> str:
    guild = (d.get("guild") or "").lower()
    fid = d["id"].lower()
    desc = (d.get("description") or "").lower()
    if guild == "flying_grazer_scavenger":
        return "fauna_flier"
    if guild == "aquatic_grazer_detritivore":
        return "fauna_aquatic_swimmer" if ("swim" in desc or "fin" in fid or "swimmer" in fid) else "fauna_aquatic_crawler"
    if guild == "predator":
        return "fauna_predator"
    if "burrow" in desc or "soil" in desc or "loam" in fid:
        return "fauna_burrower"
    if "hop" in fid or "hop" in desc:
        return "fauna_hopper"
    if "bark" in desc or "climb" in desc or "lichen" in desc:
        return "fauna_bark_grazer"
    return "fauna_shredder"


def convert_fauna():
    files = sorted(glob.glob(str(MK1_CONTENT / "fauna" / "*.json")))
    count = 0
    for fp in files:
        d = json.loads(Path(fp).read_text(encoding="utf-8-sig"))
        fid = d["id"]
        if "guardian" in fid.lower():
            continue
        guild = d.get("guild", "terrestrial_grazer_detritivore")
        medium = d.get("medium", "terrestrial")
        hab = d.get("habitat", {})
        mov = d.get("movement", {})
        body = d.get("body", {})
        vis = d.get("visual", {})
        mesh_id = map_fauna_mesh(d)

        size_mid = (float(body.get("sizeMin", 0.015)) + float(body.get("sizeMax", 0.025))) * 0.5
        scale_cm = max(1.0, min(3.2, size_mid * 80.0 * float(body.get("visualScale", 1.0)) * 0.65))
        speed_cm_s = max(0.35, min(3.5, float(mov.get("speedPerHour", 0.8)) * 0.9))

        out = {
            "species_id": fid,
            "display_name": d.get("name", fid),
            "medium": medium,
            "utility_class": guild,
            "archetype_mesh": f"fauna/{mesh_id}.glb",
            "mesh_id": mesh_id,
            "color": vis.get("color", [0.32, 0.28, 0.22]),
            "body_scale_cm": round(scale_cm, 2),
            "speed_cm_per_sec": round(speed_cm_s, 2),
            "preferred_moisture": [0.85, 1.0] if medium == "aquatic" else [0.40, 0.92],
            "preferred_par": [0.0, 0.85],
            "min_water_depth_cm": round(float(hab.get("minWaterDepth", 0.0) or 0.0) * 40.0, 2),
            "hunger_rate_per_day": 0.30,
            "litter_shred_rate_per_day": 0.45 if guild == "terrestrial_grazer_detritivore" else 0.15,
            "n_release_efficiency": 0.78,
            "aeration_boost": 0.25 if mesh_id == "fauna_burrower" else 0.03,
            "prune_rate_per_day": 0.18 if mesh_id in ("fauna_bark_grazer", "fauna_hopper") else 0.0,
            "spore_carry_capacity": 4 if guild == "flying_grazer_scavenger" else (2 if guild == "terrestrial_grazer_detritivore" else 0),
        }
        (OUT_SPECIES / f"fauna_{fid}.json").write_text(json.dumps(out, indent=2), encoding="utf-8")
        count += 1
    print(f"Generated {count} non-guardian fauna species JSONs.")


def convert_presets():
    files = sorted(glob.glob(str(MK1_CONTENT / "presets" / "*.json")))
    count = 0
    for fp in files:
        d = json.loads(Path(fp).read_text(encoding="utf-8-sig"))
        pid = d["id"]
        ter = d.get("terrain", {})
        water = d.get("water", {})
        atm = d.get("atmosphere", d.get("climate", {}))
        diam_m = float(d.get("diameter", 4.0))

        # Normalize features into 0..60 cm simulation space while storing true world diameter
        half = diam_m * 0.5
        features = []
        for f in ter.get("features", []):
            fx = ((float(f.get("x", 0.0)) + half) / diam_m) * 60.0
            fz = ((float(f.get("z", 0.0)) + half) / diam_m) * 60.0
            fr = (float(f.get("radius", 0.8)) / diam_m) * 60.0
            features.append({
                "type": f.get("type", "hill"),
                "x_cm": round(fx, 2),
                "z_cm": round(fz, 2),
                "radius_cm": round(max(2.0, fr), 2),
                "amount_cm": round(float(f.get("amount", 0.3)) * 5.5, 2),
                "bed_height_cm": round((float(f.get("bedHeight", 0.0)) + 1.0) * 4.5, 2) if "bedHeight" in f else None,
                "outline": f.get("basinOutline", "round"),
                "sharp": bool(f.get("sharp", False)),
            })

        out = {
            "preset_id": pid,
            "name": d.get("name", pid),
            "seed": int(d.get("seed", 100000)),
            "world_diameter_m": diam_m,
            "enclosure_shape": "hex" if diam_m >= 5.0 else "square",
            "base_height_cm": round(6.5 + float(ter.get("baseHeight", 0.5)) * 3.5, 2),
            "relief_cm": round(float(ter.get("relief", 0.25)) * 6.0, 2),
            "slope_x": float(ter.get("slopeX", 0.0)),
            "slope_z": float(ter.get("slopeZ", 0.0)),
            "rock_exposure": float(ter.get("rockExposure", 0.12)),
            "water_level_cm": round(4.4 + float(water.get("level", 0.0)) * 3.0, 2),
            "mist_frequency": float(atm.get("mist", 0.4)) if isinstance(atm, dict) else 0.4,
            "temperature_base_c": 14.0 if "tundra" in pid else (25.5 if "arid" in pid else 20.0),
            "features": features,
        }
        (OUT_PRESETS / f"{pid}.json").write_text(json.dumps(out, indent=2), encoding="utf-8")
        count += 1
    print(f"Generated {count} biome preset JSONs.")


if __name__ == "__main__":
    convert_presets()
    convert_flora()
    convert_fauna()
