using VivariumMk2.SimCore.Layout;
using VivariumMk2.SimCore.Math;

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

    private readonly VivariumLayout _layout;
    private bool _parDirty = true;
    private float _growLightIntensity = 1.0f;
    private float _ambientMistBoost = 0.0f;

    public MicroclimateGrid(VivariumLayout layout)
    {
        _layout = layout;
        WidthCm = layout.DimensionsCm.Width;
        HeightCm = layout.DimensionsCm.Height;
        DepthCm = layout.DimensionsCm.Depth;

        for (int z = 0; z < Nz; z++)
        {
            float zCm = (z + 0.5f) * CellZCm;
            for (int x = 0; x < Nx; x++)
            {
                float xCm = (x + 0.5f) * CellXCm;
                TerrainHeightCm[z * Nx + x] = VivariumLayout.EvaluateTerrainHeightCm(xCm, zCm);
            }
        }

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
                    HardscapeSdfCm[idx] = _layout.EvaluateHardscapeSdfCm(new Vec3(xCm, yCm, zCm), out _);
                }
            }
        }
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
                    float temp = 19.5f + lightHeat - evapCool;
                    TemperatureC[vIdx] = System.Math.Clamp(temp, 14.0f, 30.0f);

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

                // Overhead rectangular grow-light falloff
                float edgeDist = MathF.Sqrt(dx * dx + dz * dz);
                float par = _growLightIntensity * MathF.Exp(-edgeDist * edgeDist / (2f * 16f * 16f));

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
