using VivariumMk2.SimCore.Fauna;
using VivariumMk2.SimCore.Flora;
using VivariumMk2.SimCore.Hydrology;
using VivariumMk2.SimCore.Layout;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Schema;
using VivariumMk2.SimCore.Substrate;

namespace VivariumMk2.SimCore.Snapshot;

public struct InternodeSnap
{
    public int PlantId;
    public int NodeId;
    public int ParentId;
    public Vec3 BasePosCm;
    public Vec3 TipPosCm;
    public float RadiusCm;
    public float Lignification;
}

public struct OrganSnap
{
    public int OrganId;
    public int ArchetypeIndex; // 0=resin_strangler_frond, 1=pitcher_fungus_urn, 2=drip_moss_tuft, 3=bladder_lichen_blister
    public Vec3 PositionCm;
    public Vec3 UpDir;
    public float YawRad;
    public float ScaleCm;
    public float Maturity;
    public float Turgor;
    public float Chlorophyll;
    public float Senescence;
}

public struct FaunaSnap
{
    public int AgentId;
    public int GuildIndex; // 0=shredder, 1=aerator, 2=grazer
    public Vec3 PositionCm;
    public float YawRad;
    public float ScaleCm;
    public float GaitPhase;
}

public struct LitterSnap
{
    public int LitterId;
    public Vec3 PositionCm;
    public float ScaleCm;
}

/// <summary>
/// Pre-allocated, zero-steady-state-GC snapshot of SimCore state for GrowthBridge interpolation.
/// </summary>
public sealed class SimSnapshot
{
    public long TickNumber;
    public double SimulatedDays;

    public InternodeSnap[] Internodes = new InternodeSnap[1024];
    public int InternodeCount;

    public OrganSnap[] Organs = new OrganSnap[2048];
    public int OrganCount;

    public FaunaSnap[] Fauna = new FaunaSnap[64];
    public int FaunaCount;

    public LitterSnap[] Litter = new LitterSnap[512];
    public int LitterCount;

    public float[] WaterDepthCm = new float[ShallowHydrologySolver.Count];
    public float[] MineralDamCm = new float[ShallowHydrologySolver.Count];
    public float[] MossCoverage = new float[SurfaceColonyField.Count];
    public float[] LichenCoverage = new float[SurfaceColonyField.Count];
    public float[] CapillaryMoisture = new float[ShallowHydrologySolver.Count];
    public float[] DissolvedNitrogen = new float[SubstrateField.Count];
    public float[] PhysarumTrail = new float[PhysarumField.CellCount];
    public float[] FloorPar = new float[ShallowHydrologySolver.Count];

    public float TotalWaterVolumeCm3;
    public float MeanNitrogen;
    public float MeanMossCoverage;
    public int ActiveLitterTokens;
    public int TotalLitterShredded;
    public int TotalSporesDelivered;
    public int TotalShootsPruned;
}

/// <summary>
/// Headless, deterministic ecosystem simulation root (Layer 1).
/// Zero 3D-engine dependencies.
/// </summary>
public sealed class VivariumSimulation
{
    public VivariumLayout Layout { get; }
    public SpeciesRegistry Species { get; }
    public MicroclimateGrid Microclimate { get; }
    public ShallowHydrologySolver Hydrology { get; }
    public SubstrateField Substrate { get; }
    public SurfaceColonyField Colonies { get; }
    public PhysarumField Physarum { get; }
    public UtilityFaunaSystem Fauna { get; }
    public List<FspmPlant> VascularPlants { get; } = new(16);

    public long TickNumber { get; private set; }
    public double SimulatedDays { get; private set; }
    public bool IsDaylight { get; set; } = true;

    private readonly DeterministicRng _rng;
    private float _pendingMist;

