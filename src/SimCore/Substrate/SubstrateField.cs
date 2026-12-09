using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;

namespace VivariumMk2.SimCore.Substrate;

public struct LitterToken
{
    public int Id;
    public Vec3 PositionCm;
    public float BiomassMg;
    public float NRatio;
    public float CaRatio;
    public float AgeDays;
    public bool Active;
}

/// <summary>
/// Tracks per-cell substrate nutrient pools: coarse litter, faecal humus, dissolved Nitrogen (N),
/// surface Calcium (Ca), and soil aeration (boosted by Glass-Edge Aerators).
/// </summary>
public sealed class SubstrateField
{
    public const int Nx = MicroclimateGrid.Nx;
    public const int Nz = MicroclimateGrid.Nz;
    public const int Count = Nx * Nz;

    public readonly float[] CoarseLitter = new float[Count];
    public readonly float[] FaecalHumus = new float[Count];
    public readonly float[] DissolvedNitrogen = new float[Count];
    public readonly float[] SurfaceCalcium = new float[Count];
    public readonly float[] Aeration = new float[Count];

    public readonly List<LitterToken> LitterTokens = new(256);
    private int _nextLitterId = 1;
    public int TotalLitterSpawned { get; private set; }

    public SubstrateField()
    {
        for (int i = 0; i < Count; i++)
        {
            DissolvedNitrogen[i] = 0.35f;
            SurfaceCalcium[i] = 0.15f;
            Aeration[i] = 0.35f;
            CoarseLitter[i] = 0.05f;
        }
    }

    public void SpawnLitterToken(Vec3 posCm, float biomassMg, float nRatio, float caRatio)
    {
        TotalLitterSpawned++;
        // Reuse inactive slot to avoid allocations
        for (int i = 0; i < LitterTokens.Count; i++)
        {
            if (!LitterTokens[i].Active)
            {
                LitterTokens[i] = new LitterToken
                {
                    Id = _nextLitterId++,
                    PositionCm = posCm,
                    BiomassMg = biomassMg,
                    NRatio = nRatio,
                    CaRatio = caRatio,
                    AgeDays = 0f,
                    Active = true
                };
                AddCoarseLitterAt(posCm, biomassMg * 0.01f);
                return;
            }
        }

        if (LitterTokens.Count < 400)
        {
            LitterTokens.Add(new LitterToken
            {
                Id = _nextLitterId++,
                PositionCm = posCm,
                BiomassMg = biomassMg,
                NRatio = nRatio,
                CaRatio = caRatio,
                AgeDays = 0f,
                Active = true
            });
            AddCoarseLitterAt(posCm, biomassMg * 0.01f);
        }
    }

    public void AddCoarseLitterAt(Vec3 posCm, float amount)
    {
        int idx = PosToFloorIndex(posCm);
        CoarseLitter[idx] = System.Math.Clamp(CoarseLitter[idx] + amount, 0f, 5f);
    }

    public void DepositFaecalPellet(Vec3 posCm, float humusAmount, float nitrogenAmount, float calciumAmount)
    {
        int idx = PosToFloorIndex(posCm);
        FaecalHumus[idx] = System.Math.Clamp(FaecalHumus[idx] + humusAmount, 0f, 5f);
        DissolvedNitrogen[idx] = System.Math.Clamp(DissolvedNitrogen[idx] + nitrogenAmount, 0f, 3f);
        SurfaceCalcium[idx] = System.Math.Clamp(SurfaceCalcium[idx] + calciumAmount, 0f, 3f);
    }

    public void StepDecomposition(float dtDays, float[] capillaryMoisture) =>
        StepDecomposition(dtDays, capillaryMoisture, null);

