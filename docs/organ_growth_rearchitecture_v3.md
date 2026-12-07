# Vivarium Mk 2 — Organ-Level Tropic Growth, Spatial Tessellation & Ecological Architecture (v3 — Agent Execution Playbook)

**Status:** Authoritative Implementation Spec for Coding Agents  
**Target:** `Vivarium Mk 2` (`SimCore`, `RenderClient`, `tools/`, `data/species/`, `SimCore.Tests`)  
**Performance Target:** GTX 1080 locked framerate, zero steady-state GC in `SimCore` / `SimSnapshot` / `GrowthBridge`, strict cross-machine determinism

---

## 0. READ FIRST — Explicit Non-Goals & Anti-Shortcut Red Lines

### Explicit Non-Goals
- **Save-file backward compatibility is a NON-GOAL.** Do **NOT** write migration shims, legacy deserializers, or version-1 fallbacks in `WorldSerializer.cs`. Bump the save format version cleanly, serialize only the new organ-graph state, and discard/reject old saves.
- **Maintaining dual flora pipelines is a NON-GOAL.** Do **NOT** keep `PackSpeciesFloraMultiMeshes`, `stage1.glb`, `stage2_v*.glb`, or the old 18 generic VAT organ families "as a fallback." Milestone 4 deletes them completely.

### Anti-Shortcut Red Lines (DO NOT VIOLATE)
An agent that violates any rule below has **failed the task**, even if `dotnet build` passes:

| Forbidden Shortcut | Why It Ruins the Game | Required Standard |
|---|---|---|
| **Uniform "average" species tuning** (e.g. setting `phototropism = 0.5`, `lifespan = 120` on all 71 species) | Makes all 71 species behave like reskinned copies of one bland plant. | Every species MUST be tuned to one of the 8 contrasting ecological guilds in Section 5 with dramatic numerical separation (e.g., N-fixers vs. heavy N-consumers, 18-day fungi vs. 300-day cycads). |
| **Plain spheres for leaves/fronds** in `SpatialOccupancyIndex` | Creates bloated vertical bubbles that either float leaves apart or let flat blades slice through each other. | Implement exact `LeafDisc` (anisotropic tangent radius + thin normal thickness) and `FrondCapsule` / `StemCapsule` segment distance (literal code in Section 2). |
| **Straight cylinder stems** without Catmull-Rom, collar flares, or `COLOR_0` | Turns lush Blender flora into grey plastic pipes. | Port `_catmull_rom`, nodal collar flares, and `COLOR_0` (`JointAO`, `AnatomicalTag`, `WartPropensity`, `SubOrganID`) into `StemMeshBuilder.cs` (literal code in Section 6). |
| **Wall-clock organ maturity** (`org.Maturity = AgeDays / LifespanDays`) | Forces stunted/shaded plants to march linearly to full size. | Organ `Maturity` advances **only** from Borchert-Honda allocated carbon (literal code in Section 3). |
| **Blocking player transplants** on shade, crowding, or low nitrogen | Prevents the player from "digging a hole and sticking in a seedling." | `IntroduceFlora()` ALWAYS plants on physically valid substrate with a starter `ReservePool`. Only `PropaguleBank` gates on crowding/N/shade. |
| **Weak/tautological unit tests** (`Assert.True(plants.Count > 0)`) | Hides broken feedback loops and bland behavior. | Implement the **exact** numerical assertions in Section 7 (`litSideRatio >= 0.70`, `climberMaxY > 18cm`, `inPlaneOverlap < 5%`, etc.). |
| **"Cute / bright / cartoon" organ meshes** | Breaks Vivarium Mk 2's near-photorealistic, uncanny, utilitarian ecology aesthetic. | Use `tools/organ_kit_generator.py`'s tactile, lumpy, niche-adapted anatomy (leaf-sheath pseudostems, raised sori, corky galls, lacy stinkhorn veils, peristome pitchers). |

---

## 1. Root-Cause Audit of Current Mk 2 Code