    public VivariumSimulation(ulong seed, string speciesDir, VivariumLayout? layout = null)
    {
        _rng = new DeterministicRng(seed);
        Layout = layout ?? VivariumLayout.CreateDefault();
        Species = SpeciesRegistry.LoadFromDirectory(speciesDir);
        Microclimate = new MicroclimateGrid(Layout);
        Hydrology = new ShallowHydrologySolver(Microclimate.TerrainHeightCm);
        Substrate = new SubstrateField();
        Colonies = new SurfaceColonyField();
        Physarum = new PhysarumField(900, _rng);
        Fauna = new UtilityFaunaSystem();

        SeedInitialEcosystem();
    }

    private void SeedInitialEcosystem()
    {
        Colonies.SeedInitialColonies(Hydrology, _rng);

        var strangler = Species.GetFlora("thigmotropic_resin_strangler");
        var fungus = Species.GetFlora("saprophytic_pitcher_fungus");

        // 3 Resin-Strangler climbers rooted near driftwood ends & bank
        VascularPlants.Add(new FspmPlant(1, strangler, new Vec3(11.5f, VivariumLayout.EvaluateTerrainHeightCm(11.5f, 43f), 43f), new Vec3(0.45f, 0.80f, -0.40f)));
        VascularPlants.Add(new FspmPlant(2, strangler, new Vec3(48.5f, VivariumLayout.EvaluateTerrainHeightCm(48.5f, 15f), 15f), new Vec3(-0.45f, 0.80f, 0.40f)));
        VascularPlants.Add(new FspmPlant(3, strangler, new Vec3(17.0f, VivariumLayout.EvaluateTerrainHeightCm(17.0f, 34f), 34f), new Vec3(0.35f, 0.85f, -0.25f)));

        // 4 Saprophytic Pitcher-Fungus clusters in humus & rotting wood pockets
        Vec3[] fungusRoots =
        [
            new(15f, VivariumLayout.EvaluateTerrainHeightCm(15f, 25f), 25f),
            new(42f, VivariumLayout.EvaluateTerrainHeightCm(42f, 44f), 44f),
            new(24f, VivariumLayout.EvaluateTerrainHeightCm(24f, 46f), 46f),
            new(46f, VivariumLayout.EvaluateTerrainHeightCm(46f, 24f), 24f),
        ];
        for (int i = 0; i < fungusRoots.Length; i++)
            VascularPlants.Add(new FspmPlant(10 + i, fungus, fungusRoots[i], new Vec3(0.05f, 0.98f, 0.05f)));

        Fauna.SeedStarterFauna(Species, _rng);

        // Seed a few initial litter tokens for shredders & slime mold
        for (int i = 0; i < 12; i++)
        {
            float lx = _rng.Range(10f, 50f);
            float lz = _rng.Range(10f, 50f);
            Substrate.SpawnLitterToken(new Vec3(lx, VivariumLayout.EvaluateTerrainHeightCm(lx, lz) + 0.15f, lz), 4.0f, 0.05f, 0.03f);
        }

        Microclimate.StepMicroclimate(0.05f, Hydrology.CapillaryMoisture);
    }

    public void TriggerMist()
    {
        _pendingMist = 0.25f;
        Microclimate.TriggerMist(0.35f);
    }

    /// <summary>
    /// Advances the deterministic ecological simulation by dtDays (and dtRealSec for fauna locomotion).
    /// </summary>
    public void Step(float dtDays, float dtRealSec = 0.5f)
    {
        TickNumber++;
        SimulatedDays += dtDays;

        // Diurnal grow-light intensity curve when enabled
        float dayPhase = (float)(SimulatedDays - System.Math.Floor(SimulatedDays));
        float lightTarget = IsDaylight ? (0.78f + 0.22f * MathF.Sin(dayPhase * MathF.PI)) : 0.06f;
        Microclimate.SetGrowLightIntensity(lightTarget);

        // 1. Hydrology & capillary moisture
        Hydrology.StepWater(0.08f, substeps: 3);
        Hydrology.StepCapillaryDiffusion(Substrate.Aeration, _pendingMist);
        _pendingMist = 0f;

        // 2. Microclimate 3D fields
        Microclimate.StepMicroclimate(dtDays, Hydrology.CapillaryMoisture);
        Microclimate.ClearLeafAreaDensity();

        // 3. Vascular FSPM & Fungal Stalks
        for (int i = 0; i < VascularPlants.Count; i++)
        {
            var plant = VascularPlants[i];
            int maxNodes = plant.Species.Morphogenesis.GrowthMode == "modular_stalk" ? 6 : 68;
            plant.Step(dtDays, Microclimate, Layout, Substrate, _rng, maxNodes);
        }

        // 4. Surface Colonies (Calcifying Drip-Moss & Turgor Bladder-Lichen)
        var mossDef = Species.GetFlora("calcifying_drip_moss");
        var lichenDef = Species.GetFlora("turgor_bladder_lichen");
        Colonies.Step(dtDays, mossDef, lichenDef, Microclimate, Hydrology, _rng);

        // 5. Plasmodial Slime Mold (Physarum)
        Physarum.Step(dtDays, Substrate, Hydrology.CapillaryMoisture, _rng);

        // 6. Substrate Decomposition & Utility Fauna
        Substrate.StepDecomposition(dtDays, Hydrology.CapillaryMoisture);
        Fauna.Step(dtDays, dtRealSec, Microclimate, Hydrology, Substrate, VascularPlants, Colonies, _rng);
    }

