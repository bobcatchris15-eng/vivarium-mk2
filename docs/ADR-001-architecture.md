# ADR-001: Vivarium Mk 2 Rendering & Simulation Architecture

- **Status:** Accepted
- **Date:** 2026-12-01
- **Decision Makers:** Autonomous Agent (Phase 0 Architecture Decision Gate)

## 1. Hardware & Toolchain Audit

| Component | Measured Local Environment |
| :--- | :--- |
| **GPU** | NVIDIA GeForce GTX 1080 (8192 MiB VRAM, Pascal, Driver 581.57, Vulkan 1.3 capable, **no hardware RT cores**) |
| **CPU** | AMD Ryzen 5 1600 Six-Core Processor (6C / 12T) |
| **RAM** | 31.9 GB |
| **Installed SDKs & Tools** | `.NET 8.0.425 SDK`, `Godot 4.7.1 (.NET / Mono) Forward+`, `Blender 5.2.0 LTS`, `Python 3.14`, `Git`, `gltf-validator`, `meshoptimizer` |

## 2. Candidate Evaluation Matrix

Weighted Rubric:
1. **Smooth Runtime Morphogenesis Fidelity (30%)**
2. **Macro Optical Realism at 30 FPS (30%)**
3. **Agent Iteration & Headless Testability (25%)**
4. **Asset Pipeline Friction (15%)**

| Candidate | Morphogenesis (30%) | Macro Optics (30%) | Iteration & Testing (25%) | Asset Pipeline (15%) | Weighted Score | Disqualification / Notes |
| :--- | :---: | :---: | :---: | :---: | :---: | :--- |
| **Option A: Godot 4.7.1 (.NET) Forward+ + Pure C# `SimCore`** | 5.0 | 4.0 | 5.0 | 4.5 | **4.63** | Runs natively on GTX 1080 with headroom; zero-engine-import `SimCore` tested via `dotnet test`; direct `MultiMeshInstance3D` + VAT shader control. |
| **Option B: Unreal Engine 5.7 (Nanite Foliage + Lumen)** | 3.0 | 5.0 | 2.0 | 3.5 | **3.43** | Requires RTX 4070+ hardware floor; UE5 not installed; Nanite/WPO friction for arbitrary runtime FSPM morphogenesis. |
| **Option C: Slow-Tick FSPM + Progressive Path Tracer (RTXPT / UE PT)** | 4.0 | 5.0 | 2.0 | 3.0 | **3.65** | **Disqualified on target hardware:** GTX 1080 lacks hardware RT cores (RTX 4070+ floor). |

## 3. Decision

Select **Option A: Godot 4.7.1 (.NET) Forward+ (`RenderClient`) + Pure C# (.NET 8) (`SimCore`)** connected by a per-frame **`GrowthBridge`** morphological interpolator.

### Architectural Boundaries
1. **`SimCore` (`src/SimCore`)**: Pure `.NET 8.0` class library with zero Godot/rendering imports. Deterministic (`xoshiro256**`), headless, `0.5–2.0 Hz` ecological clock, pre-allocated snapshot structs.
2. **`GrowthBridge` (`src/RenderClient/scripts/GrowthBridge.cs`)**: Per-frame interpolator (`24–30 Hz+`) smoothing internode elongation, Pipe Model radial thickening, organ `(maturity, turgor, chlorophyll, senescence)` vectors, and fauna positions between `SimCore` ticks.
3. **`RenderClient` (`src/RenderClient`)**: Godot 4.7.1 Forward+ diorama (`60 × 60 × 45 cm` enclosed vivarium) with CC0 Poly Haven photogrammetry, Blender 5.2 4-stage VAT modular organs, `BACKLIGHT` mesophyll translucency, shallow creek screen-space refraction, SSIL/SSAO/AgX tonemapping, and macro DOF.

## 4. Phase 0 / Vertical-Slice GTX 1080 Benchmark Metrics

Measured via `Godot 4.7.1 Forward+ (.NET 8)` at `1600×900` (MSAA 4x, SSIL, SSAO, AgX tonemapping, `CameraAttributesPractical` macro DOF) using `--capture-verify`:

| Metric | Measured Value | Target |
| :--- | :--- | :--- |
| **GPU** | NVIDIA GeForce GTX 1080 | GTX 1660+ |
| **Average Frame Time** | **12.80 ms** (**78.1 FPS**, P95: **18.17 ms**) | ≤ 33.3 ms (≥ 30 FPS) |
| **Catalog Scale** | **19** presets, **130** flora (18 VAT families), **20** non-guardian fauna (4 guilds) | Full Mk 1 variety (0 Guardians) |
| **Day 90 Vascular Internodes** | 365 | Smooth Hermite-curved Pipe-Model stems |
| **Day 90 Modular Organs** | 705 | 4-stage VAT + Species Optical LUT |
| **Day 90 Drip-Moss Coverage** | 10.5% | Active creek-margin colony |
| **SimCore Headless Tests** | 6/6 Passed (all 19 presets, save/load, 1,000-day soak) | Zero GC / deterministic |