| File | Current Bug / Bottleneck | Required Structural Replacement |
|---|---|---|
| `src/SimCore/Microclimate/MicroclimateGrid.cs` | `RecomputeParLight()` only runs when `_parDirty` is set (bud break or grow-light delta > 0.01). Single-voxel `AddLeafAreaAt(..., 0.14f)` casts ~4% shade. `VpdKpa` is computed every tick and never read by flora. | Splat organ projected area across 3D footprint in `LeafAreaDensity`; recompute `ParLight` every `4` ticks (or on dirty event); add `SampleLadGradient(Vec3)`; feed `VpdKpa` into stomatal turgor. |
| `src/SimCore/Substrate/SubstrateField.cs` | `ConsumeNitrogen` hits 1 cell; no root-radius depletion, no N-fixation, no litter-fuel consumption, no gradients. | Add `ConsumeNitrogenRadius`, `FixNitrogenRadius`, `SampleNitrogenGradient`, `SampleLitterGradient`, `ConsumeLitterRadius`, and mycorrhizal mineralization boost. |
| `src/SimCore/Flora/FspmPlant.cs` | `CarbonPool` clamped at `>= 0.05f` (immortal); organ `Maturity` = age; carbon pooled globally; no crown shyness, no leaf-mosaic relaxation, no facultative climbing. | Remove `0.05f` floor; add `ReservePool`, `PlantAgeDays`, superlinear upkeep (`biomass^1.2`), Borchert-Honda allocation, generalized tropism, facultative climb/creep, apical release, and `SpatialOccupancyIndex` queries. |
| `src/SimCore/Ecology/PropaguleBank.cs` | `EvaluateSuitability()` ignores `Nitrogen`, `LAD`, and neighbor crowns; hardcoded upright species ID list. | Gate wild germination on `Nitrogen`, `LAD`, and crown spacing; add `GerminationCue` dormancy breaks (`MistPulse`, `CanopyGapParJump`, `LitterHotspot`). |
| `src/SimCore/Snapshot/SimSnapshot.cs` | No plant death/removal pass in `VivariumSimulation.Step()`; `CaptureSnapshot()` floors `Maturity` at `0.45f`; `PreviewFlora()` rejects placements on low suitability. | Add plant death pass (final spores + litter tokens); remove `0.45f` floor; restrict `PreviewFlora()` to hard physical impossibilities only. |
| `src/SimCore/Persistence/WorldSerializer.cs` | Serializes legacy whole-plant state. | Bump format version; serialize new `FspmPlant` organ-graph (`ReservePool`, `PlantAgeDays`, `Internodes`, `Buds`, `Organs`) cleanly. **Zero backward-compat shims.** |
| `src/RenderClient/GrowthBridge.cs` & `StemMeshBuilder.cs` | `PackSpeciesFloraMultiMeshes()` renders whole-plant GLBs scaled `0.84 -> 1.06` with hard stage 1->2 pop at `0.68`. | Dirty-flagged Catmull-Rom `StemMeshBuilder` + per-species organ-kit `MultiMesh`es driven by `OrganSnap`; delete `PackSpeciesFloraMultiMeshes`. |

---

## 2. Pillar 1 — Literal Zero-GC `SpatialOccupancyIndex` (Crown Shyness + Leaf-Mosaic Tessellation)

Create `src/SimCore/Spatial/SpatialOccupancyIndex.cs`. **Do not simplify `LeafDisc` to a sphere or use `Dictionary`/`List` per cell.**

