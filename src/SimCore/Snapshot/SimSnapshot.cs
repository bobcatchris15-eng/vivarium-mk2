using VivariumMk2.SimCore.Ecology;
using VivariumMk2.SimCore.Fauna;
using VivariumMk2.SimCore.Flora;
using VivariumMk2.SimCore.Genetics;
using VivariumMk2.SimCore.Hydrology;
using VivariumMk2.SimCore.Layout;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Schema;
using VivariumMk2.SimCore.Spatial;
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
    public float StemColorR;
    public float StemColorG;
    public float StemColorB;
    public float StemWoodiness;
}

public struct OrganSnap
{
    public int OrganId;
    public int SpeciesLutIndex; // 0..255 index into GPU Species Optical LUT
    public OrganKind Kind;
    public short BlueprintPartIdx; // >= 0 indexes OrganKitManifestEntry.BlueprintParts; -1 = legacy/colony cushion
    public byte ArchMode;          // 0 = stem/normal, 1 = grounded upright (StalkedCarpetMat), 2 = rosette/frond radial
    public float PigmentShift;  // 0..1 from individual Genome
    public bool IsAquatic;
    public Vec3 PositionCm;
    public Vec3 UpDir;
    public Vec3 AttachNormal;
    public float YawRad;
    public float PitchRad;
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
    public string SpeciesId;
    public Vec3 PositionCm;
    public Vec3 SurfaceNormal;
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
    public Vec3 AttachNormal;
    public float WaterSurfaceCm;
    public Vec2 FlowDir;
    public bool IsElevated;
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
    public Vec3 SurfaceNormal;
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
    public float IslandDiameterM = 8.0f;

    public InternodeSnap[] Internodes = new InternodeSnap[12288];
    public int InternodeCount;

    public OrganSnap[] Organs = new OrganSnap[16384];
    public int OrganCount;

    public FaunaSnap[] Fauna = new FaunaSnap[64];
    public int FaunaCount;

    public LitterSnap[] Litter = new LitterSnap[512];
    public int LitterCount;

    public PlantSnap[] Plants = new PlantSnap[1024];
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
    public float IslandDiameterM => Microclimate.Hex.DiameterM;

    public long TickNumber { get; private set; }
    public double SimulatedDays { get; private set; }
    public bool IsDaylight { get; set; } = true;
    public bool TerrainDirty { get; set; } = true;

    private DeterministicRng _rng;
    private float _pendingMist;
    private long _lastMistTick = -100;
    private readonly float[] _previousFloorPar = new float[ShallowHydrologySolver.Count];
    private readonly Vec3[] _bpWorldPos = new Vec3[128];
    private readonly float[] _bpScale = new float[128];
    private int _nextPlantId = 1;
    public SpatialOccupancyIndex Occupancy { get; } = new();
    private int _mossSpeciesLutIdx;
    private int _lichenSpeciesLutIdx;
    private readonly Dictionary<string, int> _speciesCountsScratch = new(StringComparer.Ordinal);

    public VivariumSimulation(ulong seed, string speciesDir, VivariumLayout? layout = null, string? presetsDir = null, string? presetId = null, float islandDiameterM = 8.0f)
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

        Microclimate = new MicroclimateGrid(Layout, ActivePreset);
        Microclimate.SetIslandDiameter(islandDiameterM);
        float waterLevel = ActivePreset.WaterLevelCm;
        Hydrology = new ShallowHydrologySolver(Microclimate.TerrainHeightCm, Microclimate.InHexMask);
        Hydrology.ConfigureWaterTable(waterLevel, enabled: true, rimSpillover: true);
        Hydrology.SeedInitialCreekWater(waterLevel, GetBiomeMoistureFloor());
        Substrate = new SubstrateField();
        Colonies = new SurfaceColonyField();
        Physarum = new PhysarumField(900, _rng);
        Fauna = new UtilityFaunaSystem();

        foreach (var sp in ActivePreset.Springs)
            Hydrology.AddSpring(sp.XCm, sp.ZCm, sp.FlowRate, sp.RadiusCm);
        PrewarmSprings();