    public void StepDecomposition(float dtDays, float[] capillaryMoisture, float[]? physarumTrail)
    {
        for (int i = 0; i < Count; i++)
        {
            float m = capillaryMoisture[i];
            float mycorrhizalBoost = physarumTrail != null && i < physarumTrail.Length && physarumTrail[i] > 0.2f ? 1.35f : 1.0f;
            float microbialFactor = (0.4f + 0.6f * Aeration[i]) * (0.3f + 0.7f * m) * mycorrhizalBoost;

            // Slow passive microbial breakdown of coarse litter (much slower than shredder conversion)
            float passiveDecayed = CoarseLitter[i] * 0.022f * microbialFactor * dtDays;
            CoarseLitter[i] = MathF.Max(0f, CoarseLitter[i] - passiveDecayed);
            DissolvedNitrogen[i] = System.Math.Clamp(DissolvedNitrogen[i] + passiveDecayed * 0.22f, 0f, 3f);

            // Faecal humus mineralizes into dissolved N rapidly
            float mineralized = FaecalHumus[i] * 0.14f * microbialFactor * dtDays;
            FaecalHumus[i] = MathF.Max(0f, FaecalHumus[i] - mineralized);
            DissolvedNitrogen[i] = System.Math.Clamp(DissolvedNitrogen[i] + mineralized * 0.55f, 0f, 3f);

            // Gentle aeration relaxation toward baseline
            Aeration[i] = Aeration[i] + (0.35f - Aeration[i]) * (0.04f * dtDays);
        }

        for (int i = 0; i < LitterTokens.Count; i++)
        {
            var tok = LitterTokens[i];
            if (!tok.Active) continue;
            tok.AgeDays += dtDays;
            int tokCell = PosToFloorIndex(tok.PositionCm);
            float passiveRate = 0.28f * (0.5f + 0.5f * Aeration[tokCell]) * (0.4f + 0.6f * capillaryMoisture[tokCell]);
            tok.BiomassMg -= passiveRate * dtDays;
            if (tok.BiomassMg <= 0.05f)
            {
                int idx = PosToFloorIndex(tok.PositionCm);
                AddNitrogenRadius(tok.PositionCm, 2.5f, 0.06f, 2.0f);
                SurfaceCalcium[idx] = System.Math.Clamp(SurfaceCalcium[idx] + tok.CaRatio * 0.15f, 0f, 3f);
                tok.Active = false;
            }
            LitterTokens[i] = tok;
        }
    }

    public static int PosToFloorIndex(Vec3 posCm)
    {
        int x = System.Math.Clamp((int)(posCm.X / (60f / Nx)), 0, Nx - 1);
        int z = System.Math.Clamp((int)(posCm.Z / (60f / Nz)), 0, Nz - 1);
        return z * Nx + x;
    }

    public float SampleNitrogen(Vec3 posCm) => DissolvedNitrogen[PosToFloorIndex(posCm)];

    public void ConsumeNitrogen(Vec3 posCm, float amount)
    {
        int idx = PosToFloorIndex(posCm);
        DissolvedNitrogen[idx] = MathF.Max(0.02f, DissolvedNitrogen[idx] - amount);
    }

    public void ConsumeNitrogenRadius(Vec3 rootPos, float radiusCm, float amount)
    {
        if (amount <= 0f || radiusCm <= 0f) return;
        float cell = 60f / Nx;
        float rSq = radiusCm * radiusCm;
        int cx = System.Math.Clamp((int)(rootPos.X / cell), 0, Nx - 1);
        int cz = System.Math.Clamp((int)(rootPos.Z / cell), 0, Nz - 1);
        int reach = (int)MathF.Ceiling(radiusCm / cell);

        for (int z = System.Math.Max(0, cz - reach); z <= System.Math.Min(Nz - 1, cz + reach); z++)
        {
            float zc = (z + 0.5f) * cell;
            float dz = zc - rootPos.Z;
            for (int x = System.Math.Max(0, cx - reach); x <= System.Math.Min(Nx - 1, cx + reach); x++)
            {
                float xc = (x + 0.5f) * cell;
                float dx = xc - rootPos.X;
                float dSq = dx * dx + dz * dz;
                if (dSq > rSq) continue;
                int idx = z * Nx + x;
                float w = 1.0f - MathF.Sqrt(dSq / rSq);
                DissolvedNitrogen[idx] = MathF.Max(0.025f, DissolvedNitrogen[idx] - amount * w);
            }
        }
    }

    public void AddNitrogenRadius(Vec3 centerCm, float radiusCm, float amount, float cap = 2.0f)
    {
        if (amount <= 0f || radiusCm <= 0f) return;
        float cell = 60f / Nx;
        float rSq = radiusCm * radiusCm;
        int cx = System.Math.Clamp((int)(centerCm.X / cell), 0, Nx - 1);
        int cz = System.Math.Clamp((int)(centerCm.Z / cell), 0, Nz - 1);
        int reach = (int)MathF.Ceiling(radiusCm / cell);

        for (int z = System.Math.Max(0, cz - reach); z <= System.Math.Min(Nz - 1, cz + reach); z++)
        {
            float zc = (z + 0.5f) * cell;
            float dz = zc - centerCm.Z;
            for (int x = System.Math.Max(0, cx - reach); x <= System.Math.Min(Nx - 1, cx + reach); x++)
            {
                float xc = (x + 0.5f) * cell;
                float dx = xc - centerCm.X;
                float dSq = dx * dx + dz * dz;
                if (dSq > rSq) continue;
                int idx = z * Nx + x;
                if (DissolvedNitrogen[idx] >= cap) continue;
                float w = 1.0f - MathF.Sqrt(dSq / rSq);
                DissolvedNitrogen[idx] = System.Math.Clamp(DissolvedNitrogen[idx] + amount * w, 0f, cap);
            }
        }
    }

