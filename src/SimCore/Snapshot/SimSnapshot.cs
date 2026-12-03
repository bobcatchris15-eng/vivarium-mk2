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

public struct PlantSnap
{
    public int PlantId;
    public string SpeciesId;
    public int SpeciesLutIndex;
    public Vec3 RootPosCm;
    public float YawRad;
    public float Maturity;
    public float SizeScale;
    public float Turgor;
    public float Chlorophyll;
    public float Senescence;
    public float PigmentShift;
    public bool IsAquatic;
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

    public PlantSnap[] Plants = new PlantSnap[256];
    public int PlantCount;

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

    public void LoadPreset(string presetId, ulong? newSeed = null, string? pilotTreeId = null)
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

        CreatePilotTree(pilotTreeId, effectiveSeed);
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

        // Prioritize Wave 1 hero species first so the island always showcases our full PBR Wave 1 roster
        string[] wave1Ids =
        [
            "bladder_gourd_shrub",
            "silt_umbrella_fern",
            "cleft_ear_herb",
            "wire_stitch_runner",
            "ribbon_vein_current_weed",
            "coin_pelt_floating_mat",
            "calcifying_drip_moss",
            "pulsing_mycelial_vein_slime"
        ];
        int seeded = 0;
        foreach (string wId in wave1Ids)
        {
            if (!Species.Flora.TryGetValue(wId, out var wSpec)) continue;
            for (int copy = 0; copy < 2; copy++)
            {
                for (int attempt = 0; attempt < 45; attempt++)
                {
                    float x = _rng.Range(8f, 52f);
                    float z = _rng.Range(8f, 52f);
                    if (!Microclimate.Hex.ContainsSim(x, z, 2.5f)) continue;
                    float y = Microclimate.SampleTerrainHeightCm(x, z);
                    var pos = new Vec3(x, y, z);
                    var g = Genome.RandomInitial(_rng);
                    if (PropaguleBank.EvaluateSuitability(wSpec, pos, g, Microclimate, Hydrology) >= wSpec.NicheEnvelope.MinSuitability * 0.7f)
                    {
                        var plant = new FspmPlant(_nextPlantId++, wSpec, pos, new Vec3(_rng.Range(-0.12f, 0.12f), 0.96f, _rng.Range(-0.12f, 0.12f)), g);
                        for (int o = 0; o < plant.Organs.Count; o++) plant.Organs[o].Maturity = 0.72f;
                        VascularPlants.Add(plant);
                        seeded++;
                        break;
                    }
                }
            }
        }

