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

public sealed class FloraSpeciesDef
{
    [JsonPropertyName("species_id")] public string SpeciesId { get; set; } = string.Empty;
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = string.Empty;
    [JsonPropertyName("archetype")] public string Archetype { get; set; } = "plant";
    [JsonPropertyName("placement_group")] public string PlacementGroup { get; set; } = "terrestrial";
    [JsonPropertyName("guild")] public string Guild { get; set; } = string.Empty;
    [JsonPropertyName("role")] public string Role { get; set; } = string.Empty;
    [JsonPropertyName("niche_envelope")] public NicheEnvelopeDef NicheEnvelope { get; set; } = new();
    [JsonPropertyName("morphogenesis")] public MorphogenesisDef Morphogenesis { get; set; } = new();
    [JsonPropertyName("organs")] public OrganArchetypeDef Organs { get; set; } = new();
    [JsonPropertyName("optical")] public OpticalLeafDef Optical { get; set; } = new();

    [JsonIgnore] public int LutIndex { get; set; }
    [JsonIgnore] public int OrganFamilyIndex { get; set; }
}

public sealed class FaunaSpeciesDef
{
    [JsonPropertyName("species_id")] public string SpeciesId { get; set; } = string.Empty;
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = string.Empty;
    [JsonPropertyName("medium")] public string Medium { get; set; } = "terrestrial";
    [JsonPropertyName("utility_class")] public string UtilityClass { get; set; } = string.Empty;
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
    [JsonPropertyName("n_release_efficiency")] public float NReleaseEfficiency { get; set; } = 0.7f;
    [JsonPropertyName("aeration_boost")] public float AerationBoost { get; set; } = 0.0f;
    [JsonPropertyName("prune_rate_per_day")] public float PruneRatePerDay { get; set; } = 0.0f;
    [JsonPropertyName("spore_carry_capacity")] public int SporeCarryCapacity { get; set; } = 0;

    [JsonIgnore] public int MeshIndex { get; set; }
}

public sealed class SpeciesRegistry
{
    public static readonly string[] OrganFamilyNames =
    [
        "frond_ribbed_climber",
        "frond_bipinnate_fern",
        "blade_strap_sedge",
        "rosette_cup_succulent",
        "canopy_broadleaf_simple",
        "canopy_needle_tuft",
        "aquatic_submerged_ribbon",
        "aquatic_floating_pad",
        "forb_bell_inflorescence",
        "moss_cushion_feathery",
        "moss_trailing_weft",
        "lichen_blister_rosette",
        "lichen_fruticose_antler",
        "lichen_crustose_patch",
        "fungus_pitcher_urn",
        "fungus_shelf_bracket",
        "fungus_cap_parasol",
        "fungus_coral_club"
    ];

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

    public static int ResolveOrganFamilyIndex(string archetypeId)
    {
        for (int i = 0; i < OrganFamilyNames.Length; i++)
            if (string.Equals(OrganFamilyNames[i], archetypeId, StringComparison.OrdinalIgnoreCase))
                return i;

        return archetypeId switch
        {
            "resin_strangler_frond" => 0,
            "pitcher_fungus_urn" => 14,
            "drip_moss_tuft" => 9,
            "bladder_lichen_blister" => 11,
            _ => 0
        };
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
            "predator" => 6,
            "flying_grazer_scavenger" => 7,
            _ => 0
        };
    }

    public static SpeciesRegistry LoadFromDirectory(string speciesDir)
    {
        var reg = new SpeciesRegistry();
        if (!Directory.Exists(speciesDir))
            throw new DirectoryNotFoundException($"Species directory not found: {speciesDir}");

        var files = Directory.GetFiles(speciesDir, "*.json").OrderBy(f => f, StringComparer.Ordinal);
        foreach (string file in files)
        {
            string name = Path.GetFileName(file);
            string json = File.ReadAllText(file);
            if (name.StartsWith("flora_", StringComparison.OrdinalIgnoreCase))
            {
                var def = JsonSerializer.Deserialize<FloraSpeciesDef>(json)
                    ?? throw new InvalidDataException($"Invalid flora JSON: {file}");
                if (def.SpeciesId is "calcifying_drip_moss" or "turgor_bladder_lichen" or "glass_bead_mist_lichen" or "rust_comb_bark_moss" || def.Morphogenesis.GrowthMode == "surface_colony")
                    def.PlacementGroup = "moss_lichen";
                else if (def.SpeciesId is "pulsing_mycelial_vein_slime" or "pitcher_cowl_fungus" || def.Morphogenesis.GrowthMode == "physarum_network")
                    def.PlacementGroup = "decomposer";
                else if (string.IsNullOrWhiteSpace(def.PlacementGroup))
                    def.PlacementGroup = "terrestrial";
                def.LutIndex = reg._floraList.Count;
                def.OrganFamilyIndex = ResolveOrganFamilyIndex(def.Organs.ArchetypeId);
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
}
