using System.Text.Json;
using System.Text.Json.Serialization;

namespace VivariumMk2.SimCore.Schema;

public sealed class NicheEnvelopeDef
{
    [JsonPropertyName("par_light_range")] public float[] ParLightRange { get; set; } = [0f, 1f];
    [JsonPropertyName("moisture_range")] public float[] MoistureRange { get; set; } = [0f, 1f];
    [JsonPropertyName("hard_min_moisture")] public float HardMinMoisture { get; set; } = 0.08f;
    [JsonPropertyName("max_water_depth_cm")] public float MaxWaterDepthCm { get; set; } = 0.0f;
    [JsonPropertyName("min_suitability")] public float MinSuitability { get; set; } = 0.15f;
    [JsonPropertyName("temp_c_range")] public float[] TempCRange { get; set; } = [10f, 30f];
    [JsonPropertyName("substrate_affinity")] public string[] SubstrateAffinity { get; set; } = ["soil"];
    [JsonPropertyName("refuse_substrates")] public string[] RefuseSubstrates { get; set; } = [];
}

public sealed class MorphogenesisDef
{
    [JsonPropertyName("growth_mode")] public string GrowthMode { get; set; } = "fspm_vascular";
    [JsonPropertyName("max_rate_mm_per_day")] public float MaxRateMmPerDay { get; set; } = 3.0f;
    [JsonPropertyName("pipe_exponent")] public float PipeExponent { get; set; } = 2.2f;
    [JsonPropertyName("lignification_days")] public float LignificationDays { get; set; } = 10.0f;
    [JsonPropertyName("phototropism_weight")] public float PhototropismWeight { get; set; } = 0.5f;
    [JsonPropertyName("thigmotropism_weight")] public float ThigmotropismWeight { get; set; } = 0.2f;
    [JsonPropertyName("mineral_crust_rate")] public float MineralCrustRate { get; set; } = 0.0f;
    [JsonPropertyName("apical_dominance")] public float ApicalDominance { get; set; } = 0.6f;
    [JsonPropertyName("branch_probability")] public float BranchProbability { get; set; } = 0.35f;
    [JsonPropertyName("internode_length_cm")] public float InternodeLengthCm { get; set; } = 2.2f;
    [JsonPropertyName("light_compensation_point")] public float LightCompensationPoint { get; set; } = 0.1f;
    [JsonPropertyName("crowding_limit")] public float CrowdingLimit { get; set; } = 2.0f;
    [JsonPropertyName("spread_interval_days")] public float SpreadIntervalDays { get; set; } = 12.0f;
    [JsonPropertyName("spread_radius_cm")] public float SpreadRadiusCm { get; set; } = 12.0f;
    [JsonPropertyName("propagules_per_spread")] public int PropagulesPerSpread { get; set; } = 2;
}

public sealed class OrganArchetypeDef
{
    [JsonPropertyName("archetype_id")] public string ArchetypeId { get; set; } = "frond_ribbed_climber";
    [JsonPropertyName("archetype_mesh")] public string ArchetypeMesh { get; set; } = string.Empty;
    [JsonPropertyName("morph_stages")] public string[] MorphStages { get; set; } = [];
    [JsonPropertyName("lifespan_days")] public float LifespanDays { get; set; } = 45.0f;
    [JsonPropertyName("organ_scale_cm")] public float OrganScaleCm { get; set; } = 3.5f;
    [JsonPropertyName("litter_n_ratio")] public float LitterNRatio { get; set; } = 0.05f;
    [JsonPropertyName("litter_ca_ratio")] public float LitterCaRatio { get; set; } = 0.03f;
}

public sealed class OpticalLeafDef
{
    [JsonPropertyName("color")] public float[] Color { get; set; } = [0.20f, 0.40f, 0.15f];
    [JsonPropertyName("color2")] public float[] Color2 { get; set; } = [0.46f, 0.34f, 0.14f];
    [JsonPropertyName("color_variance")] public float ColorVariance { get; set; } = 0.07f;
    [JsonPropertyName("cab")] public float Cab { get; set; } = 45.0f;
    [JsonPropertyName("car")] public float Car { get; set; } = 9.0f;
    [JsonPropertyName("thickness_lamina_mm")] public float ThicknessLaminaMm { get; set; } = 0.18f;
    [JsonPropertyName("roughness_front")] public float RoughnessFront { get; set; } = 0.45f;
    [JsonPropertyName("roughness_wax")] public float RoughnessWax { get; set; } = 0.25f;
    [JsonPropertyName("clearcoat")] public float Clearcoat { get; set; } = 0.55f;
    [JsonPropertyName("trichome")] public float Trichome { get; set; } = 0.20f;
}

