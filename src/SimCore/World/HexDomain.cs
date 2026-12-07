using VivariumMk2.SimCore.Math;

namespace VivariumMk2.SimCore.World;

/// <summary>
/// Canonical flat-top regular hexagon centered at (0, 0) in XZ (default 8.0 m diameter).
/// Also provides mapping from SimCore's [0..60] grid space to [-Radius..+Radius] meters.
/// </summary>
public sealed class HexDomain
{
    public const float SimUnitsToMeters = 8.0f / 60.0f; // 60 sim units = 8.0 m default
    public const float MetersToSimUnits = 60.0f / 8.0f;

    public float DiameterM { get; }
    public float RadiusM { get; }
    public float ApothemM { get; }
    public float UnitsToMeters => DiameterM / 60.0f;
    public float MetersToUnits => 60.0f / DiameterM;

    public readonly Vec2[] VerticesM = new Vec2[6];
    public readonly Vec2[] EdgeNormals = new Vec2[6];

    public HexDomain(float diameterM = 8.0f)
    {
        DiameterM = diameterM;
        RadiusM = diameterM * 0.5f;
        ApothemM = RadiusM * MathF.Sqrt(3f) * 0.5f;

        for (int k = 0; k < 6; k++)
        {
            float a = k * MathF.PI / 3f;
            VerticesM[k] = new Vec2(RadiusM * MathF.Cos(a), RadiusM * MathF.Sin(a));
            float na = MathF.PI / 6f + k * MathF.PI / 3f;
            EdgeNormals[k] = new Vec2(MathF.Cos(na), MathF.Sin(na));
        }
    }

    public static Vec2 SimToWorldXZ(float xSim, float zSim) =>
        new((xSim - 30f) * SimUnitsToMeters, (zSim - 30f) * SimUnitsToMeters);

    public static Vec2 WorldXZToSim(float xM, float zM) =>
        new(xM * MetersToSimUnits + 30f, zM * MetersToSimUnits + 30f);

    public Vec2 SimToWorldXZScaled(float xSim, float zSim) =>
        new((xSim - 30f) * UnitsToMeters, (zSim - 30f) * UnitsToMeters);

    public Vec2 WorldXZToSimScaled(float xM, float zM) =>
        new(xM * MetersToUnits + 30f, zM * MetersToUnits + 30f);

    public float SignedDistanceM(float xM, float zM)
    {
        float maxPlane = float.NegativeInfinity;
        for (int k = 0; k < 6; k++)
        {
            float d = xM * EdgeNormals[k].X + zM * EdgeNormals[k].Y - ApothemM;
            if (d > maxPlane) maxPlane = d;
        }
        return maxPlane;
    }

    public bool ContainsM(float xM, float zM, float marginM = 0f) =>
        SignedDistanceM(xM, zM) <= -marginM;

    public bool ContainsSim(float xSim, float zSim, float marginSim = 0f)
    {
        var w = SimToWorldXZScaled(xSim, zSim);
        return ContainsM(w.X, w.Y, marginSim * UnitsToMeters);
    }

    public Vec2 ClampInsideSim(float xSim, float zSim, float marginSim = 1.5f)
    {
        var w = SimToWorldXZScaled(xSim, zSim);
        float marginM = marginSim * UnitsToMeters;
        for (int iter = 0; iter < 3; iter++)
        {
            for (int k = 0; k < 6; k++)
            {
                float over = (w.X * EdgeNormals[k].X + w.Y * EdgeNormals[k].Y) - (ApothemM - marginM);
                if (over > 0f)
                    w = new Vec2(w.X - EdgeNormals[k].X * over, w.Y - EdgeNormals[k].Y * over);
            }
        }
        return WorldXZToSimScaled(w.X, w.Y);
    }
}
