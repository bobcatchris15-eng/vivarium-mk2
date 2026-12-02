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

    public void StepDecomposition(float dtDays, float[] capillaryMoisture)
    {
        for (int i = 0; i < Count; i++)
        {
            float m = capillaryMoisture[i];
            float microbialFactor = (0.4f + 0.6f * Aeration[i]) * (0.3f + 0.7f * m);

            // Slow passive microbial breakdown of coarse litter (much slower than shredder conversion)
            float passiveDecayed = CoarseLitter[i] * 0.015f * microbialFactor * dtDays;
            CoarseLitter[i] = MathF.Max(0f, CoarseLitter[i] - passiveDecayed);
            DissolvedNitrogen[i] = System.Math.Clamp(DissolvedNitrogen[i] + passiveDecayed * 0.12f, 0f, 3f);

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
            // Slow passive decay if no shredder eats it
            tok.BiomassMg -= 0.18f * dtDays;
            if (tok.BiomassMg <= 0.05f)
            {
                int idx = PosToFloorIndex(tok.PositionCm);
                DissolvedNitrogen[idx] = System.Math.Clamp(DissolvedNitrogen[idx] + 0.03f, 0f, 3f);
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
}