public sealed class TropismsDef
{
    [JsonPropertyName("phototropism")] public float Phototropism { get; set; } = 0.55f;
    [JsonPropertyName("crowd_avoidance")] public float CrowdAvoidance { get; set; } = 0.55f;
    [JsonPropertyName("hydrotropism")] public float Hydrotropism { get; set; } = 0.35f;
    [JsonPropertyName("nitrotropism")] public float Nitrotropism { get; set; } = 0.20f;
    [JsonPropertyName("gravitropism")] public float Gravitropism { get; set; } = 0.35f;
    [JsonPropertyName("thigmotropism")] public float Thigmotropism { get; set; } = 0.15f;
    [JsonPropertyName("thigmo_detect_cm")] public float ThigmoDetectCm { get; set; } = 3.5f;
    [JsonPropertyName("facultative_climber")] public bool FacultativeClimber { get; set; } = false;
    [JsonPropertyName("prostrate_when_unsupported")] public bool ProstrateWhenUnsupported { get; set; } = false;
}

public sealed class SpatialDef
{
    [JsonPropertyName("self_avoidance")] public float SelfAvoidance { get; set; } = 0.55f;
    [JsonPropertyName("neighbor_shyness")] public float NeighborShyness { get; set; } = 0.65f;
    [JsonPropertyName("avoid_layers")] public string[] AvoidLayers { get; set; } = ["Foliage"];
    [JsonPropertyName("climb_layers")] public string[] ClimbLayers { get; set; } = [];
    [JsonPropertyName("leaf_thickness_cm")] public float LeafThicknessCm { get; set; } = 0.35f;
    [JsonPropertyName("can_intertwine")] public bool CanIntertwine { get; set; } = true;

    [JsonIgnore] public Spatial.OccupancyLayer AvoidMask { get; set; } = Spatial.OccupancyLayer.Foliage;
    [JsonIgnore] public Spatial.OccupancyLayer ClimbMask { get; set; } = Spatial.OccupancyLayer.None;
}

public sealed class EconomyDef
{
    [JsonPropertyName("shade_strategy")] public string ShadeStrategy { get; set; } = "AvoidEtiolate";
    [JsonPropertyName("germination_cue")] public string GerminationCue { get; set; } = "Steady";
    [JsonPropertyName("light_compensation_point")] public float LightCompensationPoint { get; set; } = 0.10f;
    [JsonPropertyName("optimal_par")] public float OptimalPar { get; set; } = 0.55f;
    [JsonPropertyName("vpd_sensitivity")] public float VpdSensitivity { get; set; } = 0.45f;
    [JsonPropertyName("maintenance_exponent")] public float MaintenanceExponent { get; set; } = 1.12f;
    [JsonPropertyName("max_lifespan_days")] public float MaxLifespanDays { get; set; } = 180.0f;
    [JsonPropertyName("transplant_reserve_days")] public float TransplantReserveDays { get; set; } = 14.0f;
    [JsonPropertyName("root_radius_cm")] public float RootRadiusCm { get; set; } = 4.5f;
    [JsonPropertyName("nitrogen_uptake_rate")] public float NitrogenUptakeRate { get; set; } = 0.012f;
    [JsonPropertyName("nitrogen_fixation_rate")] public float NitrogenFixationRate { get; set; } = 0.0f;
    [JsonPropertyName("nitrogen_fix_cap")] public float NitrogenFixCap { get; set; } = 0.55f;
    [JsonPropertyName("min_germination_nitrogen")] public float MinGerminationNitrogen { get; set; } = 0.10f;
    [JsonPropertyName("max_germination_lad")] public float MaxGerminationLad { get; set; } = 0.85f;
    [JsonPropertyName("litter_fuel_affinity")] public float LitterFuelAffinity { get; set; } = 0.0f;
}

public sealed class FloraSpeciesDef
{
    [JsonPropertyName("species_id")] public string SpeciesId { get; set; } = string.Empty;
    [JsonPropertyName("habit")] public string Habit { get; set; } = "BranchingVascular";
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = string.Empty;
    [JsonPropertyName("archetype")] public string Archetype { get; set; } = "plant";
    [JsonPropertyName("placement_group")] public string PlacementGroup { get; set; } = "terrestrial";
    [JsonPropertyName("guild")] public string Guild { get; set; } = string.Empty;
    [JsonPropertyName("role")] public string Role { get; set; } = string.Empty;
    [JsonPropertyName("niche_envelope")] public NicheEnvelopeDef NicheEnvelope { get; set; } = new();
    [JsonPropertyName("morphogenesis")] public MorphogenesisDef Morphogenesis { get; set; } = new();
    [JsonPropertyName("organs")] public OrganArchetypeDef Organs { get; set; } = new();
    [JsonPropertyName("optical")] public OpticalLeafDef Optical { get; set; } = new();
    [JsonPropertyName("tropisms")] public TropismsDef Tropisms { get; set; } = new();
    [JsonPropertyName("spatial")] public SpatialDef Spatial { get; set; } = new();
    [JsonPropertyName("economy")] public EconomyDef Economy { get; set; } = new();

