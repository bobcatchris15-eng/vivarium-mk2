using VivariumMk2.SimCore.Ecology;
using VivariumMk2.SimCore.Fauna;
using VivariumMk2.SimCore.Flora;
using VivariumMk2.SimCore.Genetics;
using VivariumMk2.SimCore.Hydrology;
using VivariumMk2.SimCore.Layout;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Schema;
using VivariumMk2.SimCore.Substrate;
using VivariumMk2.SimCore.World;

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
    public int ArchetypeIndex;  // 0..17 (one of the 18 VAT organ families)
    public int SpeciesLutIndex; // 0..255 index into GPU Species Optical LUT
    public float PigmentShift;  // 0..1 from individual Genome
    public bool IsAquatic;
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
    public int GuildIndex; // 0..7 matching 8 fauna GLB meshes
    public Vec3 PositionCm;
    public float YawRad;
    public float ScaleCm;
    public float GaitPhase;
    public float ColorR;
    public float ColorG;
    public float ColorB;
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
    public string ActivePresetId = "default";

    public InternodeSnap[] Internodes = new InternodeSnap[2048];
    public int InternodeCount;

    public OrganSnap[] Organs = new OrganSnap[4096];
    public int OrganCount;

    public FaunaSnap[] Fauna = new FaunaSnap[64];
    public int FaunaCount;

    public LitterSnap[] Litter = new LitterSnap[512];
    public int LitterCount;

    public float[] TerrainHeightCm = new float[ShallowHydrologySolver.Count];
    public float[] WaterDepthCm = new float[ShallowHydrologySolver.Count];
    public float[] MineralDamCm = new float[ShallowHydrologySolver.Count];
    public float[] MossCoverage = new float[SurfaceColonyField.Count];
    public float[] LichenCoverage = new float[SurfaceColonyField.Count];
    public float[] CapillaryMoisture = new float[ShallowHydrologySolver.Count];
    public float[] DissolvedNitrogen = new float[SubstrateField.Count];
    public float[] PhysarumTrail = new float[PhysarumField.CellCount];
    public float[] FloorPar = new float[ShallowHydrologySolver.Count];
    public float[] FlowFlux = new float[ShallowHydrologySolver.Count];

    public float TotalWaterVolumeCm3;
    public float MeanNitrogen;
    public float MeanMossCoverage;
    public int ActiveLitterTokens;
    public int TotalLitterShredded;
    public int TotalSporesDelivered;
    public int TotalShootsPruned;
    public int TotalPredationEvents;
    public int PendingPropagules;
}

/// <summary>
/// Headless, deterministic ecosystem simulation root (Layer 1). Zero 3D-engine dependencies.
/// </summary>
public sealed class VivariumSimulation
{
    public VivariumLayout Layout { get; }
    public SpeciesRegistry Species { get; }
    public PresetRegistry Presets { get; }
    public BiomePresetDef ActivePreset { get; private set; }
    public MicroclimateGrid Microclimate { get; private set; }
    public ShallowHydrologySolver Hydrology { get; private set; }
    public SubstrateField Substrate { get; private set; }
    public SurfaceColonyField Colonies { get; private set; }
    public PhysarumField Physarum { get; private set; }
    public UtilityFaunaSystem Fauna { get; private set; }
    public PropaguleBank Propagules { get; } = new();
    public List<FspmPlant> VascularPlants { get; } = new(48);
    public PilotTreeState PilotTree { get; private set; } = null!;
    public ulong WorldSeed { get; private set; }

    public long TickNumber { get; private set; }
    public double SimulatedDays { get; private set; }
    public bool IsDaylight { get; set; } = true;
    public bool TerrainDirty { get; set; } = true;

    private DeterministicRng _rng;
    private float _pendingMist;
    private int _nextPlantId = 1;
    private int _mossSpeciesLutIdx;
    private int _lichenSpeciesLutIdx;

