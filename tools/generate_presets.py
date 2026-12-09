"""
Generates all 19 distinctive biome preset JSON files under data/presets/ for Vivarium Mk 2.
Uses the new geological & hydrological primitives (terrace, escarpment, pool, stream_path)
alongside hill/ridge/basin so every island has unmistakable elevation tiers, cliffs,
meandering creekbeds, or terraced pools strictly within the 8.0m hex domain (center 30,30).
"""

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PRESETS_DIR = ROOT / "data" / "presets"


def feat_terrace(x, z, r, target_h, steepness=0.22, x2=None, z2=None, outline="round"):
    d = {
        "type": "terrace",
        "x_cm": x,
        "z_cm": z,
        "radius_cm": r,
        "amount_cm": 0.0,
        "target_height_cm": target_h,
        "steepness": steepness,
        "outline": outline,
        "sharp": True,
    }
    if x2 is not None and z2 is not None:
        d["x2_cm"] = x2
        d["z2_cm"] = z2
    return d


def feat_escarpment(x, z, x2, z2, r, target_h, steepness=0.22):
    return {
        "type": "escarpment",
        "x_cm": x,
        "z_cm": z,
        "x2_cm": x2,
        "z2_cm": z2,
        "radius_cm": r,
        "amount_cm": 0.0,
        "target_height_cm": target_h,
        "steepness": steepness,
        "outline": "round",
        "sharp": True,
    }


def feat_pool(x, z, r, bed_h):
    return {
        "type": "pool",
        "x_cm": x,
        "z_cm": z,
        "radius_cm": r,
        "amount_cm": 0.0,
        "bed_height_cm": bed_h,
        "outline": "round",
        "sharp": True,
    }


def feat_stream(points, default_w=2.4):
    return {
        "type": "stream_path",
        "x_cm": points[0][0],
        "z_cm": points[0][1],
        "radius_cm": default_w,
        "amount_cm": 0.0,
        "points": points,
        "outline": "round",
        "sharp": True,
    }


def feat_hill(x, z, r, amt, sharp=False, outline="round"):
    return {
        "type": "hill",
        "x_cm": x,
        "z_cm": z,
        "radius_cm": r,
        "amount_cm": amt,
        "bed_height_cm": None,
        "outline": outline,
        "sharp": sharp,
    }


def spring(x, z, flow=5.5, r=1.8):
    return {"x_cm": x, "z_cm": z, "flow_rate": flow, "radius_cm": r}


def make_preset(
    preset_id,
    name,
    seed,
    base_h,
    relief,
    slope_x,
    slope_z,
    rock_exp,
    water_h,
    mist_freq,
    temp_c,
    features,
    springs=None,
):
    return {
        "preset_id": preset_id,
        "name": name,
        "seed": seed,
        "world_diameter_m": 8.0,
        "enclosure_shape": "hex",
        "base_height_cm": base_h,
        "relief_cm": relief,
        "slope_x": slope_x,
        "slope_z": slope_z,
        "rock_exposure": rock_exp,
        "water_level_cm": water_h,
        "mist_frequency": mist_freq,
        "temperature_base_c": temp_c,
        "features": features,
        "springs": springs or [],
    }


