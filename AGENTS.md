# AGENTS.md — Vivarium Mk 2

Vivarium Mk 2 is a 3D ecological diorama running **Godot 4.7.1 (.NET / Mono) Forward+** (`RenderClient`) paired with a pure .NET 8 headless simulation (`SimCore`). Target hardware: **NVIDIA GeForce GTX 1080** (no RT cores).

## 1. Architecture Boundaries
- **`src/SimCore/`** — Pure `.NET 8.0` class library. **Zero** Godot, rendering, or windowing imports. Deterministic (`xoshiro256**`), pre-allocated snapshot structs.
- **`src/SimCore/Snapshot/SimSnapshot.cs`** — Authoritative tick snapshot contract between `SimCore` and `RenderClient`.
- **`src/RenderClient/scripts/GrowthBridge.cs`** — Per-frame interpolator smoothing internode elongation, Pipe Model radial thickening, organ state, and fauna positions between `SimCore` ticks.
- **`src/RenderClient/`** — Godot 4.7.1 Forward+ presentation layer (`MultiMeshInstance3D`, VAT/PBR flora shaders, UI). Do not mutate authoritative simulation state outside `SimCore` APIs.
- **`src/SimCore.Tests/`** — Headless `xUnit` / `.NET` test suite.
- **`tools/`** — Blender 5.2 (`bpy`) and Python 3.14 asset, PBR, and catalog generators.

## 2. Exact Toolchain & Commands
- **Build client:**
  `dotnet build src\RenderClient\VivariumMk2.RenderClient.csproj --configuration Debug`
- **Run SimCore tests:**
  `dotnet test src\SimCore.Tests\SimCore.Tests.csproj`
- **Run Godot client:**
  `.tools\godot_mono\Godot_v4.7.1-stable_mono_win64\Godot_v4.7.1-stable_mono_win64_console.exe --path src\RenderClient`
  (or `.\run_vivarium.ps1`)
- **Tool scripts:** Run Python 3.14 or Blender 5.2 (`--background --python tools\<script>.py`) for species/organ/PBR generation.

## 3. Token-Efficiency & Navigation Rules
- **Never page through monoliths:** Locate symbols first with `rg` / `Select-String`, then call `read_file` with tight `StartLine`/`EndLine` ranges:
  - `src/RenderClient/scripts/VivariumController.cs` (~3,900 lines)
  - `tools/build_all_species_blender.py` (~5,610 lines)
  - `tools/organ_kit_generator.py` (~2,070 lines)
  - `src/SimCore/Snapshot/SimSnapshot.cs` (~1,786 lines)
  - `src/SimCore/Flora/FspmPlant.cs` (~1,255 lines)
  - `data/organ_kit_manifest.json` (~40,000 lines — query via Python/jq, never `read_file` whole)
- **Visual QA:** Batch captures or filter to failing/target species before opening individual PNGs in `captures/` so vision context stays lean.

## 4. Workspace Skills (`.agents/skills/`)
Load these workspace-local skills on demand when working in their domain:

| Skill | When to Use |
| :--- | :--- |
| `blender` | Blender 5.2 `bpy` scripting, mesh/UV/armature/export pipelines in `tools/` |
| `vegetation-artist` | Plant, tree, shrub, grass card, canopy LOD, and foliage atlas authoring |
| `lookdev` | Material, lighting, camera, and render-comparison iteration loops |
| `godot-ui-control` | Godot 4.7 `Control`/`Container` layout, anchors, themes, and focus navigation |
| `godot-particles` | `GPUParticles2D`/`3D`, `ParticleProcessMaterial`, gradients, and shader VFX |
| `game-ui-ux` | HUDs, menus, overlays, responsive scaling, and event-driven UI state |

*(Additional archived Blender/art skills live in `C:\Users\Chris\.agents\skills_archive\` if ever needed.)*