    [JsonIgnore] public int LutIndex { get; set; }
}

public sealed class FaunaSpeciesDef
{
    [JsonPropertyName("species_id")] public string SpeciesId { get; set; } = string.Empty;
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = string.Empty;
    [JsonPropertyName("order")] public string Order { get; set; } = "Malacostraca";
    [JsonPropertyName("niche_role")] public string NicheRole { get; set; } = string.Empty;
    [JsonPropertyName("medium")] public string Medium { get; set; } = "terrestrial";
    [JsonPropertyName("utility_class")] public string UtilityClass { get; set; } = string.Empty;
    [JsonPropertyName("locomotion")] public string Locomotion { get; set; } = "crawl";
    [JsonPropertyName("habitat_preference")] public string HabitatPreference { get; set; } = "dappled";
    [JsonPropertyName("archetype_mesh")] public string ArchetypeMesh { get; set; } = string.Empty;
    [JsonPropertyName("mesh_id")] public string MeshId { get; set; } = "fauna_shredder";
    [JsonPropertyName("color")] public float[] Color { get; set; } = [0.32f, 0.28f, 0.22f];
    [JsonPropertyName("body_scale_cm")] public float BodyScaleCm { get; set; } = 1.5f;
    [JsonPropertyName("speed_cm_per_sec")] public float SpeedCmPerSec { get; set; } = 0.6f;
    [JsonPropertyName("preferred_moisture")] public float[] PreferredMoisture { get; set; } = [0.4f, 0.9f];
    [JsonPropertyName("preferred_par")] public float[] PreferredPar { get; set; } = [0.0f, 0.6f];
    [JsonPropertyName("min_water_depth_cm")] public float MinWaterDepthCm { get; set; } = 0.0f;
    [JsonPropertyName("hunger_rate_per_day")] public float HungerRatePerDay { get; set; } = 0.3f;
    [JsonPropertyName("litter_shred_rate_per_day")] public float LitterShredRatePerDay { get; set; } = 0.3f;
    [JsonPropertyName("biofilm_graze_rate_per_day")] public float BiofilmGrazeRatePerDay { get; set; } = 0.0f;
    [JsonPropertyName("n_release_efficiency")] public float NReleaseEfficiency { get; set; } = 0.7f;
    [JsonPropertyName("aeration_boost")] public float AerationBoost { get; set; } = 0.0f;
    [JsonPropertyName("prune_rate_per_day")] public float PruneRatePerDay { get; set; } = 0.0f;
    [JsonPropertyName("spore_carry_capacity")] public int SporeCarryCapacity { get; set; } = 0;

    [JsonIgnore] public int MeshIndex { get; set; }
}

public sealed class SpeciesRegistry
{
    public static readonly string[] FaunaMeshNames =
    [
        "fauna_shredder",
        "fauna_burrower",
        "fauna_bark_grazer",
        "fauna_hopper",
        "fauna_aquatic_swimmer",
        "fauna_aquatic_crawler",
        "fauna_predator",
        "fauna_flier"
    ];

    private readonly Dictionary<string, FloraSpeciesDef> _flora = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FaunaSpeciesDef> _fauna = new(StringComparer.Ordinal);
    private readonly List<FloraSpeciesDef> _floraList = new(140);
    private readonly List<FaunaSpeciesDef> _faunaList = new(24);

    public IReadOnlyDictionary<string, FloraSpeciesDef> Flora => _flora;
    public IReadOnlyDictionary<string, FaunaSpeciesDef> Fauna => _fauna;
    public IReadOnlyList<FloraSpeciesDef> FloraList => _floraList;
    public IReadOnlyList<FaunaSpeciesDef> FaunaList => _faunaList;
    public OrganKitManifest Manifest { get; private set; } = new();

    public static Spatial.OccupancyLayer ParseLayerMask(string[] names)
    {
        Spatial.OccupancyLayer mask = Spatial.OccupancyLayer.None;
        foreach (string name in names)
        {
            if (Enum.TryParse<Spatial.OccupancyLayer>(name, ignoreCase: true, out var layer))
                mask |= layer;
        }
        return mask;
    }

