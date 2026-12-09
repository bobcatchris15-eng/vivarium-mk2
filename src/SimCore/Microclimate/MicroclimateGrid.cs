using VivariumMk2.SimCore.Layout;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.World;

namespace VivariumMk2.SimCore.Microclimate;

/// <summary>
/// 64 x 16 x 64 microclimate voxel field covering the 60 x 45 x 60 cm vivarium interior.
/// Tracks PAR light, moisture, temperature, VPD, canopy leaf-area-density, and hardscape SDF.
/// </summary>
public sealed class MicroclimateGrid
{
    public const int Nx = 64;
    public const int Ny = 16;
    public const int Nz = 64;
    public const int TotalVoxels = Nx * Ny * Nz;

    public float WidthCm { get; }
    public float HeightCm { get; }
    public float DepthCm { get; }
    public float CellXCm => WidthCm / Nx;
    public float CellYCm => HeightCm / Ny;
    public float CellZCm => DepthCm / Nz;

    public readonly float[] ParLight = new float[TotalVoxels];
    public readonly float[] Moisture = new float[TotalVoxels];
    public readonly float[] TemperatureC = new float[TotalVoxels];
    public readonly float[] VpdKpa = new float[TotalVoxels];
    public float[] LeafAreaDensity => _ladRead;
    private float[] _ladRead = new float[TotalVoxels];
    private float[] _ladWrite = new float[TotalVoxels];
    public readonly float[] HardscapeSdfCm = new float[TotalVoxels];
    public readonly float[] TerrainHeightCm = new float[Nx * Nz];
    public readonly byte[] CellSubstrate = new byte[Nx * Nz]; // 0=soil, 1=gravel, 2=peat, 3=rock, 4=wood, 5=water_silt
    public readonly bool[] InHexMask = new bool[Nx * Nz];

    public HexDomain Hex { get; private set; } = new(8.0f);
    public PilotTreeState? PilotTree { get; set; }
    public float TemperatureBaseC { get; set; } = 19.5f;
    public float ActiveWaterLevelCm { get; private set; } = 4.6f;
    public readonly List<(float XSim, float ZSim, float RadiusSim)> HardscapeFootprints = new();

    private readonly VivariumLayout _layout;
    private bool _parDirty = true;
    private int _microTick;
    private float _growLightIntensity = 1.0f;
    private float _ambientMistBoost = 0.0f;

    public MicroclimateGrid(VivariumLayout layout, BiomePresetDef? preset = null)
    {
        _layout = layout;
        WidthCm = layout.DimensionsCm.Width;
        HeightCm = layout.DimensionsCm.Height;
        DepthCm = layout.DimensionsCm.Depth;

        RecomputeInHexMask();
        if (preset != null)
            ApplyPreset(preset);
        else
            InitDefaultTerrain();

        RecomputeHardscapeSdf();
    }

    public void SetIslandDiameter(float diameterM)
    {
        float clamped = System.Math.Clamp(diameterM, 4.0f, 16.0f);
        Hex = new HexDomain(clamped);
        RecomputeInHexMask();
        _parDirty = true;
    }

    private void RecomputeInHexMask()
    {
        for (int z = 0; z < Nz; z++)
        {
            float zCm = (z + 0.5f) * CellZCm;
            for (int x = 0; x < Nx; x++)
            {
                float xCm = (x + 0.5f) * CellXCm;
                InHexMask[z * Nx + x] = Hex.ContainsSim(xCm, zCm, 0f);
            }
        }
    }

    private void InitDefaultTerrain()
    {
        for (int z = 0; z < Nz; z++)
        {
            float zCm = (z + 0.5f) * CellZCm;
            for (int x = 0; x < Nx; x++)
            {
                float xCm = (x + 0.5f) * CellXCm;
                float h = VivariumLayout.EvaluateTerrainHeightCm(xCm, zCm);
                TerrainHeightCm[z * Nx + x] = h;
                CellSubstrate[z * Nx + x] = (byte)(h < 4.7f ? 1 : 0);
            }
        }
    }

