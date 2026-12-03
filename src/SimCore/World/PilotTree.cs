using VivariumMk2.SimCore.Math;

namespace VivariumMk2.SimCore.World;

public sealed record PilotTreeDef(
    string Id,
    string Name,
    string Niche,
    float TrunkRadiusM,
    float TrunkHeightM,
    float CanopyRadiusM,
    float RootWidthM,
    float RootHeightM,
    float ShadeOpacity,
    float MoistureRetention,
    float LitterPerDay,
    Vec3 BarkColor,
    Vec3 FoliageColor);

public static class PilotTreeCatalog
{
    public static IReadOnlyList<PilotTreeDef> All { get; } =
    [
        new("bellow_bark_anchorwood", "Bellow-Bark Anchorwood", "Fluted buttress roots & spongy lenticel blisters channeling vertical drip-lines", 1.05f, 7.2f, 4.6f, 0.36f, 0.52f, 0.62f, 0.34f, 0.10f, new(0.32f, 0.25f, 0.19f), new(0.18f, 0.34f, 0.18f)),
        new("glass_pith_lantern_banyan", "Glass-Pith Lantern-Banyan", "Amber-resin pith seams & tangled stilt-roots straddling pools", 1.12f, 6.8f, 5.0f, 0.42f, 0.54f, 0.68f, 0.38f, 0.12f, new(0.46f, 0.43f, 0.38f), new(0.22f, 0.38f, 0.18f)),
        new("chalk_knuckle_ironbough", "Chalk-Knuckle Ironbough", "Porcelain-white burl knuckles, lacy high-light canopy & Ca-rich litter", 0.90f, 6.6f, 4.2f, 0.30f, 0.42f, 0.38f, 0.14f, 0.08f, new(0.76f, 0.75f, 0.70f), new(0.26f, 0.40f, 0.20f)),
        new("censer_pod_weeping_alder", "Censer-Pod Weeping Alder", "Drooping whip boughs hung with perforated mist-collecting seed censers", 0.88f, 7.4f, 4.3f, 0.34f, 0.44f, 0.78f, 0.44f, 0.11f, new(0.30f, 0.28f, 0.24f), new(0.22f, 0.36f, 0.22f)),
        new("spindle_flute_cloud_fig", "Spindle-Flute Cloud-Fig", "Organ-pipe trunk grooves funneling mist into miniature base cisterns", 1.18f, 7.0f, 4.8f, 0.38f, 0.62f, 0.82f, 0.42f, 0.13f, new(0.40f, 0.37f, 0.33f), new(0.15f, 0.33f, 0.16f)),
        new("copper_peel_shagbark", "Copper-Peel Shagbark", "Metallic-rust peeling bark ribbons trapping aerial humus & acidic litter", 0.96f, 8.0f, 4.4f, 0.26f, 0.38f, 0.52f, 0.20f, 0.14f, new(0.54f, 0.31f, 0.18f), new(0.20f, 0.34f, 0.20f)),
        new("gutter_frond_crown_palm", "Gutter-Frond Crown-Palm", "Ringed fibrous column & trough-shaped fronds creating waterfall splash hollows", 0.86f, 6.2f, 4.3f, 0.34f, 0.38f, 0.46f, 0.26f, 0.07f, new(0.38f, 0.33f, 0.23f), new(0.25f, 0.41f, 0.17f)),
    ];

    public static PilotTreeDef Find(string? id) =>
        All.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}

public readonly record struct PilotRootSample(Vec2 PosM, float GroundYM, float WidthM, float HeightM);

public sealed class PilotRootPath
{
    public IReadOnlyList<PilotRootSample> Samples { get; }
    public bool AlongSide { get; }
    public PilotRootPath(List<PilotRootSample> samples, bool alongSide)
    {
        Samples = samples;
        AlongSide = alongSide;
    }
}

/// <summary>
/// Monumental old-growth corner tree anchored at one of the 6 hex vertices.
/// </summary>
public sealed class PilotTreeState
{
    public PilotTreeDef Def { get; }
    public ulong Seed { get; }
    public int Corner { get; }
    public Vec2 AnchorM { get; }
    public float BaseHeightM { get; }
    public Vec2[] CutNormals { get; }
    public List<PilotRootPath> Roots { get; } = new(8);

