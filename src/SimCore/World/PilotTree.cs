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
        new("bellow_bark_anchorwood", "Bellow-Bark Anchorwood", "Fluted buttress roots & spongy lenticel blisters channeling vertical drip-lines", 0.92f, 7.2f, 4.6f, 0.22f, 0.30f, 0.62f, 0.34f, 0.10f, new(0.32f, 0.25f, 0.19f), new(0.18f, 0.34f, 0.18f)),
        new("glass_pith_lantern_banyan", "Glass-Pith Lantern-Banyan", "Amber-resin pith seams & tangled stilt-roots straddling pools", 0.96f, 6.8f, 5.0f, 0.24f, 0.32f, 0.68f, 0.38f, 0.12f, new(0.46f, 0.43f, 0.38f), new(0.22f, 0.38f, 0.18f)),
        new("chalk_knuckle_ironbough", "Chalk-Knuckle Ironbough", "Porcelain-white burl knuckles, lacy high-light canopy & Ca-rich litter", 0.80f, 6.6f, 4.2f, 0.19f, 0.26f, 0.38f, 0.14f, 0.08f, new(0.76f, 0.75f, 0.70f), new(0.26f, 0.40f, 0.20f)),
        new("censer_pod_weeping_alder", "Censer-Pod Weeping Alder", "Drooping whip boughs hung with perforated mist-collecting seed censers", 0.78f, 7.4f, 4.3f, 0.21f, 0.28f, 0.78f, 0.44f, 0.11f, new(0.30f, 0.28f, 0.24f), new(0.22f, 0.36f, 0.22f)),
        new("spindle_flute_cloud_fig", "Spindle-Flute Cloud-Fig", "Organ-pipe trunk grooves funneling mist into miniature base cisterns", 1.00f, 7.0f, 4.8f, 0.23f, 0.34f, 0.82f, 0.42f, 0.13f, new(0.40f, 0.37f, 0.33f), new(0.15f, 0.33f, 0.16f)),
        new("copper_peel_shagbark", "Copper-Peel Shagbark", "Metallic-rust peeling bark ribbons trapping aerial humus & acidic litter", 0.84f, 8.0f, 4.4f, 0.18f, 0.24f, 0.52f, 0.20f, 0.14f, new(0.54f, 0.31f, 0.18f), new(0.20f, 0.34f, 0.20f)),
        new("gutter_frond_crown_palm", "Gutter-Frond Crown-Palm", "Ringed fibrous column & trough-shaped fronds creating waterfall splash hollows", 0.76f, 6.2f, 4.3f, 0.21f, 0.24f, 0.46f, 0.26f, 0.07f, new(0.38f, 0.33f, 0.23f), new(0.25f, 0.41f, 0.17f)),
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
        AnchorM = domain.VerticesM[Corner] * 0.78f;
        BaseHeightM = sampleHeightM(AnchorM.X, AnchorM.Y);
        CutNormals = [domain.EdgeNormals[(Corner + 5) % 6], domain.EdgeNormals[Corner]];

        var rng = new DeterministicRng(seed ^ 0x50177233UL);
        Vec2[] sideDirs =
        [
            (domain.VerticesM[(Corner + 5) % 6] * 0.78f - AnchorM).Normalized(),
            (domain.VerticesM[(Corner + 1) % 6] * 0.78f - AnchorM).Normalized()
        ];

        // 2 edge-hugging buttress root paths
        for (int side = 0; side < 2; side++)
        {
            var samples = new List<PilotRootSample>(17);
            float length = domain.RadiusM * 0.56f;
            var dir = sideDirs[side];
            var inward = new Vec2(-domain.EdgeNormals[side == 0 ? (Corner + 5) % 6 : Corner].X,
                                  -domain.EdgeNormals[side == 0 ? (Corner + 5) % 6 : Corner].Y);

            for (int k = 0; k <= 16; k++)
            {
                float t = k / 16f;
                var p = AnchorM + dir * (length * t) + inward * (0.18f * MathF.Sin(t * MathF.PI));
                if (k >= 2 && !domain.ContainsM(p.X, p.Y, 0.10f)) break;
                float taper = 0.18f + 0.82f * MathF.Pow(1f - t, 0.75f);
                samples.Add(new PilotRootSample(p, sampleHeightM(p.X, p.Y), def.RootWidthM * taper, def.RootHeightM * taper));
            }
            if (samples.Count >= 3) Roots.Add(new PilotRootPath(samples, alongSide: true));
        }

        // 4 interior sprawling surface roots
        Vec2 toCenter = new Vec2(-AnchorM.X, -AnchorM.Y).Normalized();
        for (int r = 0; r < 4; r++)
        {
            var samples = new List<PilotRootSample>(15);
            float spread = (r - 1.5f) * 0.42f + rng.Range(-0.08f, 0.08f);
            float c = MathF.Cos(spread);
            float s = MathF.Sin(spread);
            Vec2 dir = new(toCenter.X * c - toCenter.Y * s, toCenter.X * s + toCenter.Y * c);
            float len = domain.RadiusM * rng.Range(0.48f, 0.78f);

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

    // -------------------------------------------------------------------------
    // Shared Trunk & Bough Geometry Contract (used by both SimSnapshot & PilotTreeBuilder)
    // -------------------------------------------------------------------------
    public float ScaledTrunkRadiusM => Def.TrunkRadiusM * 0.74f;
    public float ScaledTrunkHeightM => Def.TrunkHeightM * 0.68f;
    public float ScaledCanopyRadiusM => Def.CanopyRadiusM * 0.86f;
    public float FacingRad => MathF.Atan2(-AnchorM.Y, -AnchorM.X);

    /// <summary>
    /// Exact world-space trunk centerline at normalized height t in [0, 1],
    /// including subtle organic inward lean and deterministic S-bend.
    /// </summary>
    public Vec3 TrunkCenterM(float t)
    {
        float r = ScaledTrunkRadiusM;
        float h = ScaledTrunkHeightM;
        float facing = FacingRad;
        float phase = (float)((Seed ^ 0x50177233CAFEUL) % 10000UL) * 0.0006283185f;
        float lean = t * t * r * 0.42f;
        float sBend = MathF.Sin(t * MathF.PI * 1.45f + phase) * r * 0.14f * t;
        float cosF = MathF.Cos(facing);
        float sinF = MathF.Sin(facing);
        float perpX = -sinF;
        float perpZ = cosF;
        return new Vec3(
            AnchorM.X + cosF * lean + perpX * sBend,
            BaseHeightM + h * t,
            AnchorM.Y + sinF * lean + perpZ * sBend);
    }

    /// <summary>
    /// Exact per-species trunk radius at normalized height t in [0, 1] for all 7 Mk 2 Pilot Trees.
    /// </summary>
    public float TrunkRadiusM(float t)
    {
        float r = ScaledTrunkRadiusM;
        float tc = System.Math.Clamp(t, 0f, 1f);
        float baseR = Def.Id switch
        {
            "gutter_frond_crown_palm" => r * (0.78f + 0.22f * (1f - tc)) * (1f + 0.18f * MathF.Exp(-tc * 12f)),
            "spindle_flute_cloud_fig" => r * (0.66f + 0.48f * MathF.Sin(MathF.PI * MathF.Pow(tc, 0.72f))) * (1f + 0.20f * MathF.Exp(-tc * 11f)),
            "chalk_knuckle_ironbough" => r * (0.18f + 0.82f * MathF.Pow(1f - tc, 0.76f)) * (1f + 0.26f * MathF.Exp(-tc * 14f)),
            "glass_pith_lantern_banyan" => r * (0.30f + 0.70f * MathF.Pow(1f - tc, 0.65f)) * (1f + 0.34f * MathF.Exp(-tc * 13f)),
            "censer_pod_weeping_alder" => r * (0.24f + 0.76f * MathF.Pow(1f - tc, 0.70f)) * (1f + 0.30f * MathF.Exp(-tc * 14f)),
            "copper_peel_shagbark" => r * (0.20f + 0.80f * MathF.Pow(1f - tc, 0.72f)) * (1f + 0.28f * MathF.Exp(-tc * 15f)),
            _ => r * (0.22f + 0.78f * MathF.Pow(1f - tc, 0.74f)) * (1f + 0.32f * MathF.Exp(-tc * 14f))
        };

        float boleTop = GetBoleTopT();
        bool isBranchingCrown = Def.Id is not ("gutter_frond_crown_palm" or "copper_peel_shagbark");
        if (isBranchingCrown)
        {
            // Subtle organic crown-fork swell right where primary boughs emerge, then low rounded dome tucked cleanly inside fork
            float apexT = boleTop - 0.055f;
            float swell = 0.06f * MathF.Exp(-MathF.Pow((tc - (apexT - 0.06f)) / 0.065f, 2f));
            baseR *= 1f + swell;
            float taperSpan = 0.075f;
            if (tc > apexT - taperSpan)
            {
                float u = System.Math.Clamp((tc - (apexT - taperSpan)) / taperSpan, 0f, 1f);
                float dome = MathF.Sqrt(MathF.Max(0.015f, 1f - u * u * 0.985f));
                baseR *= dome;
            }
        }
        else if (tc > boleTop - 0.14f)
        {
            float u = System.Math.Clamp((tc - (boleTop - 0.14f)) / 0.14f, 0f, 1f);
            float dome = MathF.Sqrt(MathF.Max(0.02f, 1f - u * u * 0.92f));
            baseR *= dome;
        }
        return baseR;
    }

    public float GetBoleTopT() => Def.Id switch
    {
        "chalk_knuckle_ironbough" => 0.80f,
        "copper_peel_shagbark" or "gutter_frond_crown_palm" => 0.95f,
        _ => 0.82f
    };

    /// <summary>
    /// Signed distance in meters from a world-space point to the Pilot Tree bark surface.
    /// Negative means inside the trunk; used by facultative climbers as physical support.
    /// </summary>
    public float EvaluateBarkSdfM(Vec3 pM, out Vec3 normalM)
    {
        normalM = Vec3.Up;
        float best = float.MaxValue;
        const int segments = 10;
        Vec3 prev = TrunkCenterM(0f);
        float prevR = TrunkRadiusM(0f);
        for (int i = 1; i <= segments; i++)
        {
            float t = GetBoleTopT() * i / segments;
            Vec3 cur = TrunkCenterM(t);
            float curR = TrunkRadiusM(t);
            Vec3 ab = cur - prev;
            float abSq = ab.LengthSquared();
            float u = abSq > 1e-7f ? System.Math.Clamp(Vec3.Dot(pM - prev, ab) / abSq, 0f, 1f) : 0f;
            Vec3 closest = prev + ab * u;
            float radius = prevR + (curR - prevR) * u;
            Vec3 diff = pM - closest;
            float dist = diff.Length();
            float d = dist - radius;
            if (d < best)
            {
                best = d;
                normalM = dist > 1e-5f ? diff * (1f / dist) : Vec3.Up;
            }
            prev = cur;
            prevR = curR;
        }
        return best;
    }

    /// <summary>
    /// Deterministic world-space primary scaffold limb anchor points matching PilotTreeBuilder's
    /// exact per-species CrownAngle & branch curve geometry so hanging epiphytes attach directly
    /// beneath real woody boughs (zero floating skeins!).
    /// </summary>
    public List<Vec3> GetPrimaryBoughAnchors()
    {
        var anchors = new List<Vec3>(14);
        float facing = FacingRad;
        float r = ScaledTrunkRadiusM;
        float canopyR = ScaledCanopyRadiusM;
        float boleTop = GetBoleTopT();
        var rng = new DeterministicRng(Seed ^ 0x50177233CAFEUL);
        float phase = rng.Range(0f, MathF.PI * 2f);

        if (Def.Id == "chalk_knuckle_ironbough")
        {
            // Matches BuildCinnabar(): 6 arms radiating from Centre(boleTop - 0.06f) at pitch 0.48, len canopyR * 0.48
            float baseT = boleTop - 0.06f;
            Vec3 origin = TrunkCenterM(baseT);
            float pitch = 0.48f;
            float len = canopyR * 0.48f;
            for (int i = 0; i < 6; i++)
            {
                float a = facing + ((i * 2.3999632f) % (MathF.PI * 2f));
                float dx = MathF.Cos(a) * MathF.Cos(pitch);
                float dy = MathF.Sin(pitch);
                float dz = MathF.Sin(a) * MathF.Cos(pitch);
                foreach (float q in new[] { 0.55f, 0.85f })
                {
                    float hump = MathF.Sin(q * MathF.PI) * len * 0.08f;
                    anchors.Add(new Vec3(origin.X + dx * len * q, origin.Y + dy * len * q + hump - r * 0.14f, origin.Z + dz * len * q));
                }
            }
            return anchors;
        }

        if (Def.Id == "copper_peel_shagbark")
        {
            // Matches BuildRedwood() tier 0 & 1 limbs
            for (int c = 0; c < 5; c++)
            {
                float a = facing + ((c * 2.3999632f) % (MathF.PI * 2f));
                float t = 0.48f;
                float len = canopyR * 0.88f;
                Vec3 start = TrunkCenterM(t) + new Vec3(MathF.Cos(a) * TrunkRadiusM(t) * 0.55f, 0f, MathF.Sin(a) * TrunkRadiusM(t) * 0.55f);
                float q = 0.45f;
                anchors.Add(new Vec3(
                    start.X + MathF.Cos(a) * (len * q),
                    start.Y + len * 0.34f * q - len * 0.15f * q * q - r * 0.10f,
                    start.Z + MathF.Sin(a) * (len * q)));
            }
            return anchors;
        }

        if (Def.Id == "gutter_frond_crown_palm")
        {
            // Hang just beneath the lower palm frond petioles
            for (int f = 0; f < 6; f++)
            {
                float a = phase + MathF.PI * 2f * (f * 2) / 12f;
                Vec3 start = TrunkCenterM(0.86f) + new Vec3(MathF.Cos(a) * r * 0.35f, 0f, MathF.Sin(a) * r * 0.35f);
                float len = canopyR * 0.52f;
                float q = 0.48f;
                anchors.Add(new Vec3(
                    start.X + MathF.Cos(a) * (len * q),
                    start.Y + len * 0.14f * q - len * 0.45f * q * q - 0.04f,
                    start.Z + MathF.Sin(a) * (len * q)));
            }
            return anchors;
        }

        // Broadleaf / Banyan / Cloud-Fig / Weeping Alder: match BuildBroadleaf / BuildWillow primary boughs
        bool isWillow = Def.Id == "censer_pod_weeping_alder";
        float bStartT = isWillow ? (boleTop - 0.05f) : (boleTop - 0.08f);
        for (int p = 0; p < 7; p++)
        {
            float a = isWillow
                ? (facing + (((p * 4 + 2) * 2.3999632f) % (MathF.PI * 2f)))
                : (facing + (((p * 3 + 1) * 2.3999632f) % (MathF.PI * 2f)));
            Vec3 origin = TrunkCenterM(bStartT);
            float len = canopyR * 0.86f;
            float rise = len * (isWillow ? 0.50f : 0.46f);
            float droop = len * (isWillow ? 0.26f : 0.16f);
            float sweep = MathF.Sin(a * 3.1f + phase) * len * 0.12f;
            float cosA = MathF.Cos(a);
            float sinA = MathF.Sin(a);
            float sideX = -sinA;
            float sideZ = cosA;

            foreach (float q in new[] { 0.36f, 0.58f })
            {
                float x = origin.X + cosA * (q * len) + sideX * (sweep * q * q);
                float z = origin.Z + sinA * (q * len) + sideZ * (sweep * q * q);
                float y = origin.Y + rise * q - droop * q * q - r * 0.12f;
                anchors.Add(new Vec3(x, y, z));
            }
        }
        return anchors;
    }
}