    public void CaptureSnapshot(SimSnapshot snap)
    {
        snap.TickNumber = TickNumber;
        snap.SimulatedDays = SimulatedDays;

        // Internodes
        int iCount = 0;
        int oCount = 0;
        for (int p = 0; p < VascularPlants.Count; p++)
        {
            var plant = VascularPlants[p];
            int archIdx = plant.Species.Organs.ArchetypeId == "pitcher_fungus_urn" ? 1 : 0;

            for (int n = 0; n < plant.Internodes.Count && iCount < snap.Internodes.Length; n++)
            {
                var node = plant.Internodes[n];
                if (!node.Alive) continue;
                snap.Internodes[iCount++] = new InternodeSnap
                {
                    PlantId = plant.PlantId,
                    NodeId = plant.PlantId * 10000 + node.Id,
                    ParentId = node.ParentId > 0 ? plant.PlantId * 10000 + node.ParentId : -1,
                    BasePosCm = node.BasePosCm,
                    TipPosCm = node.TipPosCm,
                    RadiusCm = node.RadiusCm,
                    Lignification = node.Lignification
                };
            }

            for (int o = 0; o < plant.Organs.Count && oCount < snap.Organs.Length; o++)
            {
                var org = plant.Organs[o];
                if (!org.Attached) continue;
                var node = plant.FindInternode(org.InternodeId);
                if (node == null || !node.Alive) continue;

                snap.Organs[oCount++] = new OrganSnap
                {
                    OrganId = plant.PlantId * 10000 + org.Id,
                    ArchetypeIndex = archIdx,
                    PositionCm = node.TipPosCm + org.LocalOffsetDir * (node.RadiusCm * 0.9f),
                    UpDir = (node.Direction * 0.5f + org.LocalOffsetDir * 0.5f).Normalized(),
                    YawRad = org.YawRad,
                    ScaleCm = org.ScaleCm,
                    Maturity = org.Maturity,
                    Turgor = org.Turgor,
                    Chlorophyll = org.Chlorophyll,
                    Senescence = org.Senescence
                };
            }
        }

        // Colony organs: Drip-Moss Tufts (archetype 2) & Bladder-Lichen Blisters (archetype 3)
        for (int m = 0; m < Colonies.MossTufts.Count && oCount < snap.Organs.Length; m++)
        {
            var t = Colonies.MossTufts[m];
            snap.Organs[oCount++] = new OrganSnap
            {
                OrganId = 1_000_000 + t.CellIndex,
                ArchetypeIndex = 2,
                PositionCm = t.PositionCm,
                UpDir = t.Normal,
                YawRad = t.YawRad,
                ScaleCm = t.ScaleCm,
                Maturity = t.Maturity,
                Turgor = t.Turgor,
                Chlorophyll = t.Chlorophyll,
                Senescence = t.Senescence
            };
        }

        for (int l = 0; l < Colonies.LichenBlisters.Count && oCount < snap.Organs.Length; l++)
        {
            var b = Colonies.LichenBlisters[l];
            snap.Organs[oCount++] = new OrganSnap
            {
                OrganId = 2_000_000 + b.CellIndex,
                ArchetypeIndex = 3,
                PositionCm = b.PositionCm,
                UpDir = b.Normal,
                YawRad = b.YawRad,
                ScaleCm = b.ScaleCm,
                Maturity = b.Maturity,
                Turgor = b.Turgor,
                Chlorophyll = b.Chlorophyll,
                Senescence = b.Senescence
            };
        }

        snap.InternodeCount = iCount;
        snap.OrganCount = oCount;

        // Fauna
        int fCount = 0;
        for (int f = 0; f < Fauna.Agents.Count && fCount < snap.Fauna.Length; f++)
        {
            var ag = Fauna.Agents[f];
            int guildIdx = ag.Species.UtilityClass switch
            {
                "litter_shredder" => 0,
                "soil_bioturbator" => 1,
                _ => 2
            };
            snap.Fauna[fCount++] = new FaunaSnap
            {
                AgentId = ag.Id,
                GuildIndex = guildIdx,
                PositionCm = ag.PositionCm,
                YawRad = ag.YawRad,
                ScaleCm = ag.Species.BodyScaleCm,
                GaitPhase = (float)(SimulatedDays * 12.0 + ag.Id)
            };
        }
        snap.FaunaCount = fCount;

        // Litter tokens
        int litCount = 0;
        for (int i = 0; i < Substrate.LitterTokens.Count && litCount < snap.Litter.Length; i++)
        {
            var tok = Substrate.LitterTokens[i];
            if (!tok.Active) continue;
            snap.Litter[litCount++] = new LitterSnap
            {
                LitterId = tok.Id,
                PositionCm = tok.PositionCm,
                ScaleCm = 0.6f + 0.15f * tok.BiomassMg
            };
        }
        snap.LitterCount = litCount;
        snap.ActiveLitterTokens = litCount;

        // 2D fields
        Array.Copy(Hydrology.WaterDepthCm, snap.WaterDepthCm, ShallowHydrologySolver.Count);
        Array.Copy(Hydrology.MineralDamCm, snap.MineralDamCm, ShallowHydrologySolver.Count);
        Array.Copy(Colonies.MossCoverage, snap.MossCoverage, SurfaceColonyField.Count);
        Array.Copy(Colonies.LichenCoverage, snap.LichenCoverage, SurfaceColonyField.Count);
        Array.Copy(Hydrology.CapillaryMoisture, snap.CapillaryMoisture, ShallowHydrologySolver.Count);
        Array.Copy(Substrate.DissolvedNitrogen, snap.DissolvedNitrogen, SubstrateField.Count);
        Array.Copy(Physarum.TrailMap, snap.PhysarumTrail, PhysarumField.CellCount);

        for (int z = 0; z < MicroclimateGrid.Nz; z++)
        {
            for (int x = 0; x < MicroclimateGrid.Nx; x++)
            {
                int fIdx = z * MicroclimateGrid.Nx + x;
                snap.FloorPar[fIdx] = Microclimate.ParLight[MicroclimateGrid.VoxelIndex(x, 2, z)];
            }
        }

        float cellArea = Microclimate.CellXCm * Microclimate.CellZCm;
        snap.TotalWaterVolumeCm3 = Hydrology.TotalWaterVolumeCm3(cellArea);

        double nSum = 0, mSum = 0;
        for (int i = 0; i < SubstrateField.Count; i++)
        {
            nSum += Substrate.DissolvedNitrogen[i];
            mSum += Colonies.MossCoverage[i];
        }
        snap.MeanNitrogen = (float)(nSum / SubstrateField.Count);
        snap.MeanMossCoverage = (float)(mSum / SubstrateField.Count);
        snap.TotalLitterShredded = Fauna.TotalLitterShredded;
        snap.TotalSporesDelivered = Fauna.TotalSporesDelivered;
        snap.TotalShootsPruned = Fauna.TotalShootsPruned;
    }
}
