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

    public InternodeSnap[] Internodes = new InternodeSnap[4096];
    public int InternodeCount;

    public OrganSnap[] Organs = new OrganSnap[8192];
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
        float waterLevel = presetId != null ? ActivePreset.WaterLevelCm : 4.65f;
        Hydrology = new ShallowHydrologySolver(Microclimate.TerrainHeightCm, Microclimate.InHexMask);
        Hydrology.ConfigureWaterTable(waterLevel, enabled: true, rimSpillover: true);
        Hydrology.SeedInitialCreekWater(waterLevel, GetBiomeMoistureFloor());
        Substrate = new SubstrateField();
        Colonies = new SurfaceColonyField();
        Physarum = new PhysarumField(900, _rng);
        Fauna = new UtilityFaunaSystem();

        if (presetId != null)
        {
            foreach (var sp in ActivePreset.Springs)
                Hydrology.AddSpring(sp.XCm, sp.ZCm, sp.FlowRate, sp.RadiusCm);
        }
        else
        {
            Hydrology.AddSpring(13.5f, 19.0f, 4.0f, 1.6f);
        }
        PrewarmSprings();

        CreatePilotTree(null, seed);
        SeedInitialEcosystem();
    }

    private void PrewarmSprings()
    {
        if (Hydrology.Springs.Count == 0) return;
        for (int w = 0; w < 40; w++) Hydrology.StepWater(0.05f, substeps: 4);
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
            float S = HexDomain.SimUnitsToMeters;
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
                    Vec2 simPos = HexDomain.WorldXZToSim(wPos.X, wPos.Y);
                    if (!Microclimate.Hex.ContainsSim(simPos.X, simPos.Y, 1.5f)) continue;
                    int ix = System.Math.Clamp((int)(simPos.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                    int iz = System.Math.Clamp((int)(simPos.Y / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                    if (Hydrology.WaterDepthCm[iz * MicroclimateGrid.Nx + ix] > strangler.NicheEnvelope.MaxWaterDepthCm) continue;
                    var pl = new FspmPlant(_nextPlantId++, strangler,
                        new Vec3(simPos.X, Microclimate.SampleTerrainHeightCm(simPos.X, simPos.Y), simPos.Y),
                        new Vec3(0f, 1f, 0f), Genome.RandomInitial(_rng))
                    {
                        AttachNormal = Microclimate.SampleTerrainNormal(simPos.X, simPos.Y)
                    };
                    for (int o = 0; o < pl.Organs.Count; o++) pl.Organs[o].Maturity = 0.78f;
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
                    Vec2 simPos = HexDomain.WorldXZToSim(bPos.X, bPos.Z);
                    if (!Microclimate.Hex.ContainsSim(simPos.X, simPos.Y, 2.0f)) continue;
                    float yCm = (bPos.Y - 0.03f) / S;
                    var pl = new FspmPlant(_nextPlantId++, beard, new Vec3(simPos.X, yCm, simPos.Y), Vec3.Up, Genome.RandomInitial(_rng))
                    {
                        IsEpiphyticOrElevated = true,
                        AttachNormal = Vec3.Up
                    };
                    for (int o = 0; o < pl.Organs.Count; o++) pl.Organs[o].Maturity = 0.82f;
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
                    Vec2 simPos = HexDomain.WorldXZToSim(wPos.X, wPos.Y);
                    if (!Microclimate.Hex.ContainsSim(simPos.X, simPos.Y, 1.0f)) continue;
                    float yCm = tc.Y / S;
                    // Keep tank_cradle_rosette upright so its water funnel holds water naturally
                    Vec3 attachNrm = eid == "tank_cradle_rosette"
                        ? new Vec3(norm2.X * 0.25f, 1.0f, norm2.Y * 0.25f).Normalized()
                        : new Vec3(norm2.X, 0.08f, norm2.Y).Normalized();
                    var pl = new FspmPlant(_nextPlantId++, eSpec, new Vec3(simPos.X, yCm, simPos.Y), Vec3.Up, Genome.RandomInitial(_rng))
                    {
                        IsEpiphyticOrElevated = true,
                        AttachNormal = attachNrm
                    };
                    for (int o = 0; o < pl.Organs.Count; o++) pl.Organs[o].Maturity = 0.78f;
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
                    "glass_bead_mist_lichen" or "turgor_bladder_lichen" or "jaw_spindle_candelabra";
            }
            return true;
        }

        bool TryPlaceOnGround(FloraSpeciesDef spec, float cx, float cz, float jitterR, float minOtherDistSq, bool requireWet, float footR = 0.7f, Func<float, float, bool>? microhabitatFilter = null, float edgeMarginSim = 2.5f)
        {
            for (int attempt = 0; attempt < 24; attempt++)
            {
                float x = cx + _rng.Range(-jitterR, jitterR);
                float z = cz + _rng.Range(-jitterR, jitterR);
                if (!Microclimate.Hex.ContainsSim(x, z, edgeMarginSim)) continue;
                if (Microclimate.IsBlockedByHardscapeOrRoot(x, z, 0.35f)) continue;

                int ix = System.Math.Clamp((int)(x / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int iz = System.Math.Clamp((int)(z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                float wd = Hydrology.WaterDepthCm[iz * MicroclimateGrid.Nx + ix];
                if (requireWet && wd < 0.6f) continue;
                if (!requireWet && wd > spec.NicheEnvelope.MaxWaterDepthCm) continue;
                if (microhabitatFilter != null && !microhabitatFilter(x, z)) continue;

                float y = Microclimate.SampleTerrainHeightCm(x, z);
                if (Microclimate.SampleTerrainNormal(x, z).Y < 0.625f) continue;
                if (!requireWet && spec.NicheEnvelope.MaxWaterDepthCm <= 0.1f && footR >= 1.15f)
                {
                    bool badFoot = false;
                    ReadOnlySpan<(float ox, float oz)> offs = [(footR, 0f), (-footR, 0f), (0f, footR), (0f, -footR)];
                    for (int f = 0; f < offs.Length; f++)
                    {
                        float fx = x + offs[f].ox;
                        float fz = z + offs[f].oz;
                        int fix = System.Math.Clamp((int)(fx / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                        int fiz = System.Math.Clamp((int)(fz / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                        if (Hydrology.WaterDepthCm[fiz * MicroclimateGrid.Nx + fix] > 0.35f ||
                            MathF.Abs(Microclimate.SampleTerrainHeightCm(fx, fz) - y) > 1.8f)
                        {
                            badFoot = true;
                            break;
                        }
                    }
                    if (badFoot) continue;
                }

                if (minOtherDistSq > 0.01f)
                {
                    bool tooClose = false;
                    for (int p = 0; p < VascularPlants.Count; p++)
                    {
                        var op = VascularPlants[p];
                        float dx = op.RootPosCm.X - x;
                        float dz = op.RootPosCm.Z - z;
                        if (dx * dx + dz * dz < minOtherDistSq) { tooClose = true; break; }
                    }
                    if (tooClose) continue;
                }

                var pos = new Vec3(x, y, z);
                var g = Genome.RandomInitial(_rng);
                if (PropaguleBank.EvaluateSuitability(spec, pos, g, Microclimate, Hydrology) >= spec.NicheEnvelope.MinSuitability)
                {
                    var pl = new FspmPlant(_nextPlantId++, spec, pos, new Vec3(_rng.Range(-0.12f, 0.12f), 0.96f, _rng.Range(-0.12f, 0.12f)), g)
                    {
                        AttachNormal = Microclimate.SampleTerrainNormal(x, z)
                    };
                    float mat = _rng.Range(0.45f, 0.92f);
                    for (int o = 0; o < pl.Organs.Count; o++) pl.Organs[o].Maturity = mat;
                    VascularPlants.Add(pl);
                    return true;
                }
            }
            return false;
        }

        // Helper: retry 7 candidate spots strictly inside the true microhabitat guild filter instead of dropping the filter!
        bool TryPlaceInGuild(FloraSpeciesDef spec, float minDistSq, bool requireWet, float footR, Func<float, float, bool>? filt, float edgeMargin = 2.5f)
        {
            for (int r = 0; r < 7; r++)
            {
                float tx = _rng.Range(7f, 53f);
                float tz = _rng.Range(7f, 53f);
                if (TryPlaceOnGround(spec, tx, tz, 6.5f, minDistSq, requireWet, footR, filt, edgeMargin))
                    return true;
            }
            return false;
        }

        // Dense guild-clustered groundcover, microcanopy, understory & aquatic flora (~125-150 plants)
        var groundPool = new List<FloraSpeciesDef>();
        var midPool = new List<FloraSpeciesDef>();
        var tallPool = new List<FloraSpeciesDef>();
        var aquaPool = new List<FloraSpeciesDef>();
        var oddityPool = new List<FloraSpeciesDef>();

        foreach (var sp in Species.FloraList)
        {
            if (!IsAllowedInBiome(sp)) continue;
            if (sp.Morphogenesis.GrowthMode == "aquatic_vascular") aquaPool.Add(sp);
            else if (sp.SpeciesId is "thigmotropic_resin_strangler" or "beard_skein_epiphyte" or "tank_cradle_rosette" or "rust_comb_bark_moss" or "chalk_plate_shelf_cluster" or "siphon_bulb_air_vine") continue;
            else if (sp.SpeciesId is "gnarl_loom_drupebrush" or "jaw_spindle_candelabra" or "hook_comb_velvet_fern" or "goblet_snare_rush" or "velvet_spur_knucklewort")
                oddityPool.Add(sp);
            else if (sp.SpeciesId is
                "bladder_gourd_shrub" or "sponge_gall_elderbrush" or "knuckle_cane_reed" or
                "bell_rung_cane_horsetail" or "soot_velvet_giant_forb" or "tallow_bell_stalk" or
                "lattice_veil_stinkhorn" or "tiered_pagoda_dogwood" or "wax_lantern_kalmia" or
                "brook_tassel_willowwort" or "fenestrate_rib_aralia")
                tallPool.Add(sp);
            else if (sp.SpeciesId is
                "silt_umbrella_fern" or "pelt_shield_forb" or "rattle_sedge_tussock" or
                "wax_bead_umbrella_sedge" or "hump_leaf_bramble" or "bellows_frond_cycad" or
                "pitcher_cowl_fungus" or "copper_scale_tea_bush" or "resin_needle_krummholz" or
                "cinder_plume_bottlebrush" or "peat_wing_myrtle" or "shuttlecock_plume_fern" or
                "ribbed_drum_hosta" or "mottled_parasol_mandrake" or "mist_feather_spire_forb" or
                "slate_sabre_flag" or "whorl_plume_mare_tail" or "flint_dagger_rosette" or
                "amber_antler_clavaria")
                midPool.Add(sp);
            else groundPool.Add(sp);
        }

        bool IsRiparianCell(float x, float z)
        {
            int cx = System.Math.Clamp((int)(x / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
            int cz = System.Math.Clamp((int)(z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
            if (Hydrology.CapillaryMoisture[cz * MicroclimateGrid.Nx + cx] >= 0.65f) return true;
            for (int dz = -4; dz <= 4; dz++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int nx = cx + dx, nz = cz + dz;
                    if (nx >= 0 && nx < MicroclimateGrid.Nx && nz >= 0 && nz < MicroclimateGrid.Nz &&
                        Hydrology.WaterDepthCm[nz * MicroclimateGrid.Nx + nx] > 0.3f)
                        return true;
                }
            return false;
        }

        bool IsShadedCell(float x, float z)
        {
            if (PilotTree != null)
            {
                var w = HexDomain.SimToWorldXZ(x, z);
                if (PilotTree.CanopyShadeAt(w.X, w.Y) > 0.10f) return true;
            }
            return Microclimate.SampleTerrainHeightCm(x, z) < ActivePreset.BaseHeightCm + 1.5f;
        }

        bool IsSunlitCell(float x, float z)
        {
            int cx = System.Math.Clamp((int)(x / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
            int cz = System.Math.Clamp((int)(z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
            if (Hydrology.WaterDepthCm[cz * MicroclimateGrid.Nx + cx] > 0.05f) return false;
            if (PilotTree != null)
            {
                var w = HexDomain.SimToWorldXZ(x, z);
                if (PilotTree.CanopyShadeAt(w.X, w.Y) >= 0.35f) return false;
            }
            return true;
        }

        Func<float, float, bool>? FilterForSpecies(string id) => id switch
        {
            "knuckle_cane_reed" or "bell_rung_cane_horsetail" or "rattle_sedge_tussock" or
            "wax_bead_umbrella_sedge" or "silt_cress_creeper" or "spore_quill_lawn_rush" or
            "dew_lens_puddle_violet" or "calcifying_drip_moss" or "brook_tassel_willowwort" or
            "peat_wing_myrtle" or "slate_sabre_flag" or "whorl_plume_mare_tail" or
            "copper_rim_pennywort_mat" or "fen_pearl_cranberry_weave" or "goblet_snare_rush" => IsRiparianCell,

            "tallow_bell_stalk" or "lattice_veil_stinkhorn" or "pitcher_cowl_fungus" or
            "silt_umbrella_fern" or "cleft_ear_herb" or "pelt_shield_forb" or
            "litter_tongue_sedge" or "tiered_pagoda_dogwood" or "fenestrate_rib_aralia" or
            "shuttlecock_plume_fern" or "ribbed_drum_hosta" or "mottled_parasol_mandrake" or
            "amber_antler_clavaria" or "peacock_scale_spikemoss" or "black_wire_maidenhair_patch" or
            "emerald_velvet_bolster_moss" or "hook_comb_velvet_fern" or "velvet_spur_knucklewort" => IsShadedCell,

            "bladder_gourd_shrub" or "sponge_gall_elderbrush" or "soot_velvet_giant_forb" or
            "hump_leaf_bramble" or "bellows_frond_cycad" or "bristle_mat_turf" or
            "wire_stitch_runner" or "pebble_toe_succulent" or "glass_bead_mist_lichen" or
            "turgor_bladder_lichen" or "wax_lantern_kalmia" or "copper_scale_tea_bush" or
            "resin_needle_krummholz" or "cinder_plume_bottlebrush" or "flint_dagger_rosette" or
            "sunstone_thyme_cushion" or "silver_awn_meadow_sward" or "ruby_bead_stonecrop_mat" or
            "jaw_spindle_candelabra" => IsSunlitCell,

            _ => null
        };

        // Dense wilderness guild-clustered ecosystem (~380-430 plants across all strata + hex-grid gap fill)
        const int targetMaxPlants = 430;

        // 1. Aquatic beds in standing/flowing water
        if (aquaPool.Count > 0)
        {
            for (int c = 0; c < 28 && VascularPlants.Count < targetMaxPlants; c++)
            {
                var sp = aquaPool[_rng.RangeInt(0, aquaPool.Count)];
                bool isPool = sp.SpeciesId is "coin_pelt_floating_mat" or "lantern_bladder_wort" or "chimney_spore_bog_lotus" or "silt_curtain_horn_alga";
                Func<float, float, bool> aqFilter = (x, z) =>
                {
                    int cx = System.Math.Clamp((int)(x / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                    int cz = System.Math.Clamp((int)(z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                    return Hydrology.WaterDepthCm[cz * MicroclimateGrid.Nx + cx] >= (isPool ? 1.1f : 0.6f);
                };
                if (!TryPlaceOnGround(sp, 30f, 30f, 22f, 1.5f * 1.5f, requireWet: true, footR: 0.5f, microhabitatFilter: aqFilter, edgeMarginSim: 2.8f))
                    TryPlaceOnGround(sp, 30f, 30f, 22f, 1.5f * 1.5f, requireWet: true, footR: 0.5f, edgeMarginSim: 2.8f);
            }
        }

        // 2. Varied understory shrubs & tall guilds (cycling through shuffled tallPool for species diversity)
        if (tallPool.Count > 0)
        {
            var shuffledTall = tallPool.ToList();
            for (int i = shuffledTall.Count - 1; i > 0; i--)
            {
                int j = _rng.RangeInt(0, i + 1);
                (shuffledTall[i], shuffledTall[j]) = (shuffledTall[j], shuffledTall[i]);
            }
            for (int c = 0; c < 34 && VascularPlants.Count < targetMaxPlants; c++)
            {
                var sp = shuffledTall[c % shuffledTall.Count];
                var filt = FilterForSpecies(sp.SpeciesId);
                TryPlaceInGuild(sp, 3.4f * 3.4f, requireWet: false, footR: 1.4f, filt: filt, edgeMargin: 3.4f);
            }
        }

        // 2b. Scattered fantastical oddities (1-2 widely spaced specimens per oddity species)
        if (oddityPool.Count > 0)
        {
            foreach (var sp in oddityPool)
            {
                bool isShrub = sp.PlacementGroup == "woody";
                float minD = isShrub ? 3.8f * 3.8f : 2.6f * 2.6f;
                float foot = isShrub ? 1.4f : 0.0f;
                float margin = isShrub ? 3.4f : 2.2f;
                var filt = FilterForSpecies(sp.SpeciesId);
                int copies = _rng.RangeInt(1, 3); // 1 or 2 specimens
                for (int c = 0; c < copies && VascularPlants.Count < targetMaxPlants; c++)
                {
                    if (!TryPlaceInGuild(sp, minD, requireWet: false, footR: foot, filt: filt, edgeMargin: margin))
                        TryPlaceInGuild(sp, minD * 0.7f, requireWet: false, footR: foot, filt: null, edgeMargin: margin);
                }
            }
        }

        // 3. Mixed mid-canopy & micro-understory drifts (clusters of 3-4 ferns, shrubs, hostas, sedges, forbs)
        if (midPool.Count > 0)
        {
            for (int cl = 0; cl < 32 && VascularPlants.Count < targetMaxPlants; cl++)
            {
                var sp = midPool[(cl * 5 + _rng.RangeInt(0, midPool.Count)) % midPool.Count];
                var filt = FilterForSpecies(sp.SpeciesId);
                float cx = _rng.Range(7.5f, 52.5f);
                float cz = _rng.Range(7.5f, 52.5f);
                if (!TryPlaceOnGround(sp, cx, cz, 5.5f, 1.65f * 1.65f, requireWet: false, footR: 0.0f, microhabitatFilter: filt, edgeMarginSim: 2.5f))
                {
                    if (!TryPlaceInGuild(sp, 1.65f * 1.65f, requireWet: false, footR: 0.0f, filt: filt, edgeMargin: 2.5f))
                        continue;
                    cx = VascularPlants[^1].RootPosCm.X;
                    cz = VascularPlants[^1].RootPosCm.Z;
                }
                for (int k = 0; k < 3 && VascularPlants.Count < targetMaxPlants; k++)
                {
                    var sp2 = k == 1 ? midPool[_rng.RangeInt(0, midPool.Count)] : sp;
                    var filt2 = FilterForSpecies(sp2.SpeciesId);
                    if (!TryPlaceOnGround(sp2, cx, cz, 4.4f, 1.45f * 1.45f, requireWet: false, footR: 0.0f, microhabitatFilter: filt2, edgeMarginSim: 2.4f))
                        TryPlaceOnGround(sp, cx, cz, 4.4f, 1.45f * 1.45f, requireWet: false, footR: 0.0f, microhabitatFilter: filt, edgeMarginSim: 2.4f);
                }
            }
        }

        // 4. Dense groundcover & soil-smothering carpet drifts (clusters of 5-6 overlapping mats)
        if (groundPool.Count > 0)
        {
            for (int cl = 0; cl < 34 && VascularPlants.Count < targetMaxPlants; cl++)
            {
                var sp = groundPool[(cl * 3 + _rng.RangeInt(0, groundPool.Count)) % groundPool.Count];
                var filt = FilterForSpecies(sp.SpeciesId);
                float cx = _rng.Range(6.5f, 53.5f);
                float cz = _rng.Range(6.5f, 53.5f);
                if (!TryPlaceOnGround(sp, cx, cz, 5.5f, 0.95f * 0.95f, requireWet: false, footR: 0.0f, microhabitatFilter: filt, edgeMarginSim: 2.0f))
                {
                    if (!TryPlaceInGuild(sp, 0.95f * 0.95f, requireWet: false, footR: 0.0f, filt: filt, edgeMargin: 2.0f))
                        continue;
                    cx = VascularPlants[^1].RootPosCm.X;
                    cz = VascularPlants[^1].RootPosCm.Z;
                }
                for (int k = 0; k < 5 && VascularPlants.Count < targetMaxPlants; k++)
                    TryPlaceOnGround(sp, cx, cz, 4.0f, 0.95f * 0.95f, requireWet: false, footR: 0.0f, microhabitatFilter: filt, edgeMarginSim: 2.0f);
            }
        }

        // 5. Stratified hex-grid bare-dirt gap fill across outer lobes, slopes & dry scrubland
        if (groundPool.Count > 0)
        {
            int gapIdx = 0;
            for (float gz = 5.5f; gz <= 54.5f && VascularPlants.Count < targetMaxPlants; gz += 4.9f)
            {
                for (float gx = 5.5f; gx <= 54.5f && VascularPlants.Count < targetMaxPlants; gx += 4.9f)
                {
                    if (!Microclimate.Hex.ContainsSim(gx, gz, 2.0f)) continue;
                    if (Microclimate.IsBlockedByHardscapeOrRoot(gx, gz, 0.35f)) continue;
                    int ix = System.Math.Clamp((int)(gx / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                    int iz = System.Math.Clamp((int)(gz / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                    if (Hydrology.WaterDepthCm[iz * MicroclimateGrid.Nx + ix] > 0.1f) continue;

                    int nearby = 0;
                    for (int p = 0; p < VascularPlants.Count; p++)
                    {
                        var op = VascularPlants[p];
                        if (op.IsEpiphyticOrElevated) continue;
                        float dx = op.RootPosCm.X - gx;
                        float dz = op.RootPosCm.Z - gz;
                        if (dx * dx + dz * dz < 3.1f * 3.1f) nearby++;
                    }
                    if (nearby >= 2) continue;

                    int toAdd = 2 - nearby;
                    for (int a = 0; a < toAdd && VascularPlants.Count < targetMaxPlants; a++)
                    {
                        for (int tries = 0; tries < 6; tries++)
                        {
                            var sp = groundPool[_rng.RangeInt(0, groundPool.Count)];
                            if (TryPlaceOnGround(sp, gx, gz, 2.2f, 0.95f * 0.95f, requireWet: false, footR: 0.0f, microhabitatFilter: FilterForSpecies(sp.SpeciesId), edgeMarginSim: 1.9f))
                                break;
                        }
                    }

                    if (gapIdx % 3 == 0 && midPool.Count > 0 && VascularPlants.Count < targetMaxPlants)
                    {
                        for (int tries = 0; tries < 4; tries++)
                        {
                            var msp = midPool[_rng.RangeInt(0, midPool.Count)];
                            if (TryPlaceOnGround(msp, gx, gz, 2.0f, 1.35f * 1.35f, requireWet: false, footR: 0.0f, microhabitatFilter: FilterForSpecies(msp.SpeciesId), edgeMarginSim: 2.2f))
                                break;
                        }
                    }
                    gapIdx++;
                }
            }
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
                var sPt = HexDomain.WorldXZToSim(canC.X + MathF.Cos(a) * r, canC.Y + MathF.Sin(a) * r);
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

    public bool IntroduceFlora(string speciesId, Vec3 posCm)
    {
        if (!Species.Flora.TryGetValue(speciesId, out var spec)) return false;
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
            var w = HexDomain.SimToWorldXZ(clamped.X, clamped.Z);
            float dx = w.X - PilotTree.AnchorM.X;
            float dz = w.Y - PilotTree.AnchorM.Y;
            float distM = MathF.Sqrt(dx * dx + dz * dz);
            if (distM < 2.4f)
            {
                float S = HexDomain.SimUnitsToMeters;
                Vec2 norm2 = distM > 1e-4f ? new Vec2(dx / distM, dz / distM) : new Vec2(-PilotTree.AnchorM.X, -PilotTree.AnchorM.Y).Normalized();
                if (speciesId == "beard_skein_epiphyte")
                {
                    var boughs = PilotTree.GetPrimaryBoughAnchors();
                    if (boughs.Count > 0)
                    {
                        var bPos = boughs[VascularPlants.Count % boughs.Count];
                        var bSim = HexDomain.WorldXZToSim(bPos.X, bPos.Z);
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
                    Vec2 sSurf = HexDomain.WorldXZToSim(wSurf.X, wSurf.Y);
                    clamped = new Vec3(sSurf.X, tc.Y / S, sSurf.Y);
                    attachNrm = speciesId == "tank_cradle_rosette"
                        ? new Vec3(norm2.X * 0.25f, 1.0f, norm2.Y * 0.25f).Normalized()
                        : new Vec3(norm2.X, 0.08f, norm2.Y).Normalized();
                }
                elevated = true;
            }
        }

        var newPlant = new FspmPlant(_nextPlantId++, spec, clamped, Vec3.Up, Genome.RandomInitial(_rng))
        {
            AttachNormal = attachNrm,
            IsEpiphyticOrElevated = elevated
        };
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

        if (Hydrology.CapillaryMoisture[fIdx] < spec.NicheEnvelope.HardMinMoisture)
            return "soil is too dry — try misting or pouring water";

        bool isColony = spec.Morphogenesis.GrowthMode is "surface_colony" or "physarum_network";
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

    public void TriggerMist()
    {
        _pendingMist = 0.25f;
        Microclimate.TriggerMist(0.35f);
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

        float dayPhase = (float)(SimulatedDays - System.Math.Floor(SimulatedDays));
        float lightTarget = IsDaylight ? (0.78f + 0.22f * MathF.Sin(dayPhase * MathF.PI)) : 0.06f;
        Microclimate.SetGrowLightIntensity(lightTarget);

        if (stepWater)
            Hydrology.StepWater(0.08f, substeps: 3);
        Hydrology.StepCapillaryDiffusion(Substrate.Aeration, _pendingMist, GetBiomeMoistureFloor());
        _pendingMist = 0f;

        Microclimate.StepMicroclimate(dtDays, Hydrology.CapillaryMoisture);
        Microclimate.ClearLeafAreaDensity();

        for (int i = 0; i < VascularPlants.Count; i++)
        {
            var plant = VascularPlants[i];
            int maxNodes = plant.Species.Morphogenesis.GrowthMode == "modular_stalk" ? 4 : (VascularPlants.Count > 220 ? 12 : 20);
            plant.Step(dtDays, Microclimate, Layout, Substrate, _rng, maxNodes, Propagules);
        }

        // Gap-phase propagule germination
        if (VascularPlants.Count < 480 && Propagules.Pending.Count > 0 && TickNumber % 10 == 0)
        {
            int idx = _rng.RangeInt(0, Propagules.Pending.Count);
            var prop = Propagules.Pending[idx];
            if (!Microclimate.IsBlockedByHardscapeOrRoot(prop.PosCm.X, prop.PosCm.Z, 0.35f)
                && Species.Flora.TryGetValue(prop.SpeciesId, out var pDef)
                && PropaguleBank.EvaluateSuitability(pDef, prop.PosCm, prop.Genome, Microclimate, Hydrology) >= pDef.NicheEnvelope.MinSuitability)
            {
                VascularPlants.Add(new FspmPlant(_nextPlantId++, pDef, prop.PosCm, Vec3.Up, prop.Genome)
                {
                    AttachNormal = Microclimate.SampleTerrainNormal(prop.PosCm.X, prop.PosCm.Z)
                });
                Propagules.Pending.RemoveAt(idx);
            }
        }

        var mossDef = Species.GetFlora("calcifying_drip_moss");
        var lichenDef = Species.GetFlora("turgor_bladder_lichen");
        Colonies.Step(dtDays, mossDef, lichenDef, Microclimate, Hydrology, _rng);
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
            Substrate.SpawnLitterToken(new Vec3(dropSim.X, Microclimate.SampleTerrainHeightCm(dropSim.X, dropSim.Y) + 0.04f, dropSim.Y), 5.0f, 0.04f, 0.05f);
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
                int cx = System.Math.Clamp((int)(plant.RootPosCm.X / Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
                int cz = System.Math.Clamp((int)(plant.RootPosCm.Z / Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
                int fIdx = cz * MicroclimateGrid.Nx + cx;
                float waterSurf = Microclimate.TerrainHeightCm[fIdx] + Hydrology.MineralDamCm[fIdx] + Hydrology.WaterDepthCm[fIdx];
                float vx = Hydrology.VelocityX[fIdx];
                float vz = Hydrology.VelocityZ[fIdx];
                Vec2 flowDir;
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
                Vec3 attachNrm = plant.IsEpiphyticOrElevated ? plant.AttachNormal : Microclimate.SampleTerrainNormal(plant.RootPosCm.X, plant.RootPosCm.Z);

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
            bool upright = ag.Species.UtilityClass == "flying_grazer_scavenger"
                || ag.Species.UtilityClass == "canopy_pruner_courier"
                || (ag.Species.UtilityClass == "aquatic_grazer_detritivore" && ag.Species.MeshId != "fauna_aquatic_crawler");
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
        for (int i = 0; i < Substrate.LitterTokens.Count && litCount < snap.Litter.Length; i++)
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
}