```csharp
using System;
using VivariumMk2.SimCore.Math;

namespace VivariumMk2.SimCore.Spatial;

public enum VolumeKind : byte { StemCapsule, FrondCapsule, LeafDisc, SolidOrgan }

[Flags]
public enum OccupancyLayer : byte
{
    None      = 0,
    WoodyStem = 1 << 0, // Lignified stems/trunks (repels shrubs, attracts climbers!)
    SoftShoot = 1 << 1, // Young green shoots & petioles
    Foliage   = 1 << 2, // Leaves & fronds
    GroundMat = 1 << 3, // Prostrate creepers & cushions
    Fruiting  = 1 << 4  // Fungi, galls, pods, pitchers
}

public struct SpatialVolume
{
    public int PlantId;
    public int PartId;         // NodeId or OrganId
    public int ParentPartId;   // Excluded so child never repels its own attachment node
    public VolumeKind Kind;
    public OccupancyLayer Layer;
    public Vec3 PointA;        // Base / disc center (cm)
    public Vec3 PointB;        // Tip (capsules) OR unit surface normal (LeafDisc)
    public float RadiusCm;     // Stem radius, blade half-width, or disc radius
    public float ThicknessCm;  // Vertical thickness for LeafDisc (0.3–0.8 cm)
    public float Shyness;      // 0 = intertwines freely, 1 = strict crown shyness
}

/// <summary>
/// Pre-allocated, deterministic 2.0 cm uniform 3D CSR spatial grid over 60 x 45 x 60 cm.
/// Zero steady-state heap allocations.
/// </summary>
public sealed class SpatialOccupancyIndex
{
    public const float CellCm = 2.0f;
    public const int Nx = 30;
    public const int Ny = 23;
    public const int Nz = 30;
    public const int TotalCells = Nx * Ny * Nz; // 20,700 cells

    private readonly SpatialVolume[] _volumes = new SpatialVolume[16384];
    private int _volumeCount;

    private readonly int[] _cellCounts  = new int[TotalCells];
    private readonly int[] _cellOffsets = new int[TotalCells + 1];
    private readonly int[] _cellCursor  = new int[TotalCells];
    private readonly int[] _cellEntries = new int[65536];

    public void Clear() => _volumeCount = 0;

    public void AddVolume(in SpatialVolume v)
    {
        if (_volumeCount < _volumes.Length)
            _volumes[_volumeCount++] = v;
    }

    public void Build()
    {
        Array.Clear(_cellCounts);

        // Pass 1: count cell overlaps
        for (int i = 0; i < _volumeCount; i++)
        {
            GetCellBounds(_volumes[i], out int x0, out int x1, out int y0, out int y1, out int z0, out int z1);
            for (int y = y0; y <= y1; y++)
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                        _cellCounts[(y * Nz + z) * Nx + x]++;
        }

        // Prefix sum
        int sum = 0;
        for (int c = 0; c < TotalCells; c++)
        {
            _cellOffsets[c] = sum;
            _cellCursor[c] = sum;
            sum += _cellCounts[c];
        }
        _cellOffsets[TotalCells] = sum;

        // Pass 2: scatter volume indices in canonical (PlantId, PartId) order
        for (int i = 0; i < _volumeCount; i++)
        {
            GetCellBounds(_volumes[i], out int x0, out int x1, out int y0, out int y1, out int z0, out int z1);
            for (int y = y0; y <= y1; y++)
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int cell = (y * Nz + z) * Nx + x;
                        int dst = _cellCursor[cell]++;
                        if (dst < _cellEntries.Length)
                            _cellEntries[dst] = i;
                    }
        }
    }

    /// <summary>
    /// Exact anisotropic distance from point P to a SpatialVolume (capsule or thin LeafDisc).
    /// Returns signed clearance (&lt; 0 means penetration) and unit normal pointing away from volume.
    /// </summary>
    public static float SignedClearance(Vec3 p, float probeRadiusCm, in SpatialVolume v, out Vec3 pushDir)
    {
        if (v.Kind is VolumeKind.StemCapsule or VolumeKind.FrondCapsule)
        {
            Vec3 ab = v.PointB - v.PointA;
            float abSq = ab.LengthSquared();
            float t = abSq > 1e-6f ? System.Math.Clamp(Vec3.Dot(p - v.PointA, ab) / abSq, 0f, 1f) : 0f;
            Vec3 closest = v.PointA + ab * t;
            Vec3 diff = p - closest;
            float dist = diff.Length();
            pushDir = dist > 1e-5f ? diff * (1f / dist) : Vec3.Up;
            return dist - (v.RadiusCm + probeRadiusCm);
        }

        if (v.Kind == VolumeKind.LeafDisc)
        {
            // Anisotropic disc: thin along normal PointB, wide (RadiusCm) in tangent plane.
            Vec3 n = v.PointB; // unit normal
            Vec3 d = p - v.PointA;
            float axial = Vec3.Dot(d, n);
            Vec3 radialVec = d - n * axial;
            float radialDist = radialVec.Length();

            float axialExcess = MathF.Max(0f, MathF.Abs(axial) - (v.ThicknessCm * 0.5f + probeRadiusCm * 0.35f));
            float radialExcess = MathF.Max(0f, radialDist - (v.RadiusCm + probeRadiusCm));

            if (axialExcess > 0f || radialExcess > 0f)
            {
                float outside = MathF.Sqrt(axialExcess * axialExcess + radialExcess * radialExcess);
                pushDir = (radialVec + n * axial).Normalized();
                return outside;
            }
            // Penetrating: push along whichever axis resolves fastest (encourages clean vertical shingling!)
            float penAxial = (v.ThicknessCm * 0.5f + probeRadiusCm * 0.35f) - MathF.Abs(axial);
            float penRadial = (v.RadiusCm + probeRadiusCm) - radialDist;
            if (penAxial < penRadial * 0.65f)
            {
                pushDir = axial >= 0f ? n : -1f * n;
                return -penAxial;
            }
            pushDir = radialDist > 1e-5f ? radialVec * (1f / radialDist) : new Vec3(1f, 0f, 0f);
            return -penRadial;
        }

        // SolidOrgan sphere
        Vec3 sd = p - v.PointA;
        float sdist = sd.Length();
        pushDir = sdist > 1e-5f ? sd * (1f / sdist) : Vec3.Up;
        return sdist - (v.RadiusCm + probeRadiusCm);
    }

    // Implement 3 public query methods using the exact same 3x3x3 cell neighborhood loop:
    // 1. ComputeStemRepulsion(Vec3 tipCm, float stemRadiusCm, int plantId, int nodeId, int parentId,
    //                         OccupancyLayer avoidMask, float selfWeight, float neighborWeight)
    // 2. ScoreOrganPose(in SpatialVolume candidate, OccupancyLayer avoidMask, out Vec3 escapeDir, out float maxOverlap)
    // 3. TryFindNearestSupport(Vec3 tipCm, float detectCm, int plantId, OccupancyLayer climbMask,
    //                          out Vec3 closestPt, out Vec3 normal)

    private static void GetCellBounds(in SpatialVolume v, out int x0, out int x1, out int y0, out int y1, out int z0, out int z1)
    {
        float r = v.RadiusCm + 0.5f;
        Vec3 minP = v.Kind is VolumeKind.StemCapsule or VolumeKind.FrondCapsule
            ? new Vec3(MathF.Min(v.PointA.X, v.PointB.X) - r, MathF.Min(v.PointA.Y, v.PointB.Y) - r, MathF.Min(v.PointA.Z, v.PointB.Z) - r)
            : new Vec3(v.PointA.X - r, v.PointA.Y - r, v.PointA.Z - r);
        Vec3 maxP = v.Kind is VolumeKind.StemCapsule or VolumeKind.FrondCapsule
            ? new Vec3(MathF.Max(v.PointA.X, v.PointB.X) + r, MathF.Max(v.PointA.Y, v.PointB.Y) + r, MathF.Max(v.PointA.Z, v.PointB.Z) + r)
            : new Vec3(v.PointA.X + r, v.PointA.Y + r, v.PointA.Z + r);

        x0 = System.Math.Clamp((int)(minP.X / CellCm), 0, Nx - 1);
        x1 = System.Math.Clamp((int)(maxP.X / CellCm), 0, Nx - 1);
        y0 = System.Math.Clamp((int)(minP.Y / CellCm), 0, Ny - 1);
        y1 = System.Math.Clamp((int)(maxP.Y / CellCm), 0, Ny - 1);
        z0 = System.Math.Clamp((int)(minP.Z / CellCm), 0, Nz - 1);
        z1 = System.Math.Clamp((int)(maxP.Z / CellCm), 0, Nz - 1);
    }
}
```

