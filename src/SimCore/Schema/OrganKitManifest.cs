using System.Text.Json;
using System.Text.Json.Serialization;

namespace VivariumMk2.SimCore.Schema;

public sealed class OrganKitManifestEntry
{
    [JsonPropertyName("species_id")] public string SpeciesId { get; set; } = string.Empty;
    [JsonPropertyName("growth_arch")] public string GrowthArch { get; set; } = "BushyShrub";
    [JsonPropertyName("emit_stems")] public bool EmitStems { get; set; } = true;
    [JsonPropertyName("basal_stems")] public int BasalStems { get; set; } = 3;
    [JsonPropertyName("branch_angle_deg")] public float BranchAngleDeg { get; set; } = 36f;
    [JsonPropertyName("stem_gnarl")] public float StemGnarl { get; set; } = 0.25f;
    [JsonPropertyName("stem_radius_m")] public float StemRadiusM { get; set; } = 0.012f;
    [JsonPropertyName("target_height_m")] public float TargetHeightM { get; set; } = 0.65f;
    [JsonPropertyName("max_organs")] public int MaxOrgans { get; set; } = 0;
    [JsonPropertyName("organ_pitch_min_deg")] public float OrganPitchMinDeg { get; set; } = 12f;
    [JsonPropertyName("organ_pitch_max_deg")] public float OrganPitchMaxDeg { get; set; } = 42f;
    [JsonPropertyName("spread_radius_m")] public float SpreadRadiusM { get; set; } = 0.24f;
    [JsonPropertyName("crown_attach_y_m")] public float CrownAttachYM { get; set; } = 0.03f;
    [JsonPropertyName("crown_radius_m")] public float CrownRadiusM { get; set; } = 0.03f;
    [JsonPropertyName("leaf_length_m")] public float LeafLengthM { get; set; } = 0.12f;
    [JsonPropertyName("leaf_width_m")] public float LeafWidthM { get; set; } = 0.05f;
    [JsonPropertyName("organ_height_m")] public float OrganHeightM { get; set; } = 0.04f;
    [JsonPropertyName("organ_radius_m")] public float OrganRadiusM { get; set; } = 0.02f;
    [JsonPropertyName("canopy_radius_m")] public float CanopyRadiusM { get; set; } = 0.14f;
    [JsonPropertyName("has_leaves")] public bool HasLeaves { get; set; } = true;
    [JsonPropertyName("leaf_axis")] public string LeafAxis { get; set; } = "-Z";
    [JsonPropertyName("organ_axis")] public string OrganAxis { get; set; } = "+Y";
    [JsonPropertyName("use_alpha_scissor")] public bool UseAlphaScissor { get; set; }
    [JsonPropertyName("stem_color")] public float[] StemColor { get; set; } = [0.34f, 0.24f, 0.16f];
    [JsonPropertyName("stem_woodiness")] public float StemWoodiness { get; set; } = 0.65f;
    [JsonPropertyName("blueprint_parts")] public List<OrganBlueprintPart> BlueprintParts { get; set; } = new();
}

public sealed class OrganBlueprintPart
{
    [JsonPropertyName("slot")] public string Slot { get; set; } = string.Empty;
    [JsonPropertyName("kind")] public string Kind { get; set; } = "Leaf";
    [JsonPropertyName("parent_idx")] public int ParentIdx { get; set; } = -1;
    [JsonPropertyName("local_pos_m")] public float[] LocalPosM { get; set; } = [0f, 0f, 0f];
    [JsonPropertyName("center_offset_m")] public float[] CenterOffsetM { get; set; } = [0f, 0f, 0f];
    [JsonPropertyName("radius_m")] public float RadiusM { get; set; } = 0.05f;
    [JsonPropertyName("min_maturity")] public float MinMaturity { get; set; }
    [JsonPropertyName("is_juvenile")] public bool IsJuvenile { get; set; }
}

public sealed class OrganKitManifest
{
    public static readonly OrganKitManifestEntry DefaultEntry = new();
    public Dictionary<string, OrganKitManifestEntry> Entries { get; } = new(StringComparer.Ordinal);

    public OrganKitManifestEntry GetOrDefault(string speciesId) =>
        Entries.TryGetValue(speciesId, out var e) ? e : DefaultEntry;

    public static OrganKitManifest LoadFromFile(string path)
    {
        var manifest = new OrganKitManifest();
        if (!File.Exists(path)) return manifest;
        var raw = JsonSerializer.Deserialize<Dictionary<string, OrganKitManifestEntry>>(File.ReadAllText(path));
        if (raw == null) return manifest;
        foreach (var kv in raw)
            manifest.Entries[kv.Key] = kv.Value;
        return manifest;
    }
}
