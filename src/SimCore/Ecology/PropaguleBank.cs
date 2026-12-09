using VivariumMk2.SimCore.Genetics;
using VivariumMk2.SimCore.Hydrology;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Schema;
using VivariumMk2.SimCore.Spatial;
using VivariumMk2.SimCore.Substrate;

namespace VivariumMk2.SimCore.Ecology;

public struct Propagule
{
    public string SpeciesId;
    public Vec3 PosCm;
    public Genome Genome;
    public float AgeDays;
}

public struct DormantSpeciesEntry
{
    public string SpeciesId;
    public Vec3 LastPosCm;
    public Genome Genome;
    public float DormantDays;
}

/// <summary>
/// Dormant seed & spore bank supporting gap-phase ecological succession, diversity-preserving dispersal, and extinction resistance.
/// </summary>
public sealed class PropaguleBank
{
    public const int MaxPropagules = 512;
    public const int MaxPerSpecies = 16;
    public const float MaxDormancyDays = 240f;

    public readonly List<Propagule> Pending = new(MaxPropagules);
    public readonly List<DormantSpeciesEntry> DormantReserve = new(96);
    private readonly Dictionary<string, int> _dormantIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _scratchCounts = new(StringComparer.Ordinal);

    public void Clear()
    {
        Pending.Clear();
        DormantReserve.Clear();
        _dormantIndex.Clear();
    }

    public void RegisterSpecies(string speciesId, Vec3 posCm, Genome genome)
    {
        var clamped = new Vec3(System.Math.Clamp(posCm.X, 3f, 57f), posCm.Y, System.Math.Clamp(posCm.Z, 3f, 57f));
        if (_dormantIndex.TryGetValue(speciesId, out int idx))
        {
            DormantReserve[idx] = new DormantSpeciesEntry
            {
                SpeciesId = speciesId,
                LastPosCm = clamped,
                Genome = genome,
                DormantDays = 0f
            };
        }
        else
        {
            _dormantIndex[speciesId] = DormantReserve.Count;
            DormantReserve.Add(new DormantSpeciesEntry
            {
                SpeciesId = speciesId,
                LastPosCm = clamped,
                Genome = genome,
                DormantDays = 0f
            });
        }
    }

    public void Deposit(string speciesId, Vec3 posCm, Genome genome)
    {
        RegisterSpecies(speciesId, posCm, genome);

        int spCount = 0;
        int oldestSpIdx = -1;
        for (int i = 0; i < Pending.Count; i++)
        {
            if (Pending[i].SpeciesId == speciesId)
            {
                if (oldestSpIdx < 0) oldestSpIdx = i;
                spCount++;
            }
        }

        if (spCount >= MaxPerSpecies && oldestSpIdx >= 0)
        {
            Pending.RemoveAt(oldestSpIdx);
        }
        else if (Pending.Count >= MaxPropagules)
        {
            _scratchCounts.Clear();
            for (int i = 0; i < Pending.Count; i++)
            {
                string id = Pending[i].SpeciesId;
                _scratchCounts.TryGetValue(id, out int c);
                _scratchCounts[id] = c + 1;
            }
            int evictIdx = 0;
            int maxC = -1;
            for (int i = 0; i < Pending.Count; i++)
            {
                int c = _scratchCounts[Pending[i].SpeciesId];
                if (c > maxC)
                {
                    maxC = c;
                    evictIdx = i;
                }
            }
            Pending.RemoveAt(evictIdx);
        }

        Pending.Add(new Propagule
        {
            SpeciesId = speciesId,
            PosCm = new Vec3(System.Math.Clamp(posCm.X, 3f, 57f), posCm.Y, System.Math.Clamp(posCm.Z, 3f, 57f)),
            Genome = genome,
            AgeDays = 0f
        });
    }

    public void StepAge(float dtDays)
    {
        _scratchCounts.Clear();
        for (int i = 0; i < Pending.Count; i++)
        {
            string id = Pending[i].SpeciesId;
            _scratchCounts.TryGetValue(id, out int c);
            _scratchCounts[id] = c + 1;
        }

        for (int i = Pending.Count - 1; i >= 0; i--)
        {
            var p = Pending[i];
            p.AgeDays += dtDays;
            if (p.AgeDays > MaxDormancyDays)
            {
                int c = _scratchCounts[p.SpeciesId];
                if (c > 1 || Pending.Count >= MaxPropagules)
                {
                    _scratchCounts[p.SpeciesId] = c - 1;
                    Pending.RemoveAt(i);
                    continue;
                }
            }
            Pending[i] = p;
        }

        for (int i = 0; i < DormantReserve.Count; i++)
        {
            var d = DormantReserve[i];
            d.DormantDays += dtDays;
            DormantReserve[i] = d;
        }
    }

