using System.Text.Json;
using System.Text.Json.Serialization;
using VivariumMk2.SimCore.Math;

namespace VivariumMk2.SimCore.Layout;

public sealed class DimensionsCmDef
{
    [JsonPropertyName("width")] public float Width { get; set; } = 60.0f;
    [JsonPropertyName("depth")] public float Depth { get; set; } = 60.0f;
    [JsonPropertyName("height")] public float Height { get; set; } = 45.0f;
}

public sealed class GridDimsDef
{
    [JsonPropertyName("nx")] public int Nx { get; set; } = 64;
    [JsonPropertyName("ny")] public int Ny { get; set; } = 16;
    [JsonPropertyName("nz")] public int Nz { get; set; } = 64;
}

public sealed class GrowLightDef
{
    [JsonPropertyName("center_cm")] public float[] CenterCm { get; set; } = [30f, 42f, 30f];
    [JsonPropertyName("half_extents_cm")] public float[] HalfExtentsCm { get; set; } = [28f, 28f];
}

public sealed class DriftwoodArchDef
{
    [JsonPropertyName("control_points_cm")] public float[][] ControlPointsCm { get; set; } = [];
    [JsonPropertyName("base_radius_cm")] public float BaseRadiusCm { get; set; } = 3.8f;
    [JsonPropertyName("tip_radius_cm")] public float TipRadiusCm { get; set; } = 2.1f;
}

public sealed class RiverStoneDef
{
    [JsonPropertyName("center_cm")] public float[] CenterCm { get; set; } = [0f, 0f, 0f];
    [JsonPropertyName("radius_cm")] public float RadiusCm { get; set; } = 3.0f;
    [JsonPropertyName("flatten_y")] public float FlattenY { get; set; } = 0.6f;
}

public sealed class VivariumLayout
{
    [JsonPropertyName("dimensions_cm")] public DimensionsCmDef DimensionsCm { get; set; } = new();
    [JsonPropertyName("grid")] public GridDimsDef Grid { get; set; } = new();
    [JsonPropertyName("grow_light")] public GrowLightDef GrowLight { get; set; } = new();
    [JsonPropertyName("driftwood_arch")] public DriftwoodArchDef DriftwoodArch { get; set; } = new();
    [JsonPropertyName("river_stones")] public RiverStoneDef[] RiverStones { get; set; } = [];

    public static VivariumLayout LoadFromFile(string path)
    {
        string json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<VivariumLayout>(json)
            ?? throw new InvalidDataException($"Invalid layout JSON: {path}");
    }

    public static VivariumLayout CreateDefault() => new()
    {
        DriftwoodArch = new DriftwoodArchDef
        {
            ControlPointsCm =
            [
                [10f, 7.5f, 44f],
                [19f, 18f, 35f],
                [30f, 26f, 27f],
                [41f, 22f, 20f],
                [50f, 8.5f, 13f]
            ]
        },
        RiverStones =
        [
            new RiverStoneDef { CenterCm = [18f, 5.2f, 22f], RadiusCm = 3.6f, FlattenY = 0.62f },
            new RiverStoneDef { CenterCm = [28f, 4.6f, 26f], RadiusCm = 2.9f, FlattenY = 0.58f },
            new RiverStoneDef { CenterCm = [38f, 4.9f, 32f], RadiusCm = 3.3f, FlattenY = 0.60f },
            new RiverStoneDef { CenterCm = [45f, 5.4f, 39f], RadiusCm = 4.1f, FlattenY = 0.65f },
            new RiverStoneDef { CenterCm = [22f, 5.8f, 16f], RadiusCm = 2.5f, FlattenY = 0.68f }
        ]
    };

    /// <summary>
    /// Shared analytical terrain heightfield (in cm) used identically by SimCore and Blender hardscape export.
    /// Carves a 5-8 cm deep meandering creek channel and basin across the 60x60 cm floor.
    /// </summary>
    public static float EvaluateTerrainHeightCm(float xCm, float zCm)
    {
        float u = xCm / 60.0f;
        float v = zCm / 60.0f;

        // Gentle humus mounding on the back-left and front-right banks
        float baseHumus = 9.2f
            + 2.4f * MathF.Sin(u * 2.4f + 0.4f) * MathF.Cos(v * 2.1f - 0.3f)
            + 1.3f * MathF.Exp(-((u - 0.18f) * (u - 0.18f) + (v - 0.78f) * (v - 0.78f)) * 12.0f) * 3.5f
            + 1.1f * MathF.Exp(-((u - 0.82f) * (u - 0.82f) + (v - 0.22f) * (v - 0.22f)) * 10.0f) * 3.0f;

        // Meandering creek centerline: z_creek(u) runs diagonally from (0, 14cm) toward (60, 48cm) with a central pool
        float creekZ = 14.0f + 32.0f * u + 5.5f * MathF.Sin(u * 5.2f);
        float distCreek = MathF.Abs(zCm - creekZ);
        float creekCarve = 6.2f * MathF.Exp(-(distCreek * distCreek) / (2.0f * 5.8f * 5.8f));

        // Central shallow pool hollow (~6.5 cm deep)
        float dxPool = xCm - 33.0f;
        float dzPool = zCm - 32.0f;
        float poolCarve = 3.2f * MathF.Exp(-(dxPool * dxPool + dzPool * dzPool) / (2.0f * 7.5f * 7.5f));

        return System.Math.Clamp(baseHumus - creekCarve - poolCarve, 2.2f, 16.5f);
    }

    /// <summary>
    /// Evaluates signed distance (in cm) to the driftwood arch & river stones.
    /// Negative values are inside solid hardscape.
    /// </summary>
    public float EvaluateHardscapeSdfCm(Vec3 p, out Vec3 normal)
    {
        float minD = 1e6f;
        Vec3 bestVec = Vec3.Up;

        var pts = DriftwoodArch.ControlPointsCm;
        for (int i = 0; i < pts.Length - 1; i++)
        {
            var a = new Vec3(pts[i][0], pts[i][1], pts[i][2]);
            var b = new Vec3(pts[i + 1][0], pts[i + 1][1], pts[i + 1][2]);
            float t0 = (float)i / System.Math.Max(1, pts.Length - 1);
            float t1 = (float)(i + 1) / System.Math.Max(1, pts.Length - 1);

            Vec3 ab = b - a;
            float abLenSq = ab.LengthSquared();
            float segT = abLenSq > 1e-6f ? System.Math.Clamp(Vec3.Dot(p - a, ab) / abLenSq, 0f, 1f) : 0f;
            Vec3 closest = a + ab * segT;
            float t = t0 + (t1 - t0) * segT;
            float radius = DriftwoodArch.BaseRadiusCm + (DriftwoodArch.TipRadiusCm - DriftwoodArch.BaseRadiusCm) * t;

            Vec3 diff = p - closest;
            float d = diff.Length() - radius;
            if (d < minD)
            {
                minD = d;
                bestVec = diff.LengthSquared() > 1e-6f ? diff.Normalized() : Vec3.Up;
            }
        }

        foreach (var stone in RiverStones)
        {
            var c = new Vec3(stone.CenterCm[0], stone.CenterCm[1], stone.CenterCm[2]);
            Vec3 q = new Vec3(p.X - c.X, (p.Y - c.Y) / System.Math.Max(0.2f, stone.FlattenY), p.Z - c.Z);
            float d = (q.Length() - stone.RadiusCm) * stone.FlattenY;
            if (d < minD)
            {
                minD = d;
                bestVec = q.LengthSquared() > 1e-6f ? q.Normalized() : Vec3.Up;
            }
        }

        normal = bestVec;
        return minD;
    }
}
