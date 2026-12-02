# Vivarium Mk 2 — Full-Scale Expansion Build Plan

**Document Role:** Engineering roadmap to scale Vivarium Mk 2 from its 5-flora / 3-fauna / `0.6 m` prototype to the full ecological, spatial, and visual scale of `E:\Vivarium` (Mk 1) — **without Guardian animals** and **without Mk 1's per-species procedural mesh C# bloat**.

---

## 1. Executive Summary & Architectural Mandate

### 1.1 Scale Comparison (`E:\Vivarium` Mk 1 vs. Mk 2 Prototype vs. Mk 2 Full Target)

| Dimension | Mk 1 (`E:\Vivarium`) | Mk 2 Prototype (Current) | Mk 2 Full Target |
| :--- | :--- | :--- | :--- |
| **Enclosure Scale** | Up to `8.0 m` diameter (`0.25 m` cells), circular/hex | `0.60 × 0.60 × 0.45 m` (`64×16×64` voxels) | Variable `0.6 m` macro to `8.0 m` multi-terrace (`128×24×128` adaptive grid) |
| **Biome Presets** | **19** named presets | 1 default creek hollow | **19** full parametric presets (wetlands, cascades, inlets, cloud forest, tundra, canyon) |
| **Flora Species** | **125** (`90` plant, `14` moss, `14` fungus, `7` lichen) | 5 starter species | **125+** data-driven JSON species across all 5 placement groups |
| **Fauna Species** | **17** utility/trophic fauna + Guardians | 3 utility fauna | **17** non-guardian fauna across 4 trophic guilds (**0 Guardians**) |
| **Flora Rendering** | 97 `Geometry/` + 71 `Repr/` per-species C# builders | 4 Blender 5.2 VAT organ families | **18** Blender 5.2 4-stage VAT organ families + PROSPECT optical buffers |
| **Genetics & Succession** | Per-organism genomes, seed bank, competition | Carbon/N/Ca pools, basic pruning | Full heritable genomes, seed/spore bank, facilitation & competition |
| **Caretaker Tools & UI** | Sculpting, prop placement, introduce, diagnostics | Orbit presets, speed, mist, 3 overlays | Full caretaker toolkit, suitability reticle, live sparklines, save/load |
| **Performance Floor** | Heavy per-species mesh rebuilds | **29.87 ms (33.5 FPS)** on GTX 1080 | **≤ 33.3 ms (≥ 30 FPS)** on NVIDIA GeForce GTX 1080 (`1600×900` Forward+) |

### 1.2 Explicit Scope Exclusions
- **Zero Guardian Animals:** All hero vertebrate rigs, skeletal IK, head-tracking, breathing modifiers, and guardian-disturbance hooks from Mk 1 are **explicitly excluded**. Fauna remains strictly small, cryptic, ecological/trophic operators.
- **Zero Per-Species Mesh Classes:** Never repeat Mk 1's 168-file `Geometry/` + `Repr/` procedural mesh sprawl. All 125+ flora species must be expressed through **18 reusable 4-stage VAT organ families**, **PROSPECT-inspired optical material uniforms** (`cab`, `car`, `thickness_mm`, `roughness.front/back/vein/wax`, `specular.f0`), **continuous JSON morphogenesis/phyllotaxis traits**, and **real CC0 Poly Haven photogrammetry hardscape**.

---

## 2. Phase 1: Scalable World Domains, Substrates & 19 Biome Presets

### 2.1 `WorldDescriptor` & Adaptive Grid (`SimCore/World/`)
Replace the fixed `60 × 60 cm` `VivariumLayout` with a parametric `WorldDescriptor`:
- **Enclosure Geometry:** Supports `square` (`0.6–4.0 m`) and `hexagonal` (`2.0–8.0 m` diameter) rimless glass/slate domains, matching Mk 1's `HexDomain` & `WorldDescriptor` flexibility.
- **Adaptive Grid Resolution:** `128 × 24 × 128` microclimate & heightfield grid (`CellSize` scales smoothly from `0.5 cm` in macro tanks to `6.25 cm` in `8.0 m` worlds).
- **Parametric Terrain Feature Stack:** Deterministic seeded heightfield builder supporting:
  - Multi-octave fBM relief (`relief`, `noiseScale`, `octaves`, `slopeX`, `slopeZ`, `rockExposure`).
  - Additive/subtractive **Hills** (`x, z, radius, amount`) and **Basins** (`x, z, radius, amount, bedHeight, sharp`, with `round`, `bean`, and `lobed` outlines).
  - **Terraced Cascades** (stepped weir rims for waterfall spillovers) and **Submerged Inlets/Calderas**.

