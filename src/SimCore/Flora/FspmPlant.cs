using VivariumMk2.SimCore.Ecology;
using VivariumMk2.SimCore.Genetics;
using VivariumMk2.SimCore.Hydrology;
using VivariumMk2.SimCore.Layout;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Schema;
using VivariumMk2.SimCore.Spatial;
using VivariumMk2.SimCore.Substrate;
using VivariumMk2.SimCore.World;

namespace VivariumMk2.SimCore.Flora;

public sealed class Internode
{
    public int Id;
    public int ParentId; // -1 for root base
    public Vec3 BasePosCm;
    public Vec3 Direction;
    public float LengthCm;
    public float TargetLengthCm;
    public float RadiusCm;
    public float Lignification; // 0 = green shoot, 1 = rigid woody stem
    public float AgeDays;
    public float SubtreeVigor;
    public float IncomingCarbon;
    public bool Alive = true;
    public bool IsClimbing;
    public readonly List<int> ChildIds = new(4);

    public Vec3 TipPosCm => BasePosCm + Direction * LengthCm;
}

public sealed class Bud
{
    public int Id;
    public int ParentInternodeId;
    public Vec3 Direction;
    public float Dormancy;      // 1 = dormant, 0 = ready to break
    public float ShadeTimerDays;
    public bool IsApical;
    public bool Active = true;
}

public enum OrganKind : byte
{
    Leaf = 0,
    Reproductive = 1,
    FruitingBody = 2,
    ColonyCushion = 3,
    RootCrown = 4,
    Stem = 5,
    Branch = 6,
    FloweringBranch = 7,
    FruitingBranch = 8,
    MatTuft = 9
}

public sealed class OrganInstance
{
    public int Id;
    public int InternodeId;
    public OrganKind Kind = OrganKind.Leaf;
    public string ArchetypeId = string.Empty;
    public Vec3 LocalOffsetDir;
    public float YawRad;
    public float PitchRad;
    public float AllocatedCarbon;
    public float ScaleCm;
    public float AgeDays;
    public float LifespanDays;
    public float Maturity;    // 0 -> 1
    public float Turgor;      // 0 -> 1
    public float Chlorophyll; // 0 -> 1
    public float Senescence;  // 0 -> 1
    public float ShadeDays;
    public float RadialOffsetCm;
    public bool Attached = true;
}

/// <summary>
/// Self-organizing Functional-Structural Plant Model (Palubicki et al. 2009) + Pipe Model radial thickening.
/// </summary>
public sealed class FspmPlant
{
    public int PlantId { get; }
    public FloraSpeciesDef Species { get; }
    public OrganKitManifestEntry KitManifest { get; }
    public Genome Genome { get; }
    public Vec3 RootPosCm { get; private set; }
    public Vec3 AttachNormal { get; set; } = Vec3.Up;
    public bool IsEpiphyticOrElevated { get; set; }
    public float CarbonPool { get; private set; } = 1.8f;
    public float ReservePool { get; set; }
    public float PlantAgeDays { get; private set; }
    public bool Alive { get; private set; } = true;
    public bool FinalPropaguleBurstEmitted { get; private set; }
    public bool IsSleeping { get; private set; }
    private float _lastSleepPar;
    public void Wake() => IsSleeping = false;

    public void SetInitialCohortAge(float ageDays, DeterministicRng rng)
    {
        PlantAgeDays = System.Math.Max(0f, ageDays);
        for (int i = 0; i < Organs.Count; i++)
        {
            var org = Organs[i];
            if (!org.Attached) continue;
            org.AgeDays = rng.Range(0.05f, 0.65f) * System.Math.Max(5f, org.LifespanDays);
        }
        _spreadTimerDays = rng.Range(0f, System.Math.Max(1f, Species.Morphogenesis.SpreadIntervalDays));
    }

    public void AdvanceSleepAge(float dtDays)
    {
        if (!Alive || !IsSleeping) return;
        PlantAgeDays += dtDays;
        _spreadTimerDays += dtDays;
        float maxLife = System.Math.Max(1f, Species.Economy.MaxLifespanDays * Genome.LongevityFactor);
        if (PlantAgeDays >= maxLife * 0.72f || _spreadTimerDays >= Species.Morphogenesis.SpreadIntervalDays)
            Wake();
    }
    public float MaxReservePool => _maxReservePool;
    private float _maxReservePool;
    public float BaseUpkeepPerDay => 0.0040f + Species.Organs.OrganScaleCm * 0.00055f;
    private float _spreadTimerDays;

    public readonly List<Internode> Internodes = new(64);
    public readonly List<Bud> Buds = new(32);
    public readonly List<OrganInstance> Organs = new(64);

    public float[] PartMaturity = Array.Empty<float>();
    public bool[] PartPruned = Array.Empty<bool>();
    public float[] PartYawDeflectRad = Array.Empty<float>();
    public float PlantYawRad;
    public float CanopyScaleCap = 1.0f;
    private bool _yawInitialized;

    private int _nextNodeId = 1;
    private int _nextBudId = 1;
    private int _nextOrganId = 1;

    public void ReanchorToGround(float newGroundYCm, Vec3 newNormal)
    {
        float dy = newGroundYCm - RootPosCm.Y;
        if (MathF.Abs(dy) > 1e-4f)
        {
            RootPosCm = new Vec3(RootPosCm.X, newGroundYCm, RootPosCm.Z);
            for (int i = 0; i < Internodes.Count; i++)
            {
                var n = Internodes[i];
                n.BasePosCm = new Vec3(n.BasePosCm.X, n.BasePosCm.Y + dy, n.BasePosCm.Z);
            }
        }
        AttachNormal = newNormal;
    }

    public void ReanchorToPosition(Vec3 newPosCm, Vec3 newNormal)
    {
        Vec3 delta = newPosCm - RootPosCm;
        RootPosCm = newPosCm;
        for (int i = 0; i < Internodes.Count; i++)
        {
            var n = Internodes[i];
            n.BasePosCm += delta;
        }
        AttachNormal = newNormal;
    }