        // Seed additional biome-matched flora across the 8.0m hex island
        var candidates = new List<FloraSpeciesDef>(Species.FloraList);
        for (int attempt = 0; attempt < 240 && seeded < 24; attempt++)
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
        if (Species.Flora.TryGetValue("pitcher_cowl_fungus", out var fungus) && VascularPlants.Count < 6)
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
            int cx = System.Math.Clamp((int)(posCm.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
            int cz = System.Math.Clamp((int)(posCm.Z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
            bool isLichen = spec.Archetype == "lichen";
            for (int dz = -1; dz <= 1; dz++)
            {
                int z = cz + dz;
                if (z < 0 || z >= MicroclimateGrid.Nz) continue;
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx;
                    if (x < 0 || x >= MicroclimateGrid.Nx) continue;
                    int idx = z * MicroclimateGrid.Nx + x;
                    if (!Microclimate.InHexMask[idx]) continue;
                    float falloff = dx == 0 && dz == 0 ? 0.55f : 0.34f;
                    if (isLichen) Colonies.LichenCoverage[idx] = MathF.Max(Colonies.LichenCoverage[idx], falloff);
                    else Colonies.MossCoverage[idx] = MathF.Max(Colonies.MossCoverage[idx], falloff);
                }
            }
        }
        else if (spec.Morphogenesis.GrowthMode == "physarum_network")
        {
            int px = System.Math.Clamp((int)(posCm.X / Microclimate.WidthCm * PhysarumField.Size), 0, PhysarumField.Size - 1);
            int pz = System.Math.Clamp((int)(posCm.Z / Microclimate.DepthCm * PhysarumField.Size), 0, PhysarumField.Size - 1);
            for (int dz = -3; dz <= 3; dz++)
            {
                int z = pz + dz;
                if (z < 0 || z >= PhysarumField.Size) continue;
                for (int dx = -3; dx <= 3; dx++)
                {
                    int x = px + dx;
                    if (x < 0 || x >= PhysarumField.Size) continue;
                    float d2 = dx * dx + dz * dz;
                    if (d2 > 10f) continue;
                    float val = 0.85f * (1f - d2 / 11f);
                    int pIdx = z * PhysarumField.Size + x;
                    Physarum.TrailMap[pIdx] = MathF.Max(Physarum.TrailMap[pIdx], val);
                }
            }
            Substrate.AddCoarseLitterAt(posCm, 0.25f);
        }
        if (VascularPlants.Count >= 80) return spec.Morphogenesis.GrowthMode is "surface_colony" or "physarum_network";
        var clamped = new Vec3(System.Math.Clamp(posCm.X, 3f, 57f), Microclimate.SampleTerrainHeightCm(posCm.X, posCm.Z), System.Math.Clamp(posCm.Z, 3f, 57f));
        var newPlant = new FspmPlant(_nextPlantId++, spec, clamped, Vec3.Up, Genome.RandomInitial(_rng));
        for (int o = 0; o < newPlant.Organs.Count; o++)
            newPlant.Organs[o].Maturity = MathF.Max(newPlant.Organs[o].Maturity, 0.45f);
        VascularPlants.Add(newPlant);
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

    public string? PreviewFlora(string speciesId, Vec3 posCm, out float suitability)
    {
        suitability = 0f;
        if (!Species.Flora.TryGetValue(speciesId, out var spec))
            return "pick a plant species";
        if (!Microclimate.Hex.ContainsSim(posCm.X, posCm.Z, 1.0f))
            return "outside the island";

        suitability = PropaguleBank.EvaluateSuitability(spec, posCm, Genome.Default(), Microclimate, Hydrology);

        int x = System.Math.Clamp((int)(posCm.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
        int z = System.Math.Clamp((int)(posCm.Z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
        int fIdx = z * MicroclimateGrid.Nx + x;

        string sub = Microclimate.GetSubstrateNameAt(posCm.X, posCm.Z);
        if (spec.NicheEnvelope.RefuseSubstrates.Contains(sub))
            return $"cannot grow on {sub}";

        float waterDepth = Hydrology.WaterDepthCm[fIdx];
        if (spec.Morphogenesis.GrowthMode == "aquatic_vascular" && waterDepth < 0.8f)
            return "needs deeper water (>= 0.8 cm)";
        if (spec.Morphogenesis.GrowthMode != "aquatic_vascular" && waterDepth > spec.NicheEnvelope.MaxWaterDepthCm + 0.25f)
            return "too deep in water";

        if (Hydrology.CapillaryMoisture[fIdx] < spec.NicheEnvelope.HardMinMoisture)
            return "soil is too dry — try misting or pouring water";

        bool isColony = spec.Morphogenesis.GrowthMode is "surface_colony" or "physarum_network";
        if (!isColony && VascularPlants.Count >= 80)
            return "plant capacity reached (80)";

        if (!isColony && suitability < spec.NicheEnvelope.MinSuitability)
            return $"unsuitable habitat ({suitability * 100f:0}%)";

        return null;
    }

    public string? PreviewFauna(string speciesId, Vec3 posCm)
    {
        if (!Species.Fauna.TryGetValue(speciesId, out var spec))
            return "pick an animal species";
        if (!Microclimate.Hex.ContainsSim(posCm.X, posCm.Z, 1.0f))
            return "outside the island";
        if (Fauna.Agents.Count(a => a.Alive) >= 64)
            return "fauna capacity reached (64)";
        if (spec.UtilityClass == "aquatic_grazer_detritivore")
        {
            int x = System.Math.Clamp((int)(posCm.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
            int z = System.Math.Clamp((int)(posCm.Z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
            if (Hydrology.WaterDepthCm[z * MicroclimateGrid.Nx + x] < 0.8f)
                return "aquatic species needs deeper water";
        }
        return null;
    }

    public bool RemoveFloraNear(Vec3 posCm, float radiusCm, out string removedName)
    {
        removedName = string.Empty;
        float bestDistSq = radiusCm * radiusCm;
        int bestIdx = -1;
        for (int i = 0; i < VascularPlants.Count; i++)
        {
            var p = VascularPlants[i];
            float dx = p.RootPosCm.X - posCm.X;
            float dz = p.RootPosCm.Z - posCm.Z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestDistSq)
            {
                bestDistSq = d2;
                bestIdx = i;
            }
            for (int n = 0; n < p.Internodes.Count; n++)
            {
                var node = p.Internodes[n];
                if (!node.Alive) continue;
                var tip = node.TipPosCm;
                float ndx = tip.X - posCm.X;
                float ndz = tip.Z - posCm.Z;
                float nd2 = ndx * ndx + ndz * ndz;
                if (nd2 < bestDistSq)
                {
                    bestDistSq = nd2;
                    bestIdx = i;
                }
            }
        }
        if (bestIdx >= 0)
        {
            removedName = VascularPlants[bestIdx].Species.DisplayName;
            VascularPlants.RemoveAt(bestIdx);
            return true;
        }

        int cx = System.Math.Clamp((int)(posCm.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
        int cz = System.Math.Clamp((int)(posCm.Z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
        int cIdx = cz * MicroclimateGrid.Nx + cx;
        if (Colonies.MossCoverage[cIdx] > 0.1f || Colonies.LichenCoverage[cIdx] > 0.1f)
        {
            float r2 = 2.5f * 2.5f;
            for (int z = 0; z < MicroclimateGrid.Nz; z++)
            {
                float zc = (z + 0.5f) * Microclimate.CellZCm;
                for (int x = 0; x < MicroclimateGrid.Nx; x++)
                {
                    float xc = (x + 0.5f) * Microclimate.CellXCm;
                    if ((xc - posCm.X) * (xc - posCm.X) + (zc - posCm.Z) * (zc - posCm.Z) <= r2)
                    {
                        int idx = z * MicroclimateGrid.Nx + x;
                        Colonies.MossCoverage[idx] = 0f;
                        Colonies.LichenCoverage[idx] = 0f;
                    }
                }
            }
            removedName = "surface moss / lichen";
            return true;
        }
        return false;
    }

    public void AddNutrients(float xCm, float zCm, float radiusCm, float amount = 0.28f)
    {
        float rSq = MathF.Max(1.0f, radiusCm * radiusCm);
        for (int z = 0; z < MicroclimateGrid.Nz; z++)
        {
            float cz = (z + 0.5f) * Microclimate.CellZCm;
            for (int x = 0; x < MicroclimateGrid.Nx; x++)
            {
                int idx = z * MicroclimateGrid.Nx + x;
                if (!Microclimate.InHexMask[idx]) continue;
                float cx = (x + 0.5f) * Microclimate.CellXCm;
                float dSq = (cx - xCm) * (cx - xCm) + (cz - zCm) * (cz - zCm);
                if (dSq > rSq) continue;
                float w = 1.0f - MathF.Sqrt(dSq / rSq);
                Substrate.DissolvedNitrogen[idx] = System.Math.Clamp(Substrate.DissolvedNitrogen[idx] + amount * w, 0f, 3f);
                Substrate.FaecalHumus[idx] = System.Math.Clamp(Substrate.FaecalHumus[idx] + amount * 0.5f * w, 0f, 5f);
            }
        }
    }

    public void PourWater(float xCm, float zCm, float radiusCm, float amountCm = 0.45f)
    {
        float rSq = MathF.Max(1.0f, radiusCm * radiusCm);
        for (int z = 0; z < MicroclimateGrid.Nz; z++)
        {
            float cz = (z + 0.5f) * Microclimate.CellZCm;
            for (int x = 0; x < MicroclimateGrid.Nx; x++)
            {
                int idx = z * MicroclimateGrid.Nx + x;
                if (!Microclimate.InHexMask[idx]) continue;
                float cx = (x + 0.5f) * Microclimate.CellXCm;
                float dSq = (cx - xCm) * (cx - xCm) + (cz - zCm) * (cz - zCm);
                if (dSq > rSq) continue;
                float w = 1.0f - MathF.Sqrt(dSq / rSq);
                Hydrology.WaterDepthCm[idx] = System.Math.Clamp(Hydrology.WaterDepthCm[idx] + amountCm * w, 0f, 18f);
                Hydrology.CapillaryMoisture[idx] = System.Math.Clamp(Hydrology.CapillaryMoisture[idx] + amountCm * 0.6f * w, 0f, 1f);
            }
        }
    }

    public bool DrainWater(float xCm, float zCm, float radiusCm, float amountCm = 0.55f)
    {
        bool drained = false;
        float rSq = MathF.Max(1.0f, radiusCm * radiusCm);
        for (int z = 0; z < MicroclimateGrid.Nz; z++)
        {
            float cz = (z + 0.5f) * Microclimate.CellZCm;
            for (int x = 0; x < MicroclimateGrid.Nx; x++)
            {
                int idx = z * MicroclimateGrid.Nx + x;
                if (!Microclimate.InHexMask[idx] || Hydrology.WaterDepthCm[idx] <= 0.001f) continue;
                float cx = (x + 0.5f) * Microclimate.CellXCm;
                float dSq = (cx - xCm) * (cx - xCm) + (cz - zCm) * (cz - zCm);
                if (dSq > rSq) continue;
                float w = 1.0f - MathF.Sqrt(dSq / rSq);
                Hydrology.WaterDepthCm[idx] = MathF.Max(0f, Hydrology.WaterDepthCm[idx] - amountCm * w);
                drained = true;
            }
        }
        return drained;
    }

    public int PokeAt(Vec3 posCm, float radiusCm = 6.0f)
    {
        int startled = 0;
        float rSq = radiusCm * radiusCm;
        for (int i = 0; i < Fauna.Agents.Count; i++)
        {
            var a = Fauna.Agents[i];
            if (!a.Alive) continue;
            float dx = a.PositionCm.X - posCm.X;
            float dz = a.PositionCm.Z - posCm.Z;
            float d2 = dx * dx + dz * dz;
            if (d2 > rSq) continue;
            float dist = MathF.Sqrt(MathF.Max(0.01f, d2));
            float nx = dx / dist;
            float nz = dz / dist;
            if (d2 < 0.01f) { nx = 1f; nz = 0f; }
            var flee = Microclimate.Hex.ClampInsideSim(a.PositionCm.X + nx * 7.5f, a.PositionCm.Z + nz * 7.5f, 2.0f);
            float y = a.Species.UtilityClass == "aquatic_grazer_detritivore"
                ? a.PositionCm.Y
                : Microclimate.SampleTerrainHeightCm(flee.X, flee.Y) + 0.25f;
            a.TargetPosCm = new Vec3(flee.X, y, flee.Y);
            var step = Microclimate.Hex.ClampInsideSim(a.PositionCm.X + nx * 1.4f, a.PositionCm.Z + nz * 1.4f, 1.8f);
            a.PositionCm = new Vec3(step.X, a.Species.UtilityClass == "aquatic_grazer_detritivore" ? a.PositionCm.Y : Microclimate.SampleTerrainHeightCm(step.X, step.Y) + 0.25f, step.Y);
            a.StateTimerDays = 0f;
            startled++;
        }
        return startled;
    }

    public FspmPlant? FindNearestPlant(Vec3 posCm, float maxDistCm = 3.2f)
    {
        FspmPlant? best = null;
        float bestSq = maxDistCm * maxDistCm;
        for (int i = 0; i < VascularPlants.Count; i++)
        {
            var p = VascularPlants[i];
            float dx = p.RootPosCm.X - posCm.X;
            float dz = p.RootPosCm.Z - posCm.Z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestSq) { bestSq = d2; best = p; }
            for (int n = 0; n < p.Internodes.Count; n++)
            {
                var node = p.Internodes[n];
                if (!node.Alive) continue;
                var tip = node.TipPosCm;
                float ndx = tip.X - posCm.X;
                float ndz = tip.Z - posCm.Z;
                float nd2 = ndx * ndx + ndz * ndz;
                if (nd2 < bestSq) { bestSq = nd2; best = p; }
            }
        }
        return best;
    }

    public FaunaAgent? FindNearestFauna(Vec3 posCm, float maxDistCm = 3.0f)
    {
        FaunaAgent? best = null;
        float bestSq = maxDistCm * maxDistCm;
        for (int i = 0; i < Fauna.Agents.Count; i++)
        {
            var a = Fauna.Agents[i];
            if (!a.Alive) continue;
            float dx = a.PositionCm.X - posCm.X;
            float dz = a.PositionCm.Z - posCm.Z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestSq) { bestSq = d2; best = a; }
        }
        return best;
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
        int pCount = 0;
        for (int p = 0; p < VascularPlants.Count; p++)
        {
            var plant = VascularPlants[p];
            int archIdx = plant.Species.OrganFamilyIndex;
            int lutIdx = plant.Species.LutIndex;
            bool isAquatic = plant.Species.Morphogenesis.GrowthMode == "aquatic_vascular";

            float sumMat = 0f, sumTur = 0f, sumChl = 0f, sumSen = 0f;
            int attachedCount = 0;
            for (int o = 0; o < plant.Organs.Count; o++)
            {
                var org = plant.Organs[o];
                if (!org.Attached) continue;
                sumMat += org.Maturity;
                sumTur += org.Turgor;
                sumChl += org.Chlorophyll;
                sumSen += org.Senescence;
                attachedCount++;
            }
            if (pCount < snap.Plants.Length)
            {
                float meanMat = attachedCount > 0 ? sumMat / attachedCount : 0.45f;
                float dev = System.Math.Clamp(0.45f + (plant.Internodes.Count / 18f) * 0.35f + meanMat * 0.20f, 0.45f, 1.0f);
                snap.Plants[pCount++] = new PlantSnap
                {
                    PlantId = plant.PlantId,
                    SpeciesId = plant.Species.SpeciesId,
                    SpeciesLutIndex = lutIdx,
                    RootPosCm = plant.RootPosCm,
                    YawRad = (plant.PlantId * 2.399963f) % (MathF.PI * 2f),
                    Maturity = dev,
                    SizeScale = System.Math.Clamp(plant.Genome.ScaleFactor, 0.72f, 1.32f),
                    Turgor = attachedCount > 0 ? sumTur / attachedCount : 0.95f,
                    Chlorophyll = attachedCount > 0 ? sumChl / attachedCount : 0.85f,
                    Senescence = attachedCount > 0 ? sumSen / attachedCount : 0f,
                    PigmentShift = plant.Genome.PigmentShift,
                    IsAquatic = isAquatic
                };
            }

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
        snap.PlantCount = pCount;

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