    public static int ResolveFaunaMeshIndex(string meshId, string utilityClass)
    {
        for (int i = 0; i < FaunaMeshNames.Length; i++)
            if (string.Equals(FaunaMeshNames[i], meshId, StringComparison.OrdinalIgnoreCase))
                return i;

        return utilityClass switch
        {
            "soil_bioturbator" => 1,
            "canopy_pruner_courier" => 2,
            "aquatic_grazer_detritivore" => 4,
            "predator" or "aquatic_predator" => 6,
            "flying_grazer_scavenger" => 7,
            _ => 0
        };
    }

    public static SpeciesRegistry LoadFromDirectory(string speciesDir)
    {
        var reg = new SpeciesRegistry();
        if (!Directory.Exists(speciesDir))
            throw new DirectoryNotFoundException($"Species directory not found: {speciesDir}");

        string manifestPath = Path.Combine(Path.GetDirectoryName(speciesDir.TrimEnd('\\', '/')) ?? ".", "organ_kit_manifest.json");
        reg.Manifest = OrganKitManifest.LoadFromFile(manifestPath);

        var files = Directory.GetFiles(speciesDir, "*.json").OrderBy(f => f, StringComparer.Ordinal);
        foreach (string file in files)
        {
            string name = Path.GetFileName(file);
            string json = File.ReadAllText(file);
            if (name.StartsWith("flora_", StringComparison.OrdinalIgnoreCase))
            {
                var def = JsonSerializer.Deserialize<FloraSpeciesDef>(json)
                    ?? throw new InvalidDataException($"Invalid flora JSON: {file}");
                if (def.Morphogenesis.GrowthMode == "surface_colony" || def.Archetype is "moss" or "lichen")
                    def.PlacementGroup = "moss_lichen";
                else if (def.Archetype == "fungus" || def.Economy.LitterFuelAffinity > 0f)
                    def.PlacementGroup = "decomposer";
                else if (string.IsNullOrWhiteSpace(def.PlacementGroup))
                    def.PlacementGroup = "terrestrial";
                def.LutIndex = reg._floraList.Count;
                def.Spatial.AvoidMask = ParseLayerMask(def.Spatial.AvoidLayers);
                def.Spatial.ClimbMask = ParseLayerMask(def.Spatial.ClimbLayers);
                ApplyGuildLifecycleDefaults(def, hasExplicitEconomy: json.Contains("\"economy\"", StringComparison.Ordinal));
                reg._flora[def.SpeciesId] = def;
                reg._floraList.Add(def);
            }
            else if (name.StartsWith("fauna_", StringComparison.OrdinalIgnoreCase))
            {
                var def = JsonSerializer.Deserialize<FaunaSpeciesDef>(json)
                    ?? throw new InvalidDataException($"Invalid fauna JSON: {file}");
                def.MeshIndex = ResolveFaunaMeshIndex(def.MeshId, def.UtilityClass);
                reg._fauna[def.SpeciesId] = def;
                reg._faunaList.Add(def);
            }
        }
        return reg;
    }

    public FloraSpeciesDef GetFlora(string id) => _flora[id];
    public FaunaSpeciesDef GetFauna(string id) => _fauna[id];

    private static float StableSpeciesHash01(string speciesId)
    {
        uint h = 2166136261u;
        for (int i = 0; i < speciesId.Length; i++)
        {
            h ^= speciesId[i];
            h *= 16777619u;
        }
        return (h & 0xFFFFu) / 65535f;
    }

    private static float LerpRange(float min, float max, float t) => min + (max - min) * t;