---

## 3. Pillar 2 — Literal `FspmPlant` Economics, Tropism, VPD & Mortality

### 3.1 Generalized Meristem Steering & Facultative Climbing (`FspmPlant.cs`)
Every tick, each unlignified `Internode` (and every breaking `Bud`) computes:

```csharp
// 1. Check unified physical support (HardscapeSDF + PilotTree bark + other plants' WoodyStem capsules)
bool hasSupport = false;
Vec3 supPt = default, supNrm = Vec3.Up;
if (Species.Tropisms.FacultativeClimber)
{
    float hardSdf = layout.EvaluateHardscapeSdfCm(tip, out Vec3 hardNrm);
    float treeSdf = grid.PilotTree != null ? grid.PilotTree.EvaluateBarkSdfCm(tip, out Vec3 treeNrm) : 999f;
    float bestSdf = hardSdf < treeSdf ? hardSdf : treeSdf;
    Vec3 bestNrm  = hardSdf < treeSdf ? hardNrm : treeNrm;

    if (occupancy.TryFindNearestSupport(tip, Species.Tropisms.ThigmoDetectCm, PlantId,
            Species.Spatial.ClimbLayers, out Vec3 shrubPt, out Vec3 shrubNrm))
    {
        float shrubDist = Vec3.Distance(tip, shrubPt);
        if (shrubDist < bestSdf) { bestSdf = shrubDist; bestNrm = shrubNrm; }
    }

    if (bestSdf < Species.Tropisms.ThigmoDetectCm)
    {
        hasSupport = true;
        supNrm = bestNrm;
    }
}

// 2. Combine resource gradients + crown shyness repulsion
Vec3 parGrad   = grid.SampleParGradient(tip);
Vec3 ladGrad   = grid.SampleLadGradient(tip);
Vec2 moistGrad = hydro.SampleMoistureGradient(tip);
Vec2 nGrad     = substrate.SampleNitrogenGradient(tip);
Vec3 shyRepel  = occupancy.ComputeStemRepulsion(
    tip, node.RadiusCm, PlantId, node.Id, node.ParentId,
    Species.Spatial.AvoidLayers, Species.Spatial.SelfAvoidance, Species.Spatial.NeighborShyness);

Vec3 steer = parGrad * Species.Tropisms.Phototropism
           - ladGrad * Species.Tropisms.CrowdAvoidance
           + new Vec3(moistGrad.X, 0f, moistGrad.Y) * Species.Tropisms.Hydrotropism
           + new Vec3(nGrad.X,     0f, nGrad.Y)     * Species.Tropisms.Nitrotropism
           + shyRepel
           + Vec3.Up * Species.Tropisms.Gravitropism;

// 3. Facultative branch: climb support if present, else creep prostrate across soil
if (hasSupport)
{
    Vec3 tangent = (node.Direction - supNrm * Vec3.Dot(node.Direction, supNrm)).Normalized();
    steer += (tangent * 0.7f - supNrm * 0.45f + Vec3.Up * 0.65f) * Species.Tropisms.Thigmotropism;
    node.IsClimbing = true;
}
else if (Species.Tropisms.ProstrateWhenUnsupported && !IsEpiphyticOrElevated)
{
    // Hug terrain and chase moisture/nitrogen gaps horizontally
    float floorY = grid.SampleTerrainHeightCm(tip.X, tip.Z);
    Vec3 tNrm = grid.SampleTerrainNormal(tip.X, tip.Z);
    Vec3 horiz = (steer - tNrm * Vec3.Dot(steer, tNrm)).Normalized();
    steer = horiz * 1.2f + (tip.Y > floorY + 0.55f ? -1f * tNrm * 0.6f : tNrm * 0.35f);
    node.IsClimbing = false;
}
```

