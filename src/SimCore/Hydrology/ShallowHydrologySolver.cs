using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;

namespace VivariumMk2.SimCore.Hydrology;

public sealed class WaterSpring
{
    public int Id { get; set; }
    public float XCm { get; set; }
    public float ZCm { get; set; }
    public float FlowRateCmPerSec { get; set; } = 4.5f;
    public float RadiusCm { get; set; } = 1.6f;
}

/// <summary>
/// 2.5D depth-coupled virtual-pipe fill-and-spill shallow hydrology solver (Mei, Decaudin, & Hu 2007).
/// Supports a constant-head water table, continuous springs, clean rim spillover, and flow velocity/turbulence fields.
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
    public readonly float[] VelocityX = new float[Count];
    public readonly float[] VelocityZ = new float[Count];
    public readonly float[] Turbulence = new float[Count];

    public readonly List<WaterSpring> Springs = new();
    public bool WaterTableEnabled { get; set; } = false;
    public float WaterTableCm { get; set; } = 4.4f;
    public bool RimSpilloverEnabled { get; set; } = false;

    // Virtual pipe outflow fluxes: Left, Right, Down, Up
    private readonly float[] _fluxL = new float[Count];
    private readonly float[] _fluxR = new float[Count];
    private readonly float[] _fluxD = new float[Count];
    private readonly float[] _fluxU = new float[Count];
    private readonly float[] _moistureScratch = new float[Count];
    private readonly float[] _springBoil = new float[Count];

    private readonly bool[]? _inHexMask;
    private readonly bool[]? _isRimCell;
    private int _nextSpringId = 1;

    public ShallowHydrologySolver(float[] terrainHeightCm, bool[]? inHexMask = null)
    {
        _inHexMask = inHexMask;
        if (_inHexMask != null)
        {
            _isRimCell = new bool[Count];
            for (int z = 0; z < Nz; z++)
            {
                for (int x = 0; x < Nx; x++)
                {
                    int i = z * Nx + x;
                    if (!_inHexMask[i]) continue;
                    bool rim = x == 0 || x == Nx - 1 || z == 0 || z == Nz - 1
                        || !_inHexMask[i - 1] || !_inHexMask[i + 1]
                        || !_inHexMask[i - Nx] || !_inHexMask[i + Nx];
                    _isRimCell[i] = rim;
                }
            }
        }
        Array.Copy(terrainHeightCm, BedHeightCm, Count);
        SeedInitialCreekWater();
    }

    public WaterSpring AddSpring(float xCm, float zCm, float flowRateCmPerSec = 4.5f, float radiusCm = 1.6f)
    {
        var spring = new WaterSpring
        {
            Id = _nextSpringId++,
            XCm = xCm,
            ZCm = zCm,
            FlowRateCmPerSec = System.Math.Clamp(flowRateCmPerSec, 0.5f, 20.0f),
            RadiusCm = System.Math.Clamp(radiusCm, 0.5f, 6.0f)
        };
        Springs.Add(spring);
        return spring;
    }

    public bool RemoveSpring(int id)
    {
        for (int i = 0; i < Springs.Count; i++)
        {
            if (Springs[i].Id == id)
            {
                Springs.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    public WaterSpring? FindNearestSpring(float xCm, float zCm, float maxDistCm = 2.4f)
    {
        WaterSpring? best = null;
        float bestSq = maxDistCm * maxDistCm;
        for (int i = 0; i < Springs.Count; i++)
        {
            var s = Springs[i];
            float dx = s.XCm - xCm;
            float dz = s.ZCm - zCm;
            float d2 = dx * dx + dz * dz;
            if (d2 <= bestSq)
            {
                bestSq = d2;
                best = s;
            }
        }
        return best;
    }

    public void ClearSprings()
    {
        Springs.Clear();
        _nextSpringId = 1;
    }

    public void ConfigureWaterTable(float waterTableCm, bool enabled = true, bool rimSpillover = true)
    {
        WaterTableCm = waterTableCm;
        WaterTableEnabled = enabled;
        RimSpilloverEnabled = rimSpillover;
    }

    public void EnforceWaterTableImmediate()
    {
        if (!WaterTableEnabled) return;
        for (int i = 0; i < Count; i++)
        {
            if (_inHexMask != null && !_inHexMask[i]) continue;
            float effBed = BedHeightCm[i] + MineralDamCm[i];
            if (effBed < WaterTableCm)
            {
                float target = WaterTableCm - effBed;
                if (WaterDepthCm[i] < target)
                    WaterDepthCm[i] = target;
                CapillaryMoisture[i] = 1.0f;
            }
        }
    }

    public void SeedInitialCreekWater(float targetWaterLevelCm = 4.65f, float dryBankMoisture = 0.48f)
    {
        WaterTableCm = targetWaterLevelCm;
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
        Array.Clear(_fluxL);
        Array.Clear(_fluxR);
        Array.Clear(_fluxD);
        Array.Clear(_fluxU);
        Array.Clear(VelocityX);
        Array.Clear(VelocityZ);
        Array.Clear(Turbulence);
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
    /// Advances depth-coupled virtual-pipe shallow water flow, spring inflows, water table recharge/absorption,
    /// rim spillover, and flow velocity/turbulence fields.
    /// </summary>
    public void StepWater(float dtSec, int substeps = 4, float damping = 0.92f)
    {
        if (dtSec <= 0f) return;

        int effSubsteps = System.Math.Clamp(
            System.Math.Max(substeps, (int)MathF.Ceiling(dtSec / 0.008f)),
            1, 16);
        float subDt = dtSec / effSubsteps;
        float cellX = 60.0f / Nx;
        float cellZ = 60.0f / Nz;
        float minWaterTable = WaterTableEnabled ? WaterTableCm : float.NegativeInfinity;

        Array.Clear(_springBoil);

        for (int s = 0; s < effSubsteps; s++)
        {
            // 1. Continuous spring inflows
            for (int spIdx = 0; spIdx < Springs.Count; spIdx++)
            {
                var sp = Springs[spIdx];
                float rSq = MathF.Max(0.25f, sp.RadiusCm * sp.RadiusCm);
                int minX = System.Math.Clamp((int)((sp.XCm - sp.RadiusCm) / cellX), 0, Nx - 1);
                int maxX = System.Math.Clamp((int)((sp.XCm + sp.RadiusCm) / cellX), 0, Nx - 1);
                int minZ = System.Math.Clamp((int)((sp.ZCm - sp.RadiusCm) / cellZ), 0, Nz - 1);
                int maxZ = System.Math.Clamp((int)((sp.ZCm + sp.RadiusCm) / cellZ), 0, Nz - 1);

                float wSum = 0f;
                for (int z = minZ; z <= maxZ; z++)
                {
                    float cz = (z + 0.5f) * cellZ;
                    for (int x = minX; x <= maxX; x++)
                    {
                        int idx = z * Nx + x;
                        if (_inHexMask != null && !_inHexMask[idx]) continue;
                        float cx = (x + 0.5f) * cellX;
                        float d2 = (cx - sp.XCm) * (cx - sp.XCm) + (cz - sp.ZCm) * (cz - sp.ZCm);
                        if (d2 <= rSq)
                            wSum += 1.0f - MathF.Sqrt(d2 / rSq);
                    }
                }

                float addTotal = sp.FlowRateCmPerSec * subDt;
                if (wSum > 1e-5f)
                {
                    for (int z = minZ; z <= maxZ; z++)
                    {
                        float cz = (z + 0.5f) * cellZ;
                        for (int x = minX; x <= maxX; x++)
                        {
                            int idx = z * Nx + x;
                            if (_inHexMask != null && !_inHexMask[idx]) continue;
                            float cx = (x + 0.5f) * cellX;
                            float d2 = (cx - sp.XCm) * (cx - sp.XCm) + (cz - sp.ZCm) * (cz - sp.ZCm);
                            if (d2 > rSq) continue;
                            float w = (1.0f - MathF.Sqrt(d2 / rSq)) / wSum;
                            WaterDepthCm[idx] = System.Math.Clamp(WaterDepthCm[idx] + addTotal * w, 0f, 18f);
                            CapillaryMoisture[idx] = 1.0f;
                            _springBoil[idx] = MathF.Max(_springBoil[idx], System.Math.Clamp(w * 2.4f, 0.25f, 1.0f));
                        }
                    }
                }
                else
                {
                    int cx = System.Math.Clamp((int)(sp.XCm / cellX), 0, Nx - 1);
                    int cz = System.Math.Clamp((int)(sp.ZCm / cellZ), 0, Nz - 1);
                    int idx = cz * Nx + cx;
                    if (_inHexMask == null || _inHexMask[idx])
                    {
                        WaterDepthCm[idx] = System.Math.Clamp(WaterDepthCm[idx] + addTotal, 0f, 18f);
                        CapillaryMoisture[idx] = 1.0f;
                        _springBoil[idx] = 1.0f;
                    }
                }
            }

            // 2. Depth-coupled virtual-pipe outflow computation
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

                    float d = WaterDepthCm[i];
                    if (d <= 1e-6f)
                    {
                        _fluxL[i] = _fluxR[i] = _fluxD[i] = _fluxU[i] = 0f;
                        continue;
                    }

                    float effBed = BedHeightCm[i] + MineralDamCm[i];
                    float h = effBed + d;
                    float pipeK = 22.0f * MathF.Min(d, 3.0f);
                    float localDecay = MathF.Exp(-(4.2f + 1.8f / (d + 0.25f)) * subDt);
                    float rimThresh = WaterTableEnabled ? MathF.Max(effBed, minWaterTable) : effBed;

                    float fL = 0f, fR = 0f, fD = 0f, fU = 0f;

                    if (x > 0 && (_inHexMask == null || _inHexMask[i - 1]))
                        fL = MathF.Max(0f, _fluxL[i] * localDecay + subDt * pipeK * (h - (BedHeightCm[i - 1] + MineralDamCm[i - 1] + WaterDepthCm[i - 1])));
                    else if (RimSpilloverEnabled && h > rimThresh)
                        fL = MathF.Max(0f, _fluxL[i] * localDecay + subDt * pipeK * (h - rimThresh));

                    if (x < Nx - 1 && (_inHexMask == null || _inHexMask[i + 1]))
                        fR = MathF.Max(0f, _fluxR[i] * localDecay + subDt * pipeK * (h - (BedHeightCm[i + 1] + MineralDamCm[i + 1] + WaterDepthCm[i + 1])));
                    else if (RimSpilloverEnabled && h > rimThresh)
                        fR = MathF.Max(0f, _fluxR[i] * localDecay + subDt * pipeK * (h - rimThresh));

                    if (z > 0 && (_inHexMask == null || _inHexMask[i - Nx]))
                        fD = MathF.Max(0f, _fluxD[i] * localDecay + subDt * pipeK * (h - (BedHeightCm[i - Nx] + MineralDamCm[i - Nx] + WaterDepthCm[i - Nx])));
                    else if (RimSpilloverEnabled && h > rimThresh)
                        fD = MathF.Max(0f, _fluxD[i] * localDecay + subDt * pipeK * (h - rimThresh));

                    if (z < Nz - 1 && (_inHexMask == null || _inHexMask[i + Nx]))
                        fU = MathF.Max(0f, _fluxU[i] * localDecay + subDt * pipeK * (h - (BedHeightCm[i + Nx] + MineralDamCm[i + Nx] + WaterDepthCm[i + Nx])));
                    else if (RimSpilloverEnabled && h > rimThresh)
                        fU = MathF.Max(0f, _fluxU[i] * localDecay + subDt * pipeK * (h - rimThresh));

                    float totalOut = (fL + fR + fD + fU) * subDt;
                    if (totalOut > d && totalOut > 1e-8f)
                    {
                        float k = d / totalOut;
                        fL *= k; fR *= k; fD *= k; fU *= k;
                    }

                    _fluxL[i] = fL;
                    _fluxR[i] = fR;
                    _fluxD[i] = fD;
                    _fluxU[i] = fU;
                }
            }

            // 3. Flux integration + constant-head water table
            float rechargeAlpha = 1f - MathF.Exp(-14f * subDt);
            float absorbAlpha = 1f - MathF.Exp(-2.5f * subDt);

            for (int z = 0; z < Nz; z++)
            {
                for (int x = 0; x < Nx; x++)
                {
                    int i = z * Nx + x;
                    if (_inHexMask != null && !_inHexMask[i])
                    {
                        WaterDepthCm[i] = 0f;
                        FlowFlux[i] = 0f;
                        continue;
                    }

                    float inflow = 0f;
                    if (x > 0) inflow += _fluxR[i - 1];
                    if (x < Nx - 1) inflow += _fluxL[i + 1];
                    if (z > 0) inflow += _fluxU[i - Nx];
                    if (z < Nz - 1) inflow += _fluxD[i + Nx];

                    float outflow = _fluxL[i] + _fluxR[i] + _fluxD[i] + _fluxU[i];
                    FlowFlux[i] = outflow;
                    float nextDepth = MathF.Max(0f, WaterDepthCm[i] + (inflow - outflow) * subDt);

                    if (WaterTableEnabled)
                    {
                        float effBed = BedHeightCm[i] + MineralDamCm[i];
                        if (effBed < WaterTableCm)
                        {
                            float targetDepth = WaterTableCm - effBed;
                            nextDepth = nextDepth < targetDepth
                                ? nextDepth + (targetDepth - nextDepth) * rechargeAlpha
                                : nextDepth + (targetDepth - nextDepth) * absorbAlpha;
                        }
                    }

                    WaterDepthCm[i] = nextDepth;
                }
            }
        }

        // 4. Compute smoothed 2D flow velocity & turbulence for rendering and ecology
        float velSmooth = 1f - MathF.Exp(-10f * dtSec);
        float turbDecay = MathF.Exp(-3.5f * dtSec);

        for (int z = 0; z < Nz; z++)
        {
            for (int x = 0; x < Nx; x++)
            {
                int i = z * Nx + x;
                if ((_inHexMask != null && !_inHexMask[i]) || WaterDepthCm[i] <= 0.02f)
                {
                    VelocityX[i] *= (1f - velSmooth);
                    VelocityZ[i] *= (1f - velSmooth);
                    Turbulence[i] *= turbDecay;
                    continue;
                }

                float inL = x > 0 ? _fluxR[i - 1] : 0f;
                float inR = x < Nx - 1 ? _fluxL[i + 1] : 0f;
                float inD = z > 0 ? _fluxU[i - Nx] : 0f;
                float inU = z < Nz - 1 ? _fluxD[i + Nx] : 0f;

                float qx = 0.5f * ((inL - _fluxL[i]) + (_fluxR[i] - inR));
                float qz = 0.5f * ((inD - _fluxD[i]) + (_fluxU[i] - inU));

                float effD = MathF.Max(WaterDepthCm[i], 0.22f);
                float vx = System.Math.Clamp(qx / effD, -10f, 10f);
                float vz = System.Math.Clamp(qz / effD, -10f, 10f);

                VelocityX[i] += (vx - VelocityX[i]) * velSmooth;
                VelocityZ[i] += (vz - VelocityZ[i]) * velSmooth;

                float speed = MathF.Sqrt(VelocityX[i] * VelocityX[i] + VelocityZ[i] * VelocityZ[i]);
                float hC = BedHeightCm[i] + MineralDamCm[i] + WaterDepthCm[i];
                float hL = x > 0 ? BedHeightCm[i - 1] + MineralDamCm[i - 1] + WaterDepthCm[i - 1] : hC;
                float hR = x < Nx - 1 ? BedHeightCm[i + 1] + MineralDamCm[i + 1] + WaterDepthCm[i + 1] : hC;
                float hD = z > 0 ? BedHeightCm[i - Nx] + MineralDamCm[i - Nx] + WaterDepthCm[i - Nx] : hC;
                float hU = z < Nz - 1 ? BedHeightCm[i + Nx] + MineralDamCm[i + Nx] + WaterDepthCm[i + Nx] : hC;
                float slope = MathF.Max(MathF.Abs(hR - hL), MathF.Abs(hU - hD)) * 0.5f;

                float targetTurb = System.Math.Clamp(
                    (speed - 0.55f) * 0.35f + MathF.Max(0f, slope - 0.18f) * 0.65f + _springBoil[i] * 0.85f,
                    0f, 1f);
                Turbulence[i] = MathF.Max(Turbulence[i] * turbDecay, targetTurb);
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

    public Vec2 SampleMoistureGradient(Vec3 posCm)
    {
        float cell = 60.0f / Nx;
        int x = System.Math.Clamp((int)(posCm.X / cell), 0, Nx - 1);
        int z = System.Math.Clamp((int)(posCm.Z / cell), 0, Nz - 1);
        float gx = x > 0 && x < Nx - 1 ? (CapillaryMoisture[z * Nx + x + 1] - CapillaryMoisture[z * Nx + x - 1]) * 0.5f : 0f;
        float gz = z > 0 && z < Nz - 1 ? (CapillaryMoisture[(z + 1) * Nx + x] - CapillaryMoisture[(z - 1) * Nx + x]) * 0.5f : 0f;
        return new Vec2(gx, gz);
    }
}
