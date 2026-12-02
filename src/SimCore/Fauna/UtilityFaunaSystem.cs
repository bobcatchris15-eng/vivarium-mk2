using VivariumMk2.SimCore.Flora;
using VivariumMk2.SimCore.Hydrology;
using VivariumMk2.SimCore.Layout;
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
    TransportingSpores
}

public sealed class FaunaAgent
{
    public int Id;
    public FaunaSpeciesDef Species = null!;
    public Vec3 PositionCm;
    public Vec3 VelocityCmPerSec;
    public float YawRad;
    public float Hunger;       // 0 = full, 1 = starving
    public float MoistureNeed; // 0 = hydrated, 1 = desiccated
    public int CarriedSpores;
    public Vec3 TargetPosCm;
    public FaunaTaskState State;
    public float StateTimerDays;
    public int TargetPlantIdx;
    public int TargetInternodeIdx;
}

/// <summary>
/// Trait-driven Utility AI for the 3 biomass-transport fauna guilds:
/// 1. Litter Shredders (convert litter tokens -> N-rich faecal humus)
/// 2. Soil Bioturbators (aerate damp humus along glass walls & floor)
/// 3. Selective Canopy Pruners / Spore Couriers (prune crowded shoots & disperse spores across creek)
/// </summary>
public sealed class UtilityFaunaSystem
{
    public readonly List<FaunaAgent> Agents = new(32);
    public int TotalLitterShredded { get; private set; }
    public int TotalSporesDelivered { get; private set; }
    public int TotalShootsPruned { get; private set; }

    private int _nextId = 1;

    public void SeedStarterFauna(SpeciesRegistry registry, DeterministicRng rng)
    {
        var shredder = registry.GetFauna("pebble_back_shredder");
        var aerator = registry.GetFauna("glass_edge_aerator");
        var grazer = registry.GetFauna("lichen_fringe_grazer");

        // 5 Pebble-Back Shredders near riparian litter pockets
        for (int i = 0; i < 5; i++)
        {
            float x = rng.Range(10f, 50f);
            float z = rng.Range(10f, 50f);
            float y = VivariumLayout.EvaluateTerrainHeightCm(x, z) + 0.3f;
            Agents.Add(new FaunaAgent
            {
                Id = _nextId++,
                Species = shredder,
                PositionCm = new Vec3(x, y, z),
                TargetPosCm = new Vec3(x, y, z),
                YawRad = rng.Range(0f, MathF.PI * 2f),
                Hunger = rng.Range(0.2f, 0.5f),
                State = FaunaTaskState.Foraging
            });
        }

        // 4 Glass-Edge Aerators along the front/side glass soil cross-section
        float[] edgeX = [14f, 27f, 42f, 52f];
        for (int i = 0; i < edgeX.Length; i++)
        {
            float x = edgeX[i];
            float z = 59.7f; // flush against front glass cross-section!
            float floorY = VivariumLayout.EvaluateTerrainHeightCm(x, z);
            float y = System.Math.Max(1.6f, floorY - rng.Range(1.4f, 3.0f));
            Agents.Add(new FaunaAgent
            {
                Id = _nextId++,
                Species = aerator,
                PositionCm = new Vec3(x, y, z),
                TargetPosCm = new Vec3(x + 4f, y, z),
                YawRad = 0f,
                Hunger = 0.3f,
                State = FaunaTaskState.Burrowing
            });
        }

        // 3 Lichen-Fringe Grazers on driftwood & canopy
        for (int i = 0; i < 3; i++)
        {
            float x = rng.Range(18f, 42f);
            float z = rng.Range(20f, 38f);
            Agents.Add(new FaunaAgent
            {
                Id = _nextId++,
                Species = grazer,
                PositionCm = new Vec3(x, 18f + i * 3f, z),
                TargetPosCm = new Vec3(x, 20f, z),
                YawRad = rng.Range(0f, MathF.PI * 2f),
                Hunger = 0.35f,
                State = FaunaTaskState.Foraging
            });
        }
    }