    public FspmPlant(int plantId, FloraSpeciesDef species, Vec3 rootPosCm, Vec3 initialDir, Genome? genome = null, OrganKitManifestEntry? manifest = null)
    {
        PlantId = plantId;
        Species = species;
        KitManifest = manifest ?? OrganKitManifest.DefaultEntry;
        Genome = genome ?? Genome.Default();
        RootPosCm = rootPosCm;
        PlantYawRad = (plantId * 2.399963f) % (MathF.PI * 2f);
        int bpCount = KitManifest.BlueprintParts.Count;
        if (bpCount > 0)
        {
            PartMaturity = new float[bpCount];
            PartPruned = new bool[bpCount];
            PartYawDeflectRad = new float[bpCount];
            bool anyStemActive = false;
            bool hasAnyStem = false;
            for (int i = 0; i < bpCount; i++)
            {
                var bp = KitManifest.BlueprintParts[i];
                if (bp.Kind == "Stem") hasAnyStem = true;
                if (bp.Kind == "RootCrown" || (bp.IsJuvenile && bp.Kind is "Stem" or "MatTuft" or "FruitingBody"))
                {
                    PartMaturity[i] = 0.65f;
                    if (bp.Kind == "Stem") anyStemActive = true;
                }
            }
            if (hasAnyStem && !anyStemActive)
            {
                for (int i = 0; i < bpCount; i++)
                {
                    if (KitManifest.BlueprintParts[i].Kind == "Stem")
                    {
                        PartMaturity[i] = 0.65f;
                        break;
                    }
                }
            }
            for (int i = 0; i < bpCount; i++)
            {
                var bp = KitManifest.BlueprintParts[i];
                if (bp.Kind == "Branch" && (bp.ParentIdx < 0 || (bp.ParentIdx < bpCount && PartMaturity[bp.ParentIdx] > 0.05f)))
                    PartMaturity[i] = 0.60f;
            }
            for (int i = 0; i < bpCount; i++)
            {
                var bp = KitManifest.BlueprintParts[i];
                if (bp.Kind == "Leaf" && (bp.ParentIdx < 0 || (bp.ParentIdx < bpCount && PartMaturity[bp.ParentIdx] > 0.05f)))
                    PartMaturity[i] = 0.62f;
            }
        }
        Vec3 dir = initialDir.Normalized();
        string arch = KitManifest.GrowthArch;
        bool isGround = species.Tropisms.ProstrateWhenUnsupported && !species.Tropisms.FacultativeClimber;
        float stemRadSim = System.Math.Clamp(KitManifest.StemRadiusM * 7.5f, 0.04f, 0.35f);
        float targetLen = !KitManifest.EmitStems
            ? 0.35f
            : arch == "CaneReed"
                ? System.Math.Max(1.0f, KitManifest.TargetHeightM * 7.5f / 4.0f)
                : isGround
                    ? System.Math.Clamp(species.Morphogenesis.InternodeLengthCm, 0.45f, 0.90f)
                    : System.Math.Max(0.8f, species.Morphogenesis.InternodeLengthCm);

        float rootTargetLen = arch == "TrailingRunnerOrClimber"
            ? 0.20f
            : (arch is "BushyShrub" or "GnarledBonsai" or "CandelabraShrub"
                ? MathF.Min(targetLen * 0.55f, 0.65f)
                : targetLen);
        var rootNode = new Internode
        {
            Id = _nextNodeId++,
            ParentId = -1,
            BasePosCm = rootPosCm,
            Direction = dir,
            LengthCm = arch == "TrailingRunnerOrClimber" ? 0.15f : MathF.Max(0.25f, rootTargetLen * 0.45f),
            TargetLengthCm = rootTargetLen,
            RadiusCm = stemRadSim * 0.55f,
            Lignification = (arch is "TrailingRunnerOrClimber" or "BushyShrub" or "GnarledBonsai" or "CandelabraShrub") ? 0.85f : KitManifest.StemWoodiness
        };
        Internodes.Add(rootNode);

        float pitchMin = KitManifest.OrganPitchMinDeg * (MathF.PI / 180f);
        float pitchMax = KitManifest.OrganPitchMaxDeg * (MathF.PI / 180f);
        float spreadSim = MathF.Max(0.8f, KitManifest.SpreadRadiusM * 7.5f);

        if (arch == "RosetteFernOrBlade")
        {
            int initFronds = System.Math.Min(10, KitManifest.MaxOrgans);
            for (int k = 0; k < initFronds; k++)
            {
                float yaw = (k * 2.399963f) % (MathF.PI * 2f);
                float tTier = initFronds > 1 ? (float)k / (initFronds - 1) : 0.5f;
                float pitch = pitchMax - tTier * (pitchMax - pitchMin);
                Vec3 offDir = new Vec3(MathF.Cos(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Sin(yaw) * MathF.Cos(pitch)).Normalized();
                SpawnJuvenileOrgan(rootNode.Id, offDir, yaw, 0.85f + (k % 3) * 0.10f, 0.70f, 0.82f, OrganKind.Leaf, 0f);
            }
            Buds.Add(new Bud { Id = _nextBudId++, ParentInternodeId = rootNode.Id, Direction = dir, Dormancy = 0.25f, IsApical = true });
        }
        else if (arch == "StalkedCarpetMat")
        {
            int initTufts = System.Math.Min(8, KitManifest.MaxOrgans);
            for (int k = 0; k < initTufts; k++)
            {
                float yaw = (k * 2.399963f) % (MathF.PI * 2f);
                float rSim = MathF.Sqrt((k + 0.35f) / initTufts) * spreadSim * 0.85f;
                Vec3 offDir = new Vec3(MathF.Cos(yaw), 0.12f, MathF.Sin(yaw)).Normalized();
                SpawnJuvenileOrgan(rootNode.Id, offDir, yaw, 0.85f + (k % 3) * 0.10f, 0.74f, 0.82f, OrganKind.Leaf, rSim);
            }
            Buds.Add(new Bud { Id = _nextBudId++, ParentInternodeId = rootNode.Id, Direction = dir, Dormancy = 0.30f, IsApical = true });
        }
        else if (arch == "AquaticFlora")
        {
            int initPads = System.Math.Min(6, KitManifest.MaxOrgans);
            for (int k = 0; k < initPads; k++)
            {
                float yaw = (k * 2.399963f) % (MathF.PI * 2f);
                float rSim = MathF.Sqrt((k + 0.35f) / initPads) * spreadSim * 0.80f;
                Vec3 offDir = new Vec3(MathF.Cos(yaw), 0.25f, MathF.Sin(yaw)).Normalized();
                SpawnJuvenileOrgan(rootNode.Id, offDir, yaw, 0.85f + (k % 3) * 0.10f, 0.72f, 0.82f, OrganKind.Leaf, rSim);
            }
            if (Species.Organs.ArchetypeId != "none" && !Species.Guild.Contains("floating", StringComparison.OrdinalIgnoreCase))
                SpawnJuvenileOrgan(rootNode.Id, Vec3.Up, 0.4f, 1.0f, 0.75f, 0.85f, OrganKind.Reproductive, 0f);
            Buds.Add(new Bud { Id = _nextBudId++, ParentInternodeId = rootNode.Id, Direction = dir, Dormancy = 0.35f, IsApical = true });
        }
        else if (arch == "FruitingFungusOrLichen")
        {
            int initBodies = System.Math.Min(3, KitManifest.MaxOrgans);
            for (int k = 0; k < initBodies; k++)
            {
                float yaw = (k * 2.399963f + 0.5f) % (MathF.PI * 2f);
                float rSim = k == 0 ? 0f : 0.28f * spreadSim;
                Vec3 offDir = new Vec3(MathF.Cos(yaw) * 0.25f, 0.96f, MathF.Sin(yaw) * 0.25f).Normalized();
                SpawnJuvenileOrgan(rootNode.Id, offDir, yaw, 0.85f + k * 0.12f, 0.75f, 0.78f, OrganKind.FruitingBody, rSim);
            }
            Buds.Add(new Bud { Id = _nextBudId++, ParentInternodeId = rootNode.Id, Direction = dir, Dormancy = 0.30f, IsApical = true });
        }
        else
        {
            // Multi-stem vascular architectures: BushyShrub, GnarledBonsai, CandelabraShrub, CaneReed, TrailingRunnerOrClimber
            int basalCount = arch == "CaneReed"
                ? System.Math.Clamp(System.Math.Max(4, KitManifest.BasalStems), 4, 6)
                : System.Math.Clamp(KitManifest.BasalStems, 2, 5);
            float branchAngRad = KitManifest.BranchAngleDeg * (MathF.PI / 180f);
            float baseYaw = (plantId * 1.618034f) % (MathF.PI * 2f);

            for (int s = 0; s < basalCount; s++)
            {
                float a = baseYaw + (s / (float)basalCount) * MathF.PI * 2f;
                float tilt = arch == "CaneReed" ? 0.08f : (arch == "TrailingRunnerOrClimber" ? 1.42f : branchAngRad * 0.85f);
                Vec3 stemDir = new Vec3(MathF.Cos(a) * MathF.Sin(tilt), MathF.Cos(tilt), MathF.Sin(a) * MathF.Sin(tilt)).Normalized();
                bool isReed = arch == "CaneReed";
                Vec3 basePos = isReed
                    ? rootPosCm + new Vec3(MathF.Cos(a) * 0.18f, 0f, MathF.Sin(a) * 0.18f)
                    : rootNode.TipPosCm;
                var seg = new Internode
                {
                    Id = _nextNodeId++,
                    ParentId = isReed ? -1 : rootNode.Id,
                    BasePosCm = basePos,
                    Direction = stemDir,
                    LengthCm = MathF.Max(0.30f, targetLen * 0.65f),
                    TargetLengthCm = targetLen,
                    RadiusCm = stemRadSim * 0.78f,
                    Lignification = (arch is "BushyShrub" or "GnarledBonsai" or "CandelabraShrub") ? 0.72f : KitManifest.StemWoodiness * 0.6f
                };
                Internodes.Add(seg);
                if (!isReed) rootNode.ChildIds.Add(seg.Id);

                Vec3 offDir = new Vec3(MathF.Cos(a), 0.25f, MathF.Sin(a)).Normalized();
                SpawnJuvenileOrgan(seg.Id, offDir, a, 0.90f, 0.70f, 0.80f, OrganKind.Leaf, 0f);
                Buds.Add(new Bud
                {
                    Id = _nextBudId++,
                    ParentInternodeId = seg.Id,
                    Direction = stemDir,
                    Dormancy = 0.05f * s,
                    IsApical = true
                });
            }
        }

        _maxReservePool = ComputeJuvenileReservePool(1.0f);
        ReservePool = _maxReservePool;
    }

    private void SpawnJuvenileOrgan(int internodeId, Vec3 offsetDir, float yawRad, float scaleJitter, float maturity, float chlorophyll, OrganKind kind = OrganKind.Leaf, float radialOffsetCm = 0f)
    {
        if (string.IsNullOrEmpty(Species.Organs.ArchetypeId) || Species.Organs.ArchetypeId == "none")
            return;
        Organs.Add(new OrganInstance
        {
            Id = _nextOrganId++,
            InternodeId = internodeId,
            Kind = kind,
            ArchetypeId = Species.Organs.ArchetypeId,
            LocalOffsetDir = offsetDir.Normalized(),
            YawRad = yawRad,
            PitchRad = MathF.Asin(System.Math.Clamp(offsetDir.Y, -0.85f, 0.85f)),
            ScaleCm = Species.Organs.OrganScaleCm * scaleJitter,
            AgeDays = 1.5f,
            LifespanDays = Species.Organs.LifespanDays,
            Maturity = maturity,
            Turgor = 0.88f,
            Chlorophyll = chlorophyll,
            Senescence = 0.0f,
            RadialOffsetCm = radialOffsetCm,
            Attached = true
        });
    }

    private float ComputeJuvenileReservePool(float fraction)
    {
        float bio = 0f;
        for (int i = 0; i < Internodes.Count; i++)
            if (Internodes[i].Alive) bio += 0.15f;
        for (int i = 0; i < Organs.Count; i++)
            if (Organs[i].Attached) bio += Organs[i].ScaleCm * 0.35f * System.Math.Clamp(Organs[i].Maturity, 0.08f, 1f);
        float maintExp = System.Math.Clamp(Species.Economy.MaintenanceExponent, 1.02f, 1.10f);
        float bioScale = MathF.Max(0.5f, MathF.Pow(MathF.Max(0.01f, bio), maintExp));
        return MathF.Max(0.05f, Species.Economy.TransplantReserveDays * BaseUpkeepPerDay * bioScale * fraction);
    }

    public void SyncReserveForCurrentState()
    {
        _maxReservePool = ComputeJuvenileReservePool(1.0f);
        ReservePool = _maxReservePool;
    }

    public void Step(
        float dtDays,
        MicroclimateGrid grid,
        VivariumLayout layout,
        SubstrateField substrate,
        DeterministicRng rng,
        int maxInternodes = 140,
        PropaguleBank? propagules = null,
        ShallowHydrologySolver? hydro = null,
        SpatialOccupancyIndex? occupancy = null)
    {
        if (!Alive) return;
        PlantAgeDays += dtDays;

        // 1. Local organ physiology, VPD stomatal coupling, and bottom-up subtree vigor.
        float nitrogen = substrate.SampleNitrogen(RootPosCm);
        float nFactor = System.Math.Clamp(0.45f + nitrogen * 0.75f, 0.3f, 1.35f);
        float totalSugarProduced = 0f;
        float vpd = grid.SampleVpd(RootPosCm);
        float stomatal = System.Math.Clamp(1.0f - vpd * 0.35f * Species.Economy.VpdSensitivity, 0.25f, 1.0f);

        for (int i = 0; i < Internodes.Count; i++)
        {
            Internodes[i].SubtreeVigor = 0f;
            Internodes[i].IncomingCarbon = 0f;
        }

        float ageFrac = PlantAgeDays / System.Math.Max(1f, Species.Economy.MaxLifespanDays * Genome.LongevityFactor);
        float ageEfficiency = ageFrac <= 0.72f ? 1.0f
            : ageFrac <= 1.0f ? MathF.Max(0.15f, 1.0f - (ageFrac - 0.72f) / 0.28f * 0.85f)
            : MathF.Max(0.0f, 0.15f * (1.0f - (ageFrac - 1.0f) * 4.0f));
        float totalBiomass = 0f;
        for (int i = 0; i < Internodes.Count; i++)
            if (Internodes[i].Alive) totalBiomass += 0.15f;

        for (int i = 0; i < Organs.Count; i++)
        {
            var org = Organs[i];
            if (!org.Attached) continue;

            var node = FindInternode(org.InternodeId);
            if (node == null || !node.Alive)
            {
                org.Attached = false;
                continue;
            }

            Vec3 worldPos = node.TipPosCm + org.LocalOffsetDir * (node.RadiusCm * 0.9f + org.ScaleCm * 0.25f);
            float par = grid.SampleParForPlant(worldPos, IsEpiphyticOrElevated);
            float moist = grid.SampleMoistureForPlant(worldPos, IsEpiphyticOrElevated);
            float localVpd = grid.SampleVpd(worldPos);
            float localStomatal = System.Math.Clamp(1.0f - localVpd * 0.35f * Species.Economy.VpdSensitivity, 0.25f, 1.0f);

            org.AgeDays += dtDays;
            float lifeFrac = System.Math.Clamp(org.AgeDays / System.Math.Max(5f, org.LifespanDays), 0f, 1.05f);

            float targetTurgor = System.Math.Clamp((moist - 0.22f) / 0.55f, 0.28f, 1.0f) * localStomatal;
            org.Turgor += (targetTurgor - org.Turgor) * System.Math.Clamp(dtDays * 4.0f, 0.05f, 1.0f);

            float targetChlor = lifeFrac < 0.78f
                ? System.Math.Clamp(lifeFrac / 0.45f, 0.25f, 1.0f) * System.Math.Clamp(nFactor, 0.5f, 1.1f)
                : System.Math.Clamp(1.0f - (lifeFrac - 0.78f) / 0.22f, 0.05f, 1.0f);
            org.Chlorophyll += (System.Math.Clamp(targetChlor, 0f, 1f) - org.Chlorophyll) * System.Math.Clamp(dtDays * 3.0f, 0.05f, 1.0f);
            org.Senescence = System.Math.Clamp((lifeFrac - 0.80f) / 0.20f, 0f, 1f);

            float areaFactor = System.Math.Clamp(org.ScaleCm * 0.14f, 0.10f, 1.4f);
            float organMaintenance = 0.0048f * areaFactor * dtDays;
            float localNet;
            if (Species.Economy.LitterFuelAffinity > 0f)
            {
                float litterGain = substrate.ConsumeLitterRadius(worldPos, Species.Economy.RootRadiusCm, Species.Economy.LitterFuelAffinity * 0.10f * dtDays * (0.4f + moist));
                localNet = litterGain * 2.4f - organMaintenance;
            }
            else
            {
                float gross = MathF.Max(0f, par - Species.Economy.LightCompensationPoint) * org.Turgor * org.Chlorophyll * localStomatal * areaFactor * ageEfficiency;
                localNet = gross * dtDays * 2.25f - organMaintenance;
                if (par < Species.Economy.LightCompensationPoint * 0.85f)
                    org.ShadeDays += dtDays;
                else
                    org.ShadeDays = MathF.Max(0f, org.ShadeDays - dtDays * 2.0f);
            }

            org.AllocatedCarbon = localNet;
            node.SubtreeVigor += MathF.Max(0f, localNet);
            totalSugarProduced += MathF.Max(0f, localNet);
            totalBiomass += org.ScaleCm * 0.35f * System.Math.Clamp(org.Maturity, 0.08f, 1f);

            float lad = 0.24f + 0.34f * System.Math.Clamp(org.Maturity, 0f, 1f);
            grid.AddCanopyArea(worldPos, System.Math.Clamp(org.ScaleCm * 0.32f, 0.75f, 1.6f), lad);

            if (lifeFrac >= 1.0f || (org.ShadeDays > 14.0f && Organs.Count > 3))
            {
                org.Attached = false;
                float lx = System.Math.Clamp(worldPos.X + rng.Range(-1.5f, 1.5f), 2f, 58f);
                float lz = System.Math.Clamp(worldPos.Z + rng.Range(-1.5f, 1.5f), 2f, 58f);
                float floorY = grid.SampleTerrainHeightCm(lx, lz);
                var dropPos = new Vec3(lx, floorY + 0.04f, lz);
                substrate.SpawnLitterToken(dropPos, 2.5f, Species.Organs.LitterNRatio, Species.Organs.LitterCaRatio);
                grid.MarkParDirty();
            }
        }

        float minReproAge = Species.Habit == "FruitingMycelium" ? 4.0f : 8.0f;
        if (propagules != null && PlantAgeDays >= minReproAge && (CarbonPool > 0.20f || ageFrac > 0.78f))
        {
            _spreadTimerDays += dtDays;
            if (_spreadTimerDays >= Species.Morphogenesis.SpreadIntervalDays)
            {
                _spreadTimerDays = 0f;
                int count = System.Math.Clamp(Species.Morphogenesis.PropagulesPerSpread, 1, 3);
                float r = Species.Morphogenesis.SpreadRadiusCm;
                for (int pIdx = 0; pIdx < count; pIdx++)
                {
                    float rawX = RootPosCm.X + rng.Range(-r, r);
                    float rawZ = RootPosCm.Z + rng.Range(-r, r);
                    var clamped = grid.Hex.ClampInsideSim(rawX, rawZ, 2.2f);
                    float sx = clamped.X;
                    float sz = clamped.Y;
                    float sy = grid.SampleTerrainHeightCm(sx, sz);
                    propagules.Deposit(Species.SpeciesId, new Vec3(sx, sy, sz), Genome.Mutate(rng));
                }
            }

            if (!FinalPropaguleBurstEmitted && (ageFrac > 0.80f || ReservePool < 0.25f * MaxReservePool))
            {
                FinalPropaguleBurstEmitted = true;
                for (int b = 0; b < 3; b++)
                {
                    float ang = rng.Range(0f, MathF.PI * 2f);
                    float rad = rng.Range(1.5f, Species.Morphogenesis.SpreadRadiusCm);
                    var p = grid.Hex.ClampInsideSim(RootPosCm.X + MathF.Cos(ang) * rad, RootPosCm.Z + MathF.Sin(ang) * rad, 2.0f);
                    propagules.Deposit(Species.SpeciesId, new Vec3(p.X, grid.SampleTerrainHeightCm(p.X, p.Y), p.Y), Genome.Mutate(rng));
                }
            }
        }

        // Nitrogen economy is spatial: radius uptake/fixed N, not a single-cell tap.
        if (Species.Economy.NitrogenFixationRate > 0f)
            substrate.FixNitrogenRadius(RootPosCm, Species.Economy.RootRadiusCm, Species.Economy.NitrogenFixationRate * dtDays, Species.Economy.NitrogenFixCap);
        if (totalSugarProduced > 0.02f)
            substrate.ConsumeNitrogenRadius(RootPosCm, Species.Economy.RootRadiusCm, totalSugarProduced * Species.Economy.NitrogenUptakeRate * dtDays * 0.50f + 0.0005f * dtDays);

        // Universal maintenance drains photosynthate first, then the finite reserve pool.
        float senescenceDrain = ageFrac > 1.0f ? (BaseUpkeepPerDay * 2.5f + 0.045f) * (ageFrac - 1.0f) * dtDays : 0f;
        float maintExp = System.Math.Clamp(Species.Economy.MaintenanceExponent, 1.02f, 1.10f);
        float maintenance = MathF.Max(0.008f * dtDays, BaseUpkeepPerDay * MathF.Pow(MathF.Max(0.01f, totalBiomass), maintExp) * dtDays) + senescenceDrain;
        CarbonPool += totalSugarProduced * nFactor - maintenance;
        if (CarbonPool < 0f)
        {
            ReservePool += CarbonPool;
            CarbonPool = 0f;
        }
        CarbonPool = System.Math.Clamp(CarbonPool, 0f, 12.0f);
        ReservePool = System.Math.Clamp(ReservePool, 0f, MaxReservePool * 2f);
        if (ReservePool <= 0f && CarbonPool <= 0f) Alive = false;

        // 2-pass Borchert-Honda allocation: bottom-up vigor is already accumulated; now distribute carbon top-down.
        DistributeCarbon(totalSugarProduced * 0.35f);
        int relaxStep = (int)(PlantAgeDays * 10f);
        for (int i = 0; i < Organs.Count; i++)
        {
            var org = Organs[i];
            if (!org.Attached) continue;
            float cost = MathF.Max(0.025f, org.ScaleCm * 0.16f);
            org.Maturity = System.Math.Clamp(org.Maturity + MathF.Max(0f, org.AllocatedCarbon) / cost, 0f, 1f);

            // Leaf-mosaic relaxation while still unfolding: rotate away from exact volume penetration (staggered every 2 ticks).
            if (occupancy != null && org.Maturity < 0.75f && ((PlantId + org.Id + relaxStep) % 8 == 0))
            {
                var node = FindInternode(org.InternodeId);
                if (node != null && node.Alive)
                {
                    Vec3 center = node.TipPosCm + org.LocalOffsetDir * (node.RadiusCm + org.ScaleCm * 0.25f);
                    Vec3 normal = (node.Direction * 0.35f + org.LocalOffsetDir).Normalized();
                    var leaf = new SpatialVolume
                    {
                        PlantId = PlantId,
                        PartId = org.Id,
                        ParentPartId = org.InternodeId,
                        Kind = VolumeKind.LeafDisc,
                        Layer = OccupancyLayer.Foliage,
                        PointA = center,
                        PointB = normal,
                        RadiusCm = MathF.Max(0.35f, org.ScaleCm * 0.30f),
                        ThicknessCm = Species.Spatial.LeafThicknessCm,
                        Shyness = Species.Spatial.NeighborShyness
                    };
                    occupancy.ScoreOrganPose(leaf, Species.Spatial.AvoidMask, out Vec3 escape, out float overlap);
                    if (overlap > 0.05f)
                    {
                        org.YawRad += escape.X * 0.25f * dtDays;
                        org.PitchRad = System.Math.Clamp(org.PitchRad + escape.Y * 0.25f * dtDays, -0.55f, 0.55f);
                        org.LocalOffsetDir = (org.LocalOffsetDir + escape * 0.25f * dtDays).Normalized();
                        org.ScaleCm = MathF.Max(0.25f, org.ScaleCm - overlap * 0.02f * dtDays);
                    }
                }
            }
        }

        // 2. Smooth S-Curve Elongation + Tropism + Progressive Lignification
        float growthRate = (Species.Morphogenesis.MaxRateMmPerDay * 0.1f) * Genome.GrowthRateFactor * dtDays; // mm -> cm
        float carbonSupply = System.Math.Clamp(CarbonPool / 1.5f, 0.0f, 1.35f);
        float lignRate = Species.Morphogenesis.LignificationDays > 0.1f
            ? dtDays / Species.Morphogenesis.LignificationDays
            : 0.0f;

        for (int i = 0; i < Internodes.Count; i++)
        {
            var node = Internodes[i];
            if (!node.Alive) continue;
            node.AgeDays += dtDays;

            // Update base pos from parent tip so segments stay stitched seamlessly
            if (node.ParentId > 0)
            {
                var p = FindInternode(node.ParentId);
                if (p != null) node.BasePosCm = p.TipPosCm;
            }

            // Logistic/Gompertz S-curve elongation: dL/dt = k * L * (1 - L / L_max)
            if (node.LengthCm < node.TargetLengthCm)
            {
                float lMax = node.TargetLengthCm;
                float k = (growthRate / MathF.Max(0.2f, lMax)) * 3.2f * carbonSupply;
                float dL = k * MathF.Max(0.08f, node.LengthCm) * (1.0f - node.LengthCm / lMax);
                node.LengthCm = System.Math.Clamp(node.LengthCm + dL, 0.05f, lMax);
            }

            // Generalized meristem steering while lignification < 0.7
            if (node.Lignification < 0.7f)
            {
                Vec3 tip = node.TipPosCm;
                Vec3 parGrad = grid.SampleParGradient(tip);
                Vec3 ladGrad = grid.SampleLadGradient(tip);
                Vec2 moistGrad = hydro != null ? hydro.SampleMoistureGradient(tip) : new Vec2(grid.SampleMoistureGradient(tip).X, grid.SampleMoistureGradient(tip).Z);
                Vec2 nGrad = substrate.SampleNitrogenGradient(tip);
                Vec3 shyRepel = occupancy != null
                    ? occupancy.ComputeStemRepulsion(tip, node.RadiusCm, PlantId, node.Id, node.ParentId,
                        Species.Spatial.AvoidMask, Species.Spatial.SelfAvoidance, Species.Spatial.NeighborShyness)
                    : Vec3.Zero;

                float archUpBias = KitManifest.GrowthArch switch
                {
                    "TrailingRunnerOrClimber" => node.IsClimbing ? 0.25f : -0.04f,
                    "GnarledBonsai" => 0.02f,
                    "CandelabraShrub" or "BushyShrub" => 0.05f,
                    "CaneReed" => 0.35f,
                    _ => 0.15f
                };
                float gravWeight = KitManifest.GrowthArch == "TrailingRunnerOrClimber" && !node.IsClimbing ? 0.05f : 0.45f;
                Vec3 steer = parGrad * Species.Tropisms.Phototropism
                           - ladGrad * Species.Tropisms.CrowdAvoidance
                           + new Vec3(moistGrad.X, 0f, moistGrad.Y) * Species.Tropisms.Hydrotropism
                           + new Vec3(nGrad.X, 0f, nGrad.Y) * Species.Tropisms.Nitrotropism
                           + shyRepel
                           + Vec3.Up * (Species.Tropisms.Gravitropism * gravWeight + archUpBias);

                // Unified physical support: hardscape SDF, Pilot Tree bark, or another plant's climbable woody layer.
                bool hasSupport = false;
                Vec3 supNrm = Vec3.Up;
                if (Species.Tropisms.FacultativeClimber)
                {
                    float hardSdf = layout.EvaluateHardscapeSdfCm(tip, out Vec3 hardNrm);
                    float treeSdf = 999f;
                    Vec3 treeNrm = Vec3.Up;
                    if (grid.PilotTree != null)
                    {
                        var wTip = grid.Hex.SimToWorldXZScaled(tip.X, tip.Z);
                        var tipM = new Vec3(wTip.X, tip.Y * grid.Hex.UnitsToMeters, wTip.Y);
                        treeSdf = grid.PilotTree.EvaluateBarkSdfM(tipM, out treeNrm) * grid.Hex.MetersToUnits;
                    }
                    if (treeNrm.Y > 0.2f) treeNrm = new Vec3(treeNrm.X, 0.08f, treeNrm.Z).Normalized();
                    float bestSdf = hardSdf < treeSdf ? hardSdf : treeSdf;
                    Vec3 bestNrm = hardSdf < treeSdf ? hardNrm : treeNrm;

                    bool plantSupportFound = false;
                    if (occupancy != null && occupancy.TryFindNearestSupport(tip, Species.Tropisms.ThigmoDetectCm, PlantId,
                            Species.Spatial.ClimbMask, out Vec3 shrubPt, out Vec3 shrubNrm))
                    {
                        float shrubDist = Vec3.Distance(tip, shrubPt);
                        if (shrubDist < bestSdf) { bestSdf = shrubDist; bestNrm = shrubNrm; }
                        plantSupportFound = true;
                    }

                    if (hardSdf < 0f)
                    {
                        hasSupport = true;
                        supNrm = hardNrm;
                    }
                    else if (bestSdf < Species.Tropisms.ThigmoDetectCm || plantSupportFound)
                    {
                        hasSupport = true;
                        supNrm = bestNrm;
                    }
                }

                if (hasSupport)
                {
                    Vec3 tangent = (node.Direction - supNrm * Vec3.Dot(node.Direction, supNrm)).Normalized();
                    steer += (tangent * 0.7f - supNrm * 0.45f + Vec3.Up * 0.65f) * Species.Tropisms.Thigmotropism;
                    node.IsClimbing = true;
                }
                else
                {
                    node.IsClimbing = false;
                    float sdf = layout.EvaluateHardscapeSdfCm(tip, out Vec3 surfNormal);
                    if (Species.Tropisms.Thigmotropism > 0.1f && sdf < 3.5f)
                    {
                        Vec3 tangent = (node.Direction - surfNormal * Vec3.Dot(node.Direction, surfNormal)).Normalized();
                        Vec3 hug = sdf > 0.45f ? (-1f * surfNormal) * 0.65f : surfNormal * 0.35f;
                        steer += (tangent + hug) * Species.Tropisms.Thigmotropism;
                    }

                    if (Species.Tropisms.ProstrateWhenUnsupported && !IsEpiphyticOrElevated)
                    {
                        float floorY = grid.SampleTerrainHeightCm(tip.X, tip.Z);
                        Vec3 tNrm = grid.SampleTerrainNormal(tip.X, tip.Z);
                        Vec3 horiz = (steer - tNrm * Vec3.Dot(steer, tNrm)).Normalized();
                        steer = horiz * 1.2f + (tip.Y > floorY + 0.55f ? -1f * tNrm * 0.6f : tNrm * 0.35f);
                    }
                    else if (!IsEpiphyticOrElevated && node.ParentId > 0)
                    {
                        float floorY = grid.SampleTerrainHeightCm(tip.X, tip.Z);
                        if (tip.Y < floorY + 0.8f)
                        {
                            Vec3 terrainNrm = grid.SampleTerrainNormal(tip.X, tip.Z);
                            Vec3 tangent = (node.Direction - terrainNrm * Vec3.Dot(node.Direction, terrainNrm)).Normalized();
                            steer += tangent * 0.7f + terrainNrm * 0.6f;
                        }
                    }
                }

                float flex = (1.0f - node.Lignification / 0.7f) * System.Math.Clamp(dtDays * 1.4f, 0.01f, 0.35f);
                node.Direction = Vec3.Lerp(node.Direction, steer.Normalized(), flex).Normalized();
                if (KitManifest.GrowthArch == "TrailingRunnerOrClimber" && !node.IsClimbing)
                    node.Direction = new Vec3(node.Direction.X, System.Math.Clamp(node.Direction.Y, -0.05f, 0.12f), node.Direction.Z).Normalized();

                // Keep inside vivarium bounds (60 x 45 x 60 cm) with comfortable top clearance
                Vec3 nextTip = node.TipPosCm;
                if (nextTip.X < 3f || nextTip.X > 57f || nextTip.Z < 3f || nextTip.Z > 57f || nextTip.Y > 36f)
                {
                    Vec3 inward = new Vec3(30f - tip.X, 22f - tip.Y, 30f - tip.Z).Normalized();
                    node.Direction = Vec3.Lerp(node.Direction, inward, 0.35f).Normalized();
                }
            }

            if (!IsEpiphyticOrElevated && node.ParentId > 0 && node.LengthCm > 0.05f)
            {
                Vec3 curTip = node.TipPosCm;
                float tipFloor = grid.SampleTerrainHeightCm(curTip.X, curTip.Z) + 0.15f;
                if (curTip.Y < tipFloor)
                {
                    float dyNeeded = tipFloor - node.BasePosCm.Y;
                    float dirY = System.Math.Clamp(dyNeeded / node.LengthCm, -0.98f, 0.98f);
                    float horizSq = node.Direction.X * node.Direction.X + node.Direction.Z * node.Direction.Z;
                    if (horizSq > 1e-6f)
                    {
                        float horizScale = MathF.Sqrt(MathF.Max(0f, 1f - dirY * dirY) / horizSq);
                        node.Direction = new Vec3(node.Direction.X * horizScale, dirY, node.Direction.Z * horizScale).Normalized();
                    }
                    else
                    {
                        node.Direction = Vec3.Up;
                    }
                }
            }

            node.Lignification = System.Math.Clamp(node.Lignification + lignRate, 0f, 1f);
        }

        // 3. Bud perception, breaking dormancy, branching, & shade self-pruning
        if (Internodes.Count < maxInternodes && CarbonPool > 0.35f)
        {
            int budCount = Buds.Count;
            for (int i = 0; i < budCount; i++)
            {
                var bud = Buds[i];
                if (!bud.Active) continue;
                var parentNode = FindInternode(bud.ParentInternodeId);
                if (parentNode == null || !parentNode.Alive) { bud.Active = false; continue; }

                // Wait until parent internode reaches 80% target length before bud breaks
                if (parentNode.LengthCm < parentNode.TargetLengthCm * 0.80f) continue;

                Vec3 tip = parentNode.TipPosCm;
                float localPar = grid.SamplePar(tip);

                if (localPar < Species.Morphogenesis.LightCompensationPoint)
                {
                    bud.ShadeTimerDays += dtDays;
                    if (bud.ShadeTimerDays > 6.0f)
                        bud.Active = false; // Self-prune shaded bud
                    continue;
                }
                bud.ShadeTimerDays = 0f;

                float breakRate = bud.IsApical
                    ? 0.9f * carbonSupply
                    : (1.0f - Species.Morphogenesis.ApicalDominance) * 0.55f * carbonSupply;
                bud.Dormancy -= breakRate * dtDays;

                if (bud.Dormancy <= 0f && Internodes.Count < maxInternodes && CarbonPool > 0.28f)
                {
                    bud.Active = false;
                    CarbonPool -= 0.22f;
                    grid.MarkParDirty();

                    bool nonBranchingCrown = !KitManifest.EmitStems;
                    bool isGround = Species.Tropisms.ProstrateWhenUnsupported && !Species.Tropisms.FacultativeClimber;

                    if (nonBranchingCrown)
                    {
                        int organCount = KitManifest.GrowthArch == "RosetteFernOrBlade" ? 2 : 1;
                        float spreadSim = MathF.Max(0.8f, KitManifest.SpreadRadiusM * 7.5f);
                        float pMin = KitManifest.OrganPitchMinDeg * (MathF.PI / 180f);
                        float pMax = KitManifest.OrganPitchMaxDeg * (MathF.PI / 180f);
                        for (int k = 0; k < organCount; k++)
                        {
                            float yaw = (Organs.Count * 2.399963f + rng.Range(-0.18f, 0.18f)) % (MathF.PI * 2f);
                            float pitch = rng.Range(pMin, pMax);
                            Vec3 offDir = new Vec3(MathF.Cos(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Sin(yaw) * MathF.Cos(pitch)).Normalized();
                            float rSim = KitManifest.GrowthArch is "StalkedCarpetMat" or "AquaticFlora"
                                ? MathF.Sqrt(rng.Range(0.15f, 1.0f)) * spreadSim
                                : 0f;
                            SpawnOrgan(Internodes[0].Id, offDir, yaw, rng.Range(0.85f, 1.15f), occupancy, grid, rSim);
                        }
                        Buds.Add(new Bud
                        {
                            Id = _nextBudId++,
                            ParentInternodeId = Internodes[0].Id,
                            Direction = parentNode.Direction,
                            Dormancy = 0.65f,
                            IsApical = true
                        });
                    }
                    else
                    {
                        float targetHeightSim = System.Math.Max(1.0f, KitManifest.TargetHeightM * 7.5f);
                        float heightAboveRoot = tip.Y - RootPosCm.Y;
                        bool isClimbing = parentNode.IsClimbing && Species.Tropisms.FacultativeClimber;
                        if (!isClimbing && heightAboveRoot >= targetHeightSim)
                        {
                            // Reached target architectural height: cap vertical shoot and dress with a terminal organ
                            float yaw = (Organs.Count * 2.399963f + rng.Range(-0.2f, 0.2f)) % (MathF.PI * 2f);
                            Vec3 offDir = new Vec3(MathF.Cos(yaw), 0.22f, MathF.Sin(yaw)).Normalized();
                            SpawnOrgan(parentNode.Id, offDir, yaw, rng.Range(0.85f, 1.15f), occupancy, grid);
                            continue;
                        }

                        Vec3 parGrad = grid.SampleParGradient(tip);
                        Vec3 newDir = Vec3.Lerp(parentNode.Direction, (bud.Direction + parGrad * 0.45f).Normalized(), 0.5f).Normalized();
                        if (isGround && !parentNode.IsClimbing)
                            newDir = new Vec3(newDir.X, System.Math.Clamp(newDir.Y, -0.06f, 0.08f), newDir.Z).Normalized();
                        else if (heightAboveRoot >= targetHeightSim * 0.78f && KitManifest.GrowthArch != "CaneReed")
                            newDir = new Vec3(newDir.X, System.Math.Min(newDir.Y, 0.25f), newDir.Z).Normalized();

                        if (KitManifest.StemGnarl > 0.05f)
                        {
                            Vec3 gnarl = new Vec3(rng.Range(-1f, 1f), rng.Range(-0.25f, 0.35f), rng.Range(-1f, 1f)) * (KitManifest.StemGnarl * 0.42f);
                            newDir = (newDir + gnarl).Normalized();
                        }
                        float baseLen = isGround
                            ? System.Math.Clamp(Species.Morphogenesis.InternodeLengthCm, 0.45f, 0.90f)
                            : (KitManifest.GrowthArch == "GnarledBonsai"
                                ? Species.Morphogenesis.InternodeLengthCm * 0.75f
                                : Species.Morphogenesis.InternodeLengthCm);

                        var child = new Internode
                        {
                            Id = _nextNodeId++,
                            ParentId = parentNode.Id,
                            BasePosCm = tip,
                            Direction = newDir,
                            LengthCm = 0.08f,
                            TargetLengthCm = baseLen * rng.Range(0.85f, 1.15f),
                            RadiusCm = System.Math.Clamp(KitManifest.StemRadiusM * 7.5f * 0.55f, 0.04f, 0.25f),
                            Lignification = 0.0f
                        };
                        Internodes.Add(child);
                        parentNode.ChildIds.Add(child.Id);

                        // Apical bud continues while below target architectural height (or while climbing)
                        if (isClimbing || heightAboveRoot + child.TargetLengthCm * MathF.Max(0f, newDir.Y) < targetHeightSim)
                        {
                            Buds.Add(new Bud
                            {
                                Id = _nextBudId++,
                                ParentInternodeId = child.Id,
                                Direction = newDir,
                                Dormancy = 0.25f,
                                IsApical = true
                            });
                        }

                        // Axillary lateral bud using species branch_angle_deg (reeds remain unbranched culms)
                        if (KitManifest.GrowthArch != "CaneReed" && rng.NextFloat() < Species.Morphogenesis.BranchProbability)
                        {
                            float bAng = KitManifest.BranchAngleDeg * (MathF.PI / 180f) * (KitManifest.GrowthArch == "GnarledBonsai" ? 1.15f : 1.0f);
                            Vec3 side = Vec3.Cross(newDir, MathF.Abs(newDir.Y) < 0.9f ? Vec3.Up : new Vec3(1f, 0f, 0f)).Normalized();
                            if (rng.NextFloat() < 0.5f) side = -1f * side;
                            float liftY = (isGround && !parentNode.IsClimbing) ? 0.03f : 0.18f;
                            Vec3 branchDir = (newDir * MathF.Cos(bAng) + side * MathF.Sin(bAng) + Vec3.Up * liftY).Normalized();
                            Buds.Add(new Bud
                            {
                                Id = _nextBudId++,
                                ParentInternodeId = child.Id,
                                Direction = branchDir,
                                Dormancy = 0.55f,
                                IsApical = false
                            });
                        }

                        // Spawn modular organ with golden-angle phyllotaxis so upper branches stay lush
                        {
                            float yaw = (Organs.Count * 2.399963f + rng.Range(-0.2f, 0.2f)) % (MathF.PI * 2f);
                            Vec3 offDir = new Vec3(MathF.Cos(yaw), 0.18f + rng.Range(-0.12f, 0.22f), MathF.Sin(yaw)).Normalized();
                            SpawnOrgan(child.Id, offDir, yaw, rng.Range(0.82f, 1.18f), occupancy, grid);
                        }
                    }
                }
            }
        }

        // 3b. Healthy-life leaf renewal so mature plants replace shed leaves until senescence (ageFrac >= 0.75)
        if (Alive && ageFrac < 0.75f && CarbonPool > 0.25f && Internodes.Count > 0)
        {
            int attachedOrgans = 0;
            for (int i = 0; i < Organs.Count; i++)
                if (Organs[i].Attached) attachedOrgans++;
            int maxOrg = MaxOrgansForSpecies();
            bool anyActiveBud = false;
            for (int i = 0; i < Buds.Count; i++)
                if (Buds[i].Active) { anyActiveBud = true; break; }

            if (attachedOrgans < maxOrg && (!anyActiveBud || attachedOrgans < maxOrg / 2) && rng.NextFloat() < 0.35f * dtDays)
            {
                Internode? bestNode = null;
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    int idx = Internodes.Count == 1 ? 0 : rng.RangeInt(System.Math.Max(0, Internodes.Count / 2), Internodes.Count);
                    var cand = Internodes[idx];
                    if (!cand.Alive) continue;
                    float candPar = grid.SampleParForPlant(cand.TipPosCm, IsEpiphyticOrElevated);
                    if (candPar >= Species.Economy.LightCompensationPoint || Species.Economy.LitterFuelAffinity > 0f)
                    {
                        bestNode = cand;
                        break;
                    }
                    bestNode ??= cand;
                }
                if (bestNode != null)
                {
                    CarbonPool -= 0.15f;
                    float yaw = (Organs.Count * 2.399963f + rng.Range(-0.25f, 0.25f)) % (MathF.PI * 2f);
                    Vec3 offDir = new Vec3(MathF.Cos(yaw), 0.18f + rng.Range(-0.10f, 0.20f), MathF.Sin(yaw)).Normalized();
                    float rSim = KitManifest.GrowthArch is "StalkedCarpetMat" or "AquaticFlora"
                        ? MathF.Sqrt(rng.Range(0.15f, 1.0f)) * MathF.Max(0.8f, KitManifest.SpreadRadiusM * 7.5f)
                        : 0f;
                    SpawnOrgan(bestNode.Id, offDir, yaw, rng.Range(0.82f, 1.18f), occupancy, grid, rSim);
                }
            }
        }

        // 4. Bottom-up Pipe Model Radial Thickening (Shinozaki et al., 1964)
        ComputePipeModelRadii(dtDays);

        // 4b. Bespoke Organ Blueprint maturation + non-intersecting stem/branch shyness
        StepBlueprintOrgans(dtDays, grid, occupancy);

        // 5. Plant sleep state (Section 6.3): mature plants in carbon equilibrium with no active buds or unfolding organs
        float netCarbon = totalSugarProduced * nFactor - maintenance;
        bool hasActiveBud = false;
        for (int i = 0; i < Buds.Count; i++)
            if (Buds[i].Active) { hasActiveBud = true; break; }
        bool hasUnfoldingOrgan = false;
        for (int i = 0; i < Organs.Count; i++)
            if (Organs[i].Attached && Organs[i].Maturity < 0.85f) { hasUnfoldingOrgan = true; break; }

        if (Alive && MathF.Abs(netCarbon) < 0.005f && !hasActiveBud && !hasUnfoldingOrgan)
        {
            IsSleeping = true;
            _lastSleepPar = grid.SamplePar(RootPosCm);
        }
        else
        {
            IsSleeping = false;
        }
    }

    private void StepBlueprintOrgans(float dtDays, MicroclimateGrid grid, SpatialOccupancyIndex? occupancy)
    {
        int bpCount = KitManifest.BlueprintParts.Count;
        if (bpCount == 0 || PartMaturity.Length != bpCount) return;

        float m2u = grid.Hex.MetersToUnits;
        if (!_yawInitialized && occupancy != null)
        {
            _yawInitialized = true;
            float bestYaw = PlantYawRad;
            float bestOverlap = float.MaxValue;
            for (int a = 0; a < 6; a++)
            {
                float candYaw = PlantYawRad + a * (MathF.PI / 3f);
                float sumOverlap = 0f;
                for (int i = 0; i < bpCount; i++)
                {
                    var bp = KitManifest.BlueprintParts[i];
                    if (bp.Kind is not ("Stem" or "RootCrown")) continue;
                    Vec3 lp = bp.LocalPosM.Length >= 3 ? new Vec3(bp.LocalPosM[0], bp.LocalPosM[1], bp.LocalPosM[2]) : Vec3.Zero;
                    Vec3 co = bp.CenterOffsetM.Length >= 3 ? new Vec3(bp.CenterOffsetM[0], bp.CenterOffsetM[1], bp.CenterOffsetM[2]) : Vec3.Zero;
                    Vec3 worldCenter = RootPosCm + RotateY((lp + co) * m2u * 0.65f, candYaw);
                    occupancy.ScoreOrganPose(new SpatialVolume
                    {
                        PlantId = PlantId,
                        PartId = i,
                        ParentPartId = -1,
                        Kind = VolumeKind.SolidOrgan,
                        Layer = OccupancyLayer.WoodyStem,
                        PointA = worldCenter,
                        PointB = Vec3.Up,
                        RadiusCm = MathF.Max(0.20f, bp.RadiusM * m2u * 0.65f),
                        ThicknessCm = 0.5f,
                        Shyness = 1.0f
                    }, OccupancyLayer.WoodyStem, out _, out float ov);
                    sumOverlap += ov;
                }
                if (sumOverlap < bestOverlap)
                {
                    bestOverlap = sumOverlap;
                    bestYaw = candYaw;
                }
            }
            PlantYawRad = bestYaw;
            if (bestOverlap > 0.25f)
                CanopyScaleCap = System.Math.Clamp(1.0f - bestOverlap * 0.22f, 0.62f, 0.95f);
        }

        float plantDev = System.Math.Clamp(0.42f + PlantAgeDays / 32.0f, 0.42f, 1.0f);
        bool hasCarbon = CarbonPool > 0.05f || ReservePool > 0.05f;
        float rate = dtDays * 0.045f * Genome.GrowthRateFactor;
        int tickMod = (int)(PlantAgeDays * 2f);

        for (int i = 0; i < bpCount; i++)
        {
            var bp = KitManifest.BlueprintParts[i];
            if (PartPruned[i] || (bp.ParentIdx >= 0 && bp.ParentIdx < bpCount && PartPruned[bp.ParentIdx]))
            {
                PartPruned[i] = true;
                PartMaturity[i] = MathF.Max(0f, PartMaturity[i] - dtDays * 0.25f);
                continue;
            }
            bool parentReady = bp.ParentIdx < 0 || (bp.ParentIdx < bpCount && PartMaturity[bp.ParentIdx] >= 0.40f);
            if (!parentReady || plantDev < bp.MinMaturity) continue;

            if (hasCarbon)
            {
                float prevM = PartMaturity[i];
                float nextM = System.Math.Clamp(prevM + rate, 0f, 1.0f);
                PartMaturity[i] = nextM;

                bool justActivated = prevM <= 0.05f && nextM > 0.05f;
                bool periodicCheck = nextM < 0.85f && ((PlantId + i + tickMod) % 8 == 0);
                if (occupancy != null && (justActivated || periodicCheck) && bp.Kind is "Leaf" or "FloweringBranch" or "FruitingBranch")
                {
                    float sc = (0.55f + 0.45f * nextM) * CanopyScaleCap * Genome.ScaleFactor;
                    Vec3 lp = bp.LocalPosM.Length >= 3 ? new Vec3(bp.LocalPosM[0], bp.LocalPosM[1], bp.LocalPosM[2]) : Vec3.Zero;
                    Vec3 co = bp.CenterOffsetM.Length >= 3 ? new Vec3(bp.CenterOffsetM[0], bp.CenterOffsetM[1], bp.CenterOffsetM[2]) : Vec3.Zero;
                    Vec3 wCenter = RootPosCm + RotateY((lp + co) * m2u * sc, PlantYawRad + PartYawDeflectRad[i]);
                    float rSim = MathF.Max(0.20f, bp.RadiusM * m2u * sc);
                    var layer = bp.Kind == "Leaf" ? OccupancyLayer.Foliage : OccupancyLayer.Fruiting;
                    occupancy.ScoreOrganPose(new SpatialVolume
                    {
                        PlantId = PlantId,
                        PartId = i,
                        ParentPartId = bp.ParentIdx,
                        Kind = VolumeKind.SolidOrgan,
                        Layer = layer,
                        PointA = wCenter,
                        PointB = Vec3.Up,
                        RadiusCm = rSim,
                        ThicknessCm = rSim,
                        Shyness = Species.Spatial.NeighborShyness
                    }, Species.Spatial.AvoidMask, out Vec3 esc, out float ov);
                    if (ov > rSim * 0.45f)
                    {
                        PartYawDeflectRad[i] = System.Math.Clamp(PartYawDeflectRad[i] + (esc.X >= 0 ? 0.18f : -0.18f), -0.45f, 0.45f);
                        if (PlantAgeDays >= 6f && ov > rSim * 1.15f && !bp.IsJuvenile)
                            PartPruned[i] = true;
                    }
                }
            }
        }
    }

    private static Vec3 RotateY(Vec3 v, float yawRad)
    {
        float c = MathF.Cos(yawRad);
        float s = MathF.Sin(yawRad);
        return new Vec3(v.X * c - v.Z * s, v.Y, v.X * s + v.Z * c);
    }

    public int MaxOrgansForSpecies()
    {
        if (string.IsNullOrEmpty(Species.Organs.ArchetypeId) || Species.Organs.ArchetypeId == "none")
            return 0;
        if (KitManifest.MaxOrgans > 0)
            return System.Math.Max(4, KitManifest.MaxOrgans);
        if (Species.PlacementGroup == "woody")
            return 24;
        if (Species.Guild.StartsWith("groundcover_", StringComparison.Ordinal) || Species.Habit == "FruitingMycelium" || Species.PlacementGroup is "moss_lichen" or "decomposer")
            return 8;
        return 14;
    }

    public bool ShouldStepOnTick(long tickNumber, MicroclimateGrid grid)
    {
        if (!IsSleeping) return true;
        if (MathF.Abs(grid.SamplePar(RootPosCm) - _lastSleepPar) > 0.08f)
        {
            Wake();
            return true;
        }
        return (tickNumber + PlantId) % 8 == 0;
    }

    public void SplatCanopyLad(MicroclimateGrid grid)
    {
        for (int i = 0; i < Organs.Count; i++)
        {
            var org = Organs[i];
            if (!org.Attached) continue;
            var node = FindInternode(org.InternodeId);
            if (node == null || !node.Alive) continue;
            Vec3 worldPos = node.TipPosCm + org.LocalOffsetDir * (node.RadiusCm * 0.9f + org.ScaleCm * 0.25f);
            float lad = 0.24f + 0.34f * System.Math.Clamp(org.Maturity, 0f, 1f);
            grid.AddCanopyArea(worldPos, System.Math.Clamp(org.ScaleCm * 0.32f, 0.75f, 1.6f), lad);
        }
    }

    private void SpawnOrgan(int internodeId, Vec3 offsetDir, float yawRad, float scaleJitter = 1.0f,
        SpatialOccupancyIndex? occupancy = null, MicroclimateGrid? grid = null, float radialOffsetCm = 0f)
    {
        if (string.IsNullOrEmpty(Species.Organs.ArchetypeId) || Species.Organs.ArchetypeId == "none")
            return;

        int attachedCount = 0;
        for (int i = 0; i < Organs.Count; i++)
            if (Organs[i].Attached) attachedCount++;
        if (attachedCount >= MaxOrgansForSpecies())
            return;

        var node = FindInternode(internodeId);
        if (node == null) return;

        // Leaf-mosaic tessellation at spawn: 8 azimuths x 2 pitch offsets, minimizing overlap while chasing local PAR.
        Vec3 bestDir = offsetDir;
        float bestYaw = yawRad;
        float bestPitch = 0f;
        float bestScore = float.MaxValue;
        if (occupancy != null && grid != null)
        {
            for (int a = 0; a < 4; a++)
            {
                float yaw = yawRad + a * (MathF.PI * 0.5f);
                for (int p = 0; p < 2; p++)
                {
                    float pitch = p == 0 ? -0.12f : 0.18f;
                    var dir = new Vec3(MathF.Cos(yaw), pitch, MathF.Sin(yaw)).Normalized();
                    Vec3 center = node.TipPosCm + dir * (node.RadiusCm + Species.Organs.OrganScaleCm * 0.25f);
                    var leaf = new SpatialVolume
                    {
                        PlantId = PlantId,
                        PartId = _nextOrganId,
                        ParentPartId = internodeId,
                        Kind = VolumeKind.LeafDisc,
                        Layer = OccupancyLayer.Foliage,
                        PointA = center,
                        PointB = (node.Direction * 0.35f + dir).Normalized(),
                        RadiusCm = MathF.Max(0.35f, Species.Organs.OrganScaleCm * 0.30f),
                        ThicknessCm = Species.Spatial.LeafThicknessCm,
                        Shyness = Species.Spatial.NeighborShyness
                    };
                    occupancy.ScoreOrganPose(leaf, Species.Spatial.AvoidMask, out _, out float overlap);
                    float score = overlap * 3.0f - grid.SamplePar(center) * 0.12f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestDir = dir;
                        bestYaw = yaw;
                        bestPitch = pitch;
                    }
                }
            }
        }

        bool isFungus = Species.Habit == "FruitingMycelium";
        int reproCount = 0;
        if (!isFungus)
        {
            for (int i = 0; i < Organs.Count; i++)
                if (Organs[i].Attached && Organs[i].Kind == OrganKind.Reproductive) reproCount++;
        }
        OrganKind kind = isFungus
            ? OrganKind.FruitingBody
            : (PlantAgeDays >= 8.0f && Organs.Count >= 4 && reproCount < 3 && (_nextOrganId % 5 == 0))
                ? OrganKind.Reproductive
                : OrganKind.Leaf;

        Organs.Add(new OrganInstance
        {
            Id = _nextOrganId++,
            InternodeId = internodeId,
            Kind = kind,
            ArchetypeId = Species.Organs.ArchetypeId,
            LocalOffsetDir = bestDir,
            YawRad = bestYaw,
            PitchRad = bestPitch,
            ScaleCm = Species.Organs.OrganScaleCm * scaleJitter,
            RadialOffsetCm = radialOffsetCm,
            AgeDays = 0.01f,
            LifespanDays = Species.Organs.LifespanDays,
            Maturity = 0.01f,
            Turgor = 0.85f,
            Chlorophyll = 0.25f,
            Senescence = 0.0f,
            Attached = true
        });
    }