    public static bool IsRockTolerant(FloraSpeciesDef def) =>
        !def.NicheEnvelope.RefuseSubstrates.Contains("rock")
        && (def.NicheEnvelope.SubstrateAffinity.Contains("rock")
            || def.SpeciesId is "turgor_bladder_lichen" or "glass_bead_mist_lichen"
                or "pebble_toe_succulent" or "flint_dagger_rosette" or "thigmotropic_resin_strangler"
            || def.Habit is "Thallus" or "Mat"
            || def.Morphogenesis.GrowthMode.Contains("climb", StringComparison.Ordinal));

    public static float EvaluateSuitability(
        FloraSpeciesDef def,
        Vec3 posCm,
        Genome genome,
        MicroclimateGrid grid,
        ShallowHydrologySolver hydro)
    {
        int x = System.Math.Clamp((int)(posCm.X / grid.CellXCm), 0, MicroclimateGrid.Nx - 1);
        int z = System.Math.Clamp((int)(posCm.Z / grid.CellZCm), 0, MicroclimateGrid.Nz - 1);
        int fIdx = z * MicroclimateGrid.Nx + x;

        string sub = grid.GetSubstrateNameAt(posCm.X, posCm.Z);
        if (def.NicheEnvelope.RefuseSubstrates.Contains(sub))
            return 0f;
        bool rockTolerant = IsRockTolerant(def);
        if (sub == "rock" && !rockTolerant)
            return 0f;

        float waterDepth = hydro.WaterDepthCm[fIdx];
        if (waterDepth > def.NicheEnvelope.MaxWaterDepthCm + 0.25f && def.Morphogenesis.GrowthMode != "aquatic_vascular")
            return 0f;
        if (def.Morphogenesis.GrowthMode == "aquatic_vascular" && waterDepth < 0.8f)
            return 0f;

        float moist = hydro.CapillaryMoisture[fIdx];
        if (moist < def.NicheEnvelope.HardMinMoisture)
            return 0f;

        float slopeNy = grid.SampleTerrainNormal(posCm.X, posCm.Z).Y;
        bool isRigidUpright = !def.Tropisms.ProstrateWhenUnsupported
            && def.Habit is "BranchingVascular" or "FruitingMycelium"
            && def.Tropisms.Gravitropism >= 0.25f
            && !def.Guild.StartsWith("groundcover_", StringComparison.Ordinal);
        float minSlopeNy = isRigidUpright ? 0.74f : (rockTolerant ? 0.40f : 0.62f);
        if (slopeNy < minSlopeNy)
            return 0f;
        float slopeScore = isRigidUpright && slopeNy < 0.88f
            ? System.Math.Clamp((slopeNy - 0.74f) / 0.14f, 0.2f, 1.0f)
            : 1.0f;

        float mMin = def.NicheEnvelope.MoistureRange[0] + genome.MoistureOptShift;
        float mMax = def.NicheEnvelope.MoistureRange[1] + genome.MoistureOptShift;
        float mScore = moist >= mMin && moist <= mMax ? 1.0f : MathF.Max(0f, 1.0f - MathF.Min(MathF.Abs(moist - mMin), MathF.Abs(moist - mMax)) * 3.5f);

        float par = grid.SamplePar(posCm);
        float pMin = def.NicheEnvelope.ParLightRange[0] + genome.LightOptShift;
        float pMax = def.NicheEnvelope.ParLightRange[1] + genome.LightOptShift;
        float pScore = par >= pMin && par <= pMax ? 1.0f : MathF.Max(0f, 1.0f - MathF.Min(MathF.Abs(par - pMin), MathF.Abs(par - pMax)) * 3.0f);

        return mScore * pScore * slopeScore;
    }

