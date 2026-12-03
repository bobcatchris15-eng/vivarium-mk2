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
    public readonly float[] LeafAreaDensity = new float[TotalVoxels];
    public readonly float[] HardscapeSdfCm = new float[TotalVoxels];
    public readonly float[] TerrainHeightCm = new float[Nx * Nz];
    public readonly byte[] CellSubstrate = new byte[Nx * Nz]; // 0=soil, 1=gravel, 2=peat, 3=rock, 4=wood, 5=water_silt
    public readonly bool[] InHexMask = new bool[Nx * Nz];

    public HexDomain Hex { get; } = new(8.0f);
    public PilotTreeState? PilotTree { get; set; }
    public float TemperatureBaseC { get; set; } = 19.5f;

    private readonly VivariumLayout _layout;
    private bool _parDirty = true;
    private float _growLightIntensity = 1.0f;
    private float _ambientMistBoost = 0.0f;

    public MicroclimateGrid(VivariumLayout layout, BiomePresetDef? preset = null)
    {
        _layout = layout;
        WidthCm = layout.DimensionsCm.Width;
        HeightCm = layout.DimensionsCm.Height;
        DepthCm = layout.DimensionsCm.Depth;

        if (preset != null)
            ApplyPreset(preset);
        else
            InitDefaultTerrain();

        for (int z = 0; z < Nz; z++)
        {
            float zCm = (z + 0.5f) * CellZCm;
            for (int x = 0; x < Nx; x++)
            {
                float xCm = (x + 0.5f) * CellXCm;
                InHexMask[z * Nx + x] = Hex.ContainsSim(xCm, zCm, 0f);
            }
        }

        RecomputeHardscapeSdf();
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
                    float w = MathF.Exp(-distSq / (0.65f * rSq));
                    if (f.Type == "hill")
                        h += f.AmountCm * w;
                    else if (f.Type == "basin")
                    {
                        h -= f.AmountCm * w;
                        if (f.BedHeightCm.HasValue && distSq < rSq * 0.85f)
                        {
                            float blend = MathF.Exp(-distSq / (0.35f * rSq));
                            h = h * (1f - blend) + f.BedHeightCm.Value * blend;
                        }
                    }
                }

                if (h < preset.WaterLevelCm)
                {
                    float d = MathF.Min(1.0f, (preset.WaterLevelCm - h) / 2.2f);
                    h -= 1.4f * d * d * (3.0f - 2.0f * d);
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
        _parDirty = true;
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

    public void AddHardscapeProp(Vec3 centerCm, float radiusCm)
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
                    int idx = VoxelIndex(x, y, z);
                    float d = Vec3.Distance(new Vec3(xCm, yCm, zCm), centerCm) - radiusCm;
                    if (d < HardscapeSdfCm[idx]) HardscapeSdfCm[idx] = d;
                }
            }
        }
        _parDirty = true;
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

    public void ClearLeafAreaDensity() => Array.Clear(LeafAreaDensity);

    public void AddLeafAreaAt(Vec3 posCm, float ladAmount)
    {
        WorldToVoxel(posCm, out int x, out int y, out int z);
        LeafAreaDensity[VoxelIndex(x, y, z)] += ladAmount;
    }

    public void StepMicroclimate(float dtDays, float[] capillaryMoisture2D)
    {
        _ambientMistBoost = MathF.Max(0f, _ambientMistBoost - dtDays * 2.5f);

        if (_parDirty)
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
                    var w = HexDomain.SimToWorldXZ(xCm, zCm);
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
                    par *= MathF.Exp(-0.55f * lad);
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

    public float SampleMoisture(Vec3 posCm)
    {
        WorldToVoxel(posCm, out int x, out int y, out int z);
        return Moisture[VoxelIndex(x, y, z)];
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
}