    private void DistributeCarbon(float amount)
    {
        if (amount <= 0f || Internodes.Count == 0) return;

        // Pass 1 (Bottom-Up): children have higher indices than parents, so reverse order accumulates subtree vigor.
        for (int i = Internodes.Count - 1; i >= 0; i--)
        {
            var node = Internodes[i];
            if (!node.Alive) continue;
            for (int c = 0; c < node.ChildIds.Count; c++)
            {
                var child = FindInternode(node.ChildIds[c]);
                if (child != null && child.Alive)
                    node.SubtreeVigor += child.SubtreeVigor;
            }
        }

        // Pass 2 (Top-Down): push carbon from root to children and attached organs weighted by SubtreeVigor^1.35.
        Internodes[0].IncomingCarbon = amount;
        for (int i = 0; i < Internodes.Count; i++)
        {
            var node = Internodes[i];
            if (!node.Alive || node.IncomingCarbon <= 1e-6f) continue;

            float totalWeight = 0f;
            for (int c = 0; c < node.ChildIds.Count; c++)
            {
                var child = FindInternode(node.ChildIds[c]);
                if (child != null && child.Alive)
                    totalWeight += MathF.Pow(MathF.Max(0.01f, child.SubtreeVigor), 1.35f);
            }
            for (int o = 0; o < Organs.Count; o++)
            {
                var org = Organs[o];
                if (org.Attached && org.InternodeId == node.Id)
                    totalWeight += MathF.Pow(MathF.Max(0.01f, org.AllocatedCarbon), 1.35f);
            }
            if (totalWeight <= 1e-6f) continue;

            float invWeight = node.IncomingCarbon / totalWeight;
            for (int c = 0; c < node.ChildIds.Count; c++)
            {
                var child = FindInternode(node.ChildIds[c]);
                if (child != null && child.Alive)
                    child.IncomingCarbon += MathF.Pow(MathF.Max(0.01f, child.SubtreeVigor), 1.35f) * invWeight;
            }
            for (int o = 0; o < Organs.Count; o++)
            {
                var org = Organs[o];
                if (org.Attached && org.InternodeId == node.Id)
                    org.AllocatedCarbon += MathF.Pow(MathF.Max(0.01f, org.AllocatedCarbon), 1.35f) * invWeight;
            }
        }
    }

