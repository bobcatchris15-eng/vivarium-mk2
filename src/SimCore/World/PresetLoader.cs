using System.Text.Json;
using System.Text.Json.Serialization;

namespace VivariumMk2.SimCore.World;

public sealed class TerrainFeatureDef
{
    [JsonPropertyName("type")] public string Type { get; set; } = "hill";
    [JsonPropertyName("x_cm")] public float XCm { get; set; }
    [JsonPropertyName("z_cm")] public float ZCm { get; set; }
    [JsonPropertyName("radius_cm")] public float RadiusCm { get; set; } = 8.0f;
    [JsonPropertyName("amount_cm")] public float AmountCm { get; set; } = 2.0f;
    [JsonPropertyName("bed_height_cm")] public float? BedHeightCm { get; set; }
    [JsonPropertyName("outline")] public string Outline { get; set; } = "round";
    [JsonPropertyName("sharp")] public bool Sharp { get; set; }
    [JsonPropertyName("x2_cm")] public float? X2Cm { get; set; }
    [JsonPropertyName("z2_cm")] public float? Z2Cm { get; set; }
    [JsonPropertyName("target_height_cm")] public float? TargetHeightCm { get; set; }
    [JsonPropertyName("steepness")] public float Steepness { get; set; } = 0.28f;
    [JsonPropertyName("points")] public float[][]? Points { get; set; }
}

public sealed class SpringDef
{
    [JsonPropertyName("x_cm")] public float XCm { get; set; }
    [JsonPropertyName("z_cm")] public float ZCm { get; set; }
    [JsonPropertyName("flow_rate")] public float FlowRate { get; set; } = 4.5f;
    [JsonPropertyName("radius_cm")] public float RadiusCm { get; set; } = 1.6f;
}

public sealed class PlacedRockDef
{
    [JsonPropertyName("style")] public string Style { get; set; } = "smooth_cobble";
    [JsonPropertyName("variant")] public int Variant { get; set; }
    [JsonPropertyName("x_cm")] public float XCm { get; set; }
    [JsonPropertyName("z_cm")] public float ZCm { get; set; }
    [JsonPropertyName("yaw_deg")] public float YawDeg { get; set; }
    [JsonPropertyName("scale")] public float Scale { get; set; } = 1.0f;
}

public sealed class BiomePresetDef
{
    [JsonPropertyName("preset_id")] public string PresetId { get; set; } = "default";
    [JsonPropertyName("name")] public string Name { get; set; } = "Streamside Hollow";
    [JsonPropertyName("seed")] public ulong Seed { get; set; } = 104928;
    [JsonPropertyName("world_diameter_m")] public float WorldDiameterM { get; set; } = 4.0f;
    [JsonPropertyName("enclosure_shape")] public string EnclosureShape { get; set; } = "square";
    [JsonPropertyName("base_height_cm")] public float BaseHeightCm { get; set; } = 8.5f;
    [JsonPropertyName("relief_cm")] public float ReliefCm { get; set; } = 1.6f;
    [JsonPropertyName("slope_x")] public float SlopeX { get; set; }
    [JsonPropertyName("slope_z")] public float SlopeZ { get; set; }
    [JsonPropertyName("rock_exposure")] public float RockExposure { get; set; } = 0.14f;
    [JsonPropertyName("water_level_cm")] public float WaterLevelCm { get; set; } = 4.6f;
    [JsonPropertyName("mist_frequency")] public float MistFrequency { get; set; } = 0.4f;
    [JsonPropertyName("temperature_base_c")] public float TemperatureBaseC { get; set; } = 20.0f;
    [JsonPropertyName("features")] public TerrainFeatureDef[] Features { get; set; } = [];
    [JsonPropertyName("springs")] public SpringDef[] Springs { get; set; } = [];
    [JsonPropertyName("heightmap_cm")] public float[]? HeightmapCm { get; set; }
    [JsonPropertyName("rocks")] public PlacedRockDef[]? Rocks { get; set; }
}

public sealed class PresetRegistry
{
    private readonly List<BiomePresetDef> _list;
    private readonly Dictionary<string, BiomePresetDef> _presets = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<BiomePresetDef> All => _list;

    private PresetRegistry(List<BiomePresetDef> list)
    {
        _list = list;
        foreach (var p in list) _presets[p.PresetId] = p;
    }

    public static PresetRegistry LoadFromDirectory(string presetsDir)
    {
        var list = new List<BiomePresetDef>(24);
        if (Directory.Exists(presetsDir))
        {
            foreach (string file in Directory.GetFiles(presetsDir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
            {
                var def = JsonSerializer.Deserialize<BiomePresetDef>(File.ReadAllText(file));
                if (def != null) list.Add(def);
            }
        }
        return new PresetRegistry(list);
    }

    public BiomePresetDef? TryGet(string id) => _presets.TryGetValue(id, out var p) ? p : null;

    public void Upsert(BiomePresetDef preset)
    {
        int existing = _list.FindIndex(p => string.Equals(p.PresetId, preset.PresetId, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
            _list[existing] = preset;
        else
            _list.Add(preset);
        _presets[preset.PresetId] = preset;
    }

    public string SavePresetToDirectory(string presetsDir, BiomePresetDef preset)
    {
        Directory.CreateDirectory(presetsDir);
        string path = Path.Combine(presetsDir, $"{preset.PresetId}.json");
        string json = JsonSerializer.Serialize(preset, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json + Environment.NewLine);
        Upsert(preset);
        return path;
    }
}