    public void ApplyPreset(BiomePresetDef preset)
    {
        TemperatureBaseC = preset.TemperatureBaseC;
        bool isPeat = preset.PresetId.Contains("peat") || preset.PresetId.Contains("fen") || preset.PresetId.Contains("bog");
        bool isRocky = preset.RockExposure > 0.25f || preset.PresetId.Contains("rock") || preset.PresetId.Contains("canyon") || preset.PresetId.Contains("tundra");

        if (preset.HeightmapCm is { Length: Nx * Nz } baked)
        {
            for (int i = 0; i < Nx * Nz; i++)
            {
                float h = System.Math.Clamp(baked[i], 1.8f, 22.0f);
                TerrainHeightCm[i] = h;
                byte sub = 0;
                if (h < preset.WaterLevelCm - 0.3f) sub = 1;
                else if (isPeat) sub = 2;
                else if (isRocky && h > preset.BaseHeightCm + preset.ReliefCm * 0.45f) sub = 3;
                CellSubstrate[i] = sub;
            }
            RecomputeSlopeSubstrates(preset.WaterLevelCm);
            _parDirty = true;
            return;
        }

        // Pre-sample stream_path features into smooth Catmull-Rom splines
        var streamSplines = new (float X, float Z, float Bed, float W)[]?[preset.Features.Length];
        for (int fi = 0; fi < preset.Features.Length; fi++)
        {
            var f = preset.Features[fi];
            if (f.Type == "stream_path" && f.Points is { Length: >= 2 })
                streamSplines[fi] = SampleCatmullRomStream(f.Points, f.BedHeightCm ?? (preset.WaterLevelCm - 0.8f), f.RadiusCm);
        }

        for (int z = 0; z < Nz; z++)
        {
            float zCm = (z + 0.5f) * CellZCm;
            float nz = (zCm - 30.0f) / 30.0f;
            for (int x = 0; x < Nx; x++)
            {
                float xCm = (x + 0.5f) * CellXCm;
                float nx = (xCm - 30.0f) / 30.0f;

                var (wxBase, wzBase) = WarpXZ(xCm, zCm, preset.Seed ^ 0x4F1BBCDCUL, 0.045f, 3.2f);
                float h = preset.BaseHeightCm
                    + nx * preset.SlopeX * 22.0f
                    + nz * preset.SlopeZ * 22.0f
                    + preset.ReliefCm * 1.15f * Fbm2D(wxBase * 0.055f, wzBase * 0.055f, preset.Seed, 3);

                if (isRocky)
                    h += preset.ReliefCm * 0.45f * RidgedFbm2D(xCm * 0.072f, zCm * 0.072f, preset.Seed ^ 0xD1B54A32D192ED03UL, 3);

                if (isPeat || preset.RockExposure <= 0.10f)
                    h += 0.24f * Fbm2D(xCm * 0.105f, zCm * 0.105f, preset.Seed ^ 0x94D049BB133111EBUL, 2);

                for (int fi = 0; fi < preset.Features.Length; fi++)
                {
                    var f = preset.Features[fi];
                    ulong fSeed = preset.Seed ^ (ulong)(fi + 1) * 0x9E3779B97F4A7C15UL;

                    if (f.Type is "hill" or "ridge" or "ledge")
                    {
                        var (wx, wz) = WarpXZ(xCm, zCm, fSeed, 0.09f, MathF.Min(3.2f, f.RadiusCm * 0.28f));
                        float dx = wx - f.XCm;
                        float dz = wz - f.ZCm;
                        ApplyOutlineWarp(f.Outline, f.RadiusCm, ref dx, ref dz);
                        float distSq = dx * dx + dz * dz;
                        float rSq = MathF.Max(1.0f, f.RadiusCm * f.RadiusCm);
                        float falloff = f.Sharp ? 0.42f : 0.65f;
                        float w = MathF.Exp(-distSq / (falloff * rSq));
                        w *= 0.86f + 0.28f * Fbm2D(xCm * 0.11f, zCm * 0.11f, fSeed, 2);
                        h += f.AmountCm * w;
                    }
                    else if (f.Type is "terrace" or "plateau")
                    {
                        var (wx, wz) = WarpXZ(xCm, zCm, fSeed, 0.082f, MathF.Min(3.6f, f.RadiusCm * 0.30f));
                        float dSeg;
                        if (f.X2Cm.HasValue && f.Z2Cm.HasValue)
                        {
                            float abx = f.X2Cm.Value - f.XCm;
                            float abz = f.Z2Cm.Value - f.ZCm;
                            float apx = wx - f.XCm;
                            float apz = wz - f.ZCm;
                            float abLenSq = MathF.Max(1e-4f, abx * abx + abz * abz);
                            float tProj = System.Math.Clamp((apx * abx + apz * abz) / abLenSq, 0f, 1f);
                            float cx = f.XCm + abx * tProj;
                            float cz = f.ZCm + abz * tProj;
                            float dx = wx - cx;
                            float dz = wz - cz;
                            ApplyOutlineWarp(f.Outline, f.RadiusCm, ref dx, ref dz);
                            dSeg = MathF.Sqrt(dx * dx + dz * dz);
                        }
                        else
                        {
                            float dx = wx - f.XCm;
                            float dz = wz - f.ZCm;
                            ApplyOutlineWarp(f.Outline, f.RadiusCm, ref dx, ref dz);
                            dSeg = MathF.Sqrt(dx * dx + dz * dz);
                        }
                        float rEff = MathF.Max(1.0f, f.RadiusCm);
                        float steepLocal = System.Math.Clamp(
                            f.Steepness * (0.86f + 0.28f * Fbm2D(xCm * 0.10f, zCm * 0.10f, fSeed ^ 0x12345UL, 2)),
                            0.10f, 0.72f);
                        float rInner = rEff * (1.0f - steepLocal);
                        float rOuter = rEff * (1.0f + steepLocal * 0.5f);
                        float tw = dSeg <= rInner ? 1.0f
                            : dSeg >= rOuter ? 0.0f
                            : 1.0f - SmoothStep01((dSeg - rInner) / MathF.Max(0.01f, rOuter - rInner));
                        if (tw > 0f)
                        {
                            if (f.TargetHeightCm.HasValue)
                            {
                                float topRelief = Fbm2D(xCm * 0.09f, zCm * 0.09f, fSeed ^ 0x517CC1B7UL, 3)
                                    * MathF.Min(0.85f, 0.35f + preset.ReliefCm * 0.55f);
                                float targetH = f.TargetHeightCm.Value + topRelief;
                                if (isRocky && tw > 0.05f && tw < 0.95f)
                                    targetH += 0.14f * MathF.Sin(tw * MathF.PI * 2.0f);
                                h = MathF.Max(h, h * (1f - tw) + targetH * tw);
                            }
                            else
                            {
                                h += f.AmountCm * tw;
                            }
                        }
                    }
                    else if (f.Type == "escarpment")
                    {
                        float x2 = f.X2Cm ?? (f.XCm + 10.0f);
                        float z2 = f.Z2Cm ?? f.ZCm;
                        float ex = x2 - f.XCm;
                        float ez = z2 - f.ZCm;
                        float len = MathF.Sqrt(ex * ex + ez * ez);
                        if (len > 1e-4f)
                        {
                            float ux = ex / len;
                            float uz = ez / len;
                            var (wx, wz) = WarpXZ(xCm, zCm, fSeed, 0.068f, MathF.Min(4.0f, f.RadiusCm * 0.38f));
                            float apx = wx - f.XCm;
                            float apz = wz - f.ZCm;
                            float signedD = -uz * apx + ux * apz;
                            float band = MathF.Max(1.2f, f.RadiusCm * System.Math.Clamp(f.Steepness, 0.08f, 0.9f));
                            float ew = SmoothStep01((signedD + band) / (2.0f * band));
                            if (f.X2Cm.HasValue && f.Z2Cm.HasValue)
                            {
                                float along = ux * apx + uz * apz;
                                float endFade = SmoothStep01((along + band * 1.5f) / (band * 2.0f))
                                    * SmoothStep01((len - along + band * 1.5f) / (band * 2.0f));
                                ew *= endFade;
                            }
                            if (ew > 0f)
                            {
                                if (f.TargetHeightCm.HasValue)
                                {
                                    float topRelief = Fbm2D(xCm * 0.09f, zCm * 0.09f, fSeed ^ 0x517CC1B7UL, 3)
                                        * MathF.Min(0.85f, 0.35f + preset.ReliefCm * 0.55f);
                                    h = MathF.Max(h, h * (1f - ew) + (f.TargetHeightCm.Value + topRelief) * ew);
                                }
                                else
                                {
                                    h += f.AmountCm * ew;
                                }
                            }
                        }
                    }
                    else if (f.Type == "pool")
                    {
                        var (wx, wz) = WarpXZ(xCm, zCm, fSeed, 0.11f, MathF.Min(2.3f, f.RadiusCm * 0.28f));
                        float dx = wx - f.XCm;
                        float dz = wz - f.ZCm;
                        ApplyOutlineWarp(f.Outline, f.RadiusCm, ref dx, ref dz);
                        float rEff = MathF.Max(1.0f, f.RadiusCm);
                        float d = MathF.Sqrt(dx * dx + dz * dz);
                        if (d < rEff * 1.42f)
                        {
                            float rInner = rEff * 0.28f;
                            float rOuter = rEff * 1.42f;
                            float pw = d <= rInner ? 1.0f
                                : MathF.Pow(1.0f - SmoothStep01((d - rInner) / MathF.Max(0.01f, rOuter - rInner)), 1.35f);
                            float baseBed = f.BedHeightCm ?? (h - f.AmountCm);
                            float bed = MathF.Max(1.8f, baseBed + 0.10f * Fbm2D(xCm * 0.14f, zCm * 0.14f, fSeed, 2));
                            float target = h * (1f - pw) + bed * pw;
                            h = MathF.Min(h, target);
                        }
                    }
                    else if (f.Type == "stream_path" && streamSplines[fi] is { Length: >= 2 } spline)
                    {
                        var (wx, wz) = WarpXZ(xCm, zCm, fSeed, 0.10f, MathF.Min(1.5f, f.RadiusCm * 0.45f));
                        float bestDist = float.MaxValue;
                        float bestBed = f.BedHeightCm ?? (preset.WaterLevelCm - 0.8f);
                        float bestW = MathF.Max(0.8f, f.RadiusCm);
                        for (int pi = 0; pi < spline.Length - 1; pi++)
                        {
                            var p0 = spline[pi];
                            var p1 = spline[pi + 1];
                            float sx = p1.X - p0.X;
                            float sz = p1.Z - p0.Z;
                            float sLenSq = MathF.Max(1e-4f, sx * sx + sz * sz);
                            float tSeg = System.Math.Clamp(((wx - p0.X) * sx + (wz - p0.Z) * sz) / sLenSq, 0f, 1f);
                            float cx = p0.X + sx * tSeg;
                            float cz = p0.Z + sz * tSeg;
                            float d = MathF.Sqrt((wx - cx) * (wx - cx) + (wz - cz) * (wz - cz));
                            if (d < bestDist)
                            {
                                bestDist = d;
                                bestBed = p0.Bed + (p1.Bed - p0.Bed) * tSeg;
                                bestW = MathF.Max(0.8f, p0.W + (p1.W - p0.W) * tSeg);
                            }
                        }
                        if (bestDist < bestW * 1.45f)
                        {
                            float wInner = bestW * 0.18f;
                            float wOuter = bestW * 1.45f;
                            float mask = bestDist <= wInner ? 1.0f
                                : MathF.Pow(1.0f - SmoothStep01((bestDist - wInner) / MathF.Max(0.01f, wOuter - wInner)), 1.35f);
                            float bed = MathF.Max(1.8f, bestBed + 0.07f * Fbm2D(xCm * 0.18f, zCm * 0.18f, fSeed, 2));
                            float target = h * (1f - mask) + bed * mask;
                            h = MathF.Min(h, target);
                        }
                    }
                    else if (f.Type == "basin")
                    {
                        float dx = xCm - f.XCm;
                        float dz = zCm - f.ZCm;
                        ApplyOutlineWarp(f.Outline, f.RadiusCm, ref dx, ref dz);
                        float distSq = dx * dx + dz * dz;
                        float rSq = MathF.Max(1.0f, f.RadiusCm * f.RadiusCm);
                        float w = MathF.Exp(-distSq / ((f.Sharp ? 0.42f : 0.65f) * rSq));
                        h -= f.AmountCm * w;
                        if (f.BedHeightCm.HasValue && distSq < rSq * 0.95f)
                        {
                            float blend = MathF.Exp(-distSq / (0.40f * rSq));
                            float target = h * (1f - blend) + f.BedHeightCm.Value * blend;
                            h = MathF.Min(h, target);
                        }
                    }
                    else if (f.Type == "channel")
                    {
                        float dx = xCm - f.XCm;
                        float dz = zCm - f.ZCm;
                        ApplyOutlineWarp(f.Outline, f.RadiusCm, ref dx, ref dz);
                        float distSq = dx * dx + dz * dz;
                        float rSq = MathF.Max(1.0f, f.RadiusCm * f.RadiusCm);
                        float w = MathF.Exp(-distSq / ((f.Sharp ? 0.42f : 0.65f) * rSq));
                        if (f.BedHeightCm.HasValue && distSq < rSq * 0.95f)
                        {
                            float blend = MathF.Exp(-distSq / (0.42f * rSq)) * 0.68f;
                            float target = h * (1f - blend) + f.BedHeightCm.Value * blend;
                            h = MathF.Min(h, target);
                        }
                        else
                        {
                            h -= f.AmountCm * w;
                        }
                    }
                }

                h = System.Math.Clamp(h, 1.8f, 22.0f);
                int idx = z * Nx + x;
                TerrainHeightCm[idx] = h;

                byte sub = 0; // soil
                if (h < preset.WaterLevelCm - 0.3f) sub = 1; // gravel/silt bed
                else if (isPeat) sub = 2; // peat
                else if (isRocky && h > preset.BaseHeightCm + preset.ReliefCm * 0.45f) sub = 3; // rock
                CellSubstrate[idx] = sub;
            }
        }

        // Selective post-smoothing pass to soften feature-join creases while preserving steep rocky cliffs
        var heightSnapshot = new float[TerrainHeightCm.Length];
        Array.Copy(TerrainHeightCm, heightSnapshot, TerrainHeightCm.Length);
        for (int z = 1; z < Nz - 1; z++)
        {
            for (int x = 1; x < Nx - 1; x++)
            {
                int idx = z * Nx + x;
                float hC = heightSnapshot[idx];
                float avg = 0.25f * (heightSnapshot[idx - 1] + heightSnapshot[idx + 1] + heightSnapshot[idx - Nx] + heightSnapshot[idx + Nx]);
                if (MathF.Abs(hC - avg) < 1.15f)
                {
                    float smoothed = System.Math.Clamp(hC + (avg - hC) * 0.22f, 1.8f, 22.0f);
                    TerrainHeightCm[idx] = smoothed;
                    if (smoothed < preset.WaterLevelCm - 0.3f)
                        CellSubstrate[idx] = 1;
                    else if (CellSubstrate[idx] == 1 && smoothed >= preset.WaterLevelCm - 0.3f)
                        CellSubstrate[idx] = (byte)(isPeat ? 2 : 0);
                }
            }
        }

        // Ensure water-rich presets genuinely hold standing/flowing water inside the hex
        bool wantsWater = preset.PresetId is
            "isolated_pond" or "bayou_marsh" or "permanent_marsh" or "deep_inlet" or
            "woodland_vernal_pools" or "winding_pools" or "braided_springs" or "cascading_falls" or
            "estuary_delta" or "oxbow_creek" or "creek" or "default" or "peat_fen" or "shoreline" or
            "misty_cloud_forest";
        if (wantsWater && preset.Springs.Length == 0)
        {
            int wetCount = 0;
            for (int z = 2; z < Nz - 2; z++)
            {
                float zCm = (z + 0.5f) * CellZCm;
                for (int x = 2; x < Nx - 2; x++)
                {
                    float xCm = (x + 0.5f) * CellXCm;
                    if (!Hex.ContainsSim(xCm, zCm, 3.0f)) continue;
                    if (TerrainHeightCm[z * Nx + x] <= preset.WaterLevelCm - 1.0f) wetCount++;
                }
            }
            if (wetCount < 48)
            {
                float bx = 31.0f, bz = 30.0f;
                foreach (var f in preset.Features)
                {
                    if (f.Type == "basin" && Hex.ContainsSim(f.XCm, f.ZCm, 5.0f))
                    {
                        bx = f.XCm; bz = f.ZCm; break;
                    }
                }
                float rSq = 10.5f * 10.5f;
                float targetBed = MathF.Max(1.8f, preset.WaterLevelCm - 2.35f);
                for (int z = 0; z < Nz; z++)
                {
                    float zCm = (z + 0.5f) * CellZCm;
                    for (int x = 0; x < Nx; x++)
                    {
                        float xCm = (x + 0.5f) * CellXCm;
                        if (!Hex.ContainsSim(xCm, zCm, 2.5f)) continue;
                        float d2 = (xCm - bx) * (xCm - bx) + (zCm - bz) * (zCm - bz);
                        if (d2 > rSq * 2.2f) continue;
                        float w = MathF.Exp(-d2 / (0.65f * rSq));
                        int idx = z * Nx + x;
                        TerrainHeightCm[idx] = MathF.Min(TerrainHeightCm[idx], TerrainHeightCm[idx] * (1f - w) + targetBed * w);
                        if (TerrainHeightCm[idx] < preset.WaterLevelCm - 0.3f)
                            CellSubstrate[idx] = 1;
                    }
                }
            }
        }

        RecomputeSlopeSubstrates(preset.WaterLevelCm);
        _parDirty = true;
    }

