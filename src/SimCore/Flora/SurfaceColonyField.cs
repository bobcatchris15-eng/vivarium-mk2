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
                // Drip-moss seeds along wet creek margins & damp mesic soil (dry biomes & out-of-hex cells stay 0 moss)
                if (hydro.WaterDepthCm[i] < 0.18f && hydro.CapillaryMoisture[i] > 0.44f && rng.NextFloat() < 0.28f)
                    MossCoverage[i] = rng.Range(0.28f, 0.62f);

                // Bladder-lichen seeds across damp-to-mesic banks & outcrops (out-of-hex cells are 0.20f)
                float m = hydro.CapillaryMoisture[i];
                if (m >= 0.22f && m <= 0.72f && hydro.WaterDepthCm[i] < 0.05f && rng.NextFloat() < 0.14f)
                    LichenCoverage[i] = rng.Range(0.20f, 0.48f);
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

        // Terrain shader paints smooth organic moss/lichen coverage across the entire island.
        // Only emit sparse, blue-noise-jittered flat micro-cushions at dense mature fronts (> 0.74),
        // never on a Cartesian grid.
        for (int z = 2; z < Nz - 2; z += 2)
        {
            for (int x = 2; x < Nx - 2; x += 2)
            {
                int i = z * Nx + x;
                if (!grid.InHexMask[i]) continue;
                uint h = (uint)(x * 73856093 ^ z * 19349663 ^ 0x9E3779B9);
                h ^= h >> 16;
                h *= 0x85EBCA6B;
                h ^= h >> 13;
                if ((h & 0xFF) > 48) continue; // ~19% sparse blue-noise sampling

                float jx = (((h >> 8) & 0xFF) / 255f - 0.5f) * cellX * 1.85f;
                float jz = (((h >> 16) & 0xFF) / 255f - 0.5f) * cellZ * 1.85f;
                float xCm = System.Math.Clamp((x + 0.5f) * cellX + jx, 1.5f, 58.5f);
                float zCm = System.Math.Clamp((z + 0.5f) * cellZ + jz, 1.5f, 58.5f);
                float yCm = grid.SampleTerrainHeightCm(xCm, zCm) + hydro.MineralDamCm[i];
                float yaw = ((h >> 24) / 255f) * MathF.Tau;
                Vec3 surfNormal = grid.SampleTerrainNormal(xCm, zCm);

                float mc = MossCoverage[i];
                if (mc > 0.74f)
                {
                    MossTufts.Add(new ColonyOrganSnap
                    {
                        CellIndex = i,
                        PositionCm = new Vec3(xCm, yCm, zCm),
                        Normal = surfNormal,
                        YawRad = yaw,
                        ScaleCm = mossDef.Organs.OrganScaleCm * (0.45f + 0.25f * mc),
                        Maturity = SmoothStep(0.74f, 0.98f, mc),
                        Turgor = hydro.CapillaryMoisture[i],
                        Chlorophyll = System.Math.Clamp(0.55f + 0.45f * mc, 0f, 1f),
                        Senescence = SmoothStep(0.85f, 1.0f, mc) * 0.30f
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