    public VivariumSimulation(ulong seed, string speciesDir, VivariumLayout? layout = null, string? presetsDir = null, string? presetId = null)
    {
        WorldSeed = seed;
        _rng = new DeterministicRng(seed);
        Layout = layout ?? VivariumLayout.CreateDefault();
        Species = SpeciesRegistry.LoadFromDirectory(speciesDir);

        string resolvedPresets = presetsDir ?? Path.Combine(Path.GetDirectoryName(speciesDir.TrimEnd('\\', '/')) ?? ".", "presets");
        Presets = PresetRegistry.LoadFromDirectory(resolvedPresets);

        ActivePreset = (!string.IsNullOrEmpty(presetId) ? Presets.TryGet(presetId) : null)
            ?? Presets.TryGet("default")
            ?? new BiomePresetDef();

        _mossSpeciesLutIdx = Species.Flora.TryGetValue("calcifying_drip_moss", out var mossDef) ? mossDef.LutIndex : 0;
        _lichenSpeciesLutIdx = Species.Flora.TryGetValue("turgor_bladder_lichen", out var licDef) ? licDef.LutIndex : 0;

        Microclimate = new MicroclimateGrid(Layout, presetId != null ? ActivePreset : null);
        Hydrology = new ShallowHydrologySolver(Microclimate.TerrainHeightCm, Microclimate.InHexMask);
        Hydrology.SeedInitialCreekWater(presetId != null ? ActivePreset.WaterLevelCm : 4.65f);
        Substrate = new SubstrateField();
        Colonies = new SurfaceColonyField();
        Physarum = new PhysarumField(900, _rng);
        Fauna = new UtilityFaunaSystem();

        CreatePilotTree(null, seed);
        SeedInitialEcosystem();
    }

    public void CreatePilotTree(string? treeId, ulong seed)
    {
        var def = !string.IsNullOrEmpty(treeId)
            ? PilotTreeCatalog.Find(treeId)
            : PilotTreeCatalog.All[(int)(seed % (ulong)PilotTreeCatalog.All.Count)];
        int corner = (int)((seed >> 4) % 6UL);
        PilotTree = new PilotTreeState(def, corner, seed, Microclimate.Hex, (xM, zM) =>
        {
            var simPt = HexDomain.WorldXZToSim(xM, zM);
            return Microclimate.SampleTerrainHeightCm(simPt.X, simPt.Y) * HexDomain.SimUnitsToMeters;
        });
        Microclimate.PilotTree = PilotTree;
        Microclimate.MarkParDirty();
    }

    public void SetPilotTree(string treeId)
    {
        CreatePilotTree(treeId, WorldSeed);
    }

    public void NewSeed(ulong seed)
    {
        WorldSeed = seed;
        LoadPreset(ActivePreset.PresetId, seed);
    }

    public void LoadPreset(string presetId, ulong? newSeed = null)
    {
        var preset = Presets.TryGet(presetId) ?? ActivePreset;
        ActivePreset = preset;
        ulong effectiveSeed = newSeed ?? preset.Seed;
        WorldSeed = effectiveSeed;
        _rng = new DeterministicRng(effectiveSeed);
        TickNumber = 0;
        SimulatedDays = 0;
        _nextPlantId = 1;
        VascularPlants.Clear();
        Propagules.Pending.Clear();

        Microclimate = new MicroclimateGrid(Layout, preset);
        Hydrology = new ShallowHydrologySolver(Microclimate.TerrainHeightCm, Microclimate.InHexMask);
        Hydrology.SeedInitialCreekWater(preset.WaterLevelCm);
        Substrate = new SubstrateField();
        Colonies = new SurfaceColonyField();
        Physarum = new PhysarumField(900, _rng);
        Fauna = new UtilityFaunaSystem();

        CreatePilotTree(null, effectiveSeed);
        SeedInitialEcosystem();
        TerrainDirty = true;
    }

    public void RestoreClock(long tickNumber, double simulatedDays)
    {
        TickNumber = tickNumber;
        SimulatedDays = simulatedDays;
    }