    public void Step(
        float dtDays,
        float dtRealSec,
        MicroclimateGrid grid,
        ShallowHydrologySolver hydro,
        SubstrateField substrate,
        List<FspmPlant> vascularPlants,
        SurfaceColonyField colonies,
        DeterministicRng rng)
    {
        for (int i = 0; i < Agents.Count; i++)
        {
            var a = Agents[i];
            a.Hunger = System.Math.Clamp(a.Hunger + a.Species.HungerRatePerDay * dtDays, 0f, 1f);
            float localMoist = grid.SampleMoisture(a.PositionCm);
            a.MoistureNeed = localMoist < a.Species.PreferredMoisture[0] ? (a.Species.PreferredMoisture[0] - localMoist) * 2f : 0f;
            a.StateTimerDays += dtDays;

            switch (a.Species.UtilityClass)
            {
                case "litter_shredder":
                    StepShredder(a, dtDays, dtRealSec, hydro, substrate, rng);
                    break;
                case "soil_bioturbator":
                    StepBioturbator(a, dtDays, dtRealSec, substrate, rng);
                    break;
                case "canopy_pruner_courier":
                    StepPrunerCourier(a, dtDays, dtRealSec, hydro, vascularPlants, colonies, rng);
                    break;
            }
        }
    }

    private void StepShredder(FaunaAgent a, float dtDays, float dtRealSec, ShallowHydrologySolver hydro, SubstrateField substrate, DeterministicRng rng)
    {
        // Utility score: seek litter when hungry, seek damp creek margin when dry
        if (a.State == FaunaTaskState.Feeding)
        {
            if (a.StateTimerDays > 0.35f || a.Hunger < 0.1f)
            {
                a.State = FaunaTaskState.Foraging;
                a.StateTimerDays = 0f;
            }
            return;
        }

        // Find nearest active litter token
        int bestLitter = -1;
        float bestDistSq = 1e6f;
        for (int i = 0; i < substrate.LitterTokens.Count; i++)
        {
            var tok = substrate.LitterTokens[i];
            if (!tok.Active) continue;
            float dSq = (tok.PositionCm - a.PositionCm).LengthSquared();
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestLitter = i;
            }
        }

        if (bestLitter >= 0)
        {
            var tok = substrate.LitterTokens[bestLitter];
            a.TargetPosCm = tok.PositionCm;
            if (bestDistSq < 3.2f)
            {
                // Shred litter -> deposit N-rich faecal humus pellet
                float consumed = MathF.Min(tok.BiomassMg, a.Species.LitterShredRatePerDay * 8.0f * dtDays);
                tok.BiomassMg -= consumed;
                float nRelease = consumed * tok.NRatio * a.Species.NReleaseEfficiency * 0.18f;
                float caRelease = consumed * tok.CaRatio * 0.12f;
                substrate.DepositFaecalPellet(a.PositionCm, consumed * 0.04f, nRelease, caRelease);

                if (tok.BiomassMg <= 0.1f)
                {
                    tok.Active = false;
                    TotalLitterShredded++;
                }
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
            a.TargetPosCm = new Vec3(tx, VivariumLayout.EvaluateTerrainHeightCm(tx, tz) + 0.3f, tz);
            a.StateTimerDays = 0f;
        }

        MoveOnFloor(a, dtRealSec, hydro);
    }

    private void StepBioturbator(FaunaAgent a, float dtDays, float dtRealSec, SubstrateField substrate, DeterministicRng rng)
    {
        // Crawl slowly along the front glass cross-section (z ~ 57.5 cm) and side glass, aerating soil
        int idx = SubstrateField.PosToFloorIndex(a.PositionCm);
        substrate.Aeration[idx] = System.Math.Clamp(substrate.Aeration[idx] + a.Species.AerationBoost * dtDays, 0f, 1.0f);

        // Gently mix coarse litter into humus
        if (substrate.CoarseLitter[idx] > 0.02f)
        {
            float mixed = MathF.Min(substrate.CoarseLitter[idx], 0.08f * dtDays);
            substrate.CoarseLitter[idx] -= mixed;
            substrate.DepositFaecalPellet(a.PositionCm, mixed * 0.7f, mixed * 0.15f, 0f);
        }

        Vec3 delta = a.TargetPosCm - a.PositionCm;
        if (delta.LengthSquared() < 2.2f || a.StateTimerDays > 2.5f)
        {
            float nx = System.Math.Clamp(a.PositionCm.X + rng.Range(-10f, 10f), 6f, 54f);
            float nz = rng.NextFloat() < 0.75f ? 57.5f : rng.Range(42f, 57.5f);
            float floorY = VivariumLayout.EvaluateTerrainHeightCm(nx, nz);
            float ny = System.Math.Clamp(floorY - rng.Range(1.2f, 3.2f), 1.2f, floorY - 0.6f);
            a.TargetPosCm = new Vec3(nx, ny, nz);
            a.StateTimerDays = 0f;
        }

        Move3D(a, dtRealSec, 0.5f);
    }

