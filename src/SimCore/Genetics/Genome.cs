using VivariumMk2.SimCore.Math;

namespace VivariumMk2.SimCore.Genetics;

/// <summary>
/// Continuous heritable individual genome vector with bounded Gaussian mutation.
/// </summary>
public struct Genome
{
    public float MoistureOptShift; // -0.15 .. +0.15
    public float LightOptShift;    // -0.15 .. +0.15
    public float PigmentShift;     //  0.00 ..  1.00 (0.5 = neutral)
    public float ScaleFactor;      //  0.75 ..  1.30
    public float GrowthRateFactor; //  0.75 ..  1.30
    public float LongevityFactor;  //  0.80 ..  1.25

    public static Genome Default() => new()
    {
        MoistureOptShift = 0f,
        LightOptShift = 0f,
        PigmentShift = 0.5f,
        ScaleFactor = 1.0f,
        GrowthRateFactor = 1.0f,
        LongevityFactor = 1.0f
    };

    public static Genome RandomInitial(DeterministicRng rng) => new()
    {
        MoistureOptShift = rng.Range(-0.06f, 0.06f),
        LightOptShift = rng.Range(-0.06f, 0.06f),
        PigmentShift = rng.Range(0.38f, 0.62f),
        ScaleFactor = rng.Range(0.88f, 1.14f),
        GrowthRateFactor = rng.Range(0.90f, 1.12f),
        LongevityFactor = rng.Range(0.92f, 1.10f)
    };

    public readonly Genome Mutate(DeterministicRng rng, float sigma = 0.04f)
    {
        float Gauss() => (rng.NextFloat() + rng.NextFloat() + rng.NextFloat() - 1.5f) * 1.15f * sigma;
        return new Genome
        {
            MoistureOptShift = System.Math.Clamp(MoistureOptShift + Gauss(), -0.15f, 0.15f),
            LightOptShift = System.Math.Clamp(LightOptShift + Gauss(), -0.15f, 0.15f),
            PigmentShift = System.Math.Clamp(PigmentShift + Gauss() * 1.5f, 0.05f, 0.95f),
            ScaleFactor = System.Math.Clamp(ScaleFactor + Gauss(), 0.75f, 1.30f),
            GrowthRateFactor = System.Math.Clamp(GrowthRateFactor + Gauss(), 0.75f, 1.30f),
            LongevityFactor = System.Math.Clamp(LongevityFactor + Gauss(), 0.80f, 1.25f)
        };
    }
}
