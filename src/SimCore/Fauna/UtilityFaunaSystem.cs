using VivariumMk2.SimCore.Ecology;
using VivariumMk2.SimCore.Flora;
using VivariumMk2.SimCore.Genetics;
using VivariumMk2.SimCore.Hydrology;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Schema;
using VivariumMk2.SimCore.Substrate;

namespace VivariumMk2.SimCore.Fauna;

public enum FaunaTaskState
{
    Foraging,
    Feeding,
    Sheltering,
    Burrowing,
    Pruning,
    TransportingSpores,
    Swimming,
    Hunting,
    Flying
}

public sealed class FaunaAgent
{
    public int Id;
    public FaunaSpeciesDef Species = null!;
    public Genome Genome = Genome.Default();
    public Vec3 PositionCm;
    public float YawRad;
    public float Hunger;       // 0 = full, 1 = starving
    public float Energy = 0.8f;
    public float MoistureNeed;
    public int CarriedSpores;
    public string? CarriedSpeciesId;
    public Vec3 TargetPosCm;
    public FaunaTaskState State;
    public float StateTimerDays;
    public int TargetPlantIdx;
    public bool Alive = true;
}

/// <summary>
/// 4-Guild Non-Guardian Utility & Trophic Fauna System:
/// 1. Terrestrial Grazers / Detritivores (shredders, soil aerators, bark grazers, hoppers)
/// 2. Aquatic Grazers / Detritivores (3D swimmers/crawlers strictly inside WaterDepthCm > 1.2 cm)
/// 3. Cryptic Micro-Predators (regulate herbivore/detritivore density & recycle nutrients)
/// 4. Flying Grazers & Spore Couriers (cross water/cliff barriers & disperse propagules)
/// </summary>
public sealed class UtilityFaunaSystem
{
    public readonly List<FaunaAgent> Agents = new(64);
    public int TotalLitterShredded { get; private set; }
    public int TotalSporesDelivered { get; private set; }
    public int TotalShootsPruned { get; private set; }
    public int TotalPredationEvents { get; private set; }

    private int _nextId = 1;

    public void SpawnAgent(FaunaSpeciesDef spec, Vec3 posCm, DeterministicRng rng, Genome? genome = null)
    {
        if (Agents.Count >= 64) return;
        Agents.Add(new FaunaAgent
        {
            Id = _nextId++,
            Species = spec,
            Genome = genome ?? Genome.RandomInitial(rng),
            PositionCm = posCm,
            TargetPosCm = posCm,
            YawRad = rng.Range(0f, MathF.PI * 2f),
            Hunger = rng.Range(0.15f, 0.45f),
            Energy = 0.8f,
            State = spec.UtilityClass switch
            {
                "aquatic_grazer_detritivore" => FaunaTaskState.Swimming,
                "aquatic_predator" => FaunaTaskState.Hunting,
                "flying_grazer_scavenger" => FaunaTaskState.Flying,
                "predator" => FaunaTaskState.Hunting,
                "soil_bioturbator" => FaunaTaskState.Burrowing,
                _ => FaunaTaskState.Foraging
            }
        });
    }

    public void SeedBiomeFauna(SpeciesRegistry registry, MicroclimateGrid grid, ShallowHydrologySolver hydro, DeterministicRng rng)
    {
        Agents.Clear();
        bool hasWaterPool = false;
        for (int i = 0; i < ShallowHydrologySolver.Count; i++)
            if (hydro.WaterDepthCm[i] > 1.5f) { hasWaterPool = true; break; }

        foreach (var spec in registry.FaunaList)
        {
            if (spec.Medium == "aquatic" && !hasWaterPool)
                continue;

            int count = spec.SpeciesId switch
            {
                "shale_pill_isopod" or "glass_fan_shrimp" or "creek_keel_scud" => 2,
                _ => 1
            };

            for (int c = 0; c < count && Agents.Count < 42; c++)
            {
                if (TryPickSpawnPos(spec, grid, hydro, rng, out Vec3 pos))
                    SpawnAgent(spec, pos, rng);
            }
        }
    }