    private void SeedInitialEcosystem()
    {
        Colonies.SeedInitialColonies(Hydrology, _rng);
        Microclimate.StepMicroclimate(0.05f, Hydrology.CapillaryMoisture);

        string pid = ActivePreset.PresetId;
        bool isAridOrCold = pid.Contains("arid") || pid.Contains("tundra") || pid.Contains("rocky");
        bool isDeepWater = pid.Contains("deep_inlet") || pid.Contains("isolated_pond");

        // Seed signature driftwood climber only in humid woodland/riparian presets
        if (!isAridOrCold && !isDeepWater && Species.Flora.TryGetValue("thigmotropic_resin_strangler", out var strangler))
        {
            VascularPlants.Add(new FspmPlant(_nextPlantId++, strangler, new Vec3(11.5f, Microclimate.SampleTerrainHeightCm(11.5f, 43f), 43f), new Vec3(0.45f, 0.80f, -0.40f), Genome.RandomInitial(_rng)));
            VascularPlants.Add(new FspmPlant(_nextPlantId++, strangler, new Vec3(48.5f, Microclimate.SampleTerrainHeightCm(48.5f, 15f), 15f), new Vec3(-0.45f, 0.80f, 0.40f), Genome.RandomInitial(_rng)));
        }

        // Seed 24-28 biome-matched flora species across the 8.0m hex island
        var candidates = new List<FloraSpeciesDef>(Species.FloraList);
        int seeded = 0;
        for (int attempt = 0; attempt < 360 && seeded < 26; attempt++)
        {
            var spec = candidates[_rng.RangeInt(0, candidates.Count)];
            if (spec.Morphogenesis.GrowthMode == "surface_colony" || spec.Morphogenesis.GrowthMode == "physarum_network")
                continue;

            float x = _rng.Range(6f, 54f);
            float z = _rng.Range(6f, 54f);
            if (!Microclimate.Hex.ContainsSim(x, z, 2.5f)) continue;
            float y = Microclimate.SampleTerrainHeightCm(x, z);
            var pos = new Vec3(x, y, z);
            var g = Genome.RandomInitial(_rng);

            if (PropaguleBank.EvaluateSuitability(spec, pos, g, Microclimate, Hydrology) >= spec.NicheEnvelope.MinSuitability)
            {
                VascularPlants.Add(new FspmPlant(_nextPlantId++, spec, pos, new Vec3(_rng.Range(-0.15f, 0.15f), 0.95f, _rng.Range(-0.15f, 0.15f)), g));
                seeded++;
            }
        }

        // Fallback ensure at least 4 pitcher fungi if sparse
        if (Species.Flora.TryGetValue("saprophytic_pitcher_fungus", out var fungus) && VascularPlants.Count < 6)
        {
            for (int i = 0; i < 4; i++)
            {
                float fx = _rng.Range(14f, 46f);
                float fz = _rng.Range(14f, 46f);
                VascularPlants.Add(new FspmPlant(_nextPlantId++, fungus, new Vec3(fx, Microclimate.SampleTerrainHeightCm(fx, fz), fz), new Vec3(0.05f, 0.98f, 0.05f), Genome.RandomInitial(_rng)));
            }
        }

        Fauna.SeedBiomeFauna(Species, Microclimate, Hydrology, _rng);

        for (int i = 0; i < 12; i++)
        {
            float lx = _rng.Range(10f, 50f);
            float lz = _rng.Range(10f, 50f);
            Substrate.SpawnLitterToken(new Vec3(lx, Microclimate.SampleTerrainHeightCm(lx, lz) + 0.15f, lz), 4.0f, 0.05f, 0.03f);
        }
    }