        CreatePilotTree(null, seed);
        SeedInitialEcosystem();
    }

    private void PrewarmSprings()
    {
        if (Hydrology.Springs.Count == 0) return;
        for (int w = 0; w < 140; w++) Hydrology.StepWater(0.05f, substeps: 4);
        for (int w = 0; w < 6; w++) Hydrology.StepCapillaryDiffusion(Substrate.Aeration, 0f, GetBiomeMoistureFloor());
    }

    private float GetBiomeMoistureFloor()
    {
        string pid = ActivePreset.PresetId;
        if (pid.Contains("arid") || pid.Contains("rocky") || pid.Contains("tundra"))
            return 0.16f;
        if (pid.Contains("marsh") || pid.Contains("fen") || pid.Contains("pond") ||
            pid.Contains("cloud") || pid.Contains("cascading") || pid.Contains("vernal") ||
            pid.Contains("springs") || pid.Contains("inlet") || pid.Contains("estuary"))
            return 0.64f;
        return 0.48f;
    }

    public void CreatePilotTree(string? treeId, ulong seed)
    {
        var def = !string.IsNullOrEmpty(treeId)
            ? PilotTreeCatalog.Find(treeId)
            : PilotTreeCatalog.All[(int)(seed % (ulong)PilotTreeCatalog.All.Count)];
        int corner = (int)((seed >> 4) % 6UL);
        PilotTree = new PilotTreeState(def, corner, seed, Microclimate.Hex, (xM, zM) =>
        {
            var simPt = Microclimate.Hex.WorldXZToSimScaled(xM, zM);
            return Microclimate.SampleTerrainHeightCm(simPt.X, simPt.Y) * Microclimate.Hex.UnitsToMeters;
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

    public void LoadPreset(string presetId, ulong? newSeed = null, string? pilotTreeId = null, float? islandDiameterM = null)
    {
        var preset = Presets.TryGet(presetId) ?? ActivePreset;
        ActivePreset = preset;
        ulong effectiveSeed = newSeed ?? preset.Seed;
        WorldSeed = effectiveSeed;
        _rng = new DeterministicRng(effectiveSeed);
        TickNumber = 0;
        SimulatedDays = 0;
        _nextPlantId = 1;
        _lastMistTick = -100;
        Occupancy.Clear();
        VascularPlants.Clear();
        Propagules.Clear();

        float targetDiameter = islandDiameterM ?? Microclimate.Hex.DiameterM;
        Microclimate = new MicroclimateGrid(Layout, preset);
        Microclimate.SetIslandDiameter(targetDiameter);
        Hydrology = new ShallowHydrologySolver(Microclimate.TerrainHeightCm, Microclimate.InHexMask);
        Hydrology.ConfigureWaterTable(preset.WaterLevelCm, enabled: true, rimSpillover: true);
        Hydrology.SeedInitialCreekWater(preset.WaterLevelCm, GetBiomeMoistureFloor());
        Substrate = new SubstrateField();
        Colonies = new SurfaceColonyField();
        Physarum = new PhysarumField(900, _rng);
        Fauna = new UtilityFaunaSystem();

        foreach (var sp in preset.Springs)
            Hydrology.AddSpring(sp.XCm, sp.ZCm, sp.FlowRate, sp.RadiusCm);
        PrewarmSprings();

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

        // Anchor climbers & epiphytes directly onto the real Pilot Tree trunk & primary boughs
        // using the shared PilotTreeState.TrunkCenterM / TrunkRadiusM / GetPrimaryBoughAnchors contract
        if (!isAridOrCold && PilotTree != null)
        {
            var pt = PilotTree;
            float S = Microclimate.Hex.UnitsToMeters;
            Vec2 toCenter = new Vec2(-pt.AnchorM.X, -pt.AnchorM.Y).Normalized();

            if (Species.Flora.TryGetValue("thigmotropic_resin_strangler", out var strangler))
            {
                int placedStranglers = 0;
                float[] angOffsets = [-0.55f, 0.55f, -0.25f, 0.25f, -0.85f, 0.85f];
                Vec3 baseCenter = pt.TrunkCenterM(0.03f);
                float baseRad = pt.TrunkRadiusM(0.03f);
                for (int s = 0; s < angOffsets.Length && placedStranglers < 2; s++)
                {
                    float ang = MathF.Atan2(toCenter.Y, toCenter.X) + angOffsets[s];
                    Vec2 norm2 = new(MathF.Cos(ang), MathF.Sin(ang));
                    Vec2 wPos = new Vec2(baseCenter.X, baseCenter.Z) + norm2 * (baseRad * 1.04f);
                    Vec2 simPos = Microclimate.Hex.WorldXZToSimScaled(wPos.X, wPos.Y);
                    if (!Microclimate.Hex.ContainsSim(simPos.X, simPos.Y, 1.5f)) continue;
                    int ix = System.Math.Clamp((int)(simPos.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                    int iz = System.Math.Clamp((int)(simPos.Y / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                    if (Hydrology.WaterDepthCm[iz * MicroclimateGrid.Nx + ix] > strangler.NicheEnvelope.MaxWaterDepthCm) continue;
                    var pl = new FspmPlant(_nextPlantId++, strangler,
                        new Vec3(simPos.X, Microclimate.SampleTerrainHeightCm(simPos.X, simPos.Y), simPos.Y),
                        new Vec3(0f, 1f, 0f), Genome.RandomInitial(_rng), Species.Manifest.GetOrDefault(strangler.SpeciesId))
                    {
                        AttachNormal = Microclimate.SampleTerrainNormal(simPos.X, simPos.Y)
                    };
                    for (int o = 0; o < pl.Organs.Count; o++) pl.Organs[o].Maturity = 0.78f;
                    pl.SyncReserveForCurrentState();
                    pl.SetInitialCohortAge(_rng.Range(0.10f, 0.55f) * strangler.Economy.MaxLifespanDays, _rng);
                    VascularPlants.Add(pl);
                    placedStranglers++;
                }
            }

            if (Species.Flora.TryGetValue("beard_skein_epiphyte", out var beard))
            {
                var boughAnchors = pt.GetPrimaryBoughAnchors();
                int placedBeard = 0;
                for (int b = 0; b < boughAnchors.Count && placedBeard < 4; b++)
                {
                    Vec3 bPos = boughAnchors[(b * 3) % boughAnchors.Count];
                    Vec2 simPos = Microclimate.Hex.WorldXZToSimScaled(bPos.X, bPos.Z);
                    if (!Microclimate.Hex.ContainsSim(simPos.X, simPos.Y, 2.0f)) continue;
                    float yCm = (bPos.Y - 0.03f) / S;
                    var pl = new FspmPlant(_nextPlantId++, beard, new Vec3(simPos.X, yCm, simPos.Y), Vec3.Up, Genome.RandomInitial(_rng), Species.Manifest.GetOrDefault(beard.SpeciesId))
                    {
                        IsEpiphyticOrElevated = true,
                        AttachNormal = Vec3.Up
                    };
                    for (int o = 0; o < pl.Organs.Count; o++) pl.Organs[o].Maturity = 0.82f;
                    pl.SyncReserveForCurrentState();
                    pl.SetInitialCohortAge(_rng.Range(0.10f, 0.55f) * beard.Economy.MaxLifespanDays, _rng);
                    VascularPlants.Add(pl);
                    placedBeard++;
                }
            }

            string[] barkEpi = ["tank_cradle_rosette", "rust_comb_bark_moss", "chalk_plate_shelf_cluster", "siphon_bulb_air_vine"];
            foreach (string eid in barkEpi)
            {
                if (!Species.Flora.TryGetValue(eid, out var eSpec)) continue;
                for (int k = 0; k < 2; k++)
                {
                    float ang = MathF.Atan2(toCenter.Y, toCenter.X) + _rng.Range(-0.92f, 0.92f);
                    float tFrac = _rng.Range(0.15f, 0.48f);
                    Vec3 tc = pt.TrunkCenterM(tFrac);
                    float radAtT = pt.TrunkRadiusM(tFrac);
                    Vec2 norm2 = new(MathF.Cos(ang), MathF.Sin(ang));
                    // Flush against trunk surface (1.03x trunk radius — never buried inside or hovering off!)
                    float surfaceMul = eid == "tank_cradle_rosette" ? 1.05f : 1.03f;
                    Vec2 wPos = new Vec2(tc.X, tc.Z) + norm2 * (radAtT * surfaceMul);
                    Vec2 simPos = Microclimate.Hex.WorldXZToSimScaled(wPos.X, wPos.Y);
                    if (!Microclimate.Hex.ContainsSim(simPos.X, simPos.Y, 1.0f)) continue;
                    float yCm = tc.Y / S;
                    // Keep tank_cradle_rosette upright so its water funnel holds water naturally
                    Vec3 attachNrm = eid == "tank_cradle_rosette"
                        ? new Vec3(norm2.X * 0.25f, 1.0f, norm2.Y * 0.25f).Normalized()
                        : new Vec3(norm2.X, 0.08f, norm2.Y).Normalized();
                    var pl = new FspmPlant(_nextPlantId++, eSpec, new Vec3(simPos.X, yCm, simPos.Y), Vec3.Up, Genome.RandomInitial(_rng), Species.Manifest.GetOrDefault(eSpec.SpeciesId))
                    {
                        IsEpiphyticOrElevated = true,
                        AttachNormal = attachNrm
                    };
                    for (int o = 0; o < pl.Organs.Count; o++) pl.Organs[o].Maturity = 0.78f;
                    pl.SyncReserveForCurrentState();
                    pl.SetInitialCohortAge(_rng.Range(0.10f, 0.55f) * eSpec.Economy.MaxLifespanDays, _rng);
                    VascularPlants.Add(pl);
                }
            }
        }

        bool IsAllowedInBiome(FloraSpeciesDef spec)
        {
            if (isAridOrCold)
            {
                return spec.SpeciesId is
                    "resin_needle_krummholz" or "cinder_plume_bottlebrush" or "hump_leaf_bramble" or
                    "bellows_frond_cycad" or "flint_dagger_rosette" or "creeping_garnet_cotoneaster" or
                    "sunstone_thyme_cushion" or "silver_awn_meadow_sward" or "ruby_bead_stonecrop_mat" or
                    "bristle_mat_turf" or "wire_stitch_runner" or "pebble_toe_succulent" or
                    "glass_bead_mist_lichen" or "turgor_bladder_lichen" or "jaw_spindle_candelabra" or
                    "corm_club_pleuromeia" or "barrel_cone_cycadeoidea";
            }
            return true;
        }

        var eligibleSpecies = new List<FloraSpeciesDef>(Species.FloraList.Count);
        for (int i = 0; i < Species.FloraList.Count; i++)
        {
            var sp = Species.FloraList[i];
            if (!IsAllowedInBiome(sp)) continue;
            if (sp.SpeciesId is "calcifying_drip_moss" or "turgor_bladder_lichen") continue;
            if (sp.SpeciesId is "thigmotropic_resin_strangler" or "beard_skein_epiphyte" or "tank_cradle_rosette" or "rust_comb_bark_moss" or "chalk_plate_shelf_cluster" or "siphon_bulb_air_vine") continue;
            eligibleSpecies.Add(sp);
        }

        float m2u = Microclimate.Hex.MetersToUnits;
        float SpeciesSpacingR(FloraSpeciesDef sp)
        {
            if (sp.Morphogenesis.GrowthMode == "aquatic_vascular") return 1.35f;
            if (sp.PlacementGroup == "moss_lichen" || sp.Guild.StartsWith("groundcover_", StringComparison.Ordinal) || sp.Habit is "Mat" or "Thallus")
                return 0.95f;
            return MathF.Max(1.0f, Species.Manifest.GetOrDefault(sp.SpeciesId).CanopyRadiusM * m2u * 1.05f);
        }

        bool IsNearWater(float x, float z)
        {
            int cx = System.Math.Clamp((int)(x / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
            int cz = System.Math.Clamp((int)(z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
            for (int dz = -3; dz <= 3; dz++)
            {
                int nz = cz + dz;
                if (nz < 0 || nz >= MicroclimateGrid.Nz) continue;
                for (int dx = -3; dx <= 3; dx++)
                {
                    int nx = cx + dx;
                    if (nx >= 0 && nx < MicroclimateGrid.Nx && Hydrology.WaterDepthCm[nz * MicroclimateGrid.Nx + nx] > 0.15f)
                        return true;
                }
            }
            return false;
        }

        bool HasPhysicalClearance(float x, float z, float minDistSq)
        {
            if (minDistSq <= 0.01f) return true;
            for (int p = 0; p < VascularPlants.Count; p++)
            {
                var op = VascularPlants[p];
                if (op.IsEpiphyticOrElevated) continue;
                float dx = op.RootPosCm.X - x;
                float dz = op.RootPosCm.Z - z;
                if (dx * dx + dz * dz < minDistSq) return false;
            }
            return true;
        }

        float ScoreSpeciesAtSite(FloraSpeciesDef sp, Vec3 pos, Genome g, Dictionary<string, int> counts, bool applyDiversityDamping)
        {
            float suit = PropaguleBank.EvaluateSuitability(sp, pos, g, Microclimate, Hydrology);
            if (suit < sp.NicheEnvelope.MinSuitability) return 0f;

            bool isAquatic = sp.Morphogenesis.GrowthMode == "aquatic_vascular";
            if (!isAquatic && (sp.PlacementGroup == "woody" || Species.Manifest.GetOrDefault(sp.SpeciesId).CanopyRadiusM >= 0.18f))
            {
                const float footR = 1.0f;
                ReadOnlySpan<(float ox, float oz)> offs = [(footR, 0f), (-footR, 0f), (0f, footR), (0f, -footR)];
                for (int f = 0; f < offs.Length; f++)
                {
                    float fx = pos.X + offs[f].ox;
                    float fz = pos.Z + offs[f].oz;
                    int fix = System.Math.Clamp((int)(fx / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                    int fiz = System.Math.Clamp((int)(fz / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                    if (Hydrology.WaterDepthCm[fiz * MicroclimateGrid.Nx + fix] > 0.35f ||
                        MathF.Abs(Microclimate.SampleTerrainHeightCm(fx, fz) - pos.Y) > 1.8f)
                        return 0f;
                }
            }

            int cx = System.Math.Clamp((int)(pos.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
            int cz = System.Math.Clamp((int)(pos.Z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
            int fIdx = cz * MicroclimateGrid.Nx + cx;
            float waterDepth = Hydrology.WaterDepthCm[fIdx];
            float moisture = Hydrology.CapillaryMoisture[fIdx];
            string sub = Microclimate.GetSubstrateNameAt(pos.X, pos.Z);
            float slopeNy = Microclimate.SampleTerrainNormal(pos.X, pos.Z).Y;
            float par = Microclimate.SamplePar(pos);
            bool nearWater = IsNearWater(pos.X, pos.Z);
            float canopyShade = 0f;
            if (PilotTree != null)
            {
                var wPos = Microclimate.Hex.SimToWorldXZScaled(pos.X, pos.Z);
                canopyShade = PilotTree.CanopyShadeAt(wPos.X, wPos.Y);
            }

            float mult = 1.0f;
            if (sp.NicheEnvelope.SubstrateAffinity.Contains(sub)) mult *= 1.35f;
            if (isAquatic && waterDepth >= 0.8f) mult *= 1.85f;
            if (sp.PlacementGroup == "waterside_aquatic" && !isAquatic)
                mult *= (nearWater || moisture >= 0.72f) ? 1.65f : 0.25f;
            if (PropaguleBank.IsRockTolerant(sp) && (sub == "rock" || slopeNy < 0.80f))
                mult *= 1.50f;
            if ((sp.PlacementGroup == "decomposer" || sp.NicheEnvelope.ParLightRange[1] <= 0.65f) && (canopyShade > 0.12f || par < 0.65f))
                mult *= 1.45f;
            if (sp.NicheEnvelope.ParLightRange[0] >= 0.40f && par >= 0.60f)
                mult *= 1.35f;

            float score = suit * mult;
            if (applyDiversityDamping)
            {
                counts.TryGetValue(sp.SpeciesId, out int c);
                score /= 1.0f + c * 0.24f;
            }
            return score;
        }

        // Condition-aware ecological seeding scaled by island area (~275 plants on 8m island)
        float areaScale = System.Math.Clamp((IslandDiameterM / 8.0f) * (IslandDiameterM / 8.0f), 0.25f, 4.0f);
        int targetMaxPlants = System.Math.Clamp((int)(275f * areaScale), 75, 580);
        int founderBudget = (int)(targetMaxPlants * 0.38f);
        var speciesCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        // Stage 1: Condition-first founder seeding across jittered microhabitat samples
        const int gridDiv = 16;
        float stepCm = (55.0f - 5.0f) / gridDiv;
        var candidates = new List<(float X, float Z)>(gridDiv * gridDiv);
        for (int gz = 0; gz < gridDiv; gz++)
        {
            for (int gx = 0; gx < gridDiv; gx++)
            {
                float x = 5.0f + (gx + _rng.Range(0.15f, 0.85f)) * stepCm;
                float z = 5.0f + (gz + _rng.Range(0.15f, 0.85f)) * stepCm;
                if (!Microclimate.Hex.ContainsSim(x, z, 2.2f)) continue;
                if (Microclimate.IsBlockedByHardscapeOrRoot(x, z, 0.35f)) continue;
                candidates.Add((x, z));
            }
        }
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int j = _rng.RangeInt(0, i + 1);
            (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
        }

        var topScored = new List<(FloraSpeciesDef Spec, float Score, Genome Genome)>(16);
        int foundersPlaced = 0;
        for (int ci = 0; ci < candidates.Count && foundersPlaced < founderBudget && VascularPlants.Count < targetMaxPlants; ci++)
        {
            var (x, z) = candidates[ci];
            float y = Microclimate.SampleTerrainHeightCm(x, z);
            var pos = new Vec3(x, y, z);
            var g = Genome.RandomInitial(_rng);
            topScored.Clear();

            for (int si = 0; si < eligibleSpecies.Count; si++)
            {
                var sp = eligibleSpecies[si];
                float spR = SpeciesSpacingR(sp);
                if (!HasPhysicalClearance(x, z, spR * spR)) continue;
                float score = ScoreSpeciesAtSite(sp, pos, g, speciesCounts, applyDiversityDamping: true);
                if (score <= 0f) continue;

                // Keep top 6 scoring candidates
                int insertAt = topScored.Count;
                for (int k = 0; k < topScored.Count; k++)
                {
                    if (score > topScored[k].Score) { insertAt = k; break; }
                }
                if (insertAt < 6)
                {
                    topScored.Insert(insertAt, (sp, score, g));
                    if (topScored.Count > 6) topScored.RemoveAt(6);
                }
            }

            if (topScored.Count == 0) continue;
            float totalW = 0f;
            for (int k = 0; k < topScored.Count; k++) totalW += topScored[k].Score;
            float pick = _rng.Range(0f, totalW);
            int chosen = 0;
            float acc = 0f;
            for (int k = 0; k < topScored.Count; k++)
            {
                acc += topScored[k].Score;
                if (acc >= pick) { chosen = k; break; }
            }

            var winner = topScored[chosen];
            var pl = new FspmPlant(_nextPlantId++, winner.Spec, pos,
                new Vec3(_rng.Range(-0.10f, 0.10f), 0.96f, _rng.Range(-0.10f, 0.10f)),
                winner.Genome, Species.Manifest.GetOrDefault(winner.Spec.SpeciesId))
            {
                AttachNormal = Microclimate.SampleTerrainNormal(x, z)
            };
            float mat = _rng.Range(0.62f, 0.92f);
            for (int o = 0; o < pl.Organs.Count; o++) pl.Organs[o].Maturity = mat;
            pl.SyncReserveForCurrentState();
            pl.SetInitialCohortAge(_rng.Range(0.10f, 0.60f) * winner.Spec.Economy.MaxLifespanDays, _rng);
            VascularPlants.Add(pl);
            speciesCounts.TryGetValue(winner.Spec.SpeciesId, out int curC);
            speciesCounts[winner.Spec.SpeciesId] = curC + 1;
            foundersPlaced++;
        }

        // Stage 2: Condition-aware ecological propagation across 3 dispersal waves
        for (int wave = 0; wave < 3 && VascularPlants.Count < targetMaxPlants; wave++)
        {
            var parentIndices = new List<int>(VascularPlants.Count);
            for (int i = 0; i < VascularPlants.Count; i++)
            {
                if (!VascularPlants[i].IsEpiphyticOrElevated)
                    parentIndices.Add(i);
            }
            for (int i = parentIndices.Count - 1; i > 0; i--)
            {
                int j = _rng.RangeInt(0, i + 1);
                (parentIndices[i], parentIndices[j]) = (parentIndices[j], parentIndices[i]);
            }

            for (int pi = 0; pi < parentIndices.Count && VascularPlants.Count < targetMaxPlants; pi++)
            {
                var parent = VascularPlants[parentIndices[pi]];
                float minR = MathF.Max(0.95f, SpeciesSpacingR(parent.Species));
                int daughtersThisWave = 0;

                for (int attempt = 0; attempt < 3 && daughtersThisWave < 2 && VascularPlants.Count < targetMaxPlants; attempt++)
                {
                    float ang = _rng.Range(0f, MathF.PI * 2f);
                    float dist = _rng.Range(minR, minR + 4.8f);
                    float tx = parent.RootPosCm.X + MathF.Cos(ang) * dist;
                    float tz = parent.RootPosCm.Z + MathF.Sin(ang) * dist;

                    if (!Microclimate.Hex.ContainsSim(tx, tz, 2.0f)) continue;
                    if (Microclimate.IsBlockedByHardscapeOrRoot(tx, tz, 0.35f)) continue;
                    if (!HasPhysicalClearance(tx, tz, minR * minR)) continue;

                    float ty = Microclimate.SampleTerrainHeightCm(tx, tz);
                    var pos = new Vec3(tx, ty, tz);
                    var daughterGenome = parent.Genome.Mutate(_rng, 0.035f);
                    float score = ScoreSpeciesAtSite(parent.Species, pos, daughterGenome, speciesCounts, applyDiversityDamping: false);
                    if (score < parent.Species.NicheEnvelope.MinSuitability) continue;

                    var daughter = new FspmPlant(_nextPlantId++, parent.Species, pos,
                        new Vec3(_rng.Range(-0.12f, 0.12f), 0.96f, _rng.Range(-0.12f, 0.12f)),
                        daughterGenome, Species.Manifest.GetOrDefault(parent.Species.SpeciesId))
                    {
                        AttachNormal = Microclimate.SampleTerrainNormal(tx, tz)
                    };
                    float mat = _rng.Range(0.42f, 0.78f - wave * 0.08f);
                    for (int o = 0; o < daughter.Organs.Count; o++) daughter.Organs[o].Maturity = mat;
                    daughter.SyncReserveForCurrentState();
                    daughter.SetInitialCohortAge(_rng.Range(0.05f, 0.35f) * parent.Species.Economy.MaxLifespanDays, _rng);
                    VascularPlants.Add(daughter);
                    speciesCounts.TryGetValue(parent.Species.SpeciesId, out int curC);
                    speciesCounts[parent.Species.SpeciesId] = curC + 1;
                    daughtersThisWave++;
                }
            }
        }

        for (int i = 0; i < VascularPlants.Count; i++)
        {
            var vp = VascularPlants[i];
            Propagules.RegisterSpecies(vp.Species.SpeciesId, vp.RootPosCm, vp.Genome);
        }

        Fauna.SeedBiomeFauna(Species, Microclimate, Hydrology, _rng);

        // Rich leaf-litter carpet (150-165 tokens) weighted under Pilot Tree canopy & understory shrubs
        int spawnedLitter = 0;
        for (int attempt = 0; attempt < 460 && spawnedLitter < 160; attempt++)
        {
            float lx, lz;
            if (spawnedLitter < 95 && PilotTree != null)
            {
                Vec2 canC = PilotTree.AnchorM * 0.72f;
                float a = _rng.Range(0f, MathF.PI * 2f);
                float r = _rng.Range(0.25f, PilotTree.Def.CanopyRadiusM * 0.92f);
                var sPt = Microclimate.Hex.WorldXZToSimScaled(canC.X + MathF.Cos(a) * r, canC.Y + MathF.Sin(a) * r);
                lx = sPt.X;
                lz = sPt.Y;
            }
            else
            {
                lx = _rng.Range(7f, 53f);
                lz = _rng.Range(7f, 53f);
            }
            if (!Microclimate.Hex.ContainsSim(lx, lz, 2.0f)) continue;
            int ix = System.Math.Clamp((int)(lx / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
            int iz = System.Math.Clamp((int)(lz / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
            if (Hydrology.WaterDepthCm[iz * MicroclimateGrid.Nx + ix] > 0.25f) continue;
            Substrate.SpawnLitterToken(new Vec3(lx, Microclimate.SampleTerrainHeightCm(lx, lz) + 0.04f, lz), 4.0f, 0.05f, 0.03f);
            spawnedLitter++;
        }
    }

    public void ReseedEcosystem()
    {
        VascularPlants.Clear();
        Occupancy.Clear();
        Propagules.Pending.Clear();
        Fauna.Agents.Clear();
        for (int i = 0; i < Substrate.LitterTokens.Count; i++)
        {
            var tok = Substrate.LitterTokens[i];
            if (!tok.Active) continue;
            tok.Active = false;
            Substrate.LitterTokens[i] = tok;
        }
        _nextPlantId = 1;
        _rng = new DeterministicRng(WorldSeed);

        Microclimate.RecomputeSlopeSubstrates(Hydrology.WaterTableCm);
        ResetAndPrewarmWater();
        Microclimate.StepMicroclimate(0.05f, Hydrology.CapillaryMoisture);
        SeedInitialEcosystem();
    }

    public bool IntroduceFlora(string speciesId, Vec3 posCm)
    {
        if (!Species.Flora.TryGetValue(speciesId, out var spec)) return false;

        // Player transplants are gated only by physical impossibility, never by shade/crowding/N.
        if (!Microclimate.Hex.ContainsSim(posCm.X, posCm.Z, 1.0f)) return false;
        if (Microclimate.IsBlockedByHardscapeOrRoot(posCm.X, posCm.Z, 0.35f)) return false;
        {
            int px = System.Math.Clamp((int)(posCm.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
            int pz = System.Math.Clamp((int)(posCm.Z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
            int pIdx = pz * MicroclimateGrid.Nx + px;
            float depth = Hydrology.WaterDepthCm[pIdx];
            if (spec.Morphogenesis.GrowthMode == "aquatic_vascular" && depth < 0.8f) return false;
            if (spec.Morphogenesis.GrowthMode != "aquatic_vascular" && depth > spec.NicheEnvelope.MaxWaterDepthCm + 0.25f) return false;
            string sub = Microclimate.GetSubstrateNameAt(posCm.X, posCm.Z);
            if (spec.NicheEnvelope.RefuseSubstrates.Contains(sub)) return false;
        }

        if (spec.Morphogenesis.GrowthMode == "surface_colony" || speciesId is "peacock_scale_spikemoss" or "emerald_velvet_bolster_moss")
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
        var clamped = new Vec3(System.Math.Clamp(posCm.X, 3f, 57f), Microclimate.SampleTerrainHeightCm(posCm.X, posCm.Z), System.Math.Clamp(posCm.Z, 3f, 57f));
        Vec3 attachNrm = Microclimate.SampleTerrainNormal(clamped.X, clamped.Z);
        bool elevated = false;

        if (PilotTree != null && speciesId is "beard_skein_epiphyte" or "tank_cradle_rosette" or "rust_comb_bark_moss" or "siphon_bulb_air_vine" or "chalk_plate_shelf_cluster")
        {
            var w = Microclimate.Hex.SimToWorldXZScaled(clamped.X, clamped.Z);
            float dx = w.X - PilotTree.AnchorM.X;
            float dz = w.Y - PilotTree.AnchorM.Y;
            float distM = MathF.Sqrt(dx * dx + dz * dz);
            if (distM < 2.4f)
            {
                float S = Microclimate.Hex.UnitsToMeters;
                Vec2 norm2 = distM > 1e-4f ? new Vec2(dx / distM, dz / distM) : new Vec2(-PilotTree.AnchorM.X, -PilotTree.AnchorM.Y).Normalized();
                if (speciesId == "beard_skein_epiphyte")
                {
                    var boughs = PilotTree.GetPrimaryBoughAnchors();
                    if (boughs.Count > 0)
                    {
                        var bPos = boughs[VascularPlants.Count % boughs.Count];
                        var bSim = Microclimate.Hex.WorldXZToSimScaled(bPos.X, bPos.Z);
                        clamped = new Vec3(bSim.X, (bPos.Y - 0.03f) / S, bSim.Y);
                    }
                    else
                    {
                        float yCm = (PilotTree.BaseHeightM + PilotTree.ScaledTrunkHeightM * 0.72f) / S;
                        clamped = new Vec3(clamped.X, yCm, clamped.Z);
                    }
                    attachNrm = Vec3.Up;
                }
                else
                {
                    float tFrac = 0.18f + (VascularPlants.Count % 5) * 0.07f;
                    Vec3 tc = PilotTree.TrunkCenterM(tFrac);
                    float radAtT = PilotTree.TrunkRadiusM(tFrac);
                    float surfMul = speciesId == "tank_cradle_rosette" ? 1.05f : 1.03f;
                    Vec2 wSurf = new Vec2(tc.X, tc.Z) + norm2 * (radAtT * surfMul);
                    Vec2 sSurf = Microclimate.Hex.WorldXZToSimScaled(wSurf.X, wSurf.Y);
                    clamped = new Vec3(sSurf.X, tc.Y / S, sSurf.Y);
                    attachNrm = speciesId == "tank_cradle_rosette"
                        ? new Vec3(norm2.X * 0.25f, 1.0f, norm2.Y * 0.25f).Normalized()
                        : new Vec3(norm2.X, 0.08f, norm2.Y).Normalized();
                }
                elevated = true;
            }
        }

        var newPlant = new FspmPlant(_nextPlantId++, spec, clamped, Vec3.Up, Genome.RandomInitial(_rng), Species.Manifest.GetOrDefault(spec.SpeciesId))
        {
            AttachNormal = attachNrm,
            IsEpiphyticOrElevated = elevated,
            ReservePool = 0f
        };
        newPlant.BeginTransplantEstablishment(); // starter reserve for player transplants
        for (int o = 0; o < newPlant.Organs.Count; o++)
            newPlant.Organs[o].Maturity = MathF.Max(newPlant.Organs[o].Maturity, 0.05f);
        VascularPlants.Add(newPlant);
        Propagules.RegisterSpecies(spec.SpeciesId, newPlant.RootPosCm, newPlant.Genome);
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

        if (Microclimate.IsBlockedByHardscapeOrRoot(posCm.X, posCm.Z, 0.35f))
            return "blocked by hardscape or roots";

        // Elevated bark & bough epiphytes attach to the Pilot Tree above the ground — do not reject for ground water/soil below!
        bool isElevatedEpiphyte = speciesId is
            "beard_skein_epiphyte" or "tank_cradle_rosette" or "rust_comb_bark_moss" or
            "chalk_plate_shelf_cluster" or "siphon_bulb_air_vine";
        if (isElevatedEpiphyte && PilotTree != null)
        {
            suitability = MathF.Max(suitability, 0.88f);
            return null;
        }

        string sub = Microclimate.GetSubstrateNameAt(posCm.X, posCm.Z);
        if (spec.NicheEnvelope.RefuseSubstrates.Contains(sub))
            return $"cannot grow on {sub}";

        float waterDepth = Hydrology.WaterDepthCm[fIdx];
        if (spec.Morphogenesis.GrowthMode == "aquatic_vascular" && waterDepth < 0.8f)
            return "needs deeper water (>= 0.8 cm)";
        if (spec.Morphogenesis.GrowthMode != "aquatic_vascular" && waterDepth > spec.NicheEnvelope.MaxWaterDepthCm + 0.25f)
            return "too deep in water";

        // Deliberately no shade, crowding, dryness, nitrogen, or suitability rejection here:
        // those affect establishment and survival, not whether the player may physically place a plant.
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
        if (spec.Medium == "aquatic")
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
            var removedPos = VascularPlants[bestIdx].RootPosCm;
            removedName = VascularPlants[bestIdx].Species.DisplayName;
            VascularPlants.RemoveAt(bestIdx);
            WakePlantsWithin(removedPos, 12.0f);
            Microclimate.MarkParDirty();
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
                : Microclimate.SampleTerrainHeightCm(flee.X, flee.Y) + 0.05f;
            a.TargetPosCm = new Vec3(flee.X, y, flee.Y);
            var step = Microclimate.Hex.ClampInsideSim(a.PositionCm.X + nx * 1.4f, a.PositionCm.Z + nz * 1.4f, 1.8f);
            a.PositionCm = new Vec3(step.X, a.Species.UtilityClass == "aquatic_grazer_detritivore" ? a.PositionCm.Y : Microclimate.SampleTerrainHeightCm(step.X, step.Y) + 0.05f, step.Y);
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
        Hydrology.EnforceWaterTableImmediate();

        for (int i = 0; i < VascularPlants.Count; i++)
        {
            var p = VascularPlants[i];
            if (p.IsEpiphyticOrElevated) continue;
            float gy = Microclimate.SampleTerrainHeightCm(p.RootPosCm.X, p.RootPosCm.Z);
            p.ReanchorToGround(gy, Microclimate.SampleTerrainNormal(p.RootPosCm.X, p.RootPosCm.Z));
        }

        for (int i = 0; i < Substrate.LitterTokens.Count; i++)
        {
            var tok = Substrate.LitterTokens[i];
            if (!tok.Active) continue;
            tok.PositionCm = new Vec3(tok.PositionCm.X, Microclimate.SampleTerrainHeightCm(tok.PositionCm.X, tok.PositionCm.Z) + 0.04f, tok.PositionCm.Z);
            Substrate.LitterTokens[i] = tok;
        }

        for (int i = 0; i < Fauna.Agents.Count; i++)
        {
            var ag = Fauna.Agents[i];
            if (!ag.Alive) continue;
            if (ag.Species.UtilityClass is "aquatic_grazer_detritivore" or "flying_grazer_scavenger" or "canopy_pruner_courier") continue;
            float fy = Microclimate.SampleTerrainHeightCm(ag.PositionCm.X, ag.PositionCm.Z);
            float y = (ag.Species.MeshId == "fauna_burrower" || ag.Species.UtilityClass == "soil_bioturbator")
                ? MathF.Max(1.8f, fy - 0.10f)
                : fy + 0.05f;
            ag.PositionCm = new Vec3(ag.PositionCm.X, y, ag.PositionCm.Z);
        }

        TerrainDirty = true;
    }

    public bool DigCreekSegment(Vec2 fromCm, Vec2 toCm, float radiusCm, float depthCm, float[] baselineHeightsCm)
    {
        float dx = toCm.X - fromCm.X;
        float dz = toCm.Y - fromCm.Y;
        float dist = MathF.Sqrt(dx * dx + dz * dz);
        float step = MathF.Max(0.4f, radiusCm * 0.35f);
        int steps = System.Math.Max(1, (int)MathF.Ceiling(dist / step));

        bool modified = false;
        for (int s = 0; s <= steps; s++)
        {
            float t = steps == 0 ? 0f : (float)s / steps;
            float px = fromCm.X + dx * t;
            float pz = fromCm.Y + dz * t;
            if (Microclimate.CarveCreekDisc(px, pz, radiusCm, depthCm, baselineHeightsCm))
                modified = true;
        }
        if (!modified) return false;

        Array.Copy(Microclimate.TerrainHeightCm, Hydrology.BedHeightCm, ShallowHydrologySolver.Count);
        Hydrology.EnforceWaterTableImmediate();

        for (int i = 0; i < VascularPlants.Count; i++)
        {
            var p = VascularPlants[i];
            if (p.IsEpiphyticOrElevated) continue;
            float gy = Microclimate.SampleTerrainHeightCm(p.RootPosCm.X, p.RootPosCm.Z);
            p.ReanchorToGround(gy, Microclimate.SampleTerrainNormal(p.RootPosCm.X, p.RootPosCm.Z));
        }

        for (int i = 0; i < Substrate.LitterTokens.Count; i++)
        {
            var tok = Substrate.LitterTokens[i];
            if (!tok.Active) continue;
            tok.PositionCm = new Vec3(tok.PositionCm.X, Microclimate.SampleTerrainHeightCm(tok.PositionCm.X, tok.PositionCm.Z) + 0.04f, tok.PositionCm.Z);
            Substrate.LitterTokens[i] = tok;
        }

        for (int i = 0; i < Fauna.Agents.Count; i++)
        {
            var ag = Fauna.Agents[i];
            if (!ag.Alive) continue;
            if (ag.Species.UtilityClass is "aquatic_grazer_detritivore" or "flying_grazer_scavenger" or "canopy_pruner_courier") continue;
            float fy = Microclimate.SampleTerrainHeightCm(ag.PositionCm.X, ag.PositionCm.Z);
            float y = (ag.Species.MeshId == "fauna_burrower" || ag.Species.UtilityClass == "soil_bioturbator")
                ? MathF.Max(1.8f, fy - 0.10f)
                : fy + 0.05f;
            ag.PositionCm = new Vec3(ag.PositionCm.X, y, ag.PositionCm.Z);
        }

        TerrainDirty = true;
        return true;
    }

    private void ReanchorEntitiesAfterTerrainEdit()
    {
        for (int i = 0; i < VascularPlants.Count; i++)
        {
            var p = VascularPlants[i];
            if (p.IsEpiphyticOrElevated) continue;
            float gy = Microclimate.SampleTerrainHeightCm(p.RootPosCm.X, p.RootPosCm.Z);
            p.ReanchorToGround(gy, Microclimate.SampleTerrainNormal(p.RootPosCm.X, p.RootPosCm.Z));
        }

        for (int i = 0; i < Substrate.LitterTokens.Count; i++)
        {
            var tok = Substrate.LitterTokens[i];
            if (!tok.Active) continue;
            tok.PositionCm = new Vec3(tok.PositionCm.X, Microclimate.SampleTerrainHeightCm(tok.PositionCm.X, tok.PositionCm.Z) + 0.04f, tok.PositionCm.Z);
            Substrate.LitterTokens[i] = tok;
        }

        for (int i = 0; i < Fauna.Agents.Count; i++)
        {
            var ag = Fauna.Agents[i];
            if (!ag.Alive) continue;
            if (ag.Species.UtilityClass is "aquatic_grazer_detritivore" or "flying_grazer_scavenger" or "canopy_pruner_courier") continue;
            float fy = Microclimate.SampleTerrainHeightCm(ag.PositionCm.X, ag.PositionCm.Z);
            float y = (ag.Species.MeshId == "fauna_burrower" || ag.Species.UtilityClass == "soil_bioturbator")
                ? MathF.Max(1.8f, fy - 0.10f)
                : fy + 0.05f;
            ag.PositionCm = new Vec3(ag.PositionCm.X, y, ag.PositionCm.Z);
        }
    }

    public void FlattenTerrain(float xCm, float zCm, float radiusCm, float targetHeightCm, float strength)
    {
        Microclimate.FlattenTerrain(xCm, zCm, radiusCm, targetHeightCm, strength);
        Array.Copy(Microclimate.TerrainHeightCm, Hydrology.BedHeightCm, ShallowHydrologySolver.Count);
        Hydrology.EnforceWaterTableImmediate();
        ReanchorEntitiesAfterTerrainEdit();
        TerrainDirty = true;
    }

    public void ResetTerrainFlat(float heightCm = 6.5f)
    {
        Microclimate.SetFlatTerrain(heightCm);
        Array.Copy(Microclimate.TerrainHeightCm, Hydrology.BedHeightCm, ShallowHydrologySolver.Count);
        Hydrology.SeedInitialCreekWater(Hydrology.WaterTableCm, GetBiomeMoistureFloor());
        PrewarmSprings();
        ReanchorEntitiesAfterTerrainEdit();
        TerrainDirty = true;
    }

    public void ResetTerrainGentleSlope(float baseHeightCm = 7.2f, float slopeX = -0.05f, float slopeZ = -0.085f, float reliefCm = 0.65f)
    {
        Microclimate.SetGentleSlopeTerrain(baseHeightCm, slopeX, slopeZ, reliefCm, WorldSeed);
        Array.Copy(Microclimate.TerrainHeightCm, Hydrology.BedHeightCm, ShallowHydrologySolver.Count);
        Hydrology.SeedInitialCreekWater(Hydrology.WaterTableCm, GetBiomeMoistureFloor());
        PrewarmSprings();
        ReanchorEntitiesAfterTerrainEdit();
        TerrainDirty = true;
    }

    public void SmoothAllTerrain(float strength = 0.35f)
    {
        Microclimate.SmoothAllTerrain(strength);
        Array.Copy(Microclimate.TerrainHeightCm, Hydrology.BedHeightCm, ShallowHydrologySolver.Count);
        Hydrology.SeedInitialCreekWater(Hydrology.WaterTableCm, GetBiomeMoistureFloor());
        PrewarmSprings();
        ReanchorEntitiesAfterTerrainEdit();
        TerrainDirty = true;
    }

    public void ResetAndPrewarmWater()
    {
        Hydrology.SeedInitialCreekWater(Hydrology.WaterTableCm, GetBiomeMoistureFloor());
        PrewarmSprings();
    }

    public void RestoreTerrainSnapshot(float[] heightsCm, float waterTableCm, IReadOnlyList<SpringDef> springs)
    {
        Array.Copy(heightsCm, Microclimate.TerrainHeightCm, ShallowHydrologySolver.Count);
        Array.Copy(heightsCm, Hydrology.BedHeightCm, ShallowHydrologySolver.Count);
        Microclimate.RecomputeSlopeSubstrates(waterTableCm);
        Hydrology.WaterTableCm = System.Math.Clamp(waterTableCm, 1.8f, 16.0f);
        Hydrology.ClearSprings();
        foreach (var sp in springs)
            Hydrology.AddSpring(sp.XCm, sp.ZCm, sp.FlowRate, sp.RadiusCm);
        Hydrology.EnforceWaterTableImmediate();
        ReanchorEntitiesAfterTerrainEdit();
        TerrainDirty = true;
    }

    public BiomePresetDef ExportCurrentAsPreset(string presetId, string displayName, float rockExposure, PlacedRockDef[]? rocks = null)
    {
        var baked = new float[MicroclimateGrid.Nx * MicroclimateGrid.Nz];
        for (int i = 0; i < baked.Length; i++)
            baked[i] = MathF.Round(Microclimate.TerrainHeightCm[i], 2);

        var springs = new SpringDef[Hydrology.Springs.Count];
        for (int i = 0; i < Hydrology.Springs.Count; i++)
        {
            var s = Hydrology.Springs[i];
            springs[i] = new SpringDef
            {
                XCm = MathF.Round(s.XCm, 2),
                ZCm = MathF.Round(s.ZCm, 2),
                FlowRate = MathF.Round(s.FlowRateCmPerSec, 2),
                RadiusCm = MathF.Round(s.RadiusCm, 2)
            };
        }

        return new BiomePresetDef
        {
            PresetId = presetId,
            Name = displayName,
            Seed = WorldSeed,
            WorldDiameterM = IslandDiameterM,
            EnclosureShape = "hex",
            BaseHeightCm = ActivePreset.BaseHeightCm,
            ReliefCm = ActivePreset.ReliefCm,
            SlopeX = ActivePreset.SlopeX,
            SlopeZ = ActivePreset.SlopeZ,
            RockExposure = MathF.Round(System.Math.Clamp(rockExposure, 0f, 1f), 2),
            WaterLevelCm = MathF.Round(Hydrology.WaterTableCm, 2),
            MistFrequency = ActivePreset.MistFrequency,
            TemperatureBaseC = ActivePreset.TemperatureBaseC,
            Features = [],
            Springs = springs,
            HeightmapCm = baked,
            Rocks = rocks is { Length: > 0 } ? rocks : null
        };
    }

    public void SetActivePresetMetadata(BiomePresetDef preset) => ActivePreset = preset;

    public void TriggerMist()
    {
        _pendingMist = 0.25f;
        _lastMistTick = TickNumber;
        Microclimate.TriggerMist(0.35f);
        for (int i = 0; i < VascularPlants.Count; i++)
            VascularPlants[i].Wake();
    }

    private void WakePlantsWithin(Vec3 centerCm, float radiusCm)
    {
        float rSq = radiusCm * radiusCm;
        for (int i = 0; i < VascularPlants.Count; i++)
        {
            var p = VascularPlants[i];
            if ((p.RootPosCm - centerCm).LengthSquared() <= rSq)
                p.Wake();
        }
    }

    public VivariumMk2.SimCore.Hydrology.WaterSpring? PlaceSpring(float xCm, float zCm, float flowRateCmPerSec = 4.5f, float radiusCm = 1.6f)
    {
        if (!Microclimate.Hex.ContainsSim(xCm, zCm, 0.5f)) return null;
        return Hydrology.AddSpring(xCm, zCm, flowRateCmPerSec, radiusCm);
    }

    public bool RemoveSpring(int springId) => Hydrology.RemoveSpring(springId);

    public VivariumMk2.SimCore.Hydrology.WaterSpring? FindNearestSpring(float xCm, float zCm, float maxDistCm = 2.4f)
        => Hydrology.FindNearestSpring(xCm, zCm, maxDistCm);

    public void SetSpringFlowRate(int springId, float flowRateCmPerSec)
    {
        for (int i = 0; i < Hydrology.Springs.Count; i++)
        {
            if (Hydrology.Springs[i].Id == springId)
            {
                Hydrology.Springs[i].FlowRateCmPerSec = System.Math.Clamp(flowRateCmPerSec, 0.5f, 20.0f);
                return;
            }
        }
    }

    public void SetWaterTableCm(float waterTableCm)
    {
        Hydrology.WaterTableCm = System.Math.Clamp(waterTableCm, 1.8f, 16.0f);
        Hydrology.EnforceWaterTableImmediate();
    }

    public void StepHydrologyRealtime(float dtSec)
    {
        Hydrology.StepWater(dtSec, substeps: 3);
    }

    public void Step(float dtDays, float dtRealSec = 0.5f, bool stepWater = true)
    {
        TickNumber++;
        SimulatedDays += dtDays;

        // Snapshot last tick's floor PAR before this tick's possible canopy-gap recompute.
        for (int z = 0; z < MicroclimateGrid.Nz; z++)
            for (int x = 0; x < MicroclimateGrid.Nx; x++)
                _previousFloorPar[z * MicroclimateGrid.Nx + x] = Microclimate.ParLight[MicroclimateGrid.VoxelIndex(x, 2, z)];

        float dayPhase = (float)(SimulatedDays - System.Math.Floor(SimulatedDays));
        float lightTarget = IsDaylight ? (0.78f + 0.22f * MathF.Sin(dayPhase * MathF.PI)) : 0.06f;
        Microclimate.SetGrowLightIntensity(lightTarget);

        if (stepWater)
            Hydrology.StepWater(0.08f, substeps: 3);
        Hydrology.StepCapillaryDiffusion(Substrate.Aeration, _pendingMist, GetBiomeMoistureFloor());
        _pendingMist = 0f;

        Microclimate.StepMicroclimate(dtDays, Hydrology.CapillaryMoisture);
        Microclimate.BeginLeafAreaWrite();
        if (TickNumber <= 2 || TickNumber % 2 == 1)
            RebuildSpatialOccupancy();

        for (int i = 0; i < VascularPlants.Count; i++)
        {
            var plant = VascularPlants[i];
            if (!plant.ShouldStepOnTick(TickNumber, Microclimate))
            {
                plant.AdvanceSleepAge(dtDays);
                plant.SplatCanopyLad(Microclimate);
                continue;
            }
            int maxNodes = plant.Species.Morphogenesis.GrowthMode == "modular_stalk" ? 4 : (VascularPlants.Count > 220 ? 12 : 20);
            plant.Step(dtDays, Microclimate, Layout, Substrate, _rng, maxNodes, Propagules, Hydrology, Occupancy);
        }
        Microclimate.SwapLeafAreaBuffers();

        // Universal plant mortality: remove exhausted plants, return biomass as litter, and reopen canopy PAR.
        for (int i = VascularPlants.Count - 1; i >= 0; i--)
        {
            var plant = VascularPlants[i];
            if (plant.Alive) continue;
            float biomass = 2.5f + plant.Organs.Count * 0.35f;
            int litterCount = 2 + (int)(biomass * 0.4f);
            for (int l = 0; l < litterCount; l++)
            {
                float lx = System.Math.Clamp(plant.RootPosCm.X + _rng.Range(-1.8f, 1.8f), 2f, 58f);
                float lz = System.Math.Clamp(plant.RootPosCm.Z + _rng.Range(-1.8f, 1.8f), 2f, 58f);
                Substrate.SpawnLitterToken(new Vec3(lx, Microclimate.SampleTerrainHeightCm(lx, lz) + 0.04f, lz),
                    biomass / litterCount, plant.Species.Organs.LitterNRatio, plant.Species.Organs.LitterCaRatio);
            }
            Substrate.AddNitrogenRadius(plant.RootPosCm, 3.2f, 0.07f, 1.5f);
            WakePlantsWithin(plant.RootPosCm, 12.0f);
            VascularPlants.RemoveAt(i);
            Microclimate.MarkParDirty();
        }

        Propagules.StepAge(dtDays);

        // Direct juvenile recruitment: non-destructive propagule trials, negative frequency-dependent turnover, & habitat-aware establishment
        float areaScaleCap = System.Math.Clamp((IslandDiameterM / 8.0f) * (IslandDiameterM / 8.0f), 0.25f, 4.0f);
        int maxFloraCap = System.Math.Clamp((int)(320f * areaScaleCap), 85, 640);
        if (VascularPlants.Count < maxFloraCap && (Propagules.Pending.Count > 0 || Propagules.DormantReserve.Count > 0))
        {
            RebuildSpatialOccupancy();
            _speciesCountsScratch.Clear();
            int epiphyteCount = 0;
            for (int i = 0; i < VascularPlants.Count; i++)
            {
                var vp = VascularPlants[i];
                string sid = vp.Species.SpeciesId;
                _speciesCountsScratch.TryGetValue(sid, out int sc);
                _speciesCountsScratch[sid] = sc + 1;
                if (vp.IsEpiphyticOrElevated) epiphyteCount++;
            }

            string activePid = ActivePreset.PresetId;
            bool isAridOrColdBiome = activePid.Contains("arid") || activePid.Contains("tundra") || activePid.Contains("rocky");
            int monoCap = System.Math.Max(14, maxFloraCap / 12);

            for (int attempt = 0; attempt < 6 && VascularPlants.Count < maxFloraCap; attempt++)
            {
                bool useDormant = (attempt < 2 || Propagules.Pending.Count == 0) && Propagules.DormantReserve.Count > 0;
                int pendingIdx = -1;
                Propagule prop;

                if (useDormant)
                {
                    float totalW = 0f;
                    for (int d = 0; d < Propagules.DormantReserve.Count; d++)
                    {
                        _speciesCountsScratch.TryGetValue(Propagules.DormantReserve[d].SpeciesId, out int c);
                        totalW += 1.0f / (1.0f + c * 2.5f);
                    }
                    if (totalW <= 0f) continue;
                    float pick = _rng.Range(0f, totalW);
                    float acc = 0f;
                    int chosen = 0;
                    for (int d = 0; d < Propagules.DormantReserve.Count; d++)
                    {
                        _speciesCountsScratch.TryGetValue(Propagules.DormantReserve[d].SpeciesId, out int c);
                        acc += 1.0f / (1.0f + c * 2.5f);
                        if (acc >= pick) { chosen = d; break; }
                    }
                    var entry = Propagules.DormantReserve[chosen];
                    prop = new Propagule
                    {
                        SpeciesId = entry.SpeciesId,
                        PosCm = entry.LastPosCm,
                        Genome = entry.Genome.Mutate(_rng, 0.025f),
                        AgeDays = entry.DormantDays
                    };
                }
                else
                {
                    if (Propagules.Pending.Count == 0) break;
                    pendingIdx = _rng.RangeInt(0, Propagules.Pending.Count);
                    prop = Propagules.Pending[pendingIdx];
                    _speciesCountsScratch.TryGetValue(prop.SpeciesId, out int c);
                    if (c >= monoCap)
                    {
                        float skipProb = System.Math.Clamp((c - 12) / 14f, 0.35f, 0.92f);
                        if (_rng.NextFloat() < skipProb) continue;
                    }
                }

                if (!Species.Flora.TryGetValue(prop.SpeciesId, out var pDef))
                {
                    if (pendingIdx >= 0) Propagules.Pending.RemoveAt(pendingIdx);
                    continue;
                }

                bool isEpiphyte = pDef.SpeciesId is "beard_skein_epiphyte" or "tank_cradle_rosette"
                    or "rust_comb_bark_moss" or "chalk_plate_shelf_cluster" or "siphon_bulb_air_vine";

                if (isEpiphyte)
                {
                    if (PilotTree == null || isAridOrColdBiome || epiphyteCount >= 18) continue;

                    float S = Microclimate.Hex.UnitsToMeters;
                    Vec2 toCenter = new Vec2(-PilotTree.AnchorM.X, -PilotTree.AnchorM.Y).Normalized();
                    bool establishedEpi = false;

                    for (int eTry = 0; eTry < 4; eTry++)
                    {
                        Vec3 candPos;
                        Vec3 attachNrm;
                        if (pDef.SpeciesId == "beard_skein_epiphyte")
                        {
                            var boughs = PilotTree.GetPrimaryBoughAnchors();
                            if (boughs.Count == 0) break;
                            Vec3 bPos = boughs[_rng.RangeInt(0, boughs.Count)];
                            Vec2 simPos = Microclimate.Hex.WorldXZToSimScaled(bPos.X, bPos.Z);
                            if (!Microclimate.Hex.ContainsSim(simPos.X, simPos.Y, 1.5f)) continue;
                            candPos = new Vec3(simPos.X, (bPos.Y - 0.03f) / S, simPos.Y);
                            attachNrm = Vec3.Up;
                        }
                        else
                        {
                            float ang = MathF.Atan2(toCenter.Y, toCenter.X) + _rng.Range(-1.05f, 1.05f);
                            float tFrac = _rng.Range(0.14f, 0.52f);
                            Vec3 tc = PilotTree.TrunkCenterM(tFrac);
                            float radAtT = PilotTree.TrunkRadiusM(tFrac);
                            Vec2 norm2 = new(MathF.Cos(ang), MathF.Sin(ang));
                            float surfaceMul = pDef.SpeciesId == "tank_cradle_rosette" ? 1.05f : 1.03f;
                            Vec2 wPos = new Vec2(tc.X, tc.Z) + norm2 * (radAtT * surfaceMul);
                            Vec2 simPos = Microclimate.Hex.WorldXZToSimScaled(wPos.X, wPos.Y);
                            if (!Microclimate.Hex.ContainsSim(simPos.X, simPos.Y, 1.0f)) continue;
                            candPos = new Vec3(simPos.X, tc.Y / S, simPos.Y);
                            attachNrm = pDef.SpeciesId == "tank_cradle_rosette"
                                ? new Vec3(norm2.X * 0.25f, 1.0f, norm2.Y * 0.25f).Normalized()
                                : new Vec3(norm2.X, 0.08f, norm2.Y).Normalized();
                        }

                        bool clear = true;
                        for (int vpIdx = 0; vpIdx < VascularPlants.Count; vpIdx++)
                        {
                            var existing = VascularPlants[vpIdx];
                            if (!existing.IsEpiphyticOrElevated) continue;
                            if ((existing.RootPosCm - candPos).LengthSquared() < 1.8f * 1.8f)
                            {
                                clear = false;
                                break;
                            }
                        }
                        if (!clear) continue;

                        var wildEpi = new FspmPlant(_nextPlantId++, pDef, candPos, Vec3.Up, prop.Genome, Species.Manifest.GetOrDefault(pDef.SpeciesId))
                        {
                            IsEpiphyticOrElevated = true,
                            AttachNormal = attachNrm
                        };
                        wildEpi.BeginWildEstablishment();
                        VascularPlants.Add(wildEpi);
                        _speciesCountsScratch.TryGetValue(pDef.SpeciesId, out int curEpiSp);
                        _speciesCountsScratch[pDef.SpeciesId] = curEpiSp + 1;
                        epiphyteCount++;
                        establishedEpi = true;
                        break;
                    }

                    if (establishedEpi && pendingIdx >= 0)
                        Propagules.Pending.RemoveAt(pendingIdx);
                    continue;
                }

                float canopyRadSim = MathF.Max(0.65f, Species.Manifest.GetOrDefault(pDef.SpeciesId).CanopyRadiusM * Microclimate.Hex.MetersToUnits * 0.72f);
                bool isGround = pDef.Guild.StartsWith("groundcover_", StringComparison.Ordinal) || pDef.Tropisms.ProstrateWhenUnsupported;
                bool isAquatic = pDef.Morphogenesis.GrowthMode == "aquatic_vascular";
                var occLayer = pDef.Archetype == "fungus" ? OccupancyLayer.Fruiting : (isGround ? OccupancyLayer.GroundMat : OccupancyLayer.Foliage);
                float maxOverlap = (isGround || pDef.Archetype == "fungus") ? 0.28f : 0.20f;
                int candLimit = isAquatic ? 8 : 6;
                bool established = false;

                for (int candTry = 0; candTry < candLimit; candTry++)
                {
                    Vec3 candPos = prop.PosCm;
                    bool localSearch = isAquatic ? candTry < 4 : (useDormant ? candTry < 2 : candTry < 3);
                    if (candTry > 0 || useDormant)
                    {
                        if (localSearch)
                        {
                            float ang = _rng.Range(0f, MathF.PI * 2f);
                            float rad = _rng.Range(0.6f, MathF.Max(2.0f, canopyRadSim * 1.6f));
                            var cl = Microclimate.Hex.ClampInsideSim(prop.PosCm.X + MathF.Cos(ang) * rad, prop.PosCm.Z + MathF.Sin(ang) * rad, 2.2f);
                            candPos = new Vec3(cl.X, Microclimate.SampleTerrainHeightCm(cl.X, cl.Y), cl.Y);
                        }
                        else
                        {
                            float rx = _rng.Range(5f, 55f);
                            float rz = _rng.Range(5f, 55f);
                            var cl = Microclimate.Hex.ClampInsideSim(rx, rz, 2.2f);
                            candPos = new Vec3(cl.X, Microclimate.SampleTerrainHeightCm(cl.X, cl.Y), cl.Y);
                        }
                    }

                    if (isAquatic)
                    {
                        int ax = System.Math.Clamp((int)(candPos.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                        int az = System.Math.Clamp((int)(candPos.Z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                        if (Hydrology.WaterDepthCm[az * MicroclimateGrid.Nx + ax] < 0.8f) continue;
                    }

                    if (Microclimate.IsBlockedByHardscapeOrRoot(candPos.X, candPos.Z, 0.35f)) continue;

                    Occupancy.ScoreOrganPose(new SpatialVolume
                    {
                        PlantId = -1,
                        PartId = -1,
                        ParentPartId = -1,
                        Kind = VolumeKind.LeafDisc,
                        Layer = occLayer,
                        PointA = candPos + new Vec3(0f, isGround ? 0.35f : 1.0f, 0f),
                        PointB = Vec3.Up,
                        RadiusCm = canopyRadSim,
                        ThicknessCm = 1.0f,
                        Shyness = 1.0f
                    }, occLayer, out _, out float overlap);
                    if (overlap > maxOverlap) continue;

                    if (PropaguleBank.EvaluateWildGermination(pDef, candPos, prop.Genome, Microclimate, Hydrology,
                            Substrate, Occupancy, _previousFloorPar, TickNumber, _lastMistTick))
                    {
                        var wild = new FspmPlant(_nextPlantId++, pDef, candPos, Vec3.Up, prop.Genome, Species.Manifest.GetOrDefault(pDef.SpeciesId))
                        {
                            AttachNormal = Microclimate.SampleTerrainNormal(candPos.X, candPos.Z)
                        };
                        wild.BeginWildEstablishment();
                        VascularPlants.Add(wild);
                        _speciesCountsScratch.TryGetValue(pDef.SpeciesId, out int curC);
                        _speciesCountsScratch[pDef.SpeciesId] = curC + 1;
                        established = true;
                        break;
                    }
                }

                if (established && pendingIdx >= 0)
                    Propagules.Pending.RemoveAt(pendingIdx);
            }
        }

        var mossDef = Species.GetFlora("calcifying_drip_moss");
        var lichenDef = Species.GetFlora("turgor_bladder_lichen");
        Colonies.Step(dtDays, mossDef, lichenDef, Microclimate, Hydrology, _rng);
        Substrate.StepDecomposition(dtDays, Hydrology.CapillaryMoisture, Physarum.TrailMap);
        Fauna.Step(dtDays, dtRealSec, Microclimate, Hydrology, Substrate, VascularPlants, Colonies, Propagules, _rng);

        // Pilot Tree sheds occasional litter under its canopy
        if (TickNumber % 8 == 0 && _rng.NextFloat() < PilotTree.Def.LitterPerDay * 3.5f)
        {
            Vec2 canopyCenter = PilotTree.AnchorM * 0.72f;
            float ang = _rng.Range(0f, MathF.PI * 2f);
            float rad = _rng.Range(0.2f, PilotTree.Def.CanopyRadiusM * 0.85f);
            Vec2 dropSim = Microclimate.Hex.WorldXZToSimScaled(canopyCenter.X + MathF.Cos(ang) * rad, canopyCenter.Y + MathF.Sin(ang) * rad);
            dropSim = Microclimate.Hex.ClampInsideSim(dropSim.X, dropSim.Y, 2.0f);
            Substrate.SpawnLitterToken(new Vec3(dropSim.X, Microclimate.SampleTerrainHeightCm(dropSim.X, dropSim.Y) + 0.04f, dropSim.Y), 5.0f, 0.04f, 0.05f);
        }
    }

    private void RebuildSpatialOccupancy()
    {
        Occupancy.Clear();
        float m2u = Microclimate.Hex.MetersToUnits;
        float u2m = Microclimate.Hex.UnitsToMeters;

        // Register Pilot Tree trunk & lower boughs so surrounding plants avoid intersecting it
        if (PilotTree != null)
        {
            Vec3 tBotM = PilotTree.TrunkCenterM(0.0f);
            Vec3 tTopM = PilotTree.TrunkCenterM(0.55f);
            Vec2 tBotS = Microclimate.Hex.WorldXZToSimScaled(tBotM.X, tBotM.Z);
            Vec2 tTopS = Microclimate.Hex.WorldXZToSimScaled(tTopM.X, tTopM.Z);
            Occupancy.AddVolume(new SpatialVolume
            {
                PlantId = -999,
                PartId = 1,
                ParentPartId = -1,
                Kind = VolumeKind.StemCapsule,
                Layer = OccupancyLayer.WoodyStem | OccupancyLayer.SoftShoot,
                PointA = new Vec3(tBotS.X, tBotM.Y / u2m, tBotS.Y),
                PointB = new Vec3(tTopS.X, tTopM.Y / u2m, tTopS.Y),
                RadiusCm = PilotTree.Def.TrunkRadiusM * 0.85f * m2u,
                ThicknessCm = PilotTree.Def.TrunkRadiusM * 1.7f * m2u,
                Shyness = 1.0f
            });
        }

        for (int p = 0; p < VascularPlants.Count; p++)
        {
            var plant = VascularPlants[p];
            var man = Species.Manifest.GetOrDefault(plant.Species.SpeciesId);
            if (man.BlueprintParts.Count > 0 && plant.PartMaturity.Length == man.BlueprintParts.Count)
            {
                int bpN = System.Math.Min(man.BlueprintParts.Count, _bpWorldPos.Length);
                for (int i = 0; i < bpN; i++)
                {
                    if (plant.PartPruned[i] || plant.PartMaturity[i] <= 0.05f) continue;
                    var bp = man.BlueprintParts[i];
                    float sc = (0.55f + 0.45f * plant.PartMaturity[i]) * plant.CanopyScaleCap * plant.Genome.ScaleFactor;
                    _bpScale[i] = sc;
                    int par = bp.ParentIdx;
                    float parSc = (par >= 0 && par < i) ? _bpScale[par] : sc;
                    float parYaw = plant.PlantYawRad + ((par >= 0 && par < i) ? plant.PartYawDeflectRad[par] : 0f);
                    Vec3 lp = bp.LocalPosM.Length >= 3 ? new Vec3(bp.LocalPosM[0], bp.LocalPosM[1], bp.LocalPosM[2]) : Vec3.Zero;
                    Vec3 basePos = (par >= 0 && par < i) ? _bpWorldPos[par] : plant.RootPosCm;
                    _bpWorldPos[i] = basePos + RotateYSim(lp * m2u * parSc, parYaw);

                    Vec3 co = bp.CenterOffsetM.Length >= 3 ? new Vec3(bp.CenterOffsetM[0], bp.CenterOffsetM[1], bp.CenterOffsetM[2]) : Vec3.Zero;
                    Vec3 wCenter = _bpWorldPos[i] + RotateYSim(co * m2u * sc, plant.PlantYawRad + plant.PartYawDeflectRad[i]);
                    var layer = bp.Kind is "Stem" or "Branch" or "RootCrown" ? OccupancyLayer.WoodyStem
                        : (bp.Kind == "MatTuft" ? OccupancyLayer.GroundMat
                        : (bp.Kind is "FloweringBranch" or "FruitingBranch" or "FruitingBody" ? OccupancyLayer.Fruiting : OccupancyLayer.Foliage));
                    Occupancy.AddVolume(new SpatialVolume
                    {
                        PlantId = plant.PlantId,
                        PartId = i,
                        ParentPartId = par,
                        Kind = VolumeKind.SolidOrgan,
                        Layer = layer,
                        PointA = wCenter,
                        PointB = Vec3.Up,
                        RadiusCm = MathF.Max(0.20f, bp.RadiusM * m2u * sc),
                        ThicknessCm = MathF.Max(0.25f, bp.RadiusM * m2u * sc),
                        Shyness = plant.Species.Spatial.NeighborShyness
                    });
                }
                continue;
            }

            bool isFruiting = plant.Species.Archetype == "fungus";
            bool isGroundMat = plant.Species.Guild.StartsWith("groundcover_", StringComparison.Ordinal)
                || plant.Species.PlacementGroup == "moss_lichen";
            bool isRosette = plant.Species.Habit == "RosetteCrown";

            // Basal crown/root exclusion cylinder
            float crownRadSim = MathF.Max(0.32f, man.CrownRadiusM * m2u);
            Occupancy.AddVolume(new SpatialVolume
            {
                PlantId = plant.PlantId,
                PartId = 0,
                ParentPartId = -1,
                Kind = VolumeKind.SolidOrgan,
                Layer = isGroundMat ? OccupancyLayer.GroundMat : (isFruiting ? OccupancyLayer.Fruiting : OccupancyLayer.WoodyStem),
                PointA = plant.RootPosCm,
                PointB = Vec3.Up,
                RadiusCm = crownRadSim,
                ThicknessCm = MathF.Max(0.35f, man.CrownAttachYM * m2u),
                Shyness = plant.Species.Spatial.NeighborShyness
            });

            for (int n = 0; man.EmitStems && n < plant.Internodes.Count; n++)
            {
                var node = plant.Internodes[n];
                if (!node.Alive) continue;
                Occupancy.AddVolume(new SpatialVolume
                {
                    PlantId = plant.PlantId,
                    PartId = node.Id,
                    ParentPartId = node.ParentId,
                    Kind = VolumeKind.StemCapsule,
                    Layer = node.Lignification > 0.55f ? OccupancyLayer.WoodyStem : OccupancyLayer.SoftShoot,
                    PointA = node.BasePosCm,
                    PointB = node.TipPosCm,
                    RadiusCm = node.RadiusCm,
                    ThicknessCm = node.RadiusCm * 2f,
                    Shyness = plant.Species.Spatial.NeighborShyness
                });
            }

            float leafLenSim = MathF.Max(0.30f, man.LeafLengthM * m2u);
            float leafWidSim = MathF.Max(0.22f, man.LeafWidthM * m2u * 0.55f);
            float crownAttachSim = man.CrownAttachYM * m2u;
            for (int o = 0; o < plant.Organs.Count; o++)
            {
                var org = plant.Organs[o];
                if (!org.Attached) continue;
                var node = plant.FindInternode(org.InternodeId);
                if (node == null || !node.Alive) continue;
                float matScale = 0.55f + 0.45f * System.Math.Clamp(org.Maturity, 0f, 1f);
                Vec3 attachBase = (isRosette || isFruiting)
                    ? plant.RootPosCm + new Vec3(0f, crownAttachSim, 0f)
                    : node.TipPosCm;
                Vec3 dir = (node.Direction * 0.25f + org.LocalOffsetDir).Normalized();
                Occupancy.AddVolume(new SpatialVolume
                {
                    PlantId = plant.PlantId,
                    PartId = org.Id,
                    ParentPartId = org.InternodeId,
                    Kind = isRosette ? VolumeKind.FrondCapsule : VolumeKind.LeafDisc,
                    Layer = isFruiting ? OccupancyLayer.Fruiting : (isGroundMat ? OccupancyLayer.GroundMat : OccupancyLayer.Foliage),
                    PointA = isRosette ? attachBase : attachBase + org.LocalOffsetDir * (leafLenSim * 0.45f * matScale),
                    PointB = isRosette ? attachBase + dir * (leafLenSim * matScale) : dir,
                    RadiusCm = isRosette ? leafWidSim * matScale : MathF.Max(0.28f, leafLenSim * 0.48f * matScale),
                    ThicknessCm = plant.Species.Spatial.LeafThicknessCm,
                    Shyness = plant.Species.Spatial.NeighborShyness
                });
            }
        }
        Occupancy.Build();
    }

    public void CaptureIsolatedPlantSnapshot(FspmPlant plant, SimSnapshot snap)
        => CaptureSnapshotInternal(snap, customPlants: new[] { plant }, snapMatTuftToRoot: false);

    public void CaptureCustomPlantsSnapshot(IReadOnlyList<FspmPlant> plants, SimSnapshot snap, bool snapUnparentedMatTuftToRoot = true)
        => CaptureSnapshotInternal(snap, customPlants: plants, snapMatTuftToRoot: snapUnparentedMatTuftToRoot);

    public void CaptureSnapshot(SimSnapshot snap)
        => CaptureSnapshotInternal(snap, customPlants: null, snapMatTuftToRoot: false);

    private void CaptureSnapshotInternal(SimSnapshot snap, IReadOnlyList<FspmPlant>? customPlants, bool snapMatTuftToRoot)
    {
        bool flatGround = customPlants != null;
        snap.TickNumber = TickNumber;
        snap.SimulatedDays = SimulatedDays;
        snap.ActivePresetId = ActivePreset.PresetId;
        snap.IslandDiameterM = flatGround ? 6.0f : Microclimate.Hex.DiameterM;

        int iCount = 0;
        int oCount = 0;
        int pCount = 0;
        int plantTotal = customPlants != null ? customPlants.Count : VascularPlants.Count;
        for (int p = 0; p < plantTotal; p++)
        {
            var plant = customPlants != null ? customPlants[p] : VascularPlants[p];
            int lutIdx = plant.Species.LutIndex;
            bool isAquatic = plant.Species.Morphogenesis.GrowthMode == "aquatic_vascular";
            float waterSurf = 0f;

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
            if (!flatGround)
            {
                int cx = System.Math.Clamp((int)(plant.RootPosCm.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int cz = System.Math.Clamp((int)(plant.RootPosCm.Z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                int fIdx = cz * MicroclimateGrid.Nx + cx;
                waterSurf = Microclimate.TerrainHeightCm[fIdx] + Hydrology.MineralDamCm[fIdx] + Hydrology.WaterDepthCm[fIdx];
            }
            if (pCount < snap.Plants.Length)
            {
                float meanMat = attachedCount > 0 ? sumMat / attachedCount : 0f;
                float dev = System.Math.Clamp((plant.Internodes.Count / 16f) * 0.45f + meanMat * 0.55f, 0f, 1.0f);
                Vec2 flowDir = Vec2.Zero;
                if (!flatGround)
                {
                    int cx = System.Math.Clamp((int)(plant.RootPosCm.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                    int cz = System.Math.Clamp((int)(plant.RootPosCm.Z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                    int fIdx = cz * MicroclimateGrid.Nx + cx;
                    float vx = Hydrology.VelocityX[fIdx];
                    float vz = Hydrology.VelocityZ[fIdx];
                    if (vx * vx + vz * vz > 0.0025f)
                    {
                        flowDir = new Vec2(vx, vz).Normalized();
                    }
                    else
                    {
                        float hL = cx > 0 ? Microclimate.TerrainHeightCm[fIdx - 1] + Hydrology.MineralDamCm[fIdx - 1] + Hydrology.WaterDepthCm[fIdx - 1] : waterSurf;
                        float hR = cx < MicroclimateGrid.Nx - 1 ? Microclimate.TerrainHeightCm[fIdx + 1] + Hydrology.MineralDamCm[fIdx + 1] + Hydrology.WaterDepthCm[fIdx + 1] : waterSurf;
                        float hD = cz > 0 ? Microclimate.TerrainHeightCm[fIdx - MicroclimateGrid.Nx] + Hydrology.MineralDamCm[fIdx - MicroclimateGrid.Nx] + Hydrology.WaterDepthCm[fIdx - MicroclimateGrid.Nx] : waterSurf;
                        float hU = cz < MicroclimateGrid.Nz - 1 ? Microclimate.TerrainHeightCm[fIdx + MicroclimateGrid.Nx] + Hydrology.MineralDamCm[fIdx + MicroclimateGrid.Nx] + Hydrology.WaterDepthCm[fIdx + MicroclimateGrid.Nx] : waterSurf;
                        flowDir = new Vec2(hL - hR, hD - hU);
                        if (flowDir.LengthSquared() > 1e-6f) flowDir = flowDir.Normalized();
                    }
                }
                Vec3 attachNrm = flatGround ? Vec3.Up
                    : (plant.IsEpiphyticOrElevated ? plant.AttachNormal : Microclimate.SampleTerrainNormal(plant.RootPosCm.X, plant.RootPosCm.Z));

                snap.Plants[pCount++] = new PlantSnap
                {
                    PlantId = plant.PlantId,
                    SpeciesId = plant.Species.SpeciesId,
                    SpeciesLutIndex = lutIdx,
                    RootPosCm = plant.RootPosCm,
                    AttachNormal = attachNrm,
                    WaterSurfaceCm = waterSurf,
                    FlowDir = flowDir,
                    IsElevated = plant.IsEpiphyticOrElevated,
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

            var man = Species.Manifest.GetOrDefault(plant.Species.SpeciesId);
            float m2u = 60.0f / snap.IslandDiameterM;
            bool hasBlueprint = man.BlueprintParts.Count > 0 && plant.PartMaturity.Length == man.BlueprintParts.Count;
            bool emitStems = hasBlueprint ? (plant.Species.Tropisms.FacultativeClimber && plant.Internodes.Any(n => n.Alive && n.IsClimbing)) : man.EmitStems;
            float stemR = man.StemColor.Length >= 3 ? man.StemColor[0] : 0.34f;
            float stemG = man.StemColor.Length >= 3 ? man.StemColor[1] : 0.24f;
            float stemB = man.StemColor.Length >= 3 ? man.StemColor[2] : 0.16f;
            for (int n = 0; emitStems && n < plant.Internodes.Count && iCount < snap.Internodes.Length; n++)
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
                    Lignification = node.Lignification,
                    StemColorR = stemR,
                    StemColorG = stemG,
                    StemColorB = stemB,
                    StemWoodiness = man.StemWoodiness
                };
            }

            if (hasBlueprint)
            {
                int bpN = System.Math.Min(man.BlueprintParts.Count, _bpWorldPos.Length);
                float turgorAvg = attachedCount > 0 ? sumTur / attachedCount : 0.92f;
                float chlAvg = attachedCount > 0 ? sumChl / attachedCount : 0.85f;
                float senAvg = attachedCount > 0 ? sumSen / attachedCount : 0f;
                bool isFloatAq = isAquatic && plant.Species.Guild.Contains("floating", StringComparison.OrdinalIgnoreCase);
                Vec3 pAttachNrm = flatGround ? Vec3.Up : (plant.IsEpiphyticOrElevated ? plant.AttachNormal : Microclimate.SampleTerrainNormal(plant.RootPosCm.X, plant.RootPosCm.Z));

                for (int i = 0; i < bpN && oCount < snap.Organs.Length; i++)
                {
                    if (plant.PartPruned[i] || plant.PartMaturity[i] <= 0.05f) continue;
                    var bp = man.BlueprintParts[i];
                    int par = bp.ParentIdx;
                    if (par >= 0 && par < bpN && (plant.PartPruned[par] || plant.PartMaturity[par] <= 0.05f))
                    {
                        plant.PartPruned[i] = true;
                        continue;
                    }
                    float sc = (0.55f + 0.45f * plant.PartMaturity[i]) * plant.CanopyScaleCap * plant.Genome.ScaleFactor;
                    _bpScale[i] = sc;
                    float parSc = (par >= 0 && par < i) ? _bpScale[par] : sc;
                    float parYaw = plant.PlantYawRad + ((par >= 0 && par < i) ? plant.PartYawDeflectRad[par] : 0f);
                    Vec3 lp = bp.LocalPosM.Length >= 3 ? new Vec3(bp.LocalPosM[0], bp.LocalPosM[1], bp.LocalPosM[2]) : Vec3.Zero;
                    Vec3 basePos = (par >= 0 && par < i) ? _bpWorldPos[par] : plant.RootPosCm;
                    Vec3 wPos = basePos + RotateYSim(lp * m2u * parSc, parYaw);
                    if (par < 0 && bp.Kind == "MatTuft")
                    {
                        if (!flatGround)
                        {
                            float ox = System.Math.Clamp(wPos.X, 1.5f, 58.5f);
                            float oz = System.Math.Clamp(wPos.Z, 1.5f, 58.5f);
                            wPos = new Vec3(ox, isFloatAq ? waterSurf : Microclimate.SampleTerrainHeightCm(ox, oz), oz);
                        }
                        else if (snapMatTuftToRoot)
                        {
                            wPos = new Vec3(wPos.X, plant.RootPosCm.Y, wPos.Z);
                        }
                    }
                    else if (!flatGround && isFloatAq && bp.Kind is "Leaf" or "MatTuft")
                    {
                        wPos = new Vec3(wPos.X, waterSurf, wPos.Z);
                    }
                    _bpWorldPos[i] = wPos;

                    OrganKind okind = bp.Kind switch
                    {
                        "RootCrown" => OrganKind.RootCrown,
                        "Stem" => OrganKind.Stem,
                        "Branch" => OrganKind.Branch,
                        "FloweringBranch" => OrganKind.FloweringBranch,
                        "FruitingBranch" => OrganKind.FruitingBranch,
                        "FruitingBody" => OrganKind.FruitingBody,
                        "MatTuft" => OrganKind.MatTuft,
                        _ => OrganKind.Leaf
                    };
                    snap.Organs[oCount++] = new OrganSnap
                    {
                        OrganId = plant.PlantId * 100_000 + i + 1,
                        SpeciesLutIndex = lutIdx,
                        Kind = okind,
                        BlueprintPartIdx = (short)i,
                        ArchMode = 0,
                        PigmentShift = plant.Genome.PigmentShift,
                        IsAquatic = isAquatic,
                        PositionCm = wPos,
                        UpDir = pAttachNrm,
                        AttachNormal = pAttachNrm,
                        YawRad = parYaw + plant.PartYawDeflectRad[i],
                        PitchRad = 0f,
                        ScaleCm = sc,
                        Maturity = plant.PartMaturity[i],
                        Turgor = turgorAvg,
                        Chlorophyll = chlAvg,
                        Senescence = senAvg
                    };
                }
                continue;
            }

            float crownAttachSim = man.CrownAttachYM * m2u;
            float crownRadSim = man.CrownRadiusM * m2u;
            byte archMode = man.GrowthArch == "StalkedCarpetMat" ? (byte)1
                : (man.GrowthArch == "RosetteFernOrBlade" ? (byte)2 : (byte)0);

            for (int o = 0; o < plant.Organs.Count && oCount < snap.Organs.Length; o++)
            {
                var org = plant.Organs[o];
                if (!org.Attached) continue;
                var node = plant.FindInternode(org.InternodeId);
                if (node == null || !node.Alive) continue;

                Vec3 organPosCm;
                Vec3 upDir = org.LocalOffsetDir;
                if (emitStems)
                {
                    organPosCm = node.TipPosCm + org.LocalOffsetDir * (node.RadiusCm * 0.65f);
                }
                else if (man.GrowthArch == "StalkedCarpetMat")
                {
                    float ox = System.Math.Clamp(plant.RootPosCm.X + MathF.Cos(org.YawRad) * org.RadialOffsetCm, 1.5f, 58.5f);
                    float oz = System.Math.Clamp(plant.RootPosCm.Z + MathF.Sin(org.YawRad) * org.RadialOffsetCm, 1.5f, 58.5f);
                    float oy = flatGround ? plant.RootPosCm.Y : Microclimate.SampleTerrainHeightCm(ox, oz);
                    organPosCm = new Vec3(ox, oy, oz);
                    upDir = flatGround ? Vec3.Up : Microclimate.SampleTerrainNormal(ox, oz);
                }
                else if (man.GrowthArch == "AquaticFlora")
                {
                    float ox = System.Math.Clamp(plant.RootPosCm.X + MathF.Cos(org.YawRad) * org.RadialOffsetCm, 1.5f, 58.5f);
                    float oz = System.Math.Clamp(plant.RootPosCm.Z + MathF.Sin(org.YawRad) * org.RadialOffsetCm, 1.5f, 58.5f);
                    bool isFloat = plant.Species.Guild.Contains("floating", StringComparison.OrdinalIgnoreCase);
                    float oy = flatGround ? (isFloat ? 0.12f : plant.RootPosCm.Y) : (isFloat ? waterSurf : Microclimate.SampleTerrainHeightCm(ox, oz));
                    organPosCm = new Vec3(ox, oy, oz);
                }
                else
                {
                    // RosetteFernOrBlade or FruitingFungusOrLichen: anchored strictly inside the basal crown
                    Vec3 radial = new Vec3(org.LocalOffsetDir.X, 0f, org.LocalOffsetDir.Z);
                    if (radial.LengthSquared() > 1e-4f) radial = radial.Normalized();
                    float rOff = org.RadialOffsetCm > 0.01f ? org.RadialOffsetCm : crownRadSim * 0.12f;
                    organPosCm = plant.RootPosCm + new Vec3(0f, crownAttachSim * 0.72f, 0f) + radial * rOff;
                }

                snap.Organs[oCount++] = new OrganSnap
                {
                    OrganId = plant.PlantId * 100_000 + org.Id,
                    SpeciesLutIndex = lutIdx,
                    Kind = org.Kind,
                    BlueprintPartIdx = -1,
                    ArchMode = archMode,
                    PigmentShift = plant.Genome.PigmentShift,
                    IsAquatic = isAquatic,
                    PositionCm = organPosCm,
                    UpDir = upDir,
                    AttachNormal = plant.AttachNormal,
                    YawRad = org.YawRad,
                    PitchRad = org.PitchRad,
                    ScaleCm = org.ScaleCm * plant.Genome.ScaleFactor,
                    Maturity = org.Maturity,
                    Turgor = org.Turgor,
                    Chlorophyll = org.Chlorophyll,
                    Senescence = org.Senescence
                };
            }
        }

        if (flatGround)
        {
            snap.InternodeCount = iCount;
            snap.OrganCount = oCount;
            snap.PlantCount = pCount;
            snap.FaunaCount = 0;
            snap.LitterCount = 0;
            return;
        }

        // Colony cushions: sparse blue-noise-jittered flat moss tufts at dense fronts (> 0.74)
        for (int m = 0; !flatGround && m < Colonies.MossTufts.Count && oCount < snap.Organs.Length; m++)
        {
            var t = Colonies.MossTufts[m];
            snap.Organs[oCount++] = new OrganSnap
            {
                OrganId = 1_000_000_000 + t.CellIndex,
                SpeciesLutIndex = _mossSpeciesLutIdx,
                Kind = OrganKind.ColonyCushion,
                BlueprintPartIdx = -1,
                PigmentShift = 0.5f,
                PositionCm = t.PositionCm,
                UpDir = t.Normal,
                AttachNormal = t.Normal,
                YawRad = t.YawRad,
                PitchRad = 0f,
                ScaleCm = t.ScaleCm,
                Maturity = t.Maturity,
                Turgor = t.Turgor,
                Chlorophyll = t.Chlorophyll,
                Senescence = t.Senescence
            };
        }

        snap.InternodeCount = iCount;
        snap.OrganCount = oCount;
        snap.PlantCount = pCount;

        int fCount = 0;
        for (int f = 0; !flatGround && f < Fauna.Agents.Count && fCount < snap.Fauna.Length; f++)
        {
            var ag = Fauna.Agents[f];
            if (!ag.Alive) continue;
            bool upright = ag.Species.UtilityClass == "flying_grazer_scavenger"
                || ag.Species.UtilityClass == "canopy_pruner_courier"
                || (ag.Species.Medium == "aquatic" && ag.Species.MeshId != "fauna_aquatic_crawler");
            Vec3 surfNrm = upright ? Vec3.Up : Microclimate.SampleTerrainNormal(ag.PositionCm.X, ag.PositionCm.Z);
            snap.Fauna[fCount++] = new FaunaSnap
            {
                AgentId = ag.Id,
                GuildIndex = ag.Species.MeshIndex,
                SpeciesId = ag.Species.SpeciesId,
                PositionCm = ag.PositionCm,
                SurfaceNormal = surfNrm,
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
        for (int i = 0; !flatGround && i < Substrate.LitterTokens.Count && litCount < snap.Litter.Length; i++)
        {
            var tok = Substrate.LitterTokens[i];
            if (!tok.Active) continue;
            snap.Litter[litCount++] = new LitterSnap
            {
                LitterId = tok.Id,
                PositionCm = tok.PositionCm,
                SurfaceNormal = Microclimate.SampleTerrainNormal(tok.PositionCm.X, tok.PositionCm.Z),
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

    private static Vec3 RotateYSim(Vec3 v, float yawRad)
    {
        float c = MathF.Cos(yawRad);
        float s = MathF.Sin(yawRad);
        return new Vec3(v.X * c - v.Z * s, v.Y, v.X * s + v.Z * c);
    }
}