    public bool TryPruneDistalShoot(DeterministicRng rng)
    {
        // Selective Canopy Pruner grazes a random young non-root internode
        for (int attempt = 0; attempt < 8; attempt++)
        {
            if (Internodes.Count <= 3) return false;
            int idx = rng.RangeInt(1, Internodes.Count);
            var node = Internodes[idx];
            if (node.Alive && node.ChildIds.Count == 0)
            {
                node.Alive = false;
                WakeAxillaryBudsNear(node);
                return true;
            }
        }
        return false;
    }

    private void WakeAxillaryBudsNear(Internode cutNode)
    {
        Wake();
        // Apical release: dormant axillary buds within 2 hops down the parent chain break rapidly.
        int ancestor = cutNode.ParentId;
        for (int hop = 0; hop < 2 && ancestor > 0; hop++)
        {
            for (int b = 0; b < Buds.Count; b++)
            {
                var bud = Buds[b];
                if (bud.Active && bud.ParentInternodeId == ancestor && !bud.IsApical)
                    bud.Dormancy *= 0.25f;
            }
            var parent = FindInternode(ancestor);
            ancestor = parent?.ParentId ?? -1;
        }
    }

    public void ComputePipeModelRadii(float dtDays)
    {
        float exp = Species.Morphogenesis.PipeExponent;
        float leafRadiusCm = System.Math.Clamp(KitManifest.StemRadiusM * 7.5f * 0.55f, 0.035f, 0.22f);
        float smooth = System.Math.Clamp(dtDays * 2.5f, 0.05f, 1.0f);

        // Traverse reverse topological order (children always have higher indices than parents)
        for (int i = Internodes.Count - 1; i >= 0; i--)
        {
            var node = Internodes[i];
            if (!node.Alive) continue;

            float sumPow = 0f;
            int activeChildren = 0;
            for (int c = 0; c < node.ChildIds.Count; c++)
            {
                var child = FindInternode(node.ChildIds[c]);
                if (child != null && child.Alive)
                {
                    sumPow += MathF.Pow(child.RadiusCm, exp);
                    activeChildren++;
                }
            }

            if (activeChildren == 0)
            {
                float ageFactor = System.Math.Clamp(node.LengthCm / MathF.Max(0.2f, node.TargetLengthCm), 0.25f, 1.0f);
                float targetR = leafRadiusCm * ageFactor;
                node.RadiusCm += (targetR - node.RadiusCm) * smooth;
            }
            else
            {
                float targetR = MathF.Pow(sumPow + MathF.Pow(leafRadiusCm * 0.5f, exp), 1.0f / exp);
                node.RadiusCm += (targetR - node.RadiusCm) * smooth;
            }
        }
    }

