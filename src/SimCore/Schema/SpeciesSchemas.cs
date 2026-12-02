using System.Text.Json;
using System.Text.Json.Serialization;

namespace VivariumMk2.SimCore.Schema;

public sealed class NicheEnvelopeDef
{
    [JsonPropertyName("par_light_range")]
    public float[] ParLightRange { get; set; } = [0f, 1f];

    [JsonPropertyName("moisture_range")]
    public float[] MoistureRange { get; set; } = [0f, 1f];

    [JsonPropertyName("temp_c_range")]
    public float[] TempCRange { get; set; } = [15f, 26f];

    [JsonPropertyName("substrate_affinity")]
    public string[] SubstrateAffinity { get; set; } = [];
}

public sealed class MorphogenesisDef
{
    [JsonPropertyName("growth_mode")]
    public string GrowthMode { get; set; } = "fspm_vascular";

    [JsonPropertyName("max_rate_mm_per_day")]
    public float MaxRateMmPerDay { get; set; } = 3.0f;

    [JsonPropertyName("pipe_exponent")]
    public float PipeExponent { get; set; } = 2.2f;

    [JsonPropertyName("lignification_days")]
    public float LignificationDays { get; set; } = 10.0f;

    [JsonPropertyName("phototropism_weight")]
    public float PhototropismWeight { get; set; } = 0.5f;

    [JsonPropertyName("thigmotropism_weight")]
    public float ThigmotropismWeight { get; set; } = 0.2f;

    [JsonPropertyName("mineral_crust_rate")]
    public float MineralCrustRate { get; set; } = 0.0f;

    [JsonPropertyName("apical_dominance")]
    public float ApicalDominance { get; set; } = 0.6f;

    [JsonPropertyName("branch_probability")]
    public float BranchProbability { get; set; } = 0.35f;

    [JsonPropertyName("internode_length_cm")]
    public float InternodeLengthCm { get; set; } = 2.2f;

    [JsonPropertyName("light_compensation_point")]
    public float LightCompensationPoint { get; set; } = 0.1f;
}

public sealed class OrganArchetypeDef
{
    [JsonPropertyName("archetype_id")]
    public string ArchetypeId { get; set; } = string.Empty;

    [JsonPropertyName("archetype_mesh")]
    public string ArchetypeMesh { get; set; } = string.Empty;

    [JsonPropertyName("morph_stages")]
    public string[] MorphStages { get; set; } = [];

    [JsonPropertyName("lifespan_days")]
    public float LifespanDays { get; set; } = 30.0f;

    [JsonPropertyName("organ_scale_cm")]
    public float OrganScaleCm { get; set; } = 3.0f;

    [JsonPropertyName("litter_n_ratio")]
    public float LitterNRatio { get; set; } = 0.05f;

    [JsonPropertyName("litter_ca_ratio")]
    public float LitterCaRatio { get; set; } = 0.03f;
}

public sealed class FloraSpeciesDef
{
    [JsonPropertyName("species_id")]
    public string SpeciesId { get; set; } = string.Empty;

    [JsonPropertyName("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("guild")]
    public string Guild { get; set; } = string.Empty;

    [JsonPropertyName("niche_envelope")]
    public NicheEnvelopeDef NicheEnvelope { get; set; } = new();

    [JsonPropertyName("morphogenesis")]
    public MorphogenesisDef Morphogenesis { get; set; } = new();

    [JsonPropertyName("organs")]
    public OrganArchetypeDef Organs { get; set; } = new();
}

public sealed class FaunaSpeciesDef
{
    [JsonPropertyName("species_id")]
    public string SpeciesId { get; set; } = string.Empty;

    [JsonPropertyName("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("utility_class")]
    public string UtilityClass { get; set; } = string.Empty;

    [JsonPropertyName("archetype_mesh")]
    public string ArchetypeMesh { get; set; } = string.Empty;

    [JsonPropertyName("body_scale_cm")]
    public float BodyScaleCm { get; set; } = 1.5f;

    [JsonPropertyName("speed_cm_per_sec")]
    public float SpeedCmPerSec { get; set; } = 0.6f;

    [JsonPropertyName("preferred_moisture")]
    public float[] PreferredMoisture { get; set; } = [0.4f, 0.9f];

    [JsonPropertyName("preferred_par")]
    public float[] PreferredPar { get; set; } = [0.0f, 0.6f];

    [JsonPropertyName("hunger_rate_per_day")]
    public float HungerRatePerDay { get; set; } = 0.3f;

    [JsonPropertyName("litter_shred_rate_per_day")]
    public float LitterShredRatePerDay { get; set; } = 0.3f;

    [JsonPropertyName("n_release_efficiency")]
    public float NReleaseEfficiency { get; set; } = 0.7f;

    [JsonPropertyName("aeration_boost")]
    public float AerationBoost { get; set; } = 0.0f;

    [JsonPropertyName("prune_rate_per_day")]
    public float PruneRatePerDay { get; set; } = 0.0f;

    [JsonPropertyName("spore_carry_capacity")]
    public int SporeCarryCapacity { get; set; } = 0;
}

public sealed class SpeciesRegistry
{
    private readonly Dictionary<string, FloraSpeciesDef> _flora = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FaunaSpeciesDef> _fauna = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, FloraSpeciesDef> Flora => _flora;
    public IReadOnlyDictionary<string, FaunaSpeciesDef> Fauna => _fauna;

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
                reg._flora[def.SpeciesId] = def;
            }
            else if (name.StartsWith("fauna_", StringComparison.OrdinalIgnoreCase))
            {
                var def = JsonSerializer.Deserialize<FaunaSpeciesDef>(json)
                    ?? throw new InvalidDataException($"Invalid fauna JSON: {file}");
                reg._fauna[def.SpeciesId] = def;
            }
        }
        return reg;
    }

    public FloraSpeciesDef GetFlora(string id) => _flora[id];
    public FaunaSpeciesDef GetFauna(string id) => _fauna[id];
}