### 3.2 Borchert-Honda Subtree Allocation, VPD Turgor & Universal Mortality
- **VPD Stomatal Coupling:** Sample `float vpd = grid.SampleVpd(worldPos)`. Compute `float stomatal = System.Math.Clamp(1.0f - vpd * 0.35f * Species.Economy.VpdSensitivity, 0.25f, 1.0f)`. Scale both `targetTurgor` and organ photosynthesis by `stomatal`. Misting drops `VpdKpa`, visibly perking up drooping ferns/aroids within seconds.
- **2-Pass Allocation:**
  1. *Bottom-Up:* Compute each organ's local net carbon (`(par - lightComp) * turgor * chlorophyll * stomatal * area * ageEfficiency - organMaintenance`, or `substrate.ConsumeLitterRadius(...) * moistFactor` for saprotrophs). Accumulate `SubtreeVigor` upward on every `Internode`.
  2. *Top-Down:* Distribute `CarbonPool` to children weighted by `MathF.Pow(MathF.Max(0.01f, child.SubtreeVigor), 1.35f)`. Organ `Maturity` advances **only** from its allocated carbon share.
- **Apical Release:** In `TryPruneDistalShoot` (and player removal/trimming), when a leader node dies, immediately set `bud.Dormancy *= 0.25f` on all dormant axillary buds within 2 hops down the parent chain—creating bushier lateral regrowth below any cut.
- **Leaf-Mosaic Tessellation:**
  - *At Organ Spawn:* Test 8 candidate azimuths × 2 pitch offsets (`-0.12`, `+0.18` rad) via `occupancy.ScoreOrganPose(...)` and pick the pose minimizing `overlap * 3.0f - localPar`.
  - *While Unfolding (`org.Maturity < 0.85f`):* If `ScoreOrganPose` reports `maxOverlap > 0.05f`, smoothly rotate `org.YawRad` and `org.PitchRad` along `escapeDir` (`maxStep = 0.25f * dtDays`) and softly cap `org.ScaleCm` if boxed in on all sides.
- **Universal Mortality & Transplant Grace:**
  - `ageFrac = PlantAgeDays / Species.Economy.MaxLifespanDays`. Beyond `ageFrac > 0.72f`, `ageEfficiency = MathF.Max(0.15f, 1.0f - (ageFrac - 0.72f) / 0.28f * 0.85f)`.
  - `totalMaintenance = baseUpkeep * MathF.Pow(totalBiomass, Species.Economy.MaintenanceExponent) * dtDays`.
  - Remove the `0.05f` floor on `CarbonPool`. Drain `CarbonPool` first, then `ReservePool`.
  - `IntroduceFlora()` sets `ReservePool = Species.Economy.TransplantReserveDays * baseUpkeep`; wild `Propagules` start at `15%`.
  - At `ageFrac > 0.80f` or `ReservePool < 0.25f * maxReserve` (once per lifetime), emit a final burst of propagules.
  - When `ReservePool <= 0f && CarbonPool <= 0f`, `VivariumSimulation.Step()` removes the plant, spawns 2–5 biomass-scaled `LitterToken`s, and calls `Microclimate.MarkParDirty()`.

---

## 4. Pillar 3 — Spatial Feedback & Germination Cues (`MicroclimateGrid.cs`, `SubstrateField.cs`, `PropaguleBank.cs`)

- **`MicroclimateGrid.cs`:**
  - Add `AddCanopyArea(Vec3 centerCm, float radiusCm, float ladAmount)` splatting across all covered `(x, y, z)` voxels.
  - Run `RecomputeParLight()` every `4` sim ticks (or immediately when `_parDirty` is set).
  - Add `SampleLadGradient(Vec3 posCm)` and `SampleVpd(Vec3 posCm)`.
- **`SubstrateField.cs`:**
  - Add `ConsumeNitrogenRadius(Vec3 rootPos, float radiusCm, float amount)` with linear falloff `1 - d/r`.
  - Add `FixNitrogenRadius(Vec3 rootPos, float radiusCm, float amount, float cap)` (only increases cells where `DissolvedNitrogen < cap`).
  - Add `SampleNitrogenGradient(Vec3)`, `SampleLitterGradient(Vec3)`, `ConsumeLitterRadius(Vec3, float radiusCm, float amount)`.
  - **Mycorrhizal Bonus:** In `StepDecomposition()`, if a cell has active fungal mycelium or `Physarum.TrailMap > 0.2f`, boost `CoarseLitter -> DissolvedNitrogen` mineralization by `1.35x`.
- **`PropaguleBank.cs`:**
  - Wild germination requires `DissolvedNitrogen >= economy.MinGerminationNitrogen` (unless `nitrogen_fixation_rate > 0` or `litter_fuel_affinity > 0`), `LeafAreaDensity <= economy.MaxGerminationLad`, and no overlapping plant crown within `minSpacingCm`.
  - Respect `GerminationCue`: `MistPulse` requires recent mist / `Moisture > 0.72`; `CanopyGapParJump` requires `localPar - prevPar > 0.15` or `localPar > optimalPar * 0.85`; `LitterHotspot` requires `CoarseLitter > 0.25`.

