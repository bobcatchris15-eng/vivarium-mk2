using System;
using System.Collections.Generic;
using Godot;
using VivariumMk2.SimCore.Math;

namespace VivariumMk2.RenderClient;

public enum CaretakerToolKind
{
    Inspect,
    PickPlant,
    Nutrients,
    Poke,
    PlaceRock,
    IntroduceFlora,
    IntroduceFauna,
    TerrainRaise,
    TerrainLower,
    TerrainSmooth,
    TerrainFlatten,
    DigCreek,
    PourWater,
    DrainWater,
    PlaceSpring
}

public enum RockStyleKind
{
    SmoothCobble,
    VolcanicAngular,
    FlatSlateShale
}

public enum HitKind
{
    None,
    Terrain,
    Water,
    Flora,
    Fauna,
    Rock,
    Spring
}

public readonly struct WorldHit
{
    public static readonly WorldHit None = new(HitKind.None, 0, Vector3.Zero, Vec3.Zero);

    public HitKind Kind { get; }
    public int EntityId { get; }
    public Vector3 WorldPosM { get; }
    public Vec3 SimPosCm { get; }
    public bool IsHit => Kind != HitKind.None;

    public WorldHit(HitKind kind, int entityId, Vector3 worldPosM, Vec3 simPosCm)
    {
        Kind = kind;
        EntityId = entityId;
        WorldPosM = worldPosM;
        SimPosCm = simPosCm;
    }
}

public sealed class PlacedPropRecord
{
    public int Id { get; init; }
    public Node3D Node { get; init; } = null!;
    public Vector3 WorldPosM { get; init; }
    public Vec3 SimPosCm { get; init; }
    public float Scale { get; init; }
    public float RadiusM { get; init; }
    public RockStyleKind Style { get; init; }
    public int Variant { get; init; }
    public float YawDeg { get; init; }
}

public sealed class EcoHistoryPoint
{
    public double SimDays { get; init; }
    public int PlantCount { get; init; }
    public int OrganCount { get; init; }
    public int FaunaCount { get; init; }
    public float MossPct { get; init; }
    public float MeanNitrogen { get; init; }
    public float WaterVolumeCm3 { get; init; }
    public int LitterCount { get; init; }
    public Dictionary<string, int> SpeciesCounts { get; init; } = new(StringComparer.Ordinal);
}
