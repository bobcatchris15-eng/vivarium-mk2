using VivariumMk2.SimCore.Hydrology;
using VivariumMk2.SimCore.Layout;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Schema;

namespace VivariumMk2.SimCore.Flora;

public struct ColonyOrganSnap
{
    public int CellIndex;
    public Vec3 PositionCm;
    public Vec3 Normal;
    public float YawRad;
    public float ScaleCm;
    public float Maturity;
    public float Turgor;
    public float Chlorophyll;
    public float Senescence;
}

/// <summary>
/// Tracks smooth 2D surface colony coverage & thickness for Calcifying Drip-Moss and Turgor Bladder-Lichen,
/// generating instanced tufts/blisters along advancing fronts without popping.
/// </summary>
public sealed class SurfaceColonyField
{
    public const int Nx = MicroclimateGrid.Nx;
    public const int Nz = MicroclimateGrid.Nz;
    public const int Count = Nx * Nz;

    public readonly float[] MossCoverage = new float[Count];
    public readonly float[] LichenCoverage = new float[Count];
    public readonly List<ColonyOrganSnap> MossTufts = new(256);
    public readonly List<ColonyOrganSnap> LichenBlisters = new(256);

    private readonly float[] _scratch = new float[Count];

    public void SeedInitialColonies(ShallowHydrologySolver hydro, DeterministicRng rng)
    {
        for (int z = 0; z < Nz; z++)
        {
            for (int x = 0; x < Nx; x++)
            {
                int i = z * Nx + x;
                // Drip-moss seeds along wet creek margins (non-submerged but adjacent to water)
                if (hydro.WaterDepthCm[i] < 0.15f && hydro.CapillaryMoisture[i] > 0.72f && rng.NextFloat() < 0.22f)
                    MossCoverage[i] = rng.Range(0.25f, 0.55f);

                // Bladder-lichen seeds on damp mid-elevation banks/driftwood projection
                float xCm = (x + 0.5f) * (60f / Nx);
                float zCm = (z + 0.5f) * (60f / Nz);
                if (xCm > 12f && xCm < 48f && zCm > 16f && zCm < 44f && rng.NextFloat() < 0.08f)
                    LichenCoverage[i] = rng.Range(0.20f, 0.45f);
            }
        }
    }

    public void Step(
        float dtDays,
        FloraSpeciesDef mossDef,
        FloraSpeciesDef lichenDef,
        MicroclimateGrid grid,
        ShallowHydrologySolver hydro,
        DeterministicRng rng)
    {
        StepSpeciesLayer(dtDays, mossDef, MossCoverage, grid, hydro, depositCrust: true);
        StepSpeciesLayer(dtDays, lichenDef, LichenCoverage, grid, hydro, depositCrust: false);
        RebuildMarginOrgans(mossDef, lichenDef, grid, hydro, rng);
    }

    private void StepSpeciesLayer(
        float dtDays,
        FloraSpeciesDef def,
        float[] coverage,
        MicroclimateGrid grid,
        ShallowHydrologySolver hydro,
        bool depositCrust)
    {
        float rate = (def.Morphogenesis.MaxRateMmPerDay * 0.14f) * dtDays;
        float mMin = def.NicheEnvelope.MoistureRange[0];
        float mMax = def.NicheEnvelope.MoistureRange[1];
        float pMin = def.NicheEnvelope.ParLightRange[0];
        float pMax = def.NicheEnvelope.ParLightRange[1];

        for (int z = 0; z < Nz; z++)
        {
            for (int x = 0; x < Nx; x++)
            {
                int i = z * Nx + x;
                float c = coverage[i];

                // Neighbor spread
                float maxN = c;
                if (x > 0) maxN = MathF.Max(maxN, coverage[i - 1]);
                if (x < Nx - 1) maxN = MathF.Max(maxN, coverage[i + 1]);
                if (z > 0) maxN = MathF.Max(maxN, coverage[i - Nx]);
                if (z < Nz - 1) maxN = MathF.Max(maxN, coverage[i + Nx]);

                float m = hydro.CapillaryMoisture[i];
                int vIdx = MicroclimateGrid.VoxelIndex(x, 2, z);
                float par = grid.ParLight[vIdx];

                bool inNiche = m >= mMin && m <= mMax && par >= pMin && par <= pMax && hydro.WaterDepthCm[i] < 0.8f;
                if (inNiche && maxN > 0.08f)
                {
                    float growth = rate * (0.35f + 0.65f * maxN) * (1.0f - c);
                    _scratch[i] = System.Math.Clamp(c + growth, 0f, 1f);

                    if (depositCrust && c > 0.45f && def.Morphogenesis.MineralCrustRate > 0f)
                        hydro.AddMineralCrust(i, def.Morphogenesis.MineralCrustRate * 0.008f * dtDays);
                }
                else if (!inNiche && c > 0f)
                {
                    _scratch[i] = MathF.Max(0f, c - rate * 0.08f);
                }
                else
                {
                    _scratch[i] = c;
                }
            }
        }
        Array.Copy(_scratch, coverage, Count);
    }

    private void RebuildMarginOrgans(
        FloraSpeciesDef mossDef,
        FloraSpeciesDef lichenDef,
        MicroclimateGrid grid,
        ShallowHydrologySolver hydro,
        DeterministicRng rng)
    {
        MossTufts.Clear();
        LichenBlisters.Clear();

        float cellX = 60f / Nx;
        float cellZ = 60f / Nz;

        // Deterministic stride-2 sampling across the 64x64 grid keeps instance count clean & smooth
        for (int z = 1; z < Nz - 1; z += 2)
        {
            for (int x = 1; x < Nx - 1; x += 2)
            {
                int i = z * Nx + x;
                if (!grid.InHexMask[i]) continue;
                float xCm = (x + 0.5f) * cellX;
                float zCm = (z + 0.5f) * cellZ;
                float yCm = grid.TerrainHeightCm[i] + hydro.MineralDamCm[i];
                float yaw = ((x * 73 + z * 139) % 360) * (MathF.PI / 180f);

                float mc = MossCoverage[i];
                if (mc > 0.05f)
                {
                    float tuftMat = SmoothStep(0.05f, 0.70f, mc);
                    MossTufts.Add(new ColonyOrganSnap
                    {
                        CellIndex = i,
                        PositionCm = new Vec3(xCm, yCm, zCm),
                        Normal = Vec3.Up,
                        YawRad = yaw,
                        ScaleCm = mossDef.Organs.OrganScaleCm * (0.7f + 0.45f * mc),
                        Maturity = tuftMat,
                        Turgor = hydro.CapillaryMoisture[i],
                        Chlorophyll = System.Math.Clamp(0.4f + 0.6f * mc, 0f, 1f),
                        Senescence = SmoothStep(0.75f, 1.0f, mc) * 0.45f // calcified white tips
                    });
                }

                float lc = LichenCoverage[i];
                if (lc > 0.06f)
                {
                    float blisterMat = SmoothStep(0.06f, 0.75f, lc);
                    float turgor = hydro.CapillaryMoisture[i];
                    LichenBlisters.Add(new ColonyOrganSnap
                    {
                        CellIndex = i,
                        PositionCm = new Vec3(xCm, yCm + 0.05f, zCm),
                        Normal = Vec3.Up,
                        YawRad = yaw + 0.8f,
                        ScaleCm = lichenDef.Organs.OrganScaleCm * (0.65f + 0.5f * lc),
                        Maturity = blisterMat,
                        Turgor = turgor,
                        Chlorophyll = 0.65f,
                        Senescence = turgor < 0.45f ? 0.6f : 0.1f
                    });
                }
            }
        }
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = System.Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