PRESETS = [
    # 1. Terraced Cascades: 3 distinct stepped rock-faced benches + shallow surface plunge pools + spillway notches
    make_preset(
        "cascading_falls",
        "Terraced Cascades",
        319582,
        base_h=6.0,
        relief=0.35,
        slope_x=-0.01,
        slope_z=-0.02,
        rock_exp=0.40,
        water_h=4.6,
        mist_freq=0.55,
        temp_c=19.5,
        features=[
            feat_terrace(18.0, 20.0, 12.5, 13.8, steepness=0.22, x2=25.0, z2=17.0),
            feat_terrace(29.0, 29.0, 11.5, 9.4, steepness=0.22, x2=34.0, z2=26.0),
            feat_pool(20.5, 19.0, 4.0, 13.0),
            feat_pool(31.5, 29.5, 4.2, 8.6),
            feat_pool(41.5, 39.5, 5.4, 3.7),
            feat_stream([
                [20.5, 19.0, 13.1, 1.6],
                [25.5, 23.5, 11.4, 1.7],
                [31.5, 29.5, 8.7, 1.8],
                [36.5, 34.5, 6.6, 1.9],
                [41.5, 39.5, 4.8, 2.0],
                [46.5, 44.0, 3.8, 2.1],
            ]),
        ],
        springs=[spring(19.0, 18.0, flow=9.0, r=2.0)],
    ),
    # 2. Misty Cloud Forest: Two-tier mossy escarpment + shallow surface seepage stream into lower pool
    make_preset(
        "misty_cloud_forest",
        "Misty Cloud Forest",
        412891,
        base_h=6.4,
        relief=0.75,
        slope_x=-0.02,
        slope_z=-0.03,
        rock_exp=0.28,
        water_h=4.6,
        mist_freq=0.75,
        temp_c=18.0,
        features=[
            feat_escarpment(14.0, 34.0, 44.0, 18.0, r=10.5, target_h=13.2, steepness=0.24),
            feat_hill(22.0, 18.0, 8.0, 1.8),
            feat_pool(38.0, 38.0, 5.2, 3.6),
            feat_stream([
                [25.0, 20.0, 12.3, 1.5],
                [29.0, 26.0, 9.8, 1.7],
                [33.5, 32.5, 6.4, 1.8],
                [36.0, 35.5, 4.9, 1.9],
                [38.0, 38.0, 3.7, 2.0],
            ]),
        ],
        springs=[spring(24.5, 19.5, flow=6.5, r=1.8)],
    ),
    # 3. Frostfell Tundra: High weathered-limestone plateau + recessed glacial tarn + scree slope
    make_preset(
        "alpine_tundra",
        "Frostfell Tundra",
        509123,
        base_h=6.4,
        relief=1.05,
        slope_x=-0.04,
        slope_z=-0.05,
        rock_exp=0.42,
        water_h=3.8,
        mist_freq=0.35,
        temp_c=11.0,
        features=[
            feat_terrace(22.0, 22.0, 13.5, 14.6, steepness=0.22, x2=34.0, z2=19.0),
            feat_hill(20.0, 19.0, 7.0, 2.2, sharp=True),
            feat_pool(27.0, 22.5, 4.4, 13.3),
            feat_stream([
                [27.0, 22.5, 13.4, 1.4],
                [30.5, 27.0, 10.6, 1.6],
                [34.5, 32.0, 7.4, 1.7],
                [38.0, 37.0, 5.6, 1.8],
            ]),
        ],
        springs=[spring(26.5, 22.0, flow=2.4, r=1.5)],
    ),
    # 4. Sunstone Canyon: Twin ochre sandstone mesas bisected by a wide sloped canyon gorge
    make_preset(
        "arid_canyon",
        "Sunstone Canyon",
        618442,
        base_h=6.6,
        relief=0.65,
        slope_x=-0.02,
        slope_z=-0.02,
        rock_exp=0.48,
        water_h=3.2,
        mist_freq=0.10,
        temp_c=27.5,
        features=[
            feat_terrace(19.0, 21.0, 10.5, 15.2, steepness=0.20, x2=24.0, z2=18.0),
            feat_terrace(40.0, 36.0, 10.0, 14.4, steepness=0.20, x2=38.0, z2=26.0),
            feat_stream([
                [17.0, 38.0, 5.9, 2.4],
                [24.0, 33.0, 5.5, 2.6],
                [30.0, 29.0, 5.2, 3.0],
                [36.0, 24.0, 5.0, 2.7],
                [44.0, 18.0, 4.9, 2.4],
            ]),
        ],
        springs=[],
    ),
    # 5. Crag & Scree: Dramatic diagonal bedrock escarpment + mid-ledge + shallow runoff gully
    make_preset(
        "steep_rocky_slope",
        "Crag & Scree",
        729104,
        base_h=5.8,
        relief=0.95,
        slope_x=-0.05,
        slope_z=-0.09,
        rock_exp=0.50,
        water_h=3.4,
        mist_freq=0.22,
        temp_c=16.5,
        features=[
            feat_escarpment(14.0, 38.0, 45.0, 18.0, r=12.0, target_h=16.8, steepness=0.20),
            feat_terrace(26.0, 21.0, 8.5, 17.2, steepness=0.20),
            feat_terrace(34.0, 33.0, 7.5, 10.8, steepness=0.24),
            feat_stream([
                [28.0, 22.0, 15.6, 1.4],
                [30.5, 27.0, 12.2, 1.6],
                [33.5, 33.0, 8.8, 1.7],
                [36.0, 39.0, 5.6, 1.8],
            ]),
        ],
        springs=[],
    ),
    # 6. Rocky Rise: Offset stepped rocky tor + lower shoulder + subsidiary hill + seep pool
    make_preset(
        "rocky_rise",
        "Rocky Rise",
        834219,
        base_h=6.6,
        relief=0.80,
        slope_x=-0.02,
        slope_z=-0.03,
        rock_exp=0.40,
        water_h=4.0,
        mist_freq=0.24,
        temp_c=18.5,
        features=[
            feat_terrace(31.5, 29.5, 11.0, 10.4, steepness=0.25, outline="lobed"),
            feat_terrace(24.5, 24.0, 6.8, 14.8, steepness=0.20),
            feat_hill(20.0, 34.0, 6.5, 1.8),
            feat_pool(39.5, 38.5, 4.5, 3.2),
        ],
        springs=[],
    ),
    # 7. Streamside Hollow (default): Elevated back-left bench + gentle meadow + spring-fed shallow creek into terminal pool
    make_preset(
        "default",
        "Streamside Hollow",
        104928,
        base_h=6.2,
        relief=0.55,
        slope_x=-0.02,
        slope_z=-0.03,
        rock_exp=0.22,
        water_h=4.6,
        mist_freq=0.40,
        temp_c=20.0,
        features=[
            feat_terrace(19.5, 21.5, 8.5, 9.6, steepness=0.38, x2=24.0, z2=19.0),
            feat_hill(40.0, 22.0, 8.5, 1.8),
            feat_pool(39.0, 40.0, 5.2, 3.10),
            feat_stream([
                [21.0, 21.0, 8.8, 1.6],
                [25.5, 26.0, 7.1, 1.7],
                [30.5, 31.0, 5.8, 1.8],
                [35.0, 35.5, 4.9, 2.0],
                [39.0, 40.0, 3.9, 2.1],
            ]),
        ],
        springs=[spring(21.0, 21.0, flow=6.5, r=1.8)],
    ),
    # 8. Whispering Creek: Gently sloped island with meandering S-curve creekbed, small natural rises, and shallow flanking gullies
    make_preset(
        "creek",
        "Whispering Creek",
        204811,
        base_h=7.4,
        relief=0.72,
        slope_x=-0.055,
        slope_z=-0.095,
        rock_exp=0.18,
        water_h=4.55,
        mist_freq=0.42,
        temp_c=19.5,
        features=[
            feat_hill(11.0, 14.0, 6.5, 0.95),
            feat_hill(33.0, 14.5, 8.5, 1.35),
            feat_hill(13.5, 34.0, 8.5, 1.25),
            feat_hill(46.0, 38.0, 7.5, 1.15),
            feat_hill(24.0, 48.0, 7.0, 0.90),
            feat_stream([
                [42.0, 15.0, 7.80, 1.3],
                [38.5, 21.5, 7.05, 1.3],
                [36.0, 25.5, 6.65, 1.3],
            ]),
            feat_stream([
                [15.5, 43.0, 6.15, 1.3],
                [24.5, 42.0, 5.75, 1.3],
                [34.5, 42.5, 5.35, 1.3],
            ]),
            feat_stream([
                [20.1, 10.8, 8.35, 1.5],
                [15.0, 20.7, 7.65, 1.6],
                [24.0, 23.7, 7.15, 1.6],
                [34.2, 24.8, 6.70, 1.7],
                [39.6, 27.9, 6.30, 1.8],
                [35.1, 36.8, 5.75, 1.8],
                [34.8, 42.4, 5.30, 1.8],
                [39.9, 45.1, 4.95, 1.8],
                [38.5, 52.1, 4.55, 1.9],
                [43.0, 55.7, 4.25, 2.0],
            ]),
        ],
        springs=[spring(20.1, 10.8, flow=8.5, r=1.8)],
    ),
    # 9. Twin Meadows Creek (oxbow_creek): Raised bluff behind creek + sweeping shallow surface creek + cutoff oxbow pond
    make_preset(
        "oxbow_creek",
        "Twin Meadows Creek",
        308415,
        base_h=5.8,
        relief=0.35,
        slope_x=-0.01,
        slope_z=-0.02,
        rock_exp=0.18,
        water_h=4.6,
        mist_freq=0.45,
        temp_c=20.0,
        features=[
            feat_terrace(16.5, 17.5, 7.5, 9.6, steepness=0.28),
            feat_stream([
                [20.5, 22.5, 5.4, 1.7],
                [26.0, 24.0, 5.1, 1.8],
                [33.0, 27.0, 4.8, 1.9],
                [31.0, 34.0, 4.6, 2.0],
                [24.0, 37.0, 4.4, 2.0],
                [29.0, 42.5, 4.2, 2.1],
                [38.0, 43.0, 3.9, 2.2],
            ]),
            feat_pool(40.0, 27.0, 4.0, 4.0),
            feat_pool(42.5, 31.5, 3.6, 4.0),
        ],
        springs=[
            spring(20.5, 22.5, flow=7.2, r=1.8),
            spring(41.0, 29.0, flow=1.8, r=1.5),
        ],
    ),
    # 10. Springbraid Hollow: Sloped gravel fan with 2 headwater springs feeding shallow surface braided rills
    make_preset(
        "braided_springs",
        "Springbraid Hollow",
        409172,
        base_h=6.1,
        relief=0.30,
        slope_x=0.0,
        slope_z=-0.06,
        rock_exp=0.22,
        water_h=4.6,
        mist_freq=0.48,
        temp_c=19.0,
        features=[
            feat_terrace(30.0, 17.5, 11.5, 9.6, steepness=0.28),
            feat_hill(30.0, 31.0, 4.5, 1.3),
            feat_stream([
                [24.0, 18.0, 8.9, 1.4],
                [22.5, 26.0, 7.2, 1.6],
                [25.5, 34.0, 5.5, 1.7],
                [30.0, 41.0, 4.0, 1.9],
            ]),
            feat_stream([
                [36.0, 18.0, 8.9, 1.4],
                [37.5, 26.0, 7.2, 1.6],
                [34.5, 34.0, 5.5, 1.7],
                [30.0, 41.0, 4.0, 1.9],
            ]),
            feat_pool(30.0, 41.5, 4.6, 3.6),
        ],
        springs=[
            spring(24.0, 18.0, flow=6.2, r=1.7),
            spring(36.0, 18.0, flow=6.2, r=1.7),
        ],
    ),
    # 11. Winding Pools: Gentle stepped grade with 4 shallow surface pools linked by narrow surface spillways
    make_preset(
        "winding_pools",
        "Winding Pools",
        512904,
        base_h=6.2,
        relief=0.30,
        slope_x=-0.01,
        slope_z=-0.05,
        rock_exp=0.25,
        water_h=4.6,
        mist_freq=0.46,
        temp_c=19.5,
        features=[
            feat_terrace(21.0, 19.0, 8.5, 9.6, steepness=0.28),
            feat_pool(21.5, 19.5, 3.4, 8.8),
            feat_pool(28.5, 25.5, 3.6, 7.2),
            feat_pool(33.5, 33.0, 3.8, 5.6),
            feat_pool(39.0, 40.0, 4.4, 3.7),
            feat_stream([
                [21.5, 19.5, 8.8, 1.4],
                [28.5, 25.5, 7.2, 1.5],
                [33.5, 33.0, 5.6, 1.6],
                [39.0, 40.0, 3.7, 1.8],
            ]),
        ],
        springs=[spring(21.0, 19.0, flow=8.0, r=1.8)],
    ),
    # 12. Sunken Caldera (isolated_pond): Organic rocky caldera rim encircling a central pool
    make_preset(
        "isolated_pond",
        "Sunken Caldera",
        619331,
        base_h=7.4,
        relief=0.70,
        slope_x=0.0,
        slope_z=-0.02,
        rock_exp=0.38,
        water_h=5.2,
        mist_freq=0.50,
        temp_c=19.0,
        features=[
            feat_terrace(30.0, 30.0, 19.5, 13.8, steepness=0.25, outline="lobed"),
            feat_hill(20.0, 20.0, 6.5, 2.2, sharp=True),
            feat_hill(40.0, 22.0, 6.0, 1.8, sharp=True),
            feat_pool(30.0, 30.5, 10.5, 3.0),
        ],
        springs=[],
    ),
    # 13. Cobalt Inlet (deep_inlet): Asymmetric rocky headlands framing a gently curving cove
    make_preset(
        "deep_inlet",
        "Cobalt Inlet",
        710482,
        base_h=7.2,
        relief=0.65,
        slope_x=0.0,
        slope_z=-0.04,
        rock_exp=0.36,
        water_h=5.4,
        mist_freq=0.45,
        temp_c=18.5,
        features=[
            feat_terrace(19.0, 28.0, 9.0, 13.6, steepness=0.22, x2=21.0, z2=36.0),
            feat_terrace(41.0, 27.0, 9.0, 12.8, steepness=0.22, x2=39.0, z2=36.0),
            feat_stream([
                [29.0, 19.0, 4.6, 2.4],
                [31.0, 28.0, 3.4, 3.2],
                [29.5, 38.0, 3.0, 3.8],
                [30.5, 45.0, 3.0, 4.2],
            ]),
            feat_pool(30.0, 34.0, 6.5, 3.0),
        ],
        springs=[],
    ),
    # 14. Siltstone Delta (estuary_delta): Elevated back bench feeding 3 shallow surface distributaries onto a low silt flat
    make_preset(
        "estuary_delta",
        "Siltstone Delta",
        812774,
        base_h=5.3,
        relief=0.35,
        slope_x=0.0,
        slope_z=-0.05,
        rock_exp=0.16,
        water_h=4.8,
        mist_freq=0.42,
        temp_c=21.0,
        features=[
            feat_terrace(30.0, 18.0, 10.5, 9.8, steepness=0.26),
            feat_stream([
                [30.0, 19.0, 9.0, 1.6],
                [30.0, 26.0, 6.2, 2.0],
                [23.0, 35.0, 4.4, 1.7],
                [19.0, 42.0, 4.0, 1.8],
            ]),
            feat_stream([
                [30.0, 26.0, 6.2, 2.0],
                [30.0, 35.0, 4.4, 1.8],
                [30.0, 44.0, 4.0, 1.9],
            ]),
            feat_stream([
                [30.0, 26.0, 6.2, 2.0],
                [37.0, 35.0, 4.4, 1.7],
                [41.0, 42.0, 4.0, 1.8],
            ]),
        ],
        springs=[spring(30.0, 19.0, flow=7.5, r=1.9)],
    ),
    # 15. Fernwood Vernal Hollow: Rolling forest floor + mossy back ridge + 3 shallow vernal pools
    make_preset(
        "woodland_vernal_pools",
        "Fernwood Vernal Hollow",
        918205,
        base_h=6.4,
        relief=0.80,
        slope_x=0.01,
        slope_z=-0.04,
        rock_exp=0.20,
        water_h=4.6,
        mist_freq=0.52,
        temp_c=19.0,
        features=[
            feat_terrace(24.0, 19.0, 9.5, 10.2, steepness=0.30),
            feat_hill(39.0, 25.0, 7.5, 2.2),
            feat_pool(22.0, 33.0, 4.2, 5.6),
            feat_pool(33.5, 31.0, 4.6, 5.2),
            feat_pool(37.5, 40.5, 4.4, 3.7),
        ],
        springs=[
            spring(22.0, 33.0, flow=1.5, r=1.4),
            spring(33.5, 31.0, flow=1.5, r=1.4),
        ],
    ),
    # 16. Mossveil Bayou: Terrain sitting right near the water table with mossy hummocks and shallow channels
    make_preset(
        "bayou_marsh",
        "Mossveil Bayou",
        119402,
        base_h=5.2,
        relief=0.40,
        slope_x=-0.005,
        slope_z=-0.01,
        rock_exp=0.06,
        water_h=5.0,
        mist_freq=0.65,
        temp_c=23.0,
        features=[
            feat_hill(20.0, 22.0, 5.8, 2.8),
            feat_hill(38.0, 23.0, 5.5, 2.4),
            feat_hill(22.0, 38.0, 5.2, 2.2),
            feat_hill(40.0, 37.0, 5.6, 2.6),
            feat_pool(30.0, 30.0, 6.0, 4.1),
            feat_stream([
                [18.0, 30.0, 4.3, 1.9],
                [30.0, 30.0, 4.1, 2.4],
                [42.0, 31.0, 4.3, 1.9],
            ]),
        ],
        springs=[],
    ),
    # 17. Blackwater Fen: Low bog flats near the water table + low peat bank + 3 shallow bog pools
    make_preset(
        "peat_fen",
        "Blackwater Fen",
        228519,
        base_h=5.4,
        relief=0.40,
        slope_x=-0.01,
        slope_z=-0.01,
        rock_exp=0.08,
        water_h=5.0,
        mist_freq=0.58,
        temp_c=16.0,
        features=[
            feat_terrace(21.0, 21.0, 8.5, 8.2, steepness=0.34),
            feat_pool(32.0, 24.0, 4.0, 4.2),
            feat_pool(25.0, 35.0, 4.6, 4.2),
            feat_pool(38.0, 37.0, 4.3, 4.3),
            feat_stream([
                [32.0, 24.0, 4.3, 1.5],
                [30.0, 31.0, 4.4, 1.6],
                [25.0, 35.0, 4.3, 1.7],
                [38.0, 37.0, 4.4, 1.8],
            ]),
        ],
        springs=[],
    ),
    # 18. Lowland Marsh: Main terrain right at the water table with low sedge islets & shallow winding channel
    make_preset(
        "permanent_marsh",
        "Lowland Marsh",
        339104,
        base_h=5.1,
        relief=0.30,
        slope_x=0.0,
        slope_z=0.0,
        rock_exp=0.08,
        water_h=5.0,
        mist_freq=0.55,
        temp_c=21.0,
        features=[
            feat_hill(21.0, 23.0, 5.2, 2.3),
            feat_hill(37.0, 24.0, 5.0, 1.8),
            feat_hill(29.0, 39.0, 5.4, 2.1),
            feat_stream([
                [17.0, 31.0, 4.2, 2.0],
                [28.0, 29.0, 4.1, 2.3],
                [35.0, 33.0, 4.1, 2.4],
                [44.0, 30.0, 4.2, 2.0],
            ]),
        ],
        springs=[],
    ),
    # 19. Pebble Shoreline: Rocky back bluff stepping down to a low gravel beach right at the water table
    make_preset(
        "shoreline",
        "Pebble Shoreline",
        447820,
        base_h=5.6,
        relief=0.50,
        slope_x=-0.015,
        slope_z=-0.045,
        rock_exp=0.26,
        water_h=5.0,
        mist_freq=0.38,
        temp_c=19.5,
        features=[
            feat_escarpment(14.0, 26.0, 46.0, 22.0, r=9.5, target_h=11.2, steepness=0.24),
            feat_pool(31.0, 40.0, 10.5, 3.9),
        ],
        springs=[],
    ),
]


def main():
    PRESETS_DIR.mkdir(parents=True, exist_ok=True)
    for p in PRESETS:
        out_path = PRESETS_DIR / f"{p['preset_id']}.json"
        out_path.write_text(json.dumps(p, indent=2) + "\n", encoding="utf-8")
    print(f"Generated {len(PRESETS)} presets in {PRESETS_DIR}")


if __name__ == "__main__":
    main()
