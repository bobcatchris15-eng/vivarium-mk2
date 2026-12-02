# Vivarium Mk 2 — Clean-Slate Build Plan & Agent Handoff Specification

**Document Role:** Autonomous agent handoff & architectural execution plan  
**Target Domain:** Enclosed, slow-paced, near-photorealistic fictional ecosystem vivarium  
**Core Mandate:** Build from the ground up with **zero legacy codebase assumptions**. Put **smoothly growing, lifelike fictional flora** at the center of both simulation and rendering, and treat **fauna as lightweight ecological utilities** that move biomass, nutrients, and spores across microhabitats.

---

## 1. Mission Brief & Non-Negotiable Design Pillars

1. **Flora Is the Star:** Plants, bryophytes, lichens, fungi, and plasmodial slime molds carry the primary visual, morphological, and ecological weight. Every plant must grow smoothly, respond physically to local light/moisture/surfaces, age continuously, and shed litter.
2. **Fauna Is Biomass-Transport Plumbing:** Animals are small, cryptic, utilitarian operators (litter shredders, soil bioturbators, selective pruners, spore couriers) that close nutrient cycles and prevent botanical monocultures—not hero characters requiring complex skeletal animation.
3. **Unpretty, Niche-Bound Whimsy:** Fictional species must feel believably real and mildly fantastical by solving real ecological constraints (moisture retention, mineral crusting, nitrogen scarcity, light competition). Fantastical and whimsical do **not** imply cute, friendly, pastel, or conventionally elegant; lumpy, mucilaginous, asymmetrical, and utilitarian adaptations are encouraged.
4. **Slow-Camera Optical Budget (24–30 FPS):** High framerates and rapid locomotion are explicit non-goals. Spend frame time (33–41 ms/frame) on optical truth: backlit mesophyll translucency, multi-bounce canopy global illumination, wet-film clearcoat, macro depth of field, and micro-surface detail.
5. **Deterministic Core, Swappable Renderer:** Keep the ecological simulation (`SimCore`) completely headless, deterministic, and independent of any 3D engine so architecture choices never trap simulation logic.

### Explicit Anti-Sunk-Cost Guardrails (Do Not Violate)

- **Do NOT** inspect, port, or inherit patterns from the Mk 1 repository unless explicitly instructed later.
- **Do NOT** write pure-code spline-lofting scripts or NumPy noise generators to fabricate complex vertebrate anatomy or hero botanical organs; use real-world CC0 photogrammetry for hardscape and concept-to-3D + Blender morph baking for modular organs.
- **Do NOT** build species behavior as bespoke per-species classes; define all flora and fauna through continuous trait and morphological data schemas.
- **Do NOT** simulate plant growth by uniformly scaling static meshes from `0.0` to `1.0` ("balloon scaling") or popping discrete segments into existence on tick boundaries.

---

## 2. Phase 0: Architecture Decision Gate (Agent-Owned Selection)

Before writing production code, the local agent must evaluate the target machine's GPU/toolchain environment and run a strictly time-boxed **2-day vertical-slice bake-off** on a single `60 × 60 cm` microhabitat corner (one scanned mossy driftwood branch, one damp humus bed, one 5–8 cm shallow water hollow, and one smoothly unfurling fictional plant) to select one of the three viable clean-slate rendering stacks below.