---

## 5. Pillar 4 — Literal Contrasting Species JSON Examples (Anti-Bland Reference)

**DO NOT average these numbers together.** Use these 4 literal species JSON blocks as the calibration anchors when populating all 71 species in `tools/generate_mk2_catalog.py`:

### Example A: Nitrogen-Fixing Pioneer Groundcover (`jade_shamrock_sorrel_mat`)
```json
{
  "species_id": "jade_shamrock_sorrel_mat",
  "habit": "BranchingVascular",
  "tropisms": { "phototropism": 0.45, "crowd_avoidance": 0.55, "hydrotropism": 0.40, "nitrotropism": 0.05, "gravitropism": 0.05, "thigmotropism": 0.0, "facultative_climber": false, "prostrate_when_unsupported": true },
  "spatial":  { "self_avoidance": 0.35, "neighbor_shyness": 0.45, "avoid_layers": ["Foliage", "GroundMat"], "climb_layers": [], "leaf_thickness_cm": 0.25, "can_intertwine": true },
  "economy":  { "shade_strategy": "AvoidEtiolate", "germination_cue": "Steady", "light_compensation_point": 0.14, "optimal_par": 0.55, "vpd_sensitivity": 0.35, "maintenance_exponent": 1.12, "max_lifespan_days": 110.0, "transplant_reserve_days": 14.0, "root_radius_cm": 4.5, "nitrogen_uptake_rate": 0.0, "nitrogen_fixation_rate": 0.022, "nitrogen_fix_cap": 0.55, "min_germination_nitrogen": 0.02, "max_germination_lad": 0.45, "litter_fuel_affinity": 0.0 }
}
```

### Example B: Facultative Climber / Ground-Runner (`thigmotropic_resin_strangler`)
```json
{
  "species_id": "thigmotropic_resin_strangler",
  "habit": "BranchingVascular",
  "tropisms": { "phototropism": 0.80, "crowd_avoidance": 0.45, "hydrotropism": 0.30, "nitrotropism": 0.35, "gravitropism": 0.15, "thigmotropism": 0.95, "thigmo_detect_cm": 5.5, "facultative_climber": true, "prostrate_when_unsupported": true },
  "spatial":  { "self_avoidance": 0.55, "neighbor_shyness": 0.65, "avoid_layers": ["Foliage"], "climb_layers": ["WoodyStem"], "leaf_thickness_cm": 0.35, "can_intertwine": true },
  "economy":  { "shade_strategy": "AvoidEtiolate", "germination_cue": "Steady", "light_compensation_point": 0.16, "optimal_par": 0.72, "vpd_sensitivity": 0.30, "maintenance_exponent": 1.18, "max_lifespan_days": 210.0, "transplant_reserve_days": 18.0, "root_radius_cm": 5.0, "nitrogen_uptake_rate": 0.016, "nitrogen_fixation_rate": 0.0, "min_germination_nitrogen": 0.14, "max_germination_lad": 0.60, "litter_fuel_affinity": 0.0 }
}
```

### Example C: Deep-Shade Broadening Rosette Fern (`silt_umbrella_fern`)
```json
{
  "species_id": "silt_umbrella_fern",
  "habit": "RosetteCrown",
  "tropisms": { "phototropism": 0.50, "crowd_avoidance": 0.85, "hydrotropism": 0.45, "nitrotropism": 0.20, "gravitropism": 0.35, "thigmotropism": 0.0, "facultative_climber": false, "prostrate_when_unsupported": false },
  "spatial":  { "self_avoidance": 0.85, "neighbor_shyness": 0.90, "avoid_layers": ["Foliage", "WoodyStem"], "climb_layers": [], "leaf_thickness_cm": 0.45, "can_intertwine": false },
  "economy":  { "shade_strategy": "BroadenHorizontal", "germination_cue": "MistPulse", "light_compensation_point": 0.05, "optimal_par": 0.30, "vpd_sensitivity": 0.80, "maintenance_exponent": 1.15, "max_lifespan_days": 240.0, "transplant_reserve_days": 18.0, "root_radius_cm": 5.5, "nitrogen_uptake_rate": 0.012, "nitrogen_fixation_rate": 0.0, "min_germination_nitrogen": 0.12, "max_germination_lad": 0.85, "litter_fuel_affinity": 0.0 }
}
```

### Example D: Saprotrophic Litter-Chasing Fungus (`lattice_veil_stinkhorn`)
```json
{
  "species_id": "lattice_veil_stinkhorn",
  "habit": "FruitingMycelium",
  "tropisms": { "phototropism": 0.0, "crowd_avoidance": 0.60, "hydrotropism": 0.70, "nitrotropism": 0.0, "gravitropism": 0.90, "thigmotropism": 0.0, "facultative_climber": false, "prostrate_when_unsupported": false },
  "spatial":  { "self_avoidance": 0.80, "neighbor_shyness": 0.75, "avoid_layers": ["Fruiting", "WoodyStem"], "climb_layers": [], "leaf_thickness_cm": 1.0, "can_intertwine": false },
  "economy":  { "shade_strategy": "Saprotrophic", "germination_cue": "LitterHotspot", "light_compensation_point": 0.0, "optimal_par": 0.10, "vpd_sensitivity": 0.85, "maintenance_exponent": 1.05, "max_lifespan_days": 16.0, "transplant_reserve_days": 6.0, "root_radius_cm": 6.0, "nitrogen_uptake_rate": 0.0, "nitrogen_fixation_rate": 0.0, "min_germination_nitrogen": 0.0, "max_germination_lad": 1.5, "litter_fuel_affinity": 1.0 }
}
```