    private void StepPrunerCourier(
        FaunaAgent a,
        float dtDays,
        float dtRealSec,
        ShallowHydrologySolver hydro,
        List<FspmPlant> vascularPlants,
        SurfaceColonyField colonies,
        DeterministicRng rng)
    {
        // Pick up spores if empty, or prune dense vascular shoot if hungry, or deliver spores across creek
        if (a.CarriedSpores > 0 && a.State == FaunaTaskState.TransportingSpores)
        {
            if ((a.TargetPosCm - a.PositionCm).LengthSquared() < 6.0f)
            {
                // Deposit spore on far side of creek
                int fIdx = SubstrateField.PosToFloorIndex(a.TargetPosCm);
                if (hydro.WaterDepthCm[fIdx] < 0.1f)
                {
                    colonies.MossCoverage[fIdx] = MathF.Max(colonies.MossCoverage[fIdx], 0.22f);
                    TotalSporesDelivered++;
                }
                a.CarriedSpores = 0;
                a.State = FaunaTaskState.Foraging;
                a.StateTimerDays = 0f;
            }
            else
            {
                Move3D(a, dtRealSec, 0.8f);
            }
            return;
        }

        if (a.Hunger > 0.45f && vascularPlants.Count > 0)
        {
            int pIdx = a.TargetPlantIdx % vascularPlants.Count;
            var plant = vascularPlants[pIdx];
            if (plant.Internodes.Count > 12)
            {
                var tipNode = plant.Internodes[plant.Internodes.Count - 1];
                a.TargetPosCm = tipNode.TipPosCm;
                if ((a.TargetPosCm - a.PositionCm).LengthSquared() < 5.0f)
                {
                    if (plant.TryPruneDistalShoot(rng))
                    {
                        TotalShootsPruned++;
                        a.Hunger = MathF.Max(0f, a.Hunger - 0.45f);
                        a.CarriedSpores = System.Math.Min(a.Species.SporeCarryCapacity, a.CarriedSpores + 2);
                        if (a.CarriedSpores > 0)
                        {
                            a.State = FaunaTaskState.TransportingSpores;
                            float crossX = a.PositionCm.X < 30f ? rng.Range(36f, 52f) : rng.Range(8f, 24f);
                            float crossZ = rng.Range(14f, 48f);
                            a.TargetPosCm = new Vec3(crossX, VivariumLayout.EvaluateTerrainHeightCm(crossX, crossZ) + 0.5f, crossZ);
                            a.StateTimerDays = 0f;
                            return;
                        }
                    }
                }
                Move3D(a, dtRealSec, 0.8f);
                return;
            }
        }

        // Wander along driftwood arch & upper canopy
        if ((a.TargetPosCm - a.PositionCm).LengthSquared() < 4.0f || a.StateTimerDays > 2.0f)
        {
            float tx = rng.Range(14f, 46f);
            float tz = rng.Range(16f, 42f);
            float ty = rng.Range(12f, 28f);
            a.TargetPosCm = new Vec3(tx, ty, tz);
            a.TargetPlantIdx = rng.RangeInt(0, System.Math.Max(1, vascularPlants.Count));
            a.StateTimerDays = 0f;
        }
        Move3D(a, dtRealSec, 0.7f);
    }

    private static void MoveOnFloor(FaunaAgent a, float dtRealSec, ShallowHydrologySolver hydro)
    {
        Vec3 diff = a.TargetPosCm - a.PositionCm;
        Vec3 flat = new(diff.X, 0f, diff.Z);
        float len = flat.Length();
        if (len > 0.05f)
        {
            Vec3 dir = flat * (1f / len);
            float step = MathF.Min(len, a.Species.SpeedCmPerSec * dtRealSec);
            float nx = System.Math.Clamp(a.PositionCm.X + dir.X * step, 2.5f, 57.5f);
            float nz = System.Math.Clamp(a.PositionCm.Z + dir.Z * step, 2.5f, 57.5f);
            float floorY = VivariumLayout.EvaluateTerrainHeightCm(nx, nz);
            a.PositionCm = new Vec3(nx, floorY + 0.25f, nz);
            a.YawRad = MathF.Atan2(dir.X, dir.Z);
        }
    }

    private static void Move3D(FaunaAgent a, float dtRealSec, float speedScale)
    {
        Vec3 diff = a.TargetPosCm - a.PositionCm;
        float len = diff.Length();
        if (len > 0.05f)
        {
            Vec3 dir = diff * (1f / len);
            float step = MathF.Min(len, a.Species.SpeedCmPerSec * speedScale * dtRealSec);
            a.PositionCm = a.PositionCm + dir * step;
            a.YawRad = MathF.Atan2(dir.X, dir.Z);
        }
    }
}