| Candidate Architecture | Rendering & Growth Mechanism | Key Strengths for Vivarium Mk 2 | Key Risks & Constraints | Hardware Floor |
| :--- | :--- | :--- | :--- | :--- |
| **Option A: Lean Forward+ Diorama + Custom FSPM** ([Godot 4.7](https://godotengine.org/releases/4.7/) or Bevy) | Headless C#/Rust FSPM drives dynamic spline stems + GPU-instanced modular organs (`MultiMeshInstance3D`) with custom unfurling/senescence shaders, `DrawableTexture2D` creeping moss/slime masks, `AreaLight3D`, HDR output, and [VoxelGI / LightmapGI](https://www.strayspark.studio/blog/godot-3d-optimization-guide-2026). | Total control over smooth runtime morphogenesis, zero Nanite/WPO friction, tiny binary, fast agent iteration, native C# or Rust integration. | Lower out-of-the-box photorealism ceiling than UE 5.7 or path tracing; requires disciplined CC0 photogrammetry, GI tuning, and custom SSS/backlighting shaders. | GTX 1660+ (30–60 FPS) |
| **Option B: Virtualized Geometry + Dynamic GI** ([Unreal Engine 5.7](https://www.google.com/search?q=https://www.unrealengine.org/news/unreal-engine-5-7-is-now-available)) | [Nanite Foliage Voxels](https://www.google.com/search?q=https://www.unrealengine.org/news/unreal-engine-5-7-is-now-available) + Lumen multi-bounce canopy GI + Substrate layered wet/waxy materials + Virtual Shadow Maps, optionally paired with [Procedural Vegetation Editor (PVE)](https://dev.epicgames.com/documentation/unreal-engine/procedural-vegetation-editor-in-unreal-engine?lang=en-US) or custom C++ ISM growth. | Unmatched raw geometric density for moss, leaf litter, and micro-bark; effortless multi-bounce green canopy GI and soft dappled shadows. | Heavy C++/editor footprint; masked/WPO foliage hurts Nanite performance unless authored carefully; PVE is experimental (5.7→5.8 breaking changes) and less suited to arbitrary runtime FSPM growth. | RTX 4070+ (24–30 FPS) |
| **Option C: Slow-Tick FSPM + Progressive Path Tracer** ([NVIDIA RTXPT](https://github.com/NVIDIA-RTX/RTXPT) or [UE Path Tracer](https://dev.epicgames.com/documentation/unreal-engine/path-tracer-in-unreal-engine)) | Same modular organ-instanced FSPM feeding a glTF/USD scene graph into a hardware ray-traced path tracer (ReSTIR DI/GI, DLSS-RR, nested dielectrics) with multi-frame temporal accumulation. | True physical refraction through glass + shallow water + dew drops, real dermal/mesophyll SSS, true macro bokeh, zero shadow-map artifacts; slow flora motion lets accumulation converge rapidly. | Requires hardware RT GPU ([RTX 4070+ realistic floor](https://nuviraspace.com/real-time-ray-tracing-architecture/)); custom RTXPT requires C++/Vulkan engine plumbing instead of a full editor. | RTX 4070+ (15–30 FPS) |

### Decision Rubric & Required Output

The local agent must score the candidate options (1–5 scale, weighted below) against the actual local hardware and tooling, then commit **`docs/ADR-001-architecture.md`** before starting Phase 1:

1. **Smooth Runtime Morphogenesis Fidelity (30%):** Can the stack smoothly extrude stems, thicken branches, unfurl instanced organs via morph/vertex shaders, and advance creeping moss/slime fronts with zero frame hitches or popping?
2. **Macro Optical Realism at 30 FPS (30%):** Quality of backlit leaf venation, wet-surface clearcoat, soft overhead grow-light bounce, shallow water refraction, and macro depth of field on the target GPU.
3. **Agent Iteration & Headless Testability (25%):** Speed of automated builds, headless simulation testing, shader hot-reload, and deterministic screenshot regression checks.
4. **Asset Pipeline Friction (15%):** Clean glTF/USD import of CC0 photogrammetry hardscapes and multi-morph modular organ meshes.

---

## 3. System Architecture: Decoupled Three-Layer Stack

Regardless of which renderer wins Phase 0, Vivarium Mk 2 must enforce a strict boundary between ecological simulation, continuous morphological interpolation, and 3D presentation.

### Layer 1: `SimCore` (Headless, Deterministic Simulation)
- **Language:** Pure C# (.NET 8+), Rust, or C++ with zero rendering-engine imports.
- **Tick Rate:** Slow ecological clock (`0.5–2.0 Hz` real-time, or configurable time-lapse multiplier `1×` to `100×`).
- **Responsibilities:** 3D microclimate fields (PAR light, moisture/VPD, temperature, detritus/C-N-Ca pools), 5–10 cm fill-and-spill shallow hydrology, FSPM bud graphs & carbon/water allocation, creeping colony masks, and Utility AI for biomass-transport fauna.
- **Output:** Versioned, zero-allocation state snapshots (flat struct arrays + 2D/3D field buffers).

### Layer 2: `GrowthBridge` (Continuous Morphological Interpolator)
- **Tick Rate:** Per render frame (`24–30 Hz`) or GPU vertex-shader evaluation.
- **Responsibilities:** Eliminates discrete simulation "popping" by smoothly interpolating stem elongation (`length(t)`), radial cambium thickening (`radius(t)`), phototropic bending, and per-organ physiological vectors (`maturity`, `turgor`, `chlorophyll`, `senescence`) between `SimCore` ticks. Packs compact GPU instance buffers (`Transform3D` + `vec4 physio_state`).

### Layer 3: `RenderClient` (Chosen 3D Engine)
- **Responsibilities:** Photogrammetric hardscape rendering, GPU-instanced modular botanical organs, custom backlit/trichome/wetness shaders, shallow water refraction, overhead rectangular grow-light + canopy GI, macro camera DOF, and lightweight utility-fauna rendering.

---

## 4. Core Technical Specification: Smooth, Lifelike Plant Growth

Naive procedural plants fail visually in two ways: segments pop abruptly into existence, and leaves inflate like balloons. Vivarium Mk 2 solves this with **four coordinated growth mechanisms** tailored to different botanical guilds.

### 4.1 Functional-Structural Plant Model (FSPM) & Space Colonization
Implement a bud-driven **Self-Organizing FSPM** ([Palubicki et al., SIGGRAPH 2009](https://www.semanticscholar.org/paper/Self-organizing-tree-models-for-image-synthesis-Palubicki-Horel/b3241047238cc4e644155c20c456ea425653b39d); [Tree Physiology, 2024](https://academic.oup.com/treephys/article/44/5/tpae045/7663033)):
- Each vascular plant is a directed acyclic graph of `Internode` segments and `Bud` nodes (apical or axillary).
- Every active bud queries its local conical perception volume against the 3D microclimate grid (PAR light vector, free occupancy voxels, local humidity, and hardscape signed distance field for climbing vines).
- Photosynthesis at existing leaves produces a shared carbon/sugar pool; **apical dominance** and local light exposure determine which buds break dormancy, elongate, branch, or self-prune (abscise) when shaded below their light compensation point.

### 4.2 Continuous Stem Elongation, Pipe-Model Thickening & Lignification
- **S-Curve Elongation:** Newly spawned internodes start at `length = 0.0` and grow smoothly toward `target_length` along a logistic/Gompertz S-curve (`dL/dt = k * L * (1 - L / L_max)`), modulated by local turgor and carbon supply.
- **Pipe Model Radial Growth:** Compute smooth secondary stem thickening bottom-up using **Pipe Model Theory** ([Shinozaki et al., 1964](https://dejong.ucdavis.edu/sites/g/files/dgvnsk8456/files/inline-files/221%20Grisafi%2CDeJong%2C%20Tombesi%20model%20Review%202021.pdf)): a stem's cross-sectional area tracks the sum of active distal vascular pipes ($r_{\text{parent}}^n = \sum r_{\text{child}}^n$, with exponent $n \in [2.0, 2.5]$), low-pass filtered over time so trunks and petioles thicken organically as distal fronds expand.
- **Tropism & Progressive Lignification:** Maintain a `lignification` float (`0.0` = flexible green shoot, `1.0` = rigid woody stem) per internode. While `lignification < 0.7`, the segment smoothly steers its tangent toward the local PAR light gradient (phototropism), upward/downward (gravitropism), or along driftwood surface normals (thigmotropism). As `lignification → 1.0`, curvature locks permanently in place.
- **Smooth Mesh Representation:** Rebuild dirty plant stem meshes on a background thread (or ring-buffered spline extrusions) using Catmull-Rom / Hermite tubes with continuous UV V-coordinates anchored to cumulative arc length from the base so bark textures never slide during growth.

### 4.3 Modular Hero Organs with Vertex-Shader Unfurling (Zero Balloon Scaling)
Rather than generating complex leaves, pitchers, or spore caps in code, author each organ archetype as a **high-detail modular 3D mesh with 3–4 baked morphological keyframes** (packed into vertex attributes, blendshapes, or a lightweight Vertex Animation Texture / UV2 growth map — see [Godot GrowthShader pattern](https://godotshaders.com/shader/growthshader/)):

| Morph Stage (`maturity`) | Morphological State | Visual & Shader Behavior |
| :--- | :--- | :--- |
| `0.00 – 0.25` | **Coiled / Folded Bud** (circinate vernation or tight sheath) | Pale yellow-green or crimson anthocyanin tint; high translucency; zero leaf-margin expansion yet. |
| `0.25 – 0.70` | **Active Unfurling & Lamina Expansion** | Petiole elongates first, then blade unrolls outward from base to tip using a smooth UV2 growth gradient; chlorophyll deepens. |
| `0.70 – 0.90` | **Mature Functional Organ** | Full geometry, crisp venation normals, waxy cuticle clearcoat or trichome rim; subtle turgor droop responds to live `hydration`. |
| `0.90 – 1.00` | **Senescence & Abscission** | Edges curl inward via morph target, chlorophyll shifts to mottled ochre/brown, and at `1.0` the organ detaches as a physical/settled litter token on the floor. |

- **GPU Instancing Contract:** Every organ instance passes a single `vec4(maturity, turgor, chlorophyll, senescence)` per-instance custom attribute. The renderer updates thousands of organs smoothly at 30 FPS in **one draw call per organ archetype** with zero CPU mesh rebuilds.

### 4.4 Creeping & Colonial Growth (Bryophytes, Lichens & Slime Molds)
Non-vascular flora and slime molds grow across surfaces rather than via branching twigs:
- **Surface Growth Field:** Project a 2D/triplanar colony coverage & thickness texture (`RGBA16F`) onto hardscape/substrate meshes.
- **Moss & Lichen Fronts:** Advance coverage smoothly where surface moisture exceeds the species threshold and light falls in range. Drive both surface material displacement/wetness AND smoothly unfurl instanced bryophyte gametophyte tufts along the advancing margin (`tuft_maturity = smoothstep(0.0, 0.35, coverage)`).
- **Plasmodial Slime Mold (`Physarum`):** Run a lightweight GPU compute pass implementing [Jeff Jones's agent-trail diffusion model](https://www.novaframe.co.uk/blog/slime-mold-physarum-simulation-wallpaper) over the humus/driftwood UV space, biased toward fresh detritus nutrient deposits. Veins reinforce smoothly toward food and retract cleanly once a litter patch is exhausted.

---

## 5. Microclimate Fields, Shallow Hydrology & Utility Fauna

### 5.1 Layered Microclimate Grid (`64 × 64 × 16` Voxels)
Microhabitats must emerge from continuous overlapping gradients rather than hand-painted biome zones:

- **3D PAR Light Field:** Cast downward from the overhead rectangular grow-light(s) and attenuated per voxel by canopy leaf area density (recomputed lazily only when canopy biomass changes above a threshold).
- **5–10 cm Fill-and-Spill Hydrology & Capillary Moisture:** Use a minimal 2.5D overdamped virtual-pipe solver ([Mei, Decaudin, & Hu, 2007](https://www.semanticscholar.org/paper/Fast-Hydraulic-Erosion-Simulation-and-Visualization-Mei-Decaudin/6bd6dc1ff1259029422934480b76a61e53f86174)) for carved 5–10 cm creeks and basins (filling hollows flat until overflowing the lowest rim), diffusing capillary wetness outward into adjacent humus and driftwood voxels.
- **Temperature & VPD (Vapor Pressure Deficit):** Driven by grow-light radiation heat at upper exposed perches vs. evaporative cooling near wet hollows and shaded cavities.
- **Substrate Nutrient & Detritus Pools:** Track coarse leaf litter, comminuted faecal humus, dissolved nitrogen (`N`), and surface calcium (`Ca`) per floor cell.

### 5.2 Fauna as Spatial Biomass-Transport Operators
Experimental ecology demonstrates that detritivore litter shredding shifts 100-day carbon loss from **26.6% to 40.0%** and flips nitrogen from **7.7% net immobilization to 14.6% net release** ([Functional Ecology, 2018](https://www.researchgate.net/publication/325601830_Litter_conversion_into_detritivore_faeces_reshuffles_the_quality_control_over_C_and_N_dynamics_during_decomposition)). Model fauna strictly as **four lightweight utility classes** stepping on 1–2 Hz Utility AI (scoring comfort, hunger, moisture, and shelter):

| Fauna Utility Class | Ecological Function (Why Flora Needs It) | Movement & Animation Budget |
| :--- | :--- | :--- |
| **1. Litter Shredders** | Convert fallen senescent fronds into bioavailable N-rich pellets; prevent floor suffocation. | Small, cryptic; simple procedural leg/segment wave or crawl shader; spends >70% time still feeding. |
| **2. Soil Bioturbators** | Mix surface humus downward, aerate wet pockets, and alter local capillary drainage along glass walls. | Mostly subterranean or half-buried; minimal visible geometry, high visible ecological impact. |
| **3. Selective Canopy Pruners** | Graze overgrown dominant shoots and epiphytes, opening light gaps for slower understory flora. | Slow branch-following spline traversal; simple mandible/head-dip eating loop. |
| **4. Spore & Resin Couriers** | Pick up sticky spores/seeds on damp surfaces and deposit them across dry barriers or creek channels. | Lightweight wander between moisture/nectar hotspots; drives spatial flora dispersal. |

---

## 6. Asset & Optical Material Pipeline

### 6.1 The "Real Stage, Fictional Cast" Rule
To achieve near-photorealism on an indie/solo budget, make the inanimate stage **100% real-world photogrammetry** and reserve bespoke creation for the fictional organisms:
- **Hardscape & Substrates:** Source 4K–8K CC0 surface photogrammetry (mossy bark, dark humus, wet river pebbles, deadwood, unclipped HDRIs) from [Poly Haven](https://polyhaven.com/) and [ambientCG](https://ambientcg.com/view?id=Moss001) (or the [Godot ambientCG importer](https://godotengine.org/asset-library/asset/5152) / UE Fab).
- **Modular Fictional Organs:** Generate 2D botanical plate concept art → convert thin/intricate organic forms via [Microsoft TRELLIS.2 (MIT)](https://supavoxel.com/models) or high-volume hero structures via [Rodin Gen-2.5](https://help.scenario.com/articles/1263568892-comparing-generative-3d-models) → clean topology in Blender, author the 3–4 growth morph targets (`bud → unfurl → mature → curl`), and bake tangent normals + thickness maps.
- **Cryptic Utility Fauna:** Same concept-to-3D pipeline; use [UniRig / SkinTokens (MIT)](https://github.com/VAST-AI-Research/UniRig) only if skeletal articulation is genuinely needed—otherwise drive simple crawling/pulsing via vertex shaders.

### 6.2 Mandatory Botanical Material Channels
Every modular flora organ shader must support five physical cues:
1. **Backlit Vein Translucency:** Warm chlorophyll `BACKLIGHT` / SSS attenuated by a baked thickness map so primary/secondary veins silhouette cleanly against overhead light.
2. **Cuticle vs. Trichome Contrast:** High-gloss clearcoat (`roughness 0.08–0.18`) for waxy traps and wet biofilms vs. grazing-angle velvet rim sheen for fuzzy bryophytes and fine hairs.
3. **Porous Wetness Physics:** Darken diffuse albedo by 35–45% and drop roughness sharply wherever local capillary moisture or misting droplets coat a surface.
4. **Physiological Color Ramp:** Smoothly remap albedo and roughness across `maturity`, `chlorophyll`, and `senescence` so no two adjacent leaves look identical.
5. **Micro-Motion:** Gentle, asynchronous vertex-shader sway from misting drafts and subtle turgor-pressure droop when local VPD rises.

---

## 7. Data-Driven Species Schemas & Starter Roster

All species must be defined in external JSON/TOML data assets loaded by `SimCore` at startup—never hardcoded in engine scripts.

### 7.1 Starter `FloraSpeciesDef` Schema

```json
{
  "species_id": "calcifying_drip_moss",
  "guild": "bryophyte_colony",
  "niche_envelope": {
    "par_light_range": [0.15, 0.55],
    "moisture_range": [0.70, 1.00],
    "temp_c_range": [16.0, 24.0],
    "substrate_affinity": ["wet_rock", "creek_margin", "driftwood"]
  },
  "morphogenesis": {
    "growth_mode": "surface_colony",
    "max_rate_mm_per_day": 1.8,
    "pipe_exponent": 2.2,
    "lignification_days": 0.0,
    "phototropism_weight": 0.25,
    "thigmotropism_weight": 0.90,
    "mineral_crust_rate": 0.12
  },
  "organs": {
    "archetype_mesh": "organs/drip_moss_tuft.glb",
    "morph_stages": ["bud", "unfurl", "mature", "senescent"],
    "lifespan_days": 45.0,
    "litter_n_ratio": 0.02,
    "litter_ca_ratio": 0.18
  }
}
```

### 7.2 Starter Vertical-Slice Species Roster (5 Flora + 3 Utility Fauna)

| Organism | Type / Guild | Microhabitat Niche | Growth / Transport Mechanism | Unpretty Whimsy Adaptation |
| :--- | :--- | :--- | :--- | :--- |
| **Calcifying Drip-Moss** | Bryophyte colony | Creek splash zone & wet stones | Surface mask expansion + instanced tufts | Precipitates chalky white mineral tips that slowly build micro-dams redirecting creek trickles. |
| **Turgor Bladder-Lichen** | Epiphytic colony | Damp shaded driftwood undersides | Surface mask + turgor inflation cycle | Inflates translucent gray-olive water blisters during misting, then collapses them to fling spores when air dries. |
| **Saprophytic Pitcher-Fungus** | Modular fungal stalk | Rotting wood & litter pockets | Bud spawn → smooth morph unfurl | Mottled ochre-and-burgundy leathery urns ringed with shelf brackets; vents faint amber spore clouds. |
| **Thigmotropic Resin-Strangler** | Vascular climber (FSPM) | Mid-canopy driftwood & branches | Space colonization + pipe-model stems + unfurling fronds | Knobby, pale-veined tendrils that hug bark tightly and exude tacky amber resin beads that glue seeds onto passing fauna. |
| **Pulsing Mycelial Vein-Slime** | Plasmodial network | Dark humus floor & submerged bark | GPU Physarum trail-diffusion compute pass | Slowly pulsing amber-ochre vein web that reinforces toward fresh leaf drops and retracts when depleted. |
| **Pebble-Back Shredder** | Utility fauna (Detritivore) | Riparian leaf-litter pockets | 1 Hz Utility AI + slow crawl | Squat, mucus-coated carapace cemented with local sand grains; shreds fallen fronds into N-rich pellets. |
| **Glass-Edge Aerator** | Utility fauna (Bioturbator) | Subterranean damp humus | Slow burrow graph along substrate/glass | Blind, leathery segmented wedge-head visible in cross-section opening capillary drainage channels. |
| **Lichen-Fringe Grazer** | Utility fauna (Pruner/Courier) | Upper damp branches & epiphytes | Slow spline-following crawl | Flat, suction-bellied bark-clinger that trims overcrowded shoots and carries resin-glued spores across gaps. |

---

## 8. Phased Implementation Roadmap & Verification Gates

| Phase | Core Deliverables | Automated / Visual Exit Criteria |
| :--- | :--- | :--- |
| **Phase 0: Architecture Gate** (Days 1–2) | Evaluate target hardware; run `60 × 60 cm` test slice comparing candidate stacks; commit `docs/ADR-001-architecture.md`. | Signed-off ADR with frame-time captures (≤33.3 ms at 30 FPS), side-by-side macro lighting screenshots, and explicit stack choice. |
| **Phase 1: Headless `SimCore`** (Week 1) | `64×64×16` microclimate grid, 5–10 cm fill-and-spill hydrology, FSPM bud graph + Pipe Model solver, JSON species loader. | Deterministic unit tests pass: mass-conserving water fill-and-spill, buds grow toward synthetic light vector and self-prune in zero light, zero per-tick GC allocations. |
| **Phase 2: Smooth Growth Vertical Slice** (Week 2) | `GrowthBridge` interpolator, spline stem builder with fixed-anchor UVs, 1 modular organ with 4-stage vertex-shader unfurling, 1 creeping moss/Physarum GPU mask. | Time-lapse capture (1× and 50× speed) confirms **zero segment popping**, **zero UV sliding**, smooth radial thickening, and natural bud-to-senescent unfurling. |
| **Phase 3: Macro Optical Realism** (Week 3) | CC0 photogrammetry hardscape, backlit vein SSS shader, waxy clearcoat vs. velvet trichome materials, 5–10 cm creek refraction shader, overhead grow-light + GI + macro DOF. | Visual audit against macro reference: clear wet/dry contrast, glowing backlit fronds with silhouetted veins, crisp glass cross-section, stable 24–30 FPS. |
| **Phase 4: Utility Fauna & Closed Loops** (Week 4) | 3 starter utility fauna classes running on 1–2 Hz Utility AI, litter-to-N conversion, canopy pruning light gaps, and spore transport across creek barriers. | Headless 1,000-day accelerated soak test verifies closed C/N/Ca cycling (no runaway litter pileup or total flora extinction). |
| **Phase 5: Full Starter Ecosystem & Polish** (Week 5+) | All 5 starter flora archetypes + 3 utility fauna running together; misting & day/night grow-light cycle; time-lapse camera presets and ecological field inspector overlay. | Sustained 30 FPS observation mode with 5 distinct microhabitats visibly differentiating over simulated weeks without manual intervention. |

---

## 9. Technical References

1. **Self-Organizing FSPM & Space Colonization:** [Palubicki et al. (SIGGRAPH 2009) — Self-Organizing Tree Models for Image Synthesis](https://www.semanticscholar.org/paper/Self-organizing-tree-models-for-image-synthesis-Palubicki-Horel/b3241047238cc4e644155c20c456ea425653b39d) and [Parametrization of Biological Assumptions in Tree FSPMs (Tree Physiology, 2024)](https://academic.oup.com/treephys/article/44/5/tpae045/7663033).
2. **Pipe Model Radial Growth:** [Shinozaki et al. Pipe Model Review in Fruit Tree & FSPM Modeling (UC Davis, 2021)](https://dejong.ucdavis.edu/sites/g/files/dgvnsk8456/files/inline-files/221%20Grisafi%2CDeJong%2C%20Tombesi%20model%20Review%202021.pdf) and [3D Plant Modeling Cross-Cutting Review (PMC)](https://pmc.ncbi.nlm.nih.gov/articles/PMC8987840/).
3. **Shader-Driven Growth & Unfurling:** [Godot UV2 GrowthShader Pattern](https://godotshaders.com/shader/growthshader/) and [Physarum Polycephalum GPU Compute Simulation (Jeff Jones Model)](https://www.novaframe.co.uk/blog/slime-mold-physarum-simulation-wallpaper).
4. **Detritivore Nutrient Cycling & Trait Ecology:** [Litter Conversion Into Detritivore Faeces Reshuffles C & N Dynamics (Functional Ecology, 2018)](https://www.researchgate.net/publication/325601830_Litter_conversion_into_detritivore_faeces_reshuffles_the_quality_control_over_C_and_N_dynamics_during_decomposition) and [Mechanistic Functional-Trait Niche Modeling (PMC)](https://pmc.ncbi.nlm.nih.gov/articles/PMC2981966/).
5. **Shallow Hydrology:** [Mei, Decaudin, & Hu (2007) — Virtual Pipes Hydraulic Simulation](https://www.semanticscholar.org/paper/Fast-Hydraulic-Erosion-Simulation-and-Visualization-Mei-Decaudin/6bd6dc1ff1259029422934480b76a61e53f86174).
6. **Rendering Stacks:** [Godot 4.7 Release Notes](https://godotengine.org/releases/4.7/), [Godot 3D Optimization Guide (2026)](https://www.strayspark.studio/blog/godot-3d-optimization-guide-2026), [Unreal Engine 5.7 & Nanite Foliage](https://www.unrealengine.com/news/unreal-engine-5-7-is-now-available), [UE Procedural Vegetation Editor Docs](https://dev.epicgames.com/documentation/unreal-engine/procedural-vegetation-editor-in-unreal-engine?lang=en-US), [NVIDIA RTXPT Path Tracer](https://github.com/NVIDIA-RTX/RTXPT), and [UE Path Tracer Docs](https://dev.epicgames.com/documentation/unreal-engine/path-tracer-in-unreal-engine).
7. **Asset & Rigging Pipelines:** [Poly Haven (CC0)](https://polyhaven.com/), [ambientCG (CC0)](https://ambientcg.com/view?id=Moss001), [Microsoft TRELLIS.2 (MIT)](https://supavoxel.com/models), [Generative 3D Model Comparison (Scenario, 2026)](https://help.scenario.com/articles/1263568892-comparing-generative-3d-models), and [UniRig & SkinTokens (MIT)](https://github.com/VAST-AI-Research/UniRig).