*(Map the remaining 67 species across the 8 ecological guilds: N-Fixers, Facultative Climbers, Deep-Shade Broadening Understory, Sunlit Glade Pioneers, High-Draw Structural Competitors, Saprotrophic Fungi, Hydrotropic/Aquatic Flora, and Arid/Epiphyte Stress-Tolerators.)*

---

## 6. Pillar 5 — RenderClient Visual Parity & Performance Optimization

### 6.1 `StemMeshBuilder.cs` (Dirty-Flagged Catmull-Rom + Collar Flares + `COLOR_0`)
- **Dirty check:** Cache `(InternodeCount, LengthChecksum, RadiusChecksum)` per plant. Skip mesh rebuild when delta `< 0.5 mm`.
- **Spline & Vertex Attributes:** For each connected internode chain, evaluate Catmull-Rom (2–3 subs/segment), apply a `1.22x` exponential collar flare at parent forks, and emit `UV` (tileable bark), `UV2` (`x = 1.0`, `y = root-to-crown`), and `COLOR_0` (`R = JointAO` 0.25 at forks -> 1.0 exposed, `G = Mathf.Lerp(0.30f, 0.55f, lignification * stemWoodiness)`, `B = wartMask`, `A = subId`). Render using each species' existing `species_pbr_flora.gdshader` stem PBR textures.

### 6.2 Continuous `UV2.y` Unfurling in `species_pbr_flora.gdshader`
Add directly inside `vertex()` right before `MODEL_MATRIX` transform:

```glsl
// Continuous organ unfurling driven by OrganSnap.Maturity (abs(v_custom.x) in 0..1)
float org_mat = clamp(abs(v_custom.x), 0.02, 1.0);
if (!is_slime && part_tag < 1.5) {
    // Smooth scale-in along base-to-tip so new leaves unfold rather than pop
    float unfold = smoothstep(0.0, 1.0, org_mat);
    float curl = (1.0 - unfold) * tip_t * tip_t;
    // Fern/leaf distal curl inward while juvenile, opening smoothly to 0 at maturity=1
    float curl_ang = curl * 1.45;
    float cc = cos(curl_ang);
    float sc = sin(curl_ang);
    vec2 yz = vec2(local_v.y * cc - local_v.z * sc, local_v.y * sc + local_v.z * cc);
    local_v.y = yz.x;
    local_v.z = yz.y;
    local_v *= mix(0.18, 1.0, unfold);
}
```

### 6.3 Resource & GTX 1080 Optimization Rules
1. **Plant Sleep State:** Mature plants with `|netCarbon| < 0.005`, zero active buds, and zero unfolding organs step at `1/8th` tick frequency until a neighbor dies/prunes within `12 cm`, `PAR` shifts `> 0.08`, or mist fires.
2. **Strict Organ & Triangle Caps:** Max `OrganInstance` per plant: Stratum 2 = `24`, Stratum 3 = `14`, Stratum 4 = `8`. Max `2,200` tris per organ GLB enforced by `tools/organ_kit_generator.py`.
3. **Zero per-plant Godot Nodes:** All instances of `(SpeciesId, KitPartKind, VariantIdx)` pack into 1 `MultiMesh` (~120–180 draw calls total for the entire island).

---

## 7. Agentic Cutover Plan & Literal Acceptance Tests

Execute strictly in order. Paste command outputs proving each gate passed before starting the next milestone.

### Milestone 1 — `SimCore` Spatial Index, Tropism, Economics, Mortality & Save Bump
- **Tasks:** Implement `SpatialOccupancyIndex`, schema extensions + all 71 species in `generate_mk2_catalog.py`, `MicroclimateGrid` + `SubstrateField` spatial feedback, `FspmPlant` Borchert-Honda/tropism/mortality/apical-release, `PropaguleBank` gating/cues, `SimSnapshot` death pass, and `WorldSerializer` v2 format bump (no legacy compat).
- **Mandatory Literal `SimCore.Tests` Gate (`dotnet test`):**