### 2.2 Complete 19-Biome Preset Roster (`data/presets/`)

| Cluster | Preset IDs (19 Total) | Key Hydrological & Microclimate Signature |
| :--- | :--- | :--- |
| **Wetland & Riparian (10)** | `default` (Streamside Hollow), `creek` (Whispering Creek), `oxbow_creek` (Twin Meadows Creek), `winding_pools`, `woodland_vernal_pools`, `bayou_marsh` (Mossveil Bayou), `permanent_marsh`, `peat_fen` (Blackwater Fen), `estuary_delta` (Siltstone Delta), `braided_springs` | Meandering channels, seasonal/vernal pool basins, high capillary moisture halos, peat/silt accumulation, dense waterside & decomposer niches. |
| **Elevation, Cascades & Aquatic (4)** | `cascading_falls` (Terraced Cascades), `isolated_pond` (Sunken Caldera), `deep_inlet` (Cobalt Inlet), `shoreline` (Pebble Shoreline) | Multi-tier spillovers, `15–40 cm` deep aquatic zones for submerged flora & swimming fauna, gravel/cobble beaches. |
| **Upland & Extreme Microclimates (5)** | `misty_cloud_forest`, `rocky_rise`, `steep_rocky_slope` (Crag & Scree), `alpine_tundra` (Frostfell Tundra), `arid_canyon` (Sunstone Canyon) | High mist/VPD contrast, exposed bedrock outcrops, cold/high-UV or dry/skeletal mineral niches favoring lichens, succulents, and hardy cushion flora. |

### 2.3 Multi-Substrate Composition & Multi-Tier Hydrology
- **Surface & Root-Zone Substrates:** Per-cell weight vector across 6 substrates: `soil` (humus), `gravel`, `peat`, `rock` (bedrock), `deadwood`, and `submerged_silt`. Drives species `substrates` affinity, `refuseSubstrates` gating, and triplanar shader blending.
- **Upgraded `ShallowHydrologySolver` v2:**
  - Supports multi-tier **terraced cascade spillovers** (water overflowing upper weir rims into lower pools with foam/ripple intensity driven by flux).
  - Supports deep submerged pools (`0–40 cm`) with **Fluid Cross-Section** rendering against glass walls (`FluidCrossSection`) and Beer-Lambert underwater light attenuation.
  - Gentle hydraulic erosion/siltation along fast creek channels (`SurfaceErosion`) + mineral micro-dam accretion from calcifying bryophytes.

### 2.4 Expanded CC0 Poly Haven Photogrammetry Props (`tools/fetch_cc0_models.py` v2)
Expand the automated Poly Haven glTF fetcher to include biome-specific CC0 props (all AABB-centered and LOD-budgeted):
- **Rocks & Boulders:** `rock_moss_set_01`, `rock_moss_set_02`, `sand_rocks_small_01`, `coast_rocks_01`, `coast_rocks_02`, `namaqualand_boulder_02`, `namaqualand_boulder_03`, `stone_01`.
- **Deadwood & Roots:** `root_cluster_01`, `root_cluster_02`, `bark_debris_01`, `dead_quiver_branch_01`, `dead_quiver_branch_02`, `tree_stump_01`, `dry_branches_medium_01`, `pine_roots`, `single_root`.
- **Ground Clumps:** `moss_01`, `dry_quiver_leaf`.

---

## 3. Phase 2: 120+ Fictional Flora Catalog via 18 Modular VAT Organ Families

### 3.1 Catalog Target Breakdown (125+ Species)
- **By Archetype:** `plant` (~90), `moss` (~14), `fungus` (~14), `lichen` (~7).
- **By Placement Group:** `terrestrial` (~39), `waterside_aquatic` (~28), `woody` (~23), `moss_lichen` (~21), `decomposer` (~14).

### 3.2 The 18 Reusable Blender 5.2 4-Stage VAT Organ Families
Every organ family is authored once in `tools/build_organs_blender.py` with identical topology across 4 morphological stages (`0: bud → 1: unfurl → 2: mature → 3: senescent`), `UV2 = (vid_norm, base_to_tip_t)`, and a baked venation/thickness map:

| # | VAT Organ Family | Target Guilds / Examples |
| :---: | :--- | :--- |
| 1 | `frond_ribbed_climber` | Vascular climbers, stranglers, epiphytic vines |
| 2 | `frond_bipinnate_fern` | Emberbracken, cloud-forest ferns, bogfringes |
| 3 | `blade_strap_sedge` | Bannerreed, brooklace, rushes, sedges |
| 4 | `rosette_cup_succulent` | Sundews (`blue_sundew`), canyon/tundra rosettes, cradlecups |
| 5 | `canopy_broadleaf_simple` | Woody shrubs, barrowbole, burlmantle, saplings |
| 6 | `canopy_needle_tuft` | Alpine/heather needle shrubs (`blackneedle`, `coalspike`) |
| 7 | `aquatic_submerged_ribbon` | Deep-inlet & creek submerged ribbons (underwater current sway) |
| 8 | `aquatic_floating_pad` | Floating pond pads & beads (`fenbead`, `coinrunner`) |
| 9 | `forb_bell_inflorescence` | Flowering/sporing stalks (`carrion_bell`, `butterglint`, `banksorrow`) |
| 10 | `moss_cushion_feathery` | Calcifying & riparian cushions (`bogglass_moss`, `capstar_moss`) |
| 11 | `moss_trailing_weft` | Hanging/draping cloud-forest & bark mosses |
| 12 | `lichen_blister_rosette` | Turgor bladder-lichens & lobed epiphytes |
| 13 | `lichen_fruticose_antler` | Branching `antlerlace_lichen`, `ashfingers_lichen` |
| 14 | `lichen_crustose_patch` | Mineral rock crusts (`embercrust_lichen`) |
| 15 | `fungus_pitcher_urn` | Saprophytic urns & cups (`bonecup`, `cradlecup`, `embercup`) |
| 16 | `fungus_shelf_bracket` | Deadwood-rotting polypores (`emberfan_fungus`, `ashcomb`) |
| 17 | `fungus_cap_parasol` | Gilled/sporing caps & puffballs (`cragparasol`, `duskpuff`, `dewbonnet`) |
| 18 | `fungus_coral_club` | Branching `candlecoral` & slime-mold fruiting clubs |

### 3.3 `FloraSpeciesDef` v2 Schema & PROSPECT Optical Buffers
Extend `data/species/flora_*.json` to support:
- **Habitat Suitability:** `substrates` weights, `refuseSubstrates`, `moisture`/`light`/`nutrients` (`optimum`, `tolerance`), `hardMinMoisture`, `maxWaterDepth`, `minSuitability`.
- **Growth & Competition:** `ratePerDay`, `maxBiomass`, `declinePerDay`, `maturityDays`, `lifespanDays`, `crowdingLimit`, `sensitivity`, `proximity` rules (mutualism/allelopathy tags).
- **Dispersal:** `spread.intervalDays`, `radius`, `propagules`, `minBiomassFraction`.
- **PROSPECT Leaf Optics:** `cab` (chlorophyll a+b), `car` (carotenoids), `n` (mesophyll structure), `thickness_mm` (`lamina`, `midrib`, `edge`), `roughness` (`front`, `back`, `vein`, `wax`), `specular.f0`, `color`, `color2`, `colorVariance`.
- **GPU Packing:** Pack per-species optical parameters into a `128 × 4` RGBA float **Species Optical LUT** texture bound to `botanical_organ.gdshader`. Instance `INSTANCE_CUSTOM2` (or `Color` + `CustomData`) indexes the species LUT so **all 125+ flora species render in just 18 `MultiMeshInstance3D` draw calls**!

---

## 4. Phase 3: 16–18 Non-Guardian Utility & Micro-Fauna Trophic Web

Model **17 non-guardian fauna species** across **4 trophic guilds**, driven by trait-based Utility AI and **8 reusable Blender 5.2 vertex-animated meshes** (zero skeletal rigs):

