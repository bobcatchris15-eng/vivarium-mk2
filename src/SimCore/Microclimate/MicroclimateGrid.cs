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

        for (int z = 0; z < Nz; z++)
        {
            float zCm = (z + 0.5f) * CellZCm;
            float nz = (zCm - 30.0f) / 30.0f;
            for (int x = 0; x < Nx; x++)
            {
                float xCm = (x + 0.5f) * CellXCm;
                float nx = (xCm - 30.0f) / 30.0f;

                float h = preset.BaseHeightCm
                    + nx * preset.SlopeX * 22.0f
                    + nz * preset.SlopeZ * 22.0f
                    + preset.ReliefCm * (0.55f * MathF.Sin(xCm * 0.14f + preset.Seed * 0.01f) * MathF.Cos(zCm * 0.13f)
                                       + 0.30f * MathF.Sin(xCm * 0.31f - zCm * 0.27f));

                foreach (var f in preset.Features)
                {
                    float dx = xCm - f.XCm;
                    float dz = zCm - f.ZCm;
                    if (f.Outline == "bean")
                    {
                        dz += 0.35f * f.RadiusCm * MathF.Sin(dx / MathF.Max(1f, f.RadiusCm) * 1.4f);
                    }
                    else if (f.Outline == "lobed")
                    {
                        float ang = MathF.Atan2(dz, dx);
                        float lobe = 1.0f + 0.22f * MathF.Cos(ang * 3.0f);
                        dx /= lobe; dz /= lobe;
                    }
                    float distSq = dx * dx + dz * dz;
                    float rSq = MathF.Max(1.0f, f.RadiusCm * f.RadiusCm);
                    float falloff = f.Sharp ? 0.42f : 0.65f;
                    float w = MathF.Exp(-distSq / (falloff * rSq));
                    if (f.Type is "hill" or "ridge" or "ledge")
                        h += f.AmountCm * w;
                    else if (f.Type is "terrace" or "plateau")
                    {
                        float dSeg;
                        if (f.X2Cm.HasValue && f.Z2Cm.HasValue)
                        {
                            float abx = f.X2Cm.Value - f.XCm;
                            float abz = f.Z2Cm.Value - f.ZCm;
                            float apx = xCm - f.XCm;
                            float apz = zCm - f.ZCm;
                            float abLenSq = MathF.Max(1e-4f, abx * abx + abz * abz);
                            float tProj = System.Math.Clamp((apx * abx + apz * abz) / abLenSq, 0f, 1f);
                            float cx = f.XCm + abx * tProj;
                            float cz = f.ZCm + abz * tProj;
                            dSeg = MathF.Sqrt((xCm - cx) * (xCm - cx) + (zCm - cz) * (zCm - cz));
                        }
                        else
                        {
                            dSeg = MathF.Sqrt(distSq);
                        }
                        float rEff = MathF.Max(1.0f, f.RadiusCm);
                        float steep = System.Math.Clamp(f.Steepness, 0.08f, 0.75f);
                        float rInner = rEff * (1.0f - steep);
                        float rOuter = rEff * (1.0f + steep * 0.5f);
                        float tw = dSeg <= rInner ? 1.0f
                            : dSeg >= rOuter ? 0.0f
                            : 1.0f - SmoothStep01((dSeg - rInner) / MathF.Max(0.01f, rOuter - rInner));
                        if (tw > 0f)
                        {
                            if (f.TargetHeightCm.HasValue)
                                h = MathF.Max(h, h * (1f - tw) + f.TargetHeightCm.Value * tw);
                            else
                                h += f.AmountCm * tw;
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
                            // Perpendicular signed distance: left-hand normal (-uz, ux) is the high side
                            float apx = xCm - f.XCm;
                            float apz = zCm - f.ZCm;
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
                                    h = MathF.Max(h, h * (1f - ew) + f.TargetHeightCm.Value * ew);
                                else
                                    h += f.AmountCm * ew;
                            }
                        }
                    }
                    else if (f.Type == "pool")
                    {
                        float rEff = MathF.Max(1.0f, f.RadiusCm);
                        float d = MathF.Sqrt(distSq);
                        if (d < rEff * 1.45f)
                        {
                            float rInner = rEff * 0.50f;
                            float rOuter = rEff * 1.45f;
                            float pw = d <= rInner ? 1.0f
                                : 1.0f - SmoothStep01((d - rInner) / MathF.Max(0.01f, rOuter - rInner));
                            float bed = f.BedHeightCm ?? (h - f.AmountCm);
                            float target = h * (1f - pw) + bed * pw;
                            h = MathF.Min(h, target);
                        }
                    }
                    else if (f.Type == "stream_path" && f.Points is { Length: >= 2 })
                    {
                        float bestDist = float.MaxValue;
                        float bestBed = f.BedHeightCm ?? (preset.WaterLevelCm - 1.2f);
                        float bestW = MathF.Max(0.8f, f.RadiusCm);
                        for (int pi = 0; pi < f.Points.Length - 1; pi++)
                        {
                            var p0 = f.Points[pi];
                            var p1 = f.Points[pi + 1];
                            if (p0.Length < 2 || p1.Length < 2) continue;
                            float sx = p1[0] - p0[0];
                            float sz = p1[1] - p0[1];
                            float sLenSq = MathF.Max(1e-4f, sx * sx + sz * sz);
                            float tSeg = System.Math.Clamp(((xCm - p0[0]) * sx + (zCm - p0[1]) * sz) / sLenSq, 0f, 1f);
                            float cx = p0[0] + sx * tSeg;
                            float cz = p0[1] + sz * tSeg;
                            float d = MathF.Sqrt((xCm - cx) * (xCm - cx) + (zCm - cz) * (zCm - cz));
                            if (d < bestDist)
                            {
                                bestDist = d;
                                float b0 = p0.Length >= 3 ? p0[2] : (f.BedHeightCm ?? preset.WaterLevelCm - 1.2f);
                                float b1 = p1.Length >= 3 ? p1[2] : b0;
                                float w0 = p0.Length >= 4 ? p0[3] : f.RadiusCm;
                                float w1 = p1.Length >= 4 ? p1[3] : w0;
                                bestBed = b0 + (b1 - b0) * tSeg;
                                bestW = MathF.Max(0.8f, w0 + (w1 - w0) * tSeg);
                            }
                        }
                        if (bestDist < bestW * 1.90f)
                        {
                            float wInner = bestW * 0.42f;
                            float wOuter = bestW * 1.90f;
                            float mask = bestDist <= wInner ? 1.0f
                                : 1.0f - SmoothStep01((bestDist - wInner) / MathF.Max(0.01f, wOuter - wInner));
                            float target = h * (1f - mask) + bestBed * mask;
                            h = MathF.Min(h, target);
                        }
                    }
                    else if (f.Type == "basin")
                    {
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

                if (h < preset.WaterLevelCm)
                {
                    float d = MathF.Min(1.0f, (preset.WaterLevelCm - h) / 2.2f);
                    h -= 0.30f * d * d * (3.0f - 2.0f * d);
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
