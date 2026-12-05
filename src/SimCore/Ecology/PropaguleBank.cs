using VivariumMk2.SimCore.Genetics;
using VivariumMk2.SimCore.Hydrology;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Schema;

namespace VivariumMk2.SimCore.Ecology;

public struct Propagule
{
    public string SpeciesId;
    public Vec3 PosCm;
    public Genome Genome;
    public float AgeDays;
}

/// <summary>
/// Dormant seed & spore bank supporting gap-phase ecological succession and dispersal.
/// </summary>
public sealed class PropaguleBank
{
    public const int MaxPropagules = 256;
    public readonly List<Propagule> Pending = new(MaxPropagules);

    public void Deposit(string speciesId, Vec3 posCm, Genome genome)
    {
        if (Pending.Count >= MaxPropagules)
            Pending.RemoveAt(0);
        Pending.Add(new Propagule
        {
            SpeciesId = speciesId,
            PosCm = new Vec3(System.Math.Clamp(posCm.X, 3f, 57f), posCm.Y, System.Math.Clamp(posCm.Z, 3f, 57f)),
            Genome = genome,
            AgeDays = 0f
        });
    }

    public static float EvaluateSuitability(
        FloraSpeciesDef def,
        Vec3 posCm,
        Genome genome,
        MicroclimateGrid grid,
        ShallowHydrologySolver hydro)
    {
        int x = System.Math.Clamp((int)(posCm.X / grid.CellXCm), 0, MicroclimateGrid.Nx - 1);
        int z = System.Math.Clamp((int)(posCm.Z / grid.CellZCm), 0, MicroclimateGrid.Nz - 1);
        int fIdx = z * MicroclimateGrid.Nx + x;

        string sub = grid.GetSubstrateNameAt(posCm.X, posCm.Z);
        if (def.NicheEnvelope.RefuseSubstrates.Contains(sub))
            return 0f;

        float waterDepth = hydro.WaterDepthCm[fIdx];
        if (waterDepth > def.NicheEnvelope.MaxWaterDepthCm + 0.25f && def.Morphogenesis.GrowthMode != "aquatic_vascular")
            return 0f;
        if (def.Morphogenesis.GrowthMode == "aquatic_vascular" && waterDepth < 0.8f)
            return 0f;

        float moist = hydro.CapillaryMoisture[fIdx];
        if (moist < def.NicheEnvelope.HardMinMoisture)
            return 0f;

        float slopeNy = grid.SampleTerrainNormal(posCm.X, posCm.Z).Y;
        bool isRigidUpright = def.SpeciesId is
            "bladder_gourd_shrub" or "sponge_gall_elderbrush" or "soot_velvet_giant_forb" or
            "tallow_bell_stalk" or "lattice_veil_stinkhorn" or "pelt_shield_forb" or
            "bellows_frond_cycad" or "knuckle_cane_reed" or "bell_rung_cane_horsetail" or
            "tiered_pagoda_dogwood" or "wax_lantern_kalmia" or "fenestrate_rib_aralia" or
            "cinder_plume_bottlebrush" or "peat_wing_myrtle" or
            "gnarl_loom_drupebrush" or "jaw_spindle_candelabra";
        if (isRigidUpright && slopeNy < 0.74f)
            return 0f;
        if (!isRigidUpright && slopeNy < 0.62f)
            return 0f;
        float slopeScore = isRigidUpright && slopeNy < 0.88f
            ? System.Math.Clamp((slopeNy - 0.74f) / 0.14f, 0.2f, 1.0f)
            : 1.0f;

        float mMin = def.NicheEnvelope.MoistureRange[0] + genome.MoistureOptShift;
        float mMax = def.NicheEnvelope.MoistureRange[1] + genome.MoistureOptShift;
        float mScore = moist >= mMin && moist <= mMax ? 1.0f : MathF.Max(0f, 1.0f - MathF.Min(MathF.Abs(moist - mMin), MathF.Abs(moist - mMax)) * 3.5f);

        float par = grid.SamplePar(posCm);
        float pMin = def.NicheEnvelope.ParLightRange[0] + genome.LightOptShift;
        float pMax = def.NicheEnvelope.ParLightRange[1] + genome.LightOptShift;
        float pScore = par >= pMin && par <= pMax ? 1.0f : MathF.Max(0f, 1.0f - MathF.Min(MathF.Abs(par - pMin), MathF.Abs(par - pMax)) * 3.0f);

        return mScore * pScore * slopeScore;
    }
}