| Trophic Guild | Count | Example Species & Ecological Role | Locomotion & Vertex Animation |
| :--- | :---: | :--- | :--- |
| **1. Terrestrial Grazers & Detritivores** | 7 | `pebble_back_shredder`, `marbleback`, `loamthread`, `glass_edge_aerator`, `dewmantle`, `lichen_fringe_grazer`, `prismhopper` | Floor/bark crawl, subterranean glass-edge burrowing, short saltatory hop; procedural leg-wave & segment-peristalsis shader. |
| **2. Aquatic Grazers & Detritivores** | 4 | `emberglass_swimmer`, `glintfin`, `siltshield`, `glasscoil` | 3D navigation strictly bounded to cells with `WaterDepthCm > 1.5 cm`; graze submerged algae/detritus; sinusoidal lateral swim wave in vertex shader. |
| **3. Cryptic Micro-Predators** | 4 | `reedjaw`, `stiltclaw`, `rainspine`, `rustcoil` | Ambush/stalking arthropods & aquatic hunters; regulate herbivore/detritivore density to prevent overgrazing collapse. |
| **4. Flying Grazers & Spore Couriers** | 2 | `duskflicker`, `moonveil` | Hovering/darting aerial flight between canopy perches; cross water/cliff barriers to pollinate flowering flora & disperse sticky spores; high-frequency wing-flutter shader. |

- **Trophic Conservation:** Predation transfers energy (`0.20–0.35` assimilation efficiency) and returns unassimilated biomass + corpses directly to `SubstrateField` litter/N pools.

---

## 5. Phase 4: Genetics, Propagule Dispersal & Ecological Succession

### 5.1 Continuous Individual Genetics (`SimCore/Genetics/`)
- Each individual plant and fauna agent carries a compact `Genome` struct (`float[6]`): `MoistureOptShift`, `LightOptShift`, `PigmentShift`, `ScaleFactor`, `GrowthRateFactor`, `LongevityFactor`.
- **Inheritance & Mutation:** Offspring and germinated propagules inherit parent traits with bounded Gaussian mutation (`σ = 0.04`), allowing populations to slowly adapt to microhabitats (e.g., shade-tolerant understory vs. bright canopy).

### 5.2 Seed/Spore Bank & Succession Dynamics
- **Propagule Bank:** Per-cell dormant seed/spore queue (`max 8` per cell) populated by local `spread` events and `flying` / `courier` fauna dispersal.
- **Gap-Phase Succession:** Dormant propagules germinate only when local PAR, moisture, and crowding suitability cross `minSuitability`—producing realistic pioneer → mid-seral → climax/decomposer turnover after pruning or canopy senescence.

---

## 6. Phase 5: Interactive Caretaker Toolkit, UI/UX & Diagnostics

### 6.1 Caretaker Tool System (`SimCore/Tools/` + `RenderClient/ToolController.cs`)
1. **`Select / Inspect`:** Raycast any plant, colony cell, fauna agent, water pool, or soil voxel to view species card, live physiology, genetics/lineage, and local microclimate.
2. **`Terrain Sculpt`:** Raise, Lower, Smooth, and Carve Creek/Basin brushes with live preview ring and deferred hydrology/PAR/mesh rebuild on stroke end.
3. **`Hardscape Placement`:** Place, rotate, and scale CC0 photogrammetry rocks, bogwood logs, root clusters, and gravel patches (updating `MicroclimateGrid.HardscapeSdfCm` dynamically).
4. **`Introduce Flora / Fauna`:** Searchable, filterable catalog drawer (filter by archetype, placement group, moisture/light niche) with a **live habitat-suitability reticle** (green → amber → red) projected onto the terrain before placement.
5. **`Prune / Remove`**, **`Dose Nutrients (N / Ca)`**, **`Mist / Rain Shower`**, **`Diurnal Light Schedule`**, and **`Gentle Poke`** disturbance.

### 6.2 Full Caretaker UI (`RenderClient/UI/`)
- Collapsible glassmorphic side inspector (`Inspector.cs`), quick radial tool wheel (`RadialMenu.cs`), **live ecological sparkline graphs** (guild biomass, N/Ca pools, fauna counts, water volume), and **5 microclimate heatmap modes** (`Off`, `PAR`, `Moisture`, `Nitrogen`, `Habitat Suitability`).

---

## 7. Phase 6: Persistence, Audio/Atmosphere & Automated Verification

### 7.1 Deterministic Save/Load & Autosave (`SimCore/Persistence/`)
- Versioned compressed JSON/binary world snapshots (`SaveSystem.cs`, `Autosave.cs`) serializing: preset ID, seed, sculpted terrain & substrate arrays, placed hardscape props, all FSPM plant DAGs & genomes, colony/Physarum grids, fauna agents, and ecological time-series stats.
- Round-trip verification test: `Save -> Load -> Step(100)` must produce bit-identical state to uninterrupted `Step(100)`.

### 7.2 Procedural Ambience
- Subtle layered audio (creek trickle volume modulated by `ShallowHydrologySolver` flow flux, misting spray burst, soft rain/drip ambience).