    public void FixNitrogenRadius(Vec3 rootPos, float radiusCm, float amount, float cap)
    {
        if (amount <= 0f || radiusCm <= 0f) return;
        float cell = 60f / Nx;
        float rSq = radiusCm * radiusCm;
        int cx = System.Math.Clamp((int)(rootPos.X / cell), 0, Nx - 1);
        int cz = System.Math.Clamp((int)(rootPos.Z / cell), 0, Nz - 1);
        int reach = (int)MathF.Ceiling(radiusCm / cell);

        for (int z = System.Math.Max(0, cz - reach); z <= System.Math.Min(Nz - 1, cz + reach); z++)
        {
            float zc = (z + 0.5f) * cell;
            float dz = zc - rootPos.Z;
            for (int x = System.Math.Max(0, cx - reach); x <= System.Math.Min(Nx - 1, cx + reach); x++)
            {
                float xc = (x + 0.5f) * cell;
                float dx = xc - rootPos.X;
                float dSq = dx * dx + dz * dz;
                if (dSq > rSq) continue;
                int idx = z * Nx + x;
                if (DissolvedNitrogen[idx] >= cap) continue;
                float w = 1.0f - MathF.Sqrt(dSq / rSq);
                DissolvedNitrogen[idx] = System.Math.Clamp(DissolvedNitrogen[idx] + amount * w, 0f, cap);
            }
        }
    }

    public float ConsumeLitterRadius(Vec3 posCm, float radiusCm, float amount)
    {
        if (amount <= 0f || radiusCm <= 0f) return 0f;
        float consumed = 0f;
        float cell = 60f / Nx;
        float rSq = radiusCm * radiusCm;
        int cx = System.Math.Clamp((int)(posCm.X / cell), 0, Nx - 1);
        int cz = System.Math.Clamp((int)(posCm.Z / cell), 0, Nz - 1);
        int reach = (int)MathF.Ceiling(radiusCm / cell);

        for (int z = System.Math.Max(0, cz - reach); z <= System.Math.Min(Nz - 1, cz + reach); z++)
        {
            float zc = (z + 0.5f) * cell;
            float dz = zc - posCm.Z;
            for (int x = System.Math.Max(0, cx - reach); x <= System.Math.Min(Nx - 1, cx + reach); x++)
            {
                float xc = (x + 0.5f) * cell;
                float dx = xc - posCm.X;
                float dSq = dx * dx + dz * dz;
                if (dSq > rSq) continue;
                int idx = z * Nx + x;
                float w = 1.0f - MathF.Sqrt(dSq / rSq);
                float take = MathF.Min(CoarseLitter[idx], amount * w);
                CoarseLitter[idx] -= take;
                consumed += take;
            }
        }
        return consumed;
    }

    public float SampleLitter(Vec3 posCm) => CoarseLitter[PosToFloorIndex(posCm)];

    public Vec2 SampleNitrogenGradient(Vec3 posCm)
    {
        float cell = 60f / Nx;
        int x = System.Math.Clamp((int)(posCm.X / cell), 0, Nx - 1);
        int z = System.Math.Clamp((int)(posCm.Z / cell), 0, Nz - 1);
        float gx = x > 0 && x < Nx - 1 ? (DissolvedNitrogen[z * Nx + x + 1] - DissolvedNitrogen[z * Nx + x - 1]) * 0.5f : 0f;
        float gz = z > 0 && z < Nz - 1 ? (DissolvedNitrogen[(z + 1) * Nx + x] - DissolvedNitrogen[(z - 1) * Nx + x]) * 0.5f : 0f;
        return new Vec2(gx, gz);
    }

    public Vec2 SampleLitterGradient(Vec3 posCm)
    {
        float cell = 60f / Nx;
        int x = System.Math.Clamp((int)(posCm.X / cell), 0, Nx - 1);
        int z = System.Math.Clamp((int)(posCm.Z / cell), 0, Nz - 1);
        float gx = x > 0 && x < Nx - 1 ? (CoarseLitter[z * Nx + x + 1] - CoarseLitter[z * Nx + x - 1]) * 0.5f : 0f;
        float gz = z > 0 && z < Nz - 1 ? (CoarseLitter[(z + 1) * Nx + x] - CoarseLitter[(z - 1) * Nx + x]) * 0.5f : 0f;
        return new Vec2(gx, gz);
    }
}