    private static float SmoothStep01(float t)
    {
        float c = System.Math.Clamp(t, 0f, 1f);
        return c * c * (3f - 2f * c);
    }

    private static void ApplyOutlineWarp(string? outline, float radiusCm, ref float dx, ref float dz)
    {
        if (outline == "bean")
        {
            dz += 0.35f * radiusCm * MathF.Sin(dx / MathF.Max(1f, radiusCm) * 1.4f);
        }
        else if (outline == "lobed")
        {
            float ang = MathF.Atan2(dz, dx);
            float lobe = 1.0f + 0.22f * MathF.Cos(ang * 3.0f);
            dx /= lobe;
            dz /= lobe;
        }
    }

    private static (float X, float Z, float Bed, float W)[] SampleCatmullRomStream(float[][] points, float defaultBed, float defaultW)
    {
        var ctrl = new List<(float X, float Z, float Bed, float W)>(points.Length);
        for (int i = 0; i < points.Length; i++)
        {
            var p = points[i];
            if (p.Length < 2) continue;
            float bed = p.Length >= 3 ? p[2] : defaultBed;
            float w = p.Length >= 4 ? p[3] : defaultW;
            ctrl.Add((p[0], p[1], bed, w));
        }
        if (ctrl.Count < 2) return [];

        const int subSegs = 6;
        var result = new List<(float X, float Z, float Bed, float W)>((ctrl.Count - 1) * subSegs + 1);
        for (int i = 0; i < ctrl.Count - 1; i++)
        {
            var p0 = ctrl[System.Math.Max(0, i - 1)];
            var p1 = ctrl[i];
            var p2 = ctrl[i + 1];
            var p3 = ctrl[System.Math.Min(ctrl.Count - 1, i + 2)];

            for (int s = 0; s < subSegs; s++)
            {
                float t = (float)s / subSegs;
                float t2 = t * t;
                float t3 = t2 * t;
                float x = 0.5f * ((2f * p1.X) + (-p0.X + p2.X) * t + (2f * p0.X - 5f * p1.X + 4f * p2.X - p3.X) * t2 + (-p0.X + 3f * p1.X - 3f * p2.X + p3.X) * t3);
                float z = 0.5f * ((2f * p1.Z) + (-p0.Z + p2.Z) * t + (2f * p0.Z - 5f * p1.Z + 4f * p2.Z - p3.Z) * t2 + (-p0.Z + 3f * p1.Z - 3f * p2.Z + p3.Z) * t3);
                float bed = p1.Bed + (p2.Bed - p1.Bed) * t;
                float w = p1.W + (p2.W - p1.W) * t;
                result.Add((x, z, bed, w));
            }
        }
        result.Add(ctrl[^1]);
        return result.ToArray();
    }