    /// <summary>Player transplant starts as a recognizable juvenile with a finite starter reserve.</summary>
    public void BeginTransplantEstablishment()
    {
        Wake();
        CarbonPool = 0.25f;
        _maxReservePool = ComputeJuvenileReservePool(1.0f);
        ReservePool = _maxReservePool;
        PlantAgeDays = 0f;
        FinalPropaguleBurstEmitted = false;
        for (int i = 0; i < Organs.Count; i++)
            Organs[i].Maturity = MathF.Max(Organs[i].Maturity, 0.65f);
    }

    /// <summary>Wild propagules establish directly as viable miniature juveniles (no seedling stage).</summary>
    public void BeginWildEstablishment()
    {
        Wake();
        CarbonPool = 0.35f;
        _maxReservePool = ComputeJuvenileReservePool(1.0f);
        ReservePool = ComputeJuvenileReservePool(0.55f);
        PlantAgeDays = 0f;
        FinalPropaguleBurstEmitted = false;
        for (int i = 0; i < Organs.Count; i++)
            Organs[i].Maturity = MathF.Max(Organs[i].Maturity, 0.65f);
    }

    public void RestoreOrganGraphState(Vec3 rootPosCm, Vec3 attachNormal, bool elevated,
        float carbonPool, float reservePool, float plantAgeDays, bool alive, bool finalBurst,
        List<Internode> internodes, List<Bud> buds, List<OrganInstance> organs)
    {
        RootPosCm = rootPosCm;
        AttachNormal = attachNormal;
        IsEpiphyticOrElevated = elevated;
        CarbonPool = carbonPool;
        ReservePool = reservePool;
        PlantAgeDays = plantAgeDays;
        Alive = alive;
        FinalPropaguleBurstEmitted = finalBurst;
        Internodes.Clear();
        Internodes.AddRange(internodes);
        for (int i = 0; i < Internodes.Count; i++)
            Internodes[i].ChildIds.Clear();
        for (int i = 0; i < Internodes.Count; i++)
        {
            var node = Internodes[i];
            if (node.ParentId > 0)
                FindInternode(node.ParentId)?.ChildIds.Add(node.Id);
        }
        Buds.Clear();
        Buds.AddRange(buds);
        Organs.Clear();
        Organs.AddRange(organs);
        int maxNode = 0, maxBud = 0, maxOrgan = 0;
        for (int i = 0; i < Internodes.Count; i++) maxNode = System.Math.Max(maxNode, Internodes[i].Id);
        for (int i = 0; i < Buds.Count; i++) maxBud = System.Math.Max(maxBud, Buds[i].Id);
        for (int i = 0; i < Organs.Count; i++) maxOrgan = System.Math.Max(maxOrgan, Organs[i].Id);
        _nextNodeId = maxNode + 1;
        _nextBudId = maxBud + 1;
        _nextOrganId = maxOrgan + 1;
    }

    public Internode? FindInternode(int id)
    {
        // Ids are sequential starting at 1
        int approxIdx = id - 1;
        if (approxIdx >= 0 && approxIdx < Internodes.Count && Internodes[approxIdx].Id == id)
            return Internodes[approxIdx];
        for (int i = 0; i < Internodes.Count; i++)
            if (Internodes[i].Id == id) return Internodes[i];
        return null;
    }
}