```csharp
[Fact]
public void Test_AsymmetricPhototropism()
{
    // Place bladder_gourd_shrub next to an opaque hardscape wall blocking -X light.
    // Run 45 sim days. Assert >= 70% of attached organs have X > RootPosCm.X.
    Assert.True(litOrganRatio >= 0.70f, $"Expected >=0.70 lit-side organs, got {litOrganRatio:F2}");
}

[Fact]
public void Test_FacultativeClimber_ClimbsSupportAndCreepsWhenUnsupported()
{
    // Plant A (thigmotropic_resin_strangler) 2 cm from PilotTree/woody shrub; Plant B in open soil.
    // Run 60 sim days.
    Assert.True(climberMaxYCm - climberRootY > 14.0f, "Supported climber must grow vertically");
    Assert.True(prostrateMaxYCm - prostrateRootY < 5.5f, "Unsupported climber must stay prostrate");
    Assert.True(prostrateHorizSpreadCm > 10.0f, "Unsupported climber must creep horizontally");
}

[Fact]
public void Test_CrownShynessAndLeafMosaic_NoInPlaneClipping()
{
    // Plant 2 healthy silt_umbrella_fern 5 cm apart in bright, fertile soil (neither starved).
    // Run 50 sim days. Measure in-plane LeafDisc overlap fraction across all cross-plant leaf pairs.
    Assert.True(overlapPairFraction < 0.05f, $"Expected <5% clipping leaf pairs, got {overlapPairFraction:P1}");
}

[Fact]
public void Test_NitrogenFixerEnrichesDepletedSoil()
{
    // Set local DissolvedNitrogen = 0.08f. Plant jade_shamrock_sorrel_mat. Run 35 sim days.
    Assert.True(nAfter > nBefore + 0.06f, $"N-fixer must enrich soil: before={nBefore:F3}, after={nAfter:F3}");
}

[Fact]
public void Test_TransplantStuntedThenEventuallyDies()
{
    // IntroduceFlora("cinder_plume_bottlebrush", deepShadePos) where PAR < 0.06.
    Assert.True(planted, "IntroduceFlora must never reject player transplant for shade/crowding");
    // Step 12 sim days -> must still be alive & stunted (meanMaturity < 0.45f)
    Assert.True(aliveAtDay12 && maturityAtDay12 < 0.45f);
    // Step to day 60 -> must be dead and removed, having spawned LitterTokens
    Assert.False(aliveAtDay60);
    Assert.True(litterSpawned > 0);
}

[Fact]
public void Test_UniversalSenescenceAndGapSuccession()
{
    // Mature short-lived pioneer in ideal light past MaxLifespanDays -> dies, floor PAR rises > +0.15, litter > 0.
}

[Fact]
public void Test_ApicalReleaseAndVpdTurgor()
{
    // Pruning distal leader wakes dormant axillary buds within 5 days; misting restores high-VPD fern Turgor by > +0.15.
}

[Fact]
public void Test_ZeroGcAndDeterminism()
{
    // Two identical 120-day runs produce bit-identical snapshot checksums and 0 bytes allocated in SpatialOccupancyIndex.Build().
}
```

### Milestone 2 — Full 71-Species Modular Organ Kits (`tools/organ_kit_generator.py`)
- **Tasks:** Expand `tools/organ_kit_generator.py` to generate `crown.glb`, `leaf_*.glb`, and `organ_*.glb` for all 71 plantable species.
- **Gate:** `python3 tools/organ_kit_generator.py --dry-run --species all` AND `blender --background --python tools/organ_kit_generator.py -- --species all` exit 0 with 0 validation errors (`<= 2,200` tris/mesh, pivot `(0,0,0)`, valid `UV2` + `COLOR_0`).

### Milestone 3 — Unified `RenderClient` Assembly & Shader Unfurling
- **Tasks:** Upgrade `StemMeshBuilder.cs` (dirty-flagged Catmull-Rom + collars + `COLOR_0`), rewire `GrowthBridge.cs` and `VivariumController.cs` to bind `OrganSnap` to organ-kit `MultiMesh`es, add `UV2.y` unfurling to `species_pbr_flora.gdshader`.
- **Gate:** `dotnet build` exits 0 with zero warnings; lookdev & island screenshot captures confirm PBR parity (sori, stinkhorn veil, bark collars, dappled shadows, non-clipping leaf mosaics).

### Milestone 4 — Hard Deletion & Anti-87% Verification
- **Delete Completely:**
  - `GrowthBridge.PackSpeciesFloraMultiMeshes` and `SpeciesMeshLoader` stage1/stage2 loaders.
  - Legacy 18-family generic VAT organ code (`SpeciesRegistry.OrganFamilyNames`, `PackOrganMultiMeshes` legacy VAT path).
  - All `stage1.glb`, `stage2.glb`, `stage2_v*.glb` files under `src/RenderClient/assets/species/`.
  - All hardcoded species-ID lists in `GrowthBridge.cs`, `PropaguleBank.cs`, and `SpeciesSchemas.cs`.
- **Mandatory Shell Verification Gate:**
  - `rg "PackSpeciesFloraMultiMeshes|stage1\.glb|stage2_v" src/` returns **0 matches**.
  - `dotnet test` passes 100% of tests (including all 8 new Milestone 1 tests).
  - Godot headless boot + 180-day soak passes with 0 missing-asset warnings and locked GTX 1080 frame times.