    private static bool TryPickSpawnPos(FaunaSpeciesDef spec, MicroclimateGrid grid, ShallowHydrologySolver hydro, DeterministicRng rng, out Vec3 pos)
    {
        if (spec.Medium == "aquatic")
        {
            for (int attempt = 0; attempt < 60; attempt++)
            {
                int x = rng.RangeInt(4, MicroclimateGrid.Nx - 4);
                int z = rng.RangeInt(4, MicroclimateGrid.Nz - 4);
                int idx = z * MicroclimateGrid.Nx + x;
                if (hydro.WaterDepthCm[idx] > 1.2f)
                {
                    float xCm = (x + 0.5f) * grid.CellXCm;
                    float zCm = (z + 0.5f) * grid.CellZCm;
                    float bedY = grid.TerrainHeightCm[idx];
                    pos = new Vec3(xCm, spec.MeshId == "fauna_aquatic_crawler" ? bedY + 0.15f : bedY + hydro.WaterDepthCm[idx] * 0.5f, zCm);
                    return true;
                }
            }
            pos = Vec3.Zero;
            return false;
        }
        if (spec.HabitatPreference == "riparian")
        {
            for (int attempt = 0; attempt < 35; attempt++)
            {
                Vec2 cl = grid.Hex.ClampInsideSim(rng.Range(8f, 52f), rng.Range(8f, 52f), 2.5f);
                int cx = System.Math.Clamp((int)(cl.X / grid.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int cz = System.Math.Clamp((int)(cl.Y / grid.CellZCm), 0, MicroclimateGrid.Nz - 1);
                int idx = cz * MicroclimateGrid.Nx + cx;
                if (hydro.WaterDepthCm[idx] < 0.3f && hydro.CapillaryMoisture[idx] > 0.45f)
                {
                    pos = new Vec3(cl.X, grid.SampleTerrainHeightCm(cl.X, cl.Y) + 0.05f, cl.Y);
                    return true;
                }
            }
        }
        if (spec.HabitatPreference is "sunlit" or "shade")
        {
            bool wantSun = spec.HabitatPreference == "sunlit";
            for (int attempt = 0; attempt < 25; attempt++)
            {
                Vec2 cl = grid.Hex.ClampInsideSim(rng.Range(8f, 52f), rng.Range(8f, 52f), 2.5f);
                int cx = System.Math.Clamp((int)(cl.X / grid.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int cz = System.Math.Clamp((int)(cl.Y / grid.CellZCm), 0, MicroclimateGrid.Nz - 1);
                int idx = cz * MicroclimateGrid.Nx + cx;
                float par = grid.ParLight[MicroclimateGrid.VoxelIndex(cx, 2, cz)];
                if (hydro.WaterDepthCm[idx] < 0.3f && ((wantSun && par > 0.42f) || (!wantSun && par < 0.38f)))
                {
                    pos = new Vec3(cl.X, grid.SampleTerrainHeightCm(cl.X, cl.Y) + 0.05f, cl.Y);
                    return true;
                }
            }
        }
        if (spec.MeshId == "fauna_burrower" || spec.UtilityClass == "soil_bioturbator")
        {
            Vec2 clampedB = grid.Hex.ClampInsideSim(rng.Range(12f, 48f), rng.Range(38f, 52f), 2.5f);
            float floorY = grid.SampleTerrainHeightCm(clampedB.X, clampedB.Y);
            pos = new Vec3(clampedB.X, MathF.Max(1.8f, floorY - 0.15f), clampedB.Y);
            return true;
        }
        if (spec.UtilityClass == "flying_grazer_scavenger")
        {
            Vec2 clampedF = grid.Hex.ClampInsideSim(rng.Range(10f, 50f), rng.Range(10f, 50f), 2.5f);
            pos = new Vec3(clampedF.X, grid.SampleTerrainHeightCm(clampedF.X, clampedF.Y) + rng.Range(6f, 15f), clampedF.Y);
            return true;
        }
        if (spec.UtilityClass == "canopy_pruner_courier" && grid.PilotTree != null)
        {
            var pt = grid.PilotTree;
            float ang = rng.Range(0f, MathF.PI * 2f);
            float rM = pt.Def.TrunkRadiusM * 0.78f;
            var simPt = grid.Hex.WorldXZToSimScaled(pt.AnchorM.X + MathF.Cos(ang) * rM, pt.AnchorM.Y + MathF.Sin(ang) * rM);
            var cl = grid.Hex.ClampInsideSim(simPt.X, simPt.Y, 2.0f);
            float groundY = grid.SampleTerrainHeightCm(cl.X, cl.Y);
            pos = new Vec3(cl.X, groundY + rng.Range(1.5f, 9.0f), cl.Y);
            return true;
        }

        Vec2 clamped = grid.Hex.ClampInsideSim(rng.Range(10f, 50f), rng.Range(10f, 50f), 2.5f);
        pos = new Vec3(clamped.X, grid.SampleTerrainHeightCm(clamped.X, clamped.Y) + 0.05f, clamped.Y);
        return true;
    }

    public void Step(
        float dtDays,
        float dtRealSec,
        MicroclimateGrid grid,
        ShallowHydrologySolver hydro,
        SubstrateField substrate,
        List<FspmPlant> vascularPlants,
        SurfaceColonyField colonies,
        PropaguleBank propagules,
        DeterministicRng rng)
    {
        for (int i = 0; i < Agents.Count; i++)
        {
            var a = Agents[i];
            if (!a.Alive) continue;

            a.Hunger = System.Math.Clamp(a.Hunger + a.Species.HungerRatePerDay * dtDays, 0f, 1f);
            a.StateTimerDays += dtDays;

            if (a.Species.UtilityClass == "aquatic_predator")
            {
                StepAquaticPredator(a, dtDays, dtRealSec, grid, hydro, substrate, rng);
            }
            else if (a.Species.Medium == "aquatic" || a.Species.UtilityClass == "aquatic_grazer_detritivore")
            {
                StepAquatic(a, dtDays, dtRealSec, grid, hydro, substrate, rng);
            }
            else if (a.Species.UtilityClass == "flying_grazer_scavenger")
            {
                StepFlier(a, dtDays, dtRealSec, grid, vascularPlants, propagules, rng);
            }
            else if (a.Species.UtilityClass == "predator")
            {
                StepPredator(a, dtDays, dtRealSec, grid, hydro, substrate, rng);
            }
            else if (a.Species.MeshId == "fauna_burrower" || a.Species.UtilityClass == "soil_bioturbator")
            {
                StepBioturbator(a, dtDays, dtRealSec, grid, hydro, substrate, rng);
            }
            else if (a.Species.UtilityClass == "spore_disperser")
            {
                StepSporeDisperser(a, dtDays, dtRealSec, grid, hydro, substrate, vascularPlants, colonies, propagules, rng);
            }
            else if (a.Species.PruneRatePerDay > 0.01f || a.Species.UtilityClass == "canopy_pruner_courier")
            {
                StepPrunerCourier(a, dtDays, dtRealSec, grid, hydro, vascularPlants, colonies, propagules, rng);
            }
            else
            {
                StepShredder(a, dtDays, dtRealSec, grid, hydro, substrate, rng);
            }
        }
    }

    private void StepAquatic(FaunaAgent a, float dtDays, float dtRealSec, MicroclimateGrid grid, ShallowHydrologySolver hydro, SubstrateField substrate, DeterministicRng rng)
    {
        // Strictly stay inside cells where WaterDepthCm > 0.8 cm
        int cx = System.Math.Clamp((int)(a.PositionCm.X / grid.CellXCm), 0, MicroclimateGrid.Nx - 1);
        int cz = System.Math.Clamp((int)(a.PositionCm.Z / grid.CellZCm), 0, MicroclimateGrid.Nz - 1);
        int cIdx = cz * MicroclimateGrid.Nx + cx;

        if (hydro.WaterDepthCm[cIdx] < 0.6f)
        {
            if (TryPickSpawnPos(a.Species, grid, hydro, rng, out Vec3 newPos))
            {
                a.PositionCm = newPos;
                a.TargetPosCm = newPos;
            }
            else
            {
                a.Alive = false;
            }
            return;
        }

        if ((a.TargetPosCm - a.PositionCm).LengthSquared() < 2.0f || a.StateTimerDays > 1.5f)
        {
            for (int attempt = 0; attempt < 15; attempt++)
            {
                int nx = System.Math.Clamp(cx + rng.RangeInt(-8, 9), 2, MicroclimateGrid.Nx - 3);
                int nz = System.Math.Clamp(cz + rng.RangeInt(-8, 9), 2, MicroclimateGrid.Nz - 3);
                int nIdx = nz * MicroclimateGrid.Nx + nx;
                if (hydro.WaterDepthCm[nIdx] > 1.2f)
                {
                    float tx = (nx + 0.5f) * grid.CellXCm;
                    float tz = (nz + 0.5f) * grid.CellZCm;
                    float bedY = grid.TerrainHeightCm[nIdx];
                    float ty = a.Species.MeshId == "fauna_aquatic_crawler"
                        ? bedY + 0.2f
                        : bedY + rng.Range(0.4f, MathF.Max(0.5f, hydro.WaterDepthCm[nIdx] * 0.82f));
                    a.TargetPosCm = new Vec3(tx, ty, tz);
                    a.StateTimerDays = 0f;
                    break;
                }
            }
        }

        // Benthic aeration (e.g. Tri-Shield Tadpole-Shrimp churning pool silt)
        if (a.Species.AerationBoost > 0f)
        {
            int fIdx = SubstrateField.PosToFloorIndex(a.PositionCm);
            substrate.Aeration[fIdx] = System.Math.Clamp(substrate.Aeration[fIdx] + a.Species.AerationBoost * dtDays, 0f, 1.0f);
        }

        // Graze submerged detritus -> dissolved N
        if (a.Hunger > 0.3f && substrate.CoarseLitter[cIdx] > 0.01f)
        {
            float ate = MathF.Min(substrate.CoarseLitter[cIdx], 0.08f * dtDays);
            substrate.CoarseLitter[cIdx] -= ate;
            substrate.DepositFaecalPellet(a.PositionCm, ate * 0.4f, ate * 0.35f, 0f);
            a.Hunger = MathF.Max(0f, a.Hunger - 0.25f);
        }

        Vec3 diff = a.TargetPosCm - a.PositionCm;
        float len = diff.Length();
        if (len > 0.05f)
        {
            Vec3 dir = diff * (1f / len);
            float step = MathF.Min(len, a.Species.SpeedCmPerSec * dtRealSec);
            Vec3 next = a.PositionCm + dir * step;
            int nx = System.Math.Clamp((int)(next.X / grid.CellXCm), 0, MicroclimateGrid.Nx - 1);
            int nz = System.Math.Clamp((int)(next.Z / grid.CellZCm), 0, MicroclimateGrid.Nz - 1);
            int nIdx = nz * MicroclimateGrid.Nx + nx;
            if (hydro.WaterDepthCm[nIdx] > 0.8f)
            {
                float bedY = grid.TerrainHeightCm[nIdx];
                float surfY = bedY + hydro.WaterDepthCm[nIdx] - 0.15f;
                a.PositionCm = new Vec3(next.X, System.Math.Clamp(next.Y, bedY + 0.15f, MathF.Max(bedY + 0.2f, surfY)), next.Z);
                a.YawRad = MathF.Atan2(dir.X, dir.Z);
            }
            else
            {
                a.TargetPosCm = a.PositionCm;
            }
        }
    }

    private void StepFlier(FaunaAgent a, float dtDays, float dtRealSec, MicroclimateGrid grid, List<FspmPlant> plants, PropaguleBank propagules, DeterministicRng rng)
    {
        if ((a.TargetPosCm - a.PositionCm).LengthSquared() < 4.0f || a.StateTimerDays > 2.2f)
        {
            // Visit a vascular plant to pick up pollen/spores or fly across enclosure
            if (plants.Count > 0 && a.CarriedSpores == 0 && rng.NextFloat() < 0.55f)
            {
                var p = plants[rng.RangeInt(0, plants.Count)];
                var n = p.Internodes[rng.RangeInt(0, p.Internodes.Count)];
                a.TargetPosCm = n.TipPosCm + new Vec3(0f, 1.5f, 0f);
                a.CarriedSpores = 2;
                a.CarriedSpeciesId = p.Species.SpeciesId;
            }
            else
            {
                Vec2 cl = grid.Hex.ClampInsideSim(rng.Range(8f, 52f), rng.Range(8f, 52f), 2.5f);
                float ty = grid.SampleTerrainHeightCm(cl.X, cl.Y) + rng.Range(6f, 16f);
                a.TargetPosCm = new Vec3(cl.X, ty, cl.Y);

                if (a.CarriedSpores > 0 && a.CarriedSpeciesId != null)
                {
                    float dropY = grid.SampleTerrainHeightCm(a.PositionCm.X, a.PositionCm.Z);
                    propagules.Deposit(a.CarriedSpeciesId, new Vec3(a.PositionCm.X, dropY, a.PositionCm.Z), Genome.RandomInitial(rng));
                    a.CarriedSpores = 0;
                    TotalSporesDelivered++;
                }
            }
            a.StateTimerDays = 0f;
        }
        Move3D(a, dtRealSec, 1.25f, grid);
    }

    private void StepPredator(FaunaAgent a, float dtDays, float dtRealSec, MicroclimateGrid grid, ShallowHydrologySolver hydro, SubstrateField substrate, DeterministicRng rng)
    {
        // Hunt nearby terrestrial detritivores/grazers only when hungry and prey count > 8
        if (a.Hunger > 0.55f && Agents.Count > 10)
        {
            int preyIdx = -1;
            float bestDistSq = 144f; // 12 cm sense radius
            for (int i = 0; i < Agents.Count; i++)
            {
                var other = Agents[i];
                if (!other.Alive || other.Id == a.Id || other.Species.UtilityClass is "predator" or "aquatic_predator" || other.Species.Medium == "aquatic")
                    continue;
                float dSq = (other.PositionCm - a.PositionCm).LengthSquared();
                if (dSq < bestDistSq) { bestDistSq = dSq; preyIdx = i; }
            }

            if (preyIdx >= 0)
            {
                var prey = Agents[preyIdx];
                a.TargetPosCm = prey.PositionCm;
                if (bestDistSq < 1.8f)
                {
                    // Non-lethal pinch/nibble unless population is high, recycling N to floor
                    substrate.DepositFaecalPellet(a.PositionCm, 0.08f, 0.06f, 0.02f);
                    a.Hunger = 0.05f;
                    TotalPredationEvents++;
                }
                MoveOnFloor(a, dtRealSec, grid);
                return;
            }
        }

        if ((a.TargetPosCm - a.PositionCm).LengthSquared() < 4.0f || a.StateTimerDays > 2.0f)
        {
            float tx = rng.Range(6f, 54f);
            float tz = rng.Range(6f, 54f);
            a.TargetPosCm = new Vec3(tx, grid.SampleTerrainHeightCm(tx, tz) + 0.05f, tz);
            a.StateTimerDays = 0f;
        }
        MoveOnFloor(a, dtRealSec, grid);
    }

    private void StepShredder(FaunaAgent a, float dtDays, float dtRealSec, MicroclimateGrid grid, ShallowHydrologySolver hydro, SubstrateField substrate, DeterministicRng rng)
    {
        if (a.State == FaunaTaskState.Feeding)
        {
            if (a.StateTimerDays > 0.35f || a.Hunger < 0.1f) { a.State = FaunaTaskState.Foraging; a.StateTimerDays = 0f; }
            return;
        }

        int bestLitter = -1;
        float bestDistSq = 1e6f;
        for (int i = 0; i < substrate.LitterTokens.Count; i++)
        {
            var tok = substrate.LitterTokens[i];
            if (!tok.Active) continue;
            float dSq = (tok.PositionCm - a.PositionCm).LengthSquared();
            if (dSq < bestDistSq) { bestDistSq = dSq; bestLitter = i; }
        }

        if (bestLitter >= 0)
        {
            var tok = substrate.LitterTokens[bestLitter];
            a.TargetPosCm = tok.PositionCm;
            if (bestDistSq < 3.2f)
            {
                float consumed = MathF.Min(tok.BiomassMg, a.Species.LitterShredRatePerDay * 8.0f * dtDays);
                tok.BiomassMg -= consumed;
                substrate.DepositFaecalPellet(a.PositionCm, consumed * 0.04f, consumed * tok.NRatio * a.Species.NReleaseEfficiency * 0.18f, consumed * tok.CaRatio * 0.12f);
                if (tok.BiomassMg <= 0.1f) { tok.Active = false; TotalLitterShredded++; }
                substrate.LitterTokens[bestLitter] = tok;
                a.Hunger = MathF.Max(0f, a.Hunger - 0.35f);
                a.State = FaunaTaskState.Feeding;
                a.StateTimerDays = 0f;
                return;
            }
        }
        else if ((a.TargetPosCm - a.PositionCm).LengthSquared() < 4.0f || a.StateTimerDays > 1.5f)
        {
            float tx = rng.Range(8f, 52f);
            float tz = rng.Range(8f, 52f);
            for (int attempt = 0; attempt < 6; attempt++)
            {
                float candX = rng.Range(8f, 52f);
                float candZ = rng.Range(8f, 52f);
                int cx = System.Math.Clamp((int)(candX / grid.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int cz = System.Math.Clamp((int)(candZ / grid.CellZCm), 0, MicroclimateGrid.Nz - 1);
                int idx = cz * MicroclimateGrid.Nx + cx;
                float moist = hydro.CapillaryMoisture[idx];
                float par = grid.ParLight[MicroclimateGrid.VoxelIndex(cx, 2, cz)];
                if (hydro.WaterDepthCm[idx] < 0.35f
                    && moist >= a.Species.PreferredMoisture[0] - 0.1f && moist <= a.Species.PreferredMoisture[1] + 0.1f
                    && par >= a.Species.PreferredPar[0] - 0.1f && par <= a.Species.PreferredPar[1] + 0.1f)
                {
                    tx = candX;
                    tz = candZ;
                    break;
                }
            }
            a.TargetPosCm = new Vec3(tx, grid.SampleTerrainHeightCm(tx, tz) + 0.05f, tz);
            a.StateTimerDays = 0f;
        }
        MoveOnFloor(a, dtRealSec, grid);
    }

    private void StepBioturbator(FaunaAgent a, float dtDays, float dtRealSec, MicroclimateGrid grid, ShallowHydrologySolver hydro, SubstrateField substrate, DeterministicRng rng)
    {
        int idx = SubstrateField.PosToFloorIndex(a.PositionCm);
        substrate.Aeration[idx] = System.Math.Clamp(substrate.Aeration[idx] + a.Species.AerationBoost * dtDays, 0f, 1.0f);
        if (substrate.CoarseLitter[idx] > 0.02f)
        {
            float mixed = MathF.Min(substrate.CoarseLitter[idx], 0.08f * dtDays);
            substrate.CoarseLitter[idx] -= mixed;
            substrate.DepositFaecalPellet(a.PositionCm, mixed * 0.7f, mixed * 0.15f, 0f);
        }

        if ((a.TargetPosCm - a.PositionCm).LengthSquared() < 2.2f || a.StateTimerDays > 2.5f)
        {
            bool wantRiparian = a.Species.HabitatPreference == "riparian";
            Vec3 bestTarget = a.PositionCm;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                Vec2 clamped = grid.Hex.ClampInsideSim(a.PositionCm.X + rng.Range(-8f, 8f), a.PositionCm.Z + rng.Range(-8f, 8f), 2.2f);
                int cx = System.Math.Clamp((int)(clamped.X / grid.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int cz = System.Math.Clamp((int)(clamped.Y / grid.CellZCm), 0, MicroclimateGrid.Nz - 1);
                int cIdx = cz * MicroclimateGrid.Nx + cx;
                if (hydro.WaterDepthCm[cIdx] < 0.6f && (!wantRiparian || hydro.CapillaryMoisture[cIdx] > 0.4f || attempt == 7))
                {
                    float floorY = grid.SampleTerrainHeightCm(clamped.X, clamped.Y);
                    bestTarget = new Vec3(clamped.X, MathF.Max(1.5f, floorY - 0.1f), clamped.Y);
                    break;
                }
            }
            a.TargetPosCm = bestTarget;
            a.StateTimerDays = 0f;
        }
        Move3D(a, dtRealSec, 0.5f, grid);
    }

    private void StepAquaticPredator(FaunaAgent a, float dtDays, float dtRealSec, MicroclimateGrid grid, ShallowHydrologySolver hydro, SubstrateField substrate, DeterministicRng rng)
    {
        int cx = System.Math.Clamp((int)(a.PositionCm.X / grid.CellXCm), 0, MicroclimateGrid.Nx - 1);
        int cz = System.Math.Clamp((int)(a.PositionCm.Z / grid.CellZCm), 0, MicroclimateGrid.Nz - 1);
        int cIdx = cz * MicroclimateGrid.Nx + cx;

        if (hydro.WaterDepthCm[cIdx] < 0.6f)
        {
            if (TryPickSpawnPos(a.Species, grid, hydro, rng, out Vec3 newPos))
            {
                a.PositionCm = newPos;
                a.TargetPosCm = newPos;
            }
            else
            {
                a.Alive = false;
            }
            return;
        }

        if (a.Hunger > 0.50f)
        {
            int preyIdx = -1;
            float bestDistSq = 160f;
            int aquaticPreyCount = 0;
            for (int i = 0; i < Agents.Count; i++)
            {
                var other = Agents[i];
                if (!other.Alive || other.Id == a.Id || other.Species.Medium != "aquatic" || other.Species.UtilityClass == "aquatic_predator")
                    continue;
                aquaticPreyCount++;
                float dSq = (other.PositionCm - a.PositionCm).LengthSquared();
                if (dSq < bestDistSq) { bestDistSq = dSq; preyIdx = i; }
            }

            if (preyIdx >= 0 && aquaticPreyCount > 2)
            {
                var prey = Agents[preyIdx];
                a.TargetPosCm = prey.PositionCm;
                if (bestDistSq < 2.2f)
                {
                    substrate.DepositFaecalPellet(a.PositionCm, 0.09f, 0.07f, 0.02f);
                    a.Hunger = 0.05f;
                    TotalPredationEvents++;
                }
            }
        }

        if ((a.TargetPosCm - a.PositionCm).LengthSquared() < 2.5f || a.StateTimerDays > 1.6f)
        {
            for (int attempt = 0; attempt < 15; attempt++)
            {
                int nx = System.Math.Clamp(cx + rng.RangeInt(-9, 10), 2, MicroclimateGrid.Nx - 3);
                int nz = System.Math.Clamp(cz + rng.RangeInt(-9, 10), 2, MicroclimateGrid.Nz - 3);
                int nIdx = nz * MicroclimateGrid.Nx + nx;
                if (hydro.WaterDepthCm[nIdx] > 1.2f)
                {
                    float tx = (nx + 0.5f) * grid.CellXCm;
                    float tz = (nz + 0.5f) * grid.CellZCm;
                    float bedY = grid.TerrainHeightCm[nIdx];
                    float ty = bedY + rng.Range(0.35f, MathF.Max(0.45f, hydro.WaterDepthCm[nIdx] * 0.78f));
                    a.TargetPosCm = new Vec3(tx, ty, tz);
                    a.StateTimerDays = 0f;
                    break;
                }
            }
        }

        Vec3 diff = a.TargetPosCm - a.PositionCm;
        float len = diff.Length();
        if (len > 0.05f)
        {
            Vec3 dir = diff * (1f / len);
            float step = MathF.Min(len, a.Species.SpeedCmPerSec * dtRealSec);
            Vec3 next = a.PositionCm + dir * step;
            int nx = System.Math.Clamp((int)(next.X / grid.CellXCm), 0, MicroclimateGrid.Nx - 1);
            int nz = System.Math.Clamp((int)(next.Z / grid.CellZCm), 0, MicroclimateGrid.Nz - 1);
            int nIdx = nz * MicroclimateGrid.Nx + nx;
            if (hydro.WaterDepthCm[nIdx] > 0.8f)
            {
                float bedY = grid.TerrainHeightCm[nIdx];
                float surfY = bedY + hydro.WaterDepthCm[nIdx] - 0.15f;
                a.PositionCm = new Vec3(next.X, System.Math.Clamp(next.Y, bedY + 0.15f, MathF.Max(bedY + 0.2f, surfY)), next.Z);
                a.YawRad = MathF.Atan2(dir.X, dir.Z);
            }
            else
            {
                a.TargetPosCm = a.PositionCm;
            }
        }
    }

    private void StepSporeDisperser(
        FaunaAgent a, float dtDays, float dtRealSec, MicroclimateGrid grid, ShallowHydrologySolver hydro,
        SubstrateField substrate, List<FspmPlant> vascularPlants, SurfaceColonyField colonies, PropaguleBank propagules, DeterministicRng rng)
    {
        if (a.Species.AerationBoost > 0f)
        {
            int idx = SubstrateField.PosToFloorIndex(a.PositionCm);
            substrate.Aeration[idx] = System.Math.Clamp(substrate.Aeration[idx] + a.Species.AerationBoost * dtDays, 0f, 1.0f);
        }

        if (a.CarriedSpores > 0 && a.State == FaunaTaskState.TransportingSpores)
        {
            if ((a.TargetPosCm - a.PositionCm).LengthSquared() < 4.5f)
            {
                int fIdx = SubstrateField.PosToFloorIndex(a.TargetPosCm);
                if (hydro.WaterDepthCm[fIdx] < 0.15f)
                {
                    colonies.MossCoverage[fIdx] = MathF.Max(colonies.MossCoverage[fIdx], 0.18f);
                    if (a.CarriedSpeciesId != null)
                        propagules.Deposit(a.CarriedSpeciesId, a.TargetPosCm, Genome.RandomInitial(rng));
                    TotalSporesDelivered++;
                }
                a.CarriedSpores = 0;
                a.State = FaunaTaskState.Foraging;
                a.StateTimerDays = 0f;
            }
            else MoveOnFloor(a, dtRealSec, grid);
            return;
        }

        if (a.CarriedSpores == 0 && vascularPlants.Count > 0 && rng.NextFloat() < 0.35f * dtDays)
        {
            var plant = vascularPlants[rng.RangeInt(0, vascularPlants.Count)];
            a.CarriedSpores = System.Math.Min(a.Species.SporeCarryCapacity, 2);
            a.CarriedSpeciesId = plant.Species.SpeciesId;
            if (a.CarriedSpores > 0)
            {
                a.State = FaunaTaskState.TransportingSpores;
                Vec2 cl = grid.Hex.ClampInsideSim(rng.Range(8f, 52f), rng.Range(8f, 52f), 2.2f);
                a.TargetPosCm = new Vec3(cl.X, grid.SampleTerrainHeightCm(cl.X, cl.Y) + 0.05f, cl.Y);
                a.StateTimerDays = 0f;
                return;
            }
        }

        StepShredder(a, dtDays, dtRealSec, grid, hydro, substrate, rng);
    }

    private void StepPrunerCourier(
        FaunaAgent a, float dtDays, float dtRealSec, MicroclimateGrid grid, ShallowHydrologySolver hydro,
        List<FspmPlant> vascularPlants, SurfaceColonyField colonies, PropaguleBank propagules, DeterministicRng rng)
    {
        if (a.CarriedSpores > 0 && a.State == FaunaTaskState.TransportingSpores)
        {
            if ((a.TargetPosCm - a.PositionCm).LengthSquared() < 6.0f)
            {
                int fIdx = SubstrateField.PosToFloorIndex(a.TargetPosCm);
                if (hydro.WaterDepthCm[fIdx] < 0.1f)
                {
                    colonies.MossCoverage[fIdx] = MathF.Max(colonies.MossCoverage[fIdx], 0.22f);
                    if (a.CarriedSpeciesId != null)
                        propagules.Deposit(a.CarriedSpeciesId, a.TargetPosCm, Genome.RandomInitial(rng));
                    TotalSporesDelivered++;
                }
                a.CarriedSpores = 0;
                a.State = FaunaTaskState.Foraging;
                a.StateTimerDays = 0f;
            }
            else Move3D(a, dtRealSec, 0.8f, grid);
            return;
        }

        if (a.Hunger > 0.45f && vascularPlants.Count > 0)
        {
            int pIdx = a.TargetPlantIdx % vascularPlants.Count;
            var plant = vascularPlants[pIdx];
            if (plant.Internodes.Count > 12)
            {
                a.TargetPosCm = plant.Internodes[^1].TipPosCm;
                if ((a.TargetPosCm - a.PositionCm).LengthSquared() < 5.0f && plant.TryPruneDistalShoot(rng))
                {
                    TotalShootsPruned++;
                    a.Hunger = MathF.Max(0f, a.Hunger - 0.45f);
                    a.CarriedSpores = System.Math.Min(a.Species.SporeCarryCapacity, a.CarriedSpores + 2);
                    a.CarriedSpeciesId = plant.Species.SpeciesId;
                    if (a.CarriedSpores > 0)
                    {
                        a.State = FaunaTaskState.TransportingSpores;
                        float crossX = a.PositionCm.X < 30f ? rng.Range(36f, 52f) : rng.Range(8f, 24f);
                        float crossZ = rng.Range(14f, 48f);
                        Vec2 cl = grid.Hex.ClampInsideSim(crossX, crossZ, 2.2f);
                        a.TargetPosCm = new Vec3(cl.X, grid.SampleTerrainHeightCm(cl.X, cl.Y) + 0.5f, cl.Y);
                        a.StateTimerDays = 0f;
                        return;
                    }
                }
                Move3D(a, dtRealSec, 0.8f, grid);
                return;
            }
        }

        if ((a.TargetPosCm - a.PositionCm).LengthSquared() < 4.0f || a.StateTimerDays > 2.0f)
        {
            if (grid.PilotTree != null)
            {
                var pt = grid.PilotTree;
                float ang = rng.Range(0f, MathF.PI * 2f);
                float rM = pt.Def.TrunkRadiusM * 0.78f;
                var simPt = grid.Hex.WorldXZToSimScaled(pt.AnchorM.X + MathF.Cos(ang) * rM, pt.AnchorM.Y + MathF.Sin(ang) * rM);
                Vec2 cl = grid.Hex.ClampInsideSim(simPt.X, simPt.Y, 2.0f);
                a.TargetPosCm = new Vec3(cl.X, grid.SampleTerrainHeightCm(cl.X, cl.Y) + rng.Range(1.2f, 9.5f), cl.Y);
            }
            else
            {
                Vec2 cl = grid.Hex.ClampInsideSim(rng.Range(14f, 46f), rng.Range(16f, 42f), 2.5f);
                a.TargetPosCm = new Vec3(cl.X, grid.SampleTerrainHeightCm(cl.X, cl.Y) + rng.Range(1.5f, 8.0f), cl.Y);
            }
            a.TargetPlantIdx = rng.RangeInt(0, System.Math.Max(1, vascularPlants.Count));
            a.StateTimerDays = 0f;
        }
        Move3D(a, dtRealSec, 0.7f, grid);
    }

    private static void MoveOnFloor(FaunaAgent a, float dtRealSec, MicroclimateGrid grid)
    {
        Vec3 diff = a.TargetPosCm - a.PositionCm;
        Vec3 flat = new(diff.X, 0f, diff.Z);
        float len = flat.Length();
        if (len > 0.05f)
        {
            Vec3 dir = flat * (1f / len);
            float step = MathF.Min(len, a.Species.SpeedCmPerSec * dtRealSec);
            Vec2 clamped = grid.Hex.ClampInsideSim(a.PositionCm.X + dir.X * step, a.PositionCm.Z + dir.Z * step, 2.0f);
            a.PositionCm = new Vec3(clamped.X, grid.SampleTerrainHeightCm(clamped.X, clamped.Y) + 0.05f, clamped.Y);
            a.YawRad = MathF.Atan2(dir.X, dir.Z);
        }
    }

    private static void Move3D(FaunaAgent a, float dtRealSec, float speedScale, MicroclimateGrid? grid = null)
    {
        Vec3 diff = a.TargetPosCm - a.PositionCm;
        float len = diff.Length();
        if (len > 0.05f)
        {
            Vec3 dir = diff * (1f / len);
            float step = MathF.Min(len, a.Species.SpeedCmPerSec * speedScale * dtRealSec);
            Vec3 next = a.PositionCm + dir * step;
            if (grid != null)
            {
                Vec2 cl = grid.Hex.ClampInsideSim(next.X, next.Z, 1.8f);
                next = new Vec3(cl.X, next.Y, cl.Y);
            }
            a.PositionCm = next;
            a.YawRad = MathF.Atan2(dir.X, dir.Z);
        }
    }
}