### 7.3 Automated Regression Suite
- **`SimCore.Tests`:** Parameterized tests across all **19 presets** and **125+ species JSONs** (schema validation, aquatic containment, trophic stability over 10,000-day soak, genetics inheritance, save/load determinism).
- **Godot Visual & Perf Harness (`--capture-verify`):**
  - `--preset <id>` to capture Day 0/15/45/90 across any preset.
  - `--review-flora-sheet` to render a contact sheet of all 18 VAT organ families across all 4 morph stages.
  - Automated GTX 1080 regression gate: `avg_frame_ms <= 33.3 ms`, `p95_frame_ms <= 42.0 ms`.

---

## 8. GTX 1080 Performance Budget Strategy (`1600×900` Forward+)

| Subsystem | Target Budget | Key Optimization |
| :--- | :---: | :--- |
| **`SimCore` Tick (0.5–2 Hz)** | `< 4.0 ms` | Spatial hash for crowding/predation; lazy PAR raymarch only when canopy LAD changes > 5%. |
| **`GrowthBridge` + Stem Meshes** | `< 3.5 ms` | **Dirty-plant stem caching**: only rebuild Hermite tube meshes for plants whose internodes grew/bent > threshold since last rebuild. |
| **Botanical Organs & Fauna** | `< 6.0 ms` | **18 organ + 8 fauna `MultiMeshInstance3D` draw calls** via Species Optical LUT; spatial 2×2 chunking for frustum culling on `4–8 m` presets; distance LOD fade on micro-moss tufts. |
| **Colonies & `PhysarumField`** | `< 2.5 ms` | Move `PhysarumField` (`256×256`) and `SurfaceColonyField` diffusion to Godot GPU Compute Shaders for large `4–8 m` worlds. |
| **Forward+ Lighting, GI, Water** | `< 14.0 ms` | MSAA 4x, half-res SSIL/SSAO, single shadow-casting overhead grow-light + baked/screen-space creek refraction. |
| **Total Frame Time** | **`≤ 30.0 ms`** | **≥ 33 FPS** (leaving headroom under the `33.3 ms` / 30 FPS ceiling). |

---

## 9. Phased Delivery Roadmap & Exit Gates

| Milestone | Scope | Exit Gate (Automated & Visual) |
| :--- | :--- | :--- |
| **M1: Scalable Worlds & 19 Presets** | `WorldDescriptor`, `128×24×128` grid, 6 substrates, terraced hydrology, expanded Poly Haven props, all 19 presets. | All 19 presets load, settle water without mass loss, and pass `--capture-verify` on GTX 1080. |
| **M2: 18 VAT Organs & 125+ Flora** | 18 Blender VAT organ families, Species Optical LUT shader, 125+ flora JSONs, dirty-plant stem caching. | `--review-flora-sheet` passes visual inspection for all 18 families; 125 schemas validated in `dotnet test`. |
| **M3: 17-Species Trophic Fauna** | 4 fauna guilds (terrestrial, aquatic, micro-predator, flying) + 8 vertex-animated meshes. | Aquatic fauna remain 100% submerged; 10,000-day soak test maintains multi-guild coexistence. |
| **M4: Genetics & Succession** | Heritable genomes, propagule seed/spore bank, competition & proximity facilitation. | Gap-phase succession verified after simulated canopy pruning; genetic drift measurable across microhabitats. |
| **M5: Caretaker Toolkit & UI** | Sculpting, prop placement, suitability-reticle planting, inspector, sparklines, 5 heatmaps. | Interactive end-to-end playtest of all tools with zero `SimCore` coupling violations. |
| **M6: Persistence, Audio & Polish** | Save/load + autosave, procedural creek/mist audio, final GTX 1080 perf audit. | Bit-identical save/load round-trip test passes; `avg_frame_ms <= 33.3 ms` across all 19 presets. |

---

## 10. Fast Authoring Workflow (Zero-Code Content Expansion)
- **Adding a New Flora Species (< 5 minutes):** Create `data/species/flora_<id>.json`, pick one of the 18 `archetype_id` VAT families, set `niche_envelope`, `morphogenesis`, and `optical` (`cab`, `car`, `thickness_mm`, `color`, `color2`). `SimCore` and the Species Optical LUT pick it up automatically at startup—no C# or shader edits required.
- **Adding a New Biome Preset:** Create `data/presets/<id>.json` specifying enclosure dimensions, terrain hills/basins/cascades, initial water level, and starter flora/fauna seed list.