    public PilotTreeState(PilotTreeDef def, int corner, ulong seed, HexDomain domain, Func<float, float, float> sampleHeightM)
    {
        Def = def;
        Seed = seed;
        Corner = ((corner % 6) + 6) % 6;
        AnchorM = domain.VerticesM[Corner];
        BaseHeightM = sampleHeightM(AnchorM.X, AnchorM.Y);
        CutNormals = [domain.EdgeNormals[(Corner + 5) % 6], domain.EdgeNormals[Corner]];

        var rng = new DeterministicRng(seed ^ 0x50177233UL);
        Vec2[] sideDirs =
        [
            (domain.VerticesM[(Corner + 5) % 6] - AnchorM).Normalized(),
            (domain.VerticesM[(Corner + 1) % 6] - AnchorM).Normalized()
        ];

        // 2 edge-hugging buttress root paths
        for (int side = 0; side < 2; side++)
        {
            var samples = new List<PilotRootSample>(17);
            float length = domain.RadiusM * 0.92f;
            var dir = sideDirs[side];
            var inward = new Vec2(-domain.EdgeNormals[side == 0 ? (Corner + 5) % 6 : Corner].X,
                                  -domain.EdgeNormals[side == 0 ? (Corner + 5) % 6 : Corner].Y);

            for (int k = 0; k <= 16; k++)
            {
                float t = k / 16f;
                var p = AnchorM + dir * (length * t) + inward * (0.28f * MathF.Sin(t * MathF.PI));
                float taper = 0.22f + 0.78f * MathF.Pow(1f - t, 0.72f);
                samples.Add(new PilotRootSample(p, sampleHeightM(p.X, p.Y), def.RootWidthM * taper, def.RootHeightM * taper));
            }
            Roots.Add(new PilotRootPath(samples, alongSide: true));
        }

        // 4 interior sprawling surface roots
        Vec2 toCenter = new Vec2(-AnchorM.X, -AnchorM.Y).Normalized();
        for (int r = 0; r < 4; r++)
        {
            var samples = new List<PilotRootSample>(15);
            float spread = (r - 1.5f) * 0.38f + rng.Range(-0.08f, 0.08f);
            float c = MathF.Cos(spread);
            float s = MathF.Sin(spread);
            Vec2 dir = new(toCenter.X * c - toCenter.Y * s, toCenter.X * s + toCenter.Y * c);
            float len = domain.RadiusM * rng.Range(0.75f, 1.15f);

            for (int k = 0; k <= 14; k++)
            {
                float t = k / 14f;
                float wiggle = 0.22f * MathF.Sin(t * 7.5f + r * 1.9f) * t;
                Vec2 perp = new(-dir.Y, dir.X);
                Vec2 p = AnchorM + dir * (len * t) + perp * wiggle;
                if (k >= 2 && !domain.ContainsM(p.X, p.Y, 0.05f)) break;
                float taper = 0.18f + 0.82f * MathF.Pow(1f - t, 0.75f);
                samples.Add(new PilotRootSample(p, sampleHeightM(p.X, p.Y), def.RootWidthM * 0.85f * taper, def.RootHeightM * 0.82f * taper));
            }
            if (samples.Count >= 3) Roots.Add(new PilotRootPath(samples, alongSide: false));
        }
    }

    public float CanopyShadeAt(float xM, float zM)
    {
        // Canopy center is slightly inward from the corner anchor
        Vec2 canopyCenter = AnchorM * 0.72f;
        float dx = xM - canopyCenter.X;
        float dz = zM - canopyCenter.Y;
        float dist = MathF.Sqrt(dx * dx + dz * dz);
        if (dist >= Def.CanopyRadiusM) return 0f;
        float t = 1f - dist / Def.CanopyRadiusM;
        return Def.ShadeOpacity * t * t;
    }

    public float MoistureEffectAt(float xM, float zM)
    {
        Vec2 canopyCenter = AnchorM * 0.72f;
        float dist = MathF.Sqrt((xM - canopyCenter.X) * (xM - canopyCenter.X) + (zM - canopyCenter.Y) * (zM - canopyCenter.Y));
        if (dist >= Def.CanopyRadiusM) return 0f;
        return Def.MoistureRetention * (1f - dist / Def.CanopyRadiusM) * 0.25f;
    }
}
