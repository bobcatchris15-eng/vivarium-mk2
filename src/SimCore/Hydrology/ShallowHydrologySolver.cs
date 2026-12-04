using VivariumMk2.SimCore.Microclimate;

namespace VivariumMk2.SimCore.Hydrology;

/// <summary>
/// 2.5D overdamped virtual-pipe fill-and-spill shallow hydrology solver (Mei, Decaudin, & Hu 2007).
/// Strictly conserves water volume across the 64x64 vivarium floor and diffuses capillary wetness.
/// </summary>
public sealed class ShallowHydrologySolver
{
    public const int Nx = MicroclimateGrid.Nx;
    public const int Nz = MicroclimateGrid.Nz;
    public const int Count = Nx * Nz;

    public readonly float[] BedHeightCm = new float[Count];
    public readonly float[] MineralDamCm = new float[Count];
    public readonly float[] WaterDepthCm = new float[Count];
    public readonly float[] CapillaryMoisture = new float[Count];
    public readonly float[] FlowFlux = new float[Count];

    // Virtual pipe outflow fluxes: Left, Right, Down, Up
    private readonly float[] _fluxL = new float[Count];
    private readonly float[] _fluxR = new float[Count];
    private readonly float[] _fluxD = new float[Count];
    private readonly float[] _fluxU = new float[Count];
    private readonly float[] _moistureScratch = new float[Count];

    private readonly bool[]? _inHexMask;

    public ShallowHydrologySolver(float[] terrainHeightCm, bool[]? inHexMask = null)
    {
        _inHexMask = inHexMask;
        Array.Copy(terrainHeightCm, BedHeightCm, Count);
        SeedInitialCreekWater();
    }

    public void SeedInitialCreekWater(float targetWaterLevelCm = 4.65f, float dryBankMoisture = 0.48f)
    {
        for (int i = 0; i < Count; i++)
        {
            if (_inHexMask != null && !_inHexMask[i])
            {
                WaterDepthCm[i] = 0f;
                CapillaryMoisture[i] = 0.2f;
                continue;
            }
            float effBed = BedHeightCm[i] + MineralDamCm[i];
            WaterDepthCm[i] = MathF.Max(0f, targetWaterLevelCm - effBed);
            CapillaryMoisture[i] = WaterDepthCm[i] > 0.02f ? 1.0f : dryBankMoisture;
        }
    }

    public float TotalWaterVolumeCm3(float cellAreaCm2)
    {
        double sum = 0.0;
        for (int i = 0; i < Count; i++) sum += WaterDepthCm[i];
        return (float)(sum * cellAreaCm2);
    }

    public void AddMineralCrust(int idx, float deltaCm)
    {
        MineralDamCm[idx] = System.Math.Clamp(MineralDamCm[idx] + deltaCm, 0f, 1.8f);
    }

    /// <summary>
    /// Advances virtual-pipe shallow water flow with strict mass conservation (zero evaporation/inflow unless requested).
    /// </summary>
    public void StepWater(float dtSec, int substeps = 4, float damping = 0.92f)
    {
        float subDt = dtSec / System.Math.Max(1, substeps);
        const float pipeFactor = 14.0f;

        for (int s = 0; s < substeps; s++)
        {
            for (int z = 0; z < Nz; z++)
            {
                for (int x = 0; x < Nx; x++)
                {
                    int i = z * Nx + x;
                    if (_inHexMask != null && !_inHexMask[i])
                    {
                        _fluxL[i] = _fluxR[i] = _fluxD[i] = _fluxU[i] = 0f;
                        continue;
                    }
                    float h = BedHeightCm[i] + MineralDamCm[i] + WaterDepthCm[i];

                    float fL = (x > 0 && (_inHexMask == null || _inHexMask[i - 1])) ? MathF.Max(0f, _fluxL[i] * damping + subDt * pipeFactor * (h - (BedHeightCm[i - 1] + MineralDamCm[i - 1] + WaterDepthCm[i - 1]))) : 0f;
                    float fR = (x < Nx - 1 && (_inHexMask == null || _inHexMask[i + 1])) ? MathF.Max(0f, _fluxR[i] * damping + subDt * pipeFactor * (h - (BedHeightCm[i + 1] + MineralDamCm[i + 1] + WaterDepthCm[i + 1]))) : 0f;
                    float fD = (z > 0 && (_inHexMask == null || _inHexMask[i - Nx])) ? MathF.Max(0f, _fluxD[i] * damping + subDt * pipeFactor * (h - (BedHeightCm[i - Nx] + MineralDamCm[i - Nx] + WaterDepthCm[i - Nx]))) : 0f;
                    float fU = (z < Nz - 1 && (_inHexMask == null || _inHexMask[i + Nx])) ? MathF.Max(0f, _fluxU[i] * damping + subDt * pipeFactor * (h - (BedHeightCm[i + Nx] + MineralDamCm[i + Nx] + WaterDepthCm[i + Nx]))) : 0f;

                    float totalOut = (fL + fR + fD + fU) * subDt;
                    if (totalOut > WaterDepthCm[i] && totalOut > 1e-8f)
                    {
                        float k = WaterDepthCm[i] / totalOut;
                        fL *= k; fR *= k; fD *= k; fU *= k;
                    }

                    _fluxL[i] = fL;
                    _fluxR[i] = fR;
                    _fluxD[i] = fD;
                    _fluxU[i] = fU;
                }
            }

            for (int z = 0; z < Nz; z++)
            {
                for (int x = 0; x < Nx; x++)
                {
                    int i = z * Nx + x;
                    float inflow = 0f;
                    if (x > 0) inflow += _fluxR[i - 1];
                    if (x < Nx - 1) inflow += _fluxL[i + 1];
                    if (z > 0) inflow += _fluxU[i - Nx];
                    if (z < Nz - 1) inflow += _fluxD[i + Nx];

                    float outflow = _fluxL[i] + _fluxR[i] + _fluxD[i] + _fluxU[i];
                    FlowFlux[i] = outflow;
                    if (_inHexMask != null && !_inHexMask[i])
                        WaterDepthCm[i] = 0f;
                    else
                        WaterDepthCm[i] = MathF.Max(0f, WaterDepthCm[i] + (inflow - outflow) * subDt);
                }
            }
        }
    }

    public void StepCapillaryDiffusion(float[] aerationField, float mistAdd, float moistureFloor = 0.48f)
    {
        for (int z = 0; z < Nz; z++)
        {
            for (int x = 0; x < Nx; x++)
            {
                int i = z * Nx + x;
                if (WaterDepthCm[i] > 0.04f)
                {
                    _moistureScratch[i] = 1.0f;
                    continue;
                }

                float sum = CapillaryMoisture[i] * 2.0f;
                float weight = 2.0f;

                if (x > 0) { sum += CapillaryMoisture[i - 1]; weight += 1f; }
                if (x < Nx - 1) { sum += CapillaryMoisture[i + 1]; weight += 1f; }
                if (z > 0) { sum += CapillaryMoisture[i - Nx]; weight += 1f; }
                if (z < Nz - 1) { sum += CapillaryMoisture[i + Nx]; weight += 1f; }

                float avg = sum / weight;
                float drainRate = 0.002f + 0.003f * aerationField[i];
                float target = System.Math.Clamp(avg - drainRate + mistAdd, moistureFloor, 0.98f);
                _moistureScratch[i] = CapillaryMoisture[i] + (target - CapillaryMoisture[i]) * 0.25f;
            }
        }
        Array.Copy(_moistureScratch, CapillaryMoisture, Count);
    }
}