    /// <summary>
    /// Wild gap-phase germination gate: dissolved N, local LAD, physical crown clearance,
    /// and species-specific dormancy-breaking cues. Player transplants intentionally do not use this gate.
    /// </summary>
    public static bool EvaluateWildGermination(
        FloraSpeciesDef def,
        Vec3 posCm,
        Genome genome,
        MicroclimateGrid grid,
        ShallowHydrologySolver hydro,
        SubstrateField substrate,
        SpatialOccupancyIndex occupancy,
        float[] previousFloorPar,
        long currentTick,
        long lastMistTick)
    {
        int x = System.Math.Clamp((int)(posCm.X / grid.CellXCm), 0, MicroclimateGrid.Nx - 1);
        int z = System.Math.Clamp((int)(posCm.Z / grid.CellZCm), 0, MicroclimateGrid.Nz - 1);
        int fIdx = z * MicroclimateGrid.Nx + x;

        string sub = grid.GetSubstrateNameAt(posCm.X, posCm.Z);
        if (def.NicheEnvelope.RefuseSubstrates.Contains(sub)) return false;
        bool isRockTolerant = IsRockTolerant(def);
        if (sub == "rock" && !isRockTolerant) return false;

        float waterDepth = hydro.WaterDepthCm[fIdx];
        if (waterDepth > def.NicheEnvelope.MaxWaterDepthCm + 0.25f && def.Morphogenesis.GrowthMode != "aquatic_vascular") return false;
        if (def.Morphogenesis.GrowthMode == "aquatic_vascular" && waterDepth < 0.8f) return false;

        float slopeNy = grid.SampleTerrainNormal(posCm.X, posCm.Z).Y;
        if (slopeNy < (isRockTolerant ? 0.40f : 0.62f)) return false;

        float nitrogen = substrate.SampleNitrogen(posCm);
        bool nitrogenIndependent = def.Economy.NitrogenFixationRate > 0f || def.Economy.LitterFuelAffinity > 0f;
        if (!nitrogenIndependent && nitrogen < def.Economy.MinGerminationNitrogen) return false;

        int ladVoxel = MicroclimateGrid.VoxelIndex(x, 2, z);
        float lad = grid.LeafAreaDensity[ladVoxel];
        if (lad > def.Economy.MaxGerminationLad) return false;

        var crown = new SpatialVolume
        {
            PlantId = -1,
            PartId = -1,
            ParentPartId = -1,
            Kind = VolumeKind.SolidOrgan,
            Layer = OccupancyLayer.GroundMat,
            PointA = posCm,
            PointB = Vec3.Up,
            RadiusCm = 0.75f,
            ThicknessCm = 0.5f,
            Shyness = 1f
        };
        occupancy.ScoreOrganPose(crown,
            OccupancyLayer.WoodyStem | OccupancyLayer.GroundMat,
            out _, out float overlap);
        if (overlap > 0.22f) return false;

        float localPar = grid.SamplePar(posCm);
        float prevPar = previousFloorPar != null && fIdx < previousFloorPar.Length ? previousFloorPar[fIdx] : localPar;
        float moist = hydro.CapillaryMoisture[fIdx];
        switch (def.Economy.GerminationCue)
        {
            case "MistPulse":
                if (currentTick - lastMistTick > 2 || moist <= 0.72f) return false;
                break;
            case "CanopyGapParJump":
                if (!((localPar - prevPar) > 0.15f || localPar > def.Economy.OptimalPar * 0.85f)) return false;
                break;
            case "LitterHotspot":
                if (substrate.SampleLitter(posCm) <= 0.25f) return false;
                break;
        }

        float mMin = def.NicheEnvelope.MoistureRange[0] + genome.MoistureOptShift;
        float mMax = def.NicheEnvelope.MoistureRange[1] + genome.MoistureOptShift;
        float mScore = moist >= mMin && moist <= mMax ? 1.0f : MathF.Max(0f, 1.0f - MathF.Min(MathF.Abs(moist - mMin), MathF.Abs(moist - mMax)) * 3.5f);
        float pMin = def.NicheEnvelope.ParLightRange[0] + genome.LightOptShift;
        float pMax = def.NicheEnvelope.ParLightRange[1] + genome.LightOptShift;
        float pScore = localPar >= pMin && localPar <= pMax ? 1.0f : MathF.Max(0f, 1.0f - MathF.Min(MathF.Abs(localPar - pMin), MathF.Abs(localPar - pMax)) * 3.0f);
        return mScore * pScore > 0.01f;
    }
}