    private static void ApplyGuildLifecycleDefaults(FloraSpeciesDef def, bool hasExplicitEconomy)
    {
        float u = StableSpeciesHash01(def.SpeciesId);
        float u2 = StableSpeciesHash01(def.SpeciesId + "_b");
        var ec = def.Economy;
        var mo = def.Morphogenesis;

        if (!hasExplicitEconomy)
        {
            string g = def.Guild;
            bool isFungus = def.Archetype == "fungus" || def.Habit == "FruitingMycelium" || g.Contains("fungus", StringComparison.Ordinal);

            if (isFungus)
            {
                ec.MaxLifespanDays = LerpRange(55f, 95f, u);
                def.Organs.LifespanDays = LerpRange(30f, 55f, u2);
                ec.LitterFuelAffinity = 0.75f;
                ec.MinGerminationNitrogen = 0.0f;
                ec.MaxGerminationLad = 1.40f;
                mo.SpreadIntervalDays = LerpRange(6f, 10f, u2);
                mo.SpreadRadiusCm = LerpRange(14f, 22f, u);
            }
            else if (g is "groundcover_herb" or "groundcover_creeper" or "groundcover_riparian" or "understory_forb" or "microcanopy_forb" or "aquatic_floating")
            {
                ec.MaxLifespanDays = LerpRange(95f, 155f, u);
                def.Organs.LifespanDays = LerpRange(42f, 68f, u2);
                ec.MinGerminationNitrogen = LerpRange(0.05f, 0.08f, u);
                ec.MaxGerminationLad = 1.05f;
                mo.SpreadIntervalDays = LerpRange(8f, 13f, u2);
                mo.SpreadRadiusCm = LerpRange(11f, 16f, u);
            }
            else if (g is "groundcover_carpet" or "groundcover_turf" or "groundcover_rush" or "groundcover_sedge"
                or "groundcover_fern_mat" or "groundcover_moss_mat" or "microcanopy_fern" or "microcanopy_sedge"
                or "understory_reed" or "aquatic_flowing" or "aquatic_standing" or "aquatic_submerged")
            {
                ec.MaxLifespanDays = LerpRange(160f, 255f, u);
                def.Organs.LifespanDays = LerpRange(58f, 95f, u2);
                ec.MinGerminationNitrogen = LerpRange(0.05f, 0.09f, u);
                bool shadeTolerant = g.Contains("fern", StringComparison.Ordinal) || g.Contains("mat", StringComparison.Ordinal) || g == "groundcover_carpet";
                ec.MaxGerminationLad = shadeTolerant ? 1.25f : 1.15f;
                mo.SpreadIntervalDays = LerpRange(10f, 16f, u2);
                mo.SpreadRadiusCm = g.StartsWith("aquatic_", StringComparison.Ordinal)
                    ? LerpRange(15f, 22f, u)
                    : LerpRange(11f, 17f, u);
            }
            else if (g is "groundcover_succulent" or "microcanopy_succulent" or "liana"
                || g.StartsWith("epiphyte_", StringComparison.Ordinal)
                || g.StartsWith("bryophyte_", StringComparison.Ordinal))
            {
                ec.MaxLifespanDays = LerpRange(210f, 330f, u);
                def.Organs.LifespanDays = LerpRange(75f, 125f, u2);
                ec.MinGerminationNitrogen = LerpRange(0.04f, 0.08f, u);
                ec.MaxGerminationLad = 1.10f;
                mo.SpreadIntervalDays = LerpRange(12f, 19f, u2);
                mo.SpreadRadiusCm = LerpRange(12f, 18f, u);
            }
            else if (g is "understory_shrub" or "microcanopy_shrub" or "riparian_shrub" or "groundcover_woody_mat" or "microcanopy_cycad")
            {
                bool isPioneerShrub = def.SpeciesId is "bladder_gourd_shrub" or "hump_leaf_bramble" or "sponge_gall_elderbrush";
                ec.MaxLifespanDays = isPioneerShrub ? LerpRange(185f, 225f, u) : LerpRange(270f, 410f, u);
                def.Organs.LifespanDays = LerpRange(75f, 115f, u2);
                ec.TransplantReserveDays = LerpRange(12f, 15f, u);
                ec.MinGerminationNitrogen = LerpRange(0.08f, 0.12f, u);
                ec.MaxGerminationLad = 0.95f;
                mo.SpreadIntervalDays = LerpRange(14f, 22f, u2);
                mo.SpreadRadiusCm = LerpRange(12f, 18f, u);
            }
            else
            {
                ec.MaxLifespanDays = LerpRange(150f, 240f, u);
                def.Organs.LifespanDays = LerpRange(55f, 95f, u2);
                ec.MinGerminationNitrogen = LerpRange(0.06f, 0.10f, u);
                ec.MaxGerminationLad = 1.05f;
                mo.SpreadIntervalDays = LerpRange(10f, 16f, u2);
                mo.SpreadRadiusCm = LerpRange(11f, 17f, u);
            }
        }
        else
        {
            def.Organs.LifespanDays = System.Math.Max(45f, MathF.Min(def.Organs.LifespanDays, ec.MaxLifespanDays * 0.55f));
        }

        if (def.SpeciesId is "jade_shamrock_sorrel_mat" or "peat_wing_myrtle" or "fen_pearl_cranberry_weave" or "copper_rim_pennywort_mat" or "silt_cress_creeper")
        {
            ec.NitrogenFixationRate = 0.028f;
            ec.NitrogenFixCap = 0.55f;
            ec.MinGerminationNitrogen = 0.03f;
        }
    }
}