    public bool IntroduceFlora(string speciesId, Vec3 posCm)
    {
        if (!Species.Flora.TryGetValue(speciesId, out var spec)) return false;
        if (spec.Morphogenesis.GrowthMode == "surface_colony")
        {
            int x = System.Math.Clamp((int)(posCm.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
            int z = System.Math.Clamp((int)(posCm.Z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
            int idx = z * MicroclimateGrid.Nx + x;
            if (spec.Archetype == "lichen") Colonies.LichenCoverage[idx] = MathF.Max(Colonies.LichenCoverage[idx], 0.45f);
            else Colonies.MossCoverage[idx] = MathF.Max(Colonies.MossCoverage[idx], 0.45f);
            return true;
        }
        if (VascularPlants.Count >= 40) return false;
        var clamped = new Vec3(System.Math.Clamp(posCm.X, 3f, 57f), Microclimate.SampleTerrainHeightCm(posCm.X, posCm.Z), System.Math.Clamp(posCm.Z, 3f, 57f));
        VascularPlants.Add(new FspmPlant(_nextPlantId++, spec, clamped, Vec3.Up, Genome.RandomInitial(_rng)));
        return true;
    }

    public bool IntroduceFauna(string speciesId, Vec3 posCm)
    {
        if (!Species.Fauna.TryGetValue(speciesId, out var spec)) return false;
        if (spec.UtilityClass == "aquatic_grazer_detritivore")
        {
            int x = System.Math.Clamp((int)(posCm.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
            int z = System.Math.Clamp((int)(posCm.Z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
            if (Hydrology.WaterDepthCm[z * MicroclimateGrid.Nx + x] < 0.8f)
                return false;
        }
        Fauna.SpawnAgent(spec, posCm, _rng);
        return true;
    }

    public void SculptTerrain(float xCm, float zCm, float radiusCm, float deltaCm, int mode)
    {
        Microclimate.SculptTerrain(xCm, zCm, radiusCm, deltaCm, mode);
        Array.Copy(Microclimate.TerrainHeightCm, Hydrology.BedHeightCm, ShallowHydrologySolver.Count);
        TerrainDirty = true;
    }

    public void TriggerMist()
    {
        _pendingMist = 0.25f;
        Microclimate.TriggerMist(0.35f);
    }

    public void Step(float dtDays, float dtRealSec = 0.5f)
    {
        TickNumber++;
        SimulatedDays += dtDays;

        float dayPhase = (float)(SimulatedDays - System.Math.Floor(SimulatedDays));
        float lightTarget = IsDaylight ? (0.78f + 0.22f * MathF.Sin(dayPhase * MathF.PI)) : 0.06f;
        Microclimate.SetGrowLightIntensity(lightTarget);

        Hydrology.StepWater(0.08f, substeps: 3);
        Hydrology.StepCapillaryDiffusion(Substrate.Aeration, _pendingMist);
        _pendingMist = 0f;

        Microclimate.StepMicroclimate(dtDays, Hydrology.CapillaryMoisture);
        Microclimate.ClearLeafAreaDensity();

        for (int i = 0; i < VascularPlants.Count; i++)
        {
            var plant = VascularPlants[i];
            int maxNodes = plant.Species.Morphogenesis.GrowthMode == "modular_stalk" ? 6 : 48;
            plant.Step(dtDays, Microclimate, Layout, Substrate, _rng, maxNodes, Propagules);
        }

        // Gap-phase propagule germination
        if (VascularPlants.Count < 32 && Propagules.Pending.Count > 0 && TickNumber % 10 == 0)
        {
            int idx = _rng.RangeInt(0, Propagules.Pending.Count);
            var prop = Propagules.Pending[idx];
            if (Species.Flora.TryGetValue(prop.SpeciesId, out var pDef)
                && PropaguleBank.EvaluateSuitability(pDef, prop.PosCm, prop.Genome, Microclimate, Hydrology) >= pDef.NicheEnvelope.MinSuitability)
            {
                VascularPlants.Add(new FspmPlant(_nextPlantId++, pDef, prop.PosCm, Vec3.Up, prop.Genome));
                Propagules.Pending.RemoveAt(idx);
            }
        }

        var mossDef = Species.GetFlora("calcifying_drip_moss");
        var lichenDef = Species.GetFlora("turgor_bladder_lichen");
        Colonies.Step(dtDays, mossDef, lichenDef, Microclimate, Hydrology, _rng);
        Physarum.Step(dtDays, Substrate, Hydrology.CapillaryMoisture, _rng);
        Substrate.StepDecomposition(dtDays, Hydrology.CapillaryMoisture);
        Fauna.Step(dtDays, dtRealSec, Microclimate, Hydrology, Substrate, VascularPlants, Colonies, Propagules, _rng);

        // Pilot Tree sheds occasional litter under its canopy
        if (TickNumber % 8 == 0 && _rng.NextFloat() < PilotTree.Def.LitterPerDay * 3.5f)
        {
            Vec2 canopyCenter = PilotTree.AnchorM * 0.72f;
            float ang = _rng.Range(0f, MathF.PI * 2f);
            float rad = _rng.Range(0.2f, PilotTree.Def.CanopyRadiusM * 0.85f);
            Vec2 dropSim = HexDomain.WorldXZToSim(canopyCenter.X + MathF.Cos(ang) * rad, canopyCenter.Y + MathF.Sin(ang) * rad);
            dropSim = Microclimate.Hex.ClampInsideSim(dropSim.X, dropSim.Y, 2.0f);
            Substrate.SpawnLitterToken(new Vec3(dropSim.X, Microclimate.SampleTerrainHeightCm(dropSim.X, dropSim.Y) + 0.15f, dropSim.Y), 5.0f, 0.04f, 0.05f);
        }
    }

    public void CaptureSnapshot(SimSnapshot snap)
    {
        snap.TickNumber = TickNumber;
        snap.SimulatedDays = SimulatedDays;
        snap.ActivePresetId = ActivePreset.PresetId;

        int iCount = 0;
        int oCount = 0;
        for (int p = 0; p < VascularPlants.Count; p++)
        {
            var plant = VascularPlants[p];
            int archIdx = plant.Species.OrganFamilyIndex;
            int lutIdx = plant.Species.LutIndex;
            bool isAquatic = plant.Species.Morphogenesis.GrowthMode == "aquatic_vascular";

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
                    SpeciesLutIndex = lutIdx,
                    PigmentShift = plant.Genome.PigmentShift,
                    IsAquatic = isAquatic,
                    PositionCm = node.TipPosCm + org.LocalOffsetDir * (node.RadiusCm * 0.9f),
                    UpDir = (node.Direction * 0.5f + org.LocalOffsetDir * 0.5f).Normalized(),
                    YawRad = org.YawRad,
                    ScaleCm = org.ScaleCm * plant.Genome.ScaleFactor,
                    Maturity = org.Maturity,
                    Turgor = org.Turgor,
                    Chlorophyll = org.Chlorophyll,
                    Senescence = org.Senescence
                };
            }
        }

        // Colony organs: Drip-Moss Cushions (family 9) & Bladder-Lichen Rosettes (family 11)
        for (int m = 0; m < Colonies.MossTufts.Count && oCount < snap.Organs.Length; m++)
        {
            var t = Colonies.MossTufts[m];
            snap.Organs[oCount++] = new OrganSnap
            {
                OrganId = 1_000_000 + t.CellIndex,
                ArchetypeIndex = 9,
                SpeciesLutIndex = _mossSpeciesLutIdx,
                PigmentShift = 0.5f,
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
                ArchetypeIndex = 11,
                SpeciesLutIndex = _lichenSpeciesLutIdx,
                PigmentShift = 0.5f,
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

        int fCount = 0;
        for (int f = 0; f < Fauna.Agents.Count && fCount < snap.Fauna.Length; f++)
        {
            var ag = Fauna.Agents[f];
            if (!ag.Alive) continue;
            snap.Fauna[fCount++] = new FaunaSnap
            {
                AgentId = ag.Id,
                GuildIndex = ag.Species.MeshIndex,
                PositionCm = ag.PositionCm,
                YawRad = ag.YawRad,
                ScaleCm = ag.Species.BodyScaleCm * ag.Genome.ScaleFactor,
                GaitPhase = (float)(SimulatedDays * 12.0 + ag.Id),
                ColorR = ag.Species.Color.Length > 0 ? ag.Species.Color[0] : 0.35f,
                ColorG = ag.Species.Color.Length > 1 ? ag.Species.Color[1] : 0.30f,
                ColorB = ag.Species.Color.Length > 2 ? ag.Species.Color[2] : 0.22f
            };
        }
        snap.FaunaCount = fCount;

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

        Array.Copy(Microclimate.TerrainHeightCm, snap.TerrainHeightCm, ShallowHydrologySolver.Count);
        Array.Copy(Hydrology.WaterDepthCm, snap.WaterDepthCm, ShallowHydrologySolver.Count);
        Array.Copy(Hydrology.MineralDamCm, snap.MineralDamCm, ShallowHydrologySolver.Count);
        Array.Copy(Colonies.MossCoverage, snap.MossCoverage, SurfaceColonyField.Count);
        Array.Copy(Colonies.LichenCoverage, snap.LichenCoverage, SurfaceColonyField.Count);
        Array.Copy(Hydrology.CapillaryMoisture, snap.CapillaryMoisture, ShallowHydrologySolver.Count);
        Array.Copy(Substrate.DissolvedNitrogen, snap.DissolvedNitrogen, SubstrateField.Count);
        Array.Copy(Physarum.TrailMap, snap.PhysarumTrail, PhysarumField.CellCount);
        Array.Copy(Hydrology.FlowFlux, snap.FlowFlux, ShallowHydrologySolver.Count);

        for (int z = 0; z < MicroclimateGrid.Nz; z++)
            for (int x = 0; x < MicroclimateGrid.Nx; x++)
                snap.FloorPar[z * MicroclimateGrid.Nx + x] = Microclimate.ParLight[MicroclimateGrid.VoxelIndex(x, 2, z)];

        snap.TotalWaterVolumeCm3 = Hydrology.TotalWaterVolumeCm3(Microclimate.CellXCm * Microclimate.CellZCm);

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
        snap.TotalPredationEvents = Fauna.TotalPredationEvents;
        snap.PendingPropagules = Propagules.Pending.Count;
    }
}