    private static float Hash2D(int ix, int iz, ulong seed)
    {
        unchecked
        {
            ulong h = seed ^ ((ulong)(uint)ix * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)iz * 0xBF58476D1CE4E5B9UL);
            h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL;
            h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
            h ^= h >> 31;
            return ((h & 0xFFFFFFUL) / (float)0xFFFFFFUL) * 2.0f - 1.0f;
        }
    }

    private static float ValueNoise2D(float x, float z, ulong seed)
    {
        int ix = (int)MathF.Floor(x);
        int iz = (int)MathF.Floor(z);
        float fx = x - ix;
        float fz = z - iz;
        float ux = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
        float uz = fz * fz * fz * (fz * (fz * 6f - 15f) + 10f);

        float v00 = Hash2D(ix, iz, seed);
        float v10 = Hash2D(ix + 1, iz, seed);
        float v01 = Hash2D(ix, iz + 1, seed);
        float v11 = Hash2D(ix + 1, iz + 1, seed);

        float a = v00 + (v10 - v00) * ux;
        float b = v01 + (v11 - v01) * ux;
        return a + (b - a) * uz;
    }

    private static float Fbm2D(float x, float z, ulong seed, int octaves = 3, float lacunarity = 2.05f, float gain = 0.48f)
    {
        float sum = 0f;
        float amp = 1f;
        float norm = 0f;
        float freq = 1f;
        for (int i = 0; i < octaves; i++)
        {
            sum += amp * ValueNoise2D(x * freq, z * freq, seed ^ ((ulong)i * 0x517CC1B727220A95UL));
            norm += amp;
            amp *= gain;
            freq *= lacunarity;
        }
        return norm > 0f ? sum / norm : 0f;
    }

    private static float RidgedFbm2D(float x, float z, ulong seed, int octaves = 3)
    {
        float sum = 0f;
        float amp = 1f;
        float norm = 0f;
        float freq = 1f;
        for (int i = 0; i < octaves; i++)
        {
            float n = 1f - MathF.Abs(ValueNoise2D(x * freq, z * freq, seed ^ ((ulong)i * 0x94D049BB133111EBUL)));
            sum += amp * n * n;
            norm += amp;
            amp *= 0.48f;
            freq *= 2.08f;
        }
        return norm > 0f ? (sum / norm) - 0.5f : 0f;
    }

    private static (float wx, float wz) WarpXZ(float xCm, float zCm, ulong seed, float freq, float ampCm)
    {
        float dx = Fbm2D(xCm * freq, zCm * freq, seed ^ 0xA24BAED4963EE407UL, 2) * ampCm;
        float dz = Fbm2D(xCm * freq + 17.3f, zCm * freq - 11.7f, seed ^ 0x9FB21C651E98DF25UL, 2) * ampCm;
        return (xCm + dx, zCm + dz);
    }

    public void RecomputeSlopeSubstrates(float waterLevelCm, float rockSlopeNy = 0.78f, float rockMinHeightCm = 9.5f)
    {
        ActiveWaterLevelCm = waterLevelCm;
        float minRockH = MathF.Max(rockMinHeightCm, waterLevelCm + 2.5f);
        for (int z = 0; z < Nz; z++)
        {
            float zCm = (z + 0.5f) * CellZCm;
            for (int x = 0; x < Nx; x++)
            {
                int idx = z * Nx + x;
                if (!InHexMask[idx]) continue;
                float h = TerrainHeightCm[idx];
                if (h < waterLevelCm - 0.3f)
                {
                    CellSubstrate[idx] = 1; // submerged gravel/silt bed
                    continue;
                }
                float ny = SampleTerrainNormal(x * CellXCm + CellXCm * 0.5f, zCm).Y;
                if (ny < rockSlopeNy && h >= minRockH)
                    CellSubstrate[idx] = 3; // exposed steep cliff rock face
                else if (CellSubstrate[idx] == 3 && ny >= rockSlopeNy + 0.05f)
                    CellSubstrate[idx] = 0; // flattened back to soil during sculpting
            }
        }
    }

    public void RecomputeHardscapeSdf()
    {
        for (int y = 0; y < Ny; y++)
        {
            float yCm = (y + 0.5f) * CellYCm;
            for (int z = 0; z < Nz; z++)
            {
                float zCm = (z + 0.5f) * CellZCm;
                for (int x = 0; x < Nx; x++)
                {
                    float xCm = (x + 0.5f) * CellXCm;
                    HardscapeSdfCm[VoxelIndex(x, y, z)] = _layout.EvaluateHardscapeSdfCm(new Vec3(xCm, yCm, zCm), out _);
                }
            }
        }
    }

    public void ClearHardscapeProps()
    {
        HardscapeFootprints.Clear();
    }

    public void AddHardscapeProp(Vec3 centerCm, float radiusCm)
    {
        HardscapeFootprints.Add((centerCm.X, centerCm.Z, radiusCm));
        for (int y = 0; y < Ny; y++)
        {
            float yCm = (y + 0.5f) * CellYCm;
            for (int z = 0; z < Nz; z++)
            {
                float zCm = (z + 0.5f) * CellZCm;
                for (int x = 0; x < Nx; x++)
                {
                    float xCm = (x + 0.5f) * CellXCm;
                    int idx = VoxelIndex(x, y, z);
                    float d = Vec3.Distance(new Vec3(xCm, yCm, zCm), centerCm) - radiusCm;
                    if (d < HardscapeSdfCm[idx]) HardscapeSdfCm[idx] = d;
                }
            }
        }
        _parDirty = true;
    }

    public bool IsBlockedByHardscapeOrRoot(float xSim, float zSim, float extraPadSim = 0.4f)
    {
        for (int i = 0; i < HardscapeFootprints.Count; i++)
        {
            var fp = HardscapeFootprints[i];
            float r = fp.RadiusSim + extraPadSim;
            float dx = xSim - fp.XSim;
            float dz = zSim - fp.ZSim;
            if (dx * dx + dz * dz < r * r) return true;
        }

        if (PilotTree != null)
        {
            var w = Hex.SimToWorldXZScaled(xSim, zSim);
            float padM = extraPadSim * Hex.UnitsToMeters;
            float trunkR = PilotTree.Def.TrunkRadiusM * 0.85f + padM;
            float tdx = w.X - PilotTree.AnchorM.X;
            float tdz = w.Y - PilotTree.AnchorM.Y;
            if (tdx * tdx + tdz * tdz < trunkR * trunkR) return true;

            foreach (var path in PilotTree.Roots)
            {
                for (int s = 0; s < path.Samples.Count; s++)
                {
                    var smp = path.Samples[s];
                    float rr = smp.WidthM * 0.80f + padM * 0.6f;
                    float rdx = w.X - smp.PosM.X;
                    float rdz = w.Y - smp.PosM.Y;
                    if (rdx * rdx + rdz * rdz < rr * rr) return true;
                }
            }
        }
        return false;
    }

    public Vec3 SampleTerrainNormal(float xCm, float zCm)
    {
        float dx = CellXCm;
        float dz = CellZCm;
        float hl = SampleTerrainHeightCm(xCm - dx, zCm);
        float hr = SampleTerrainHeightCm(xCm + dx, zCm);
        float hd = SampleTerrainHeightCm(xCm, zCm - dz);
        float hu = SampleTerrainHeightCm(xCm, zCm + dz);
        return new Vec3(hl - hr, 2f * dx, hd - hu).Normalized();
    }

    public void SculptTerrain(float xCm, float zCm, float radiusCm, float deltaCm, int mode)
    {
        // mode: 0=Raise, 1=Lower, 2=Smooth, 3=Carve
        float rSq = MathF.Max(1.0f, radiusCm * radiusCm);
        for (int z = 1; z < Nz - 1; z++)
        {
            float cz = (z + 0.5f) * CellZCm;
            for (int x = 1; x < Nx - 1; x++)
            {
                float cx = (x + 0.5f) * CellXCm;
                float dSq = (cx - xCm) * (cx - xCm) + (cz - zCm) * (cz - zCm);
                if (dSq > rSq) continue;
                float w = 1.0f - MathF.Sqrt(dSq / rSq);
                int idx = z * Nx + x;
                if (mode == 0) TerrainHeightCm[idx] = System.Math.Clamp(TerrainHeightCm[idx] + deltaCm * w, 1.8f, 22.0f);
                else if (mode == 1 || mode == 3) TerrainHeightCm[idx] = System.Math.Clamp(TerrainHeightCm[idx] - deltaCm * w, 1.8f, 22.0f);
                else if (mode == 2)
                {
                    float avg = (TerrainHeightCm[idx - 1] + TerrainHeightCm[idx + 1] + TerrainHeightCm[idx - Nx] + TerrainHeightCm[idx + Nx]) * 0.25f;
                    TerrainHeightCm[idx] = TerrainHeightCm[idx] + (avg - TerrainHeightCm[idx]) * (0.5f * w);
                }
            }
        }
        RecomputeSlopeSubstrates(ActiveWaterLevelCm);
        _parDirty = true;
    }

    public bool CarveCreekDisc(float xCm, float zCm, float radiusCm, float depthCm, float[] baselineHeightsCm)
    {
        bool modified = false;
        float rSq = MathF.Max(1.0f, radiusCm * radiusCm);
        for (int z = 1; z < Nz - 1; z++)
        {
            float cz = (z + 0.5f) * CellZCm;
            for (int x = 1; x < Nx - 1; x++)
            {
                float cx = (x + 0.5f) * CellXCm;
                float dSq = (cx - xCm) * (cx - xCm) + (cz - zCm) * (cz - zCm);
                if (dSq > rSq) continue;

                float normR = MathF.Sqrt(dSq / rSq);
                float mask;
                if (normR <= 0.78f)
                {
                    mask = 1.0f;
                }
                else
                {
                    float t = (normR - 0.78f) / 0.22f;
                    mask = 1.0f - t * t * (3.0f - 2.0f * t);
                }

                int idx = z * Nx + x;
                float targetH = MathF.Max(1.8f, baselineHeightsCm[idx] - depthCm * mask);
                if (targetH < TerrainHeightCm[idx] - 1e-4f)
                {
                    TerrainHeightCm[idx] = targetH;
                    modified = true;
                }
            }
        }
        if (modified)
        {
            RecomputeSlopeSubstrates(ActiveWaterLevelCm);
            _parDirty = true;
        }
        return modified;
    }

    public void FlattenTerrain(float xCm, float zCm, float radiusCm, float targetHeightCm, float strength)
    {
        float rSq = MathF.Max(1.0f, radiusCm * radiusCm);
        float target = System.Math.Clamp(targetHeightCm, 1.8f, 22.0f);
        float k = System.Math.Clamp(strength, 0f, 1f);
        for (int z = 1; z < Nz - 1; z++)
        {
            float cz = (z + 0.5f) * CellZCm;
            for (int x = 1; x < Nx - 1; x++)
            {
                int idx = z * Nx + x;
                if (!InHexMask[idx]) continue;
                float cx = (x + 0.5f) * CellXCm;
                float dSq = (cx - xCm) * (cx - xCm) + (cz - zCm) * (cz - zCm);
                if (dSq > rSq) continue;
                float w = 1.0f - MathF.Sqrt(dSq / rSq);
                float alpha = System.Math.Clamp(w * w * k, 0f, 1f);
                TerrainHeightCm[idx] = System.Math.Clamp(TerrainHeightCm[idx] + (target - TerrainHeightCm[idx]) * alpha, 1.8f, 22.0f);
            }
        }
        RecomputeSlopeSubstrates(ActiveWaterLevelCm);
        _parDirty = true;
    }

    public void SetFlatTerrain(float heightCm)
    {
        float h = System.Math.Clamp(heightCm, 1.8f, 22.0f);
        for (int i = 0; i < Nx * Nz; i++)
        {
            TerrainHeightCm[i] = h;
            CellSubstrate[i] = (byte)(h < ActiveWaterLevelCm - 0.3f ? 1 : 0);
        }
        RecomputeSlopeSubstrates(ActiveWaterLevelCm);
        _parDirty = true;
    }

    public void SetGentleSlopeTerrain(float baseHeightCm, float slopeX, float slopeZ, float reliefCm, ulong seed)
    {
        for (int z = 0; z < Nz; z++)
        {
            float zCm = (z + 0.5f) * CellZCm;
            float nz = (zCm - 30.0f) / 30.0f;
            for (int x = 0; x < Nx; x++)
            {
                float xCm = (x + 0.5f) * CellXCm;
                float nx = (xCm - 30.0f) / 30.0f;
                var (wx, wz) = WarpXZ(xCm, zCm, seed ^ 0x4F1BBCDCUL, 0.045f, 3.0f);
                float h = baseHeightCm
                    + nx * slopeX * 22.0f
                    + nz * slopeZ * 22.0f
                    + reliefCm * Fbm2D(wx * 0.055f, wz * 0.055f, seed, 3);
                h = System.Math.Clamp(h, 1.8f, 22.0f);
                int idx = z * Nx + x;
                TerrainHeightCm[idx] = h;
                CellSubstrate[idx] = (byte)(h < ActiveWaterLevelCm - 0.3f ? 1 : 0);
            }
        }
        RecomputeSlopeSubstrates(ActiveWaterLevelCm);
        _parDirty = true;
    }

    public void SmoothAllTerrain(float strength = 0.35f)
    {
        float k = System.Math.Clamp(strength, 0f, 1f);
        var snap = new float[TerrainHeightCm.Length];
        Array.Copy(TerrainHeightCm, snap, snap.Length);
        for (int z = 1; z < Nz - 1; z++)
        {
            for (int x = 1; x < Nx - 1; x++)
            {
                int idx = z * Nx + x;
                if (!InHexMask[idx]) continue;
                float avg = 0.25f * (snap[idx - 1] + snap[idx + 1] + snap[idx - Nx] + snap[idx + Nx]);
                TerrainHeightCm[idx] = System.Math.Clamp(snap[idx] + (avg - snap[idx]) * k, 1.8f, 22.0f);
            }
        }
        RecomputeSlopeSubstrates(ActiveWaterLevelCm);
        _parDirty = true;
    }

    public float SampleTerrainHeightCm(float xCm, float zCm)
    {
        float fx = System.Math.Clamp(xCm / CellXCm - 0.5f, 0f, Nx - 1.001f);
        float fz = System.Math.Clamp(zCm / CellZCm - 0.5f, 0f, Nz - 1.001f);
        int x0 = (int)fx; int z0 = (int)fz;
        int x1 = System.Math.Min(Nx - 1, x0 + 1);
        int z1 = System.Math.Min(Nz - 1, z0 + 1);
        float tx = fx - x0; float tz = fz - z0;
        float h00 = TerrainHeightCm[z0 * Nx + x0];
        float h10 = TerrainHeightCm[z0 * Nx + x1];
        float h01 = TerrainHeightCm[z1 * Nx + x0];
        float h11 = TerrainHeightCm[z1 * Nx + x1];
        return (h00 * (1f - tx) + h10 * tx) * (1f - tz) + (h01 * (1f - tx) + h11 * tx) * tz;
    }

    public string GetSubstrateNameAt(float xCm, float zCm)
    {
        int x = System.Math.Clamp((int)(xCm / CellXCm), 0, Nx - 1);
        int z = System.Math.Clamp((int)(zCm / CellZCm), 0, Nz - 1);
        return CellSubstrate[z * Nx + x] switch
        {
            1 => "gravel",
            2 => "peat",
            3 => "rock",
            4 => "wood",
            5 => "water",
            _ => "soil"
        };
    }

    public static int VoxelIndex(int x, int y, int z) => (y * Nz + z) * Nx + x;
    public static int FloorIndex(int x, int z) => z * Nx + x;

    public void MarkParDirty() => _parDirty = true;
    public void SetGrowLightIntensity(float intensity)
    {
        float clamped = System.Math.Clamp(intensity, 0.02f, 1.5f);
        if (MathF.Abs(clamped - _growLightIntensity) > 0.01f)
        {
            _growLightIntensity = clamped;
            _parDirty = true;
        }
    }

    public void TriggerMist(float boost = 0.35f)
    {
        _ambientMistBoost = System.Math.Clamp(_ambientMistBoost + boost, 0f, 0.45f);
    }

    public void ClearLeafAreaDensity()
    {
        Array.Clear(_ladRead);
        Array.Clear(_ladWrite);
    }

    public void BeginLeafAreaWrite() => Array.Clear(_ladWrite);

    public void SwapLeafAreaBuffers()
    {
        (_ladRead, _ladWrite) = (_ladWrite, _ladRead);
        Array.Clear(_ladWrite);
    }

    public void AddLeafAreaAt(Vec3 posCm, float ladAmount)
    {
        WorldToVoxel(posCm, out int x, out int y, out int z);
        _ladWrite[VoxelIndex(x, y, z)] += ladAmount;
    }

    /// <summary>
    /// Splats one organ's projected area across every voxel covered by its footprint, not just one voxel.
    /// </summary>
    public void AddCanopyArea(Vec3 centerCm, float radiusCm, float ladAmount)
    {
        float r = MathF.Max(CellXCm, radiusCm);
        int x0 = System.Math.Clamp((int)((centerCm.X - r) / CellXCm), 0, Nx - 1);
        int x1 = System.Math.Clamp((int)((centerCm.X + r) / CellXCm), 0, Nx - 1);
        int y0 = System.Math.Clamp((int)((centerCm.Y - r) / CellYCm), 0, Ny - 1);
        int y1 = System.Math.Clamp((int)((centerCm.Y + r) / CellYCm), 0, Ny - 1);
        int z0 = System.Math.Clamp((int)((centerCm.Z - r) / CellZCm), 0, Nz - 1);
        int z1 = System.Math.Clamp((int)((centerCm.Z + r) / CellZCm), 0, Nz - 1);
        float rSq = r * r;

        for (int y = y0; y <= y1; y++)
        {
            float yCm = (y + 0.5f) * CellYCm;
            float dy = yCm - centerCm.Y;
            for (int z = z0; z <= z1; z++)
            {
                float zCm = (z + 0.5f) * CellZCm;
                float dz = zCm - centerCm.Z;
                for (int x = x0; x <= x1; x++)
                {
                    float xCm = (x + 0.5f) * CellXCm;
                    float dx = xCm - centerCm.X;
                    float dSq = dx * dx + dy * dy + dz * dz;
                    if (dSq > rSq) continue;
                    float w = 1.0f - (dSq / rSq);
                    _ladWrite[VoxelIndex(x, y, z)] += ladAmount * w;
                }
            }
        }
    }

    public void StepMicroclimate(float dtDays, float[] capillaryMoisture2D)
    {
        _ambientMistBoost = MathF.Max(0f, _ambientMistBoost - dtDays * 2.5f);
        _microTick++;

        if (_parDirty || _microTick % 4 == 0)
        {
            RecomputeParLight();
            _parDirty = false;
        }

        float lightCx = _layout.GrowLight.CenterCm[0];
        float lightCy = _layout.GrowLight.CenterCm[1];
        float lightCz = _layout.GrowLight.CenterCm[2];

        for (int y = 0; y < Ny; y++)
        {
            float yCm = (y + 0.5f) * CellYCm;
            float heightFrac = yCm / HeightCm;
            for (int z = 0; z < Nz; z++)
            {
                float zCm = (z + 0.5f) * CellZCm;
                for (int x = 0; x < Nx; x++)
                {
                    float xCm = (x + 0.5f) * CellXCm;
                    int fIdx = FloorIndex(x, z);
                    int vIdx = VoxelIndex(x, y, z);

                    float floorY = TerrainHeightCm[fIdx];
                    float heightAboveFloor = MathF.Max(0f, yCm - floorY);
                    float capM = capillaryMoisture2D[fIdx];

                    // Moisture decreases gently with height above damp humus/creek, boosted by misting
                    float m = capM * MathF.Exp(-heightAboveFloor * 0.028f) + 0.32f * (1f - heightFrac) + _ambientMistBoost;
                    Moisture[vIdx] = System.Math.Clamp(m, 0.15f, 1.0f);

                    // Temperature: warmer near overhead grow-light, cooler near wet floor
                    float dx = (xCm - lightCx) / 30f;
                    float dz = (zCm - lightCz) / 30f;
                    float lightHeat = MathF.Exp(-(dx * dx + dz * dz) * 1.4f) * _growLightIntensity * 4.5f * heightFrac;
                    float evapCool = capM * 2.4f * MathF.Exp(-heightAboveFloor * 0.08f);
                    float temp = TemperatureBaseC + lightHeat - evapCool;
                    TemperatureC[vIdx] = System.Math.Clamp(temp, 6.0f, 35.0f);

                    // Saturation vapor pressure (Tetens equation, kPa) * (1 - RH)
                    float es = 0.61078f * MathF.Exp((17.27f * temp) / (temp + 237.3f));
                    float rh = System.Math.Clamp(0.45f + 0.52f * Moisture[vIdx], 0.35f, 0.99f);
                    VpdKpa[vIdx] = es * (1.0f - rh);
                }
            }
        }
    }

    private void RecomputeParLight()
    {
        float lx = _layout.GrowLight.CenterCm[0];
        float lz = _layout.GrowLight.CenterCm[2];
        float hx = _layout.GrowLight.HalfExtentsCm[0];
        float hz = _layout.GrowLight.HalfExtentsCm[1];

        for (int z = 0; z < Nz; z++)
        {
            float zCm = (z + 0.5f) * CellZCm;
            float dz = MathF.Max(0f, MathF.Abs(zCm - lz) - hz);
            for (int x = 0; x < Nx; x++)
            {
                float xCm = (x + 0.5f) * CellXCm;
                float dx = MathF.Max(0f, MathF.Abs(xCm - lx) - hx);

                // Overhead rectangular grow-light / sky + PilotTree canopy shade
                float edgeDist = MathF.Sqrt(dx * dx + dz * dz);
                float par = _growLightIntensity * MathF.Exp(-edgeDist * edgeDist / (2f * 26f * 26f));
                if (PilotTree != null)
                {
                    var w = Hex.SimToWorldXZScaled(xCm, zCm);
                    par *= 1.0f - PilotTree.CanopyShadeAt(w.X, w.Y) * 0.72f;
                }

                for (int y = Ny - 1; y >= 0; y--)
                {
                    int vIdx = VoxelIndex(x, y, z);
                    // Hardscape occlusion (driftwood casts dappled shade)
                    if (HardscapeSdfCm[vIdx] < 0.0f)
                    {
                        par *= 0.28f;
                    }
                    float lad = LeafAreaDensity[vIdx];
                    par *= MathF.Exp(-0.32f * lad);
                    ParLight[vIdx] = System.Math.Clamp(par, 0.0f, 1.2f);
                }
            }
        }
    }

    public void WorldToVoxel(Vec3 posCm, out int x, out int y, out int z)
    {
        x = System.Math.Clamp((int)(posCm.X / CellXCm), 0, Nx - 1);
        y = System.Math.Clamp((int)(posCm.Y / CellYCm), 0, Ny - 1);
        z = System.Math.Clamp((int)(posCm.Z / CellZCm), 0, Nz - 1);
    }

    public float SamplePar(Vec3 posCm)
    {
        WorldToVoxel(posCm, out int x, out int y, out int z);
        return ParLight[VoxelIndex(x, y, z)];
    }

    public float SampleParForPlant(Vec3 posCm, bool isElevated)
    {
        float par = SamplePar(posCm);
        if (isElevated)
            return MathF.Max(par, 0.38f * _growLightIntensity);
        return par;
    }

    public float SampleMoisture(Vec3 posCm)
    {
        WorldToVoxel(posCm, out int x, out int y, out int z);
        return Moisture[VoxelIndex(x, y, z)];
    }

    public float SampleMoistureForPlant(Vec3 posCm, bool isElevated)
    {
        float m = SampleMoisture(posCm);
        if (isElevated)
            return System.Math.Clamp(MathF.Max(m, 0.44f + _ambientMistBoost * 0.65f), 0.15f, 1.0f);
        return m;
    }

    public float SampleTemperature(Vec3 posCm)
    {
        WorldToVoxel(posCm, out int x, out int y, out int z);
        return TemperatureC[VoxelIndex(x, y, z)];
    }

    public Vec3 SampleParGradient(Vec3 posCm)
    {
        float step = CellXCm;
        float gx = SamplePar(posCm + new Vec3(step, 0f, 0f)) - SamplePar(posCm - new Vec3(step, 0f, 0f));
        float gy = SamplePar(posCm + new Vec3(0f, CellYCm, 0f)) - SamplePar(posCm - new Vec3(0f, CellYCm, 0f));
        float gz = SamplePar(posCm + new Vec3(0f, 0f, step)) - SamplePar(posCm - new Vec3(0f, 0f, step));
        Vec3 g = new(gx, gy, gz);
        return g.LengthSquared() > 1e-6f ? g.Normalized() : Vec3.Up;
    }

    public float SampleVpd(Vec3 posCm)
    {
        WorldToVoxel(posCm, out int x, out int y, out int z);
        return VpdKpa[VoxelIndex(x, y, z)];
    }

    public Vec3 SampleLadGradient(Vec3 posCm)
    {
        float Sample(Vec3 p)
        {
            WorldToVoxel(p, out int x, out int y, out int z);
            return LeafAreaDensity[VoxelIndex(x, y, z)];
        }

        float step = CellXCm;
        var g = new Vec3(
            Sample(posCm + new Vec3(step, 0f, 0f)) - Sample(posCm - new Vec3(step, 0f, 0f)),
            Sample(posCm + new Vec3(0f, CellYCm, 0f)) - Sample(posCm - new Vec3(0f, CellYCm, 0f)),
            Sample(posCm + new Vec3(0f, 0f, step)) - Sample(posCm - new Vec3(0f, 0f, step)));
        return g.LengthSquared() > 1e-8f ? g.Normalized() : Vec3.Zero;
    }

    public Vec3 SampleMoistureGradient(Vec3 posCm)
    {
        float step = CellXCm;
        var g = new Vec3(
            SampleMoisture(posCm + new Vec3(step, 0f, 0f)) - SampleMoisture(posCm - new Vec3(step, 0f, 0f)),
            0f,
            SampleMoisture(posCm + new Vec3(0f, 0f, step)) - SampleMoisture(posCm - new Vec3(0f, 0f, step)));
        return g.LengthSquared() > 1e-8f ? g.Normalized() : Vec3.Zero;
    }
}
