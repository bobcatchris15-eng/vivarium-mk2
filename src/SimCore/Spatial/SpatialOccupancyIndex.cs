using VivariumMk2.SimCore.Math;

namespace VivariumMk2.SimCore.Spatial;

public enum VolumeKind : byte { StemCapsule, FrondCapsule, LeafDisc, SolidOrgan }

[Flags]
public enum OccupancyLayer : byte
{
    None      = 0,
    WoodyStem = 1 << 0,
    SoftShoot = 1 << 1,
    Foliage   = 1 << 2,
    GroundMat = 1 << 3,
    Fruiting  = 1 << 4
}

public struct SpatialVolume
{
    public int PlantId;
    public int PartId;
    public int ParentPartId;
    public VolumeKind Kind;
    public OccupancyLayer Layer;
    public Vec3 PointA;
    public Vec3 PointB;
    public float RadiusCm;
    public float ThicknessCm;
    public float Shyness;
}

/// <summary>
/// Pre-allocated, deterministic 2.0 cm uniform 3D CSR spatial grid over the 60 x 45 x 60 cm vivarium.
/// Steady-state queries and rebuilds allocate zero heap memory.
/// </summary>
public sealed class SpatialOccupancyIndex
{
    public const float CellCm = 2.0f;
    public const int Nx = 30;
    public const int Ny = 23;
    public const int Nz = 30;
    public const int TotalCells = Nx * Ny * Nz;

    private readonly SpatialVolume[] _volumes = new SpatialVolume[16384];
    private int _volumeCount;
    private readonly int[] _seenStamp = new int[16384];
    private int _queryStamp = 1;

    private int NextStamp()
    {
        if (_queryStamp == int.MaxValue)
        {
            Array.Clear(_seenStamp);
            _queryStamp = 1;
        }
        return ++_queryStamp;
    }

    private readonly int[] _cellCounts  = new int[TotalCells];
    private readonly int[] _cellOffsets = new int[TotalCells + 1];
    private readonly int[] _cellCursor  = new int[TotalCells];
    private readonly int[] _cellEntries = new int[65536];

    public int VolumeCount => _volumeCount;

    public void Clear() => _volumeCount = 0;

    public void AddVolume(in SpatialVolume v)
    {
        if (_volumeCount < _volumes.Length)
            _volumes[_volumeCount++] = v;
    }

    public void Build()
    {
        Array.Clear(_cellCounts);

        for (int i = 0; i < _volumeCount; i++)
        {
            GetCellBounds(_volumes[i], out int x0, out int x1, out int y0, out int y1, out int z0, out int z1);
            for (int y = y0; y <= y1; y++)
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                        _cellCounts[(y * Nz + z) * Nx + x]++;
        }

        int sum = 0;
        for (int c = 0; c < TotalCells; c++)
        {
            _cellOffsets[c] = sum;
            _cellCursor[c] = sum;
            sum += _cellCounts[c];
        }
        _cellOffsets[TotalCells] = sum;

        for (int i = 0; i < _volumeCount; i++)
        {
            GetCellBounds(_volumes[i], out int x0, out int x1, out int y0, out int y1, out int z0, out int z1);
            for (int y = y0; y <= y1; y++)
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int cell = (y * Nz + z) * Nx + x;
                        int dst = _cellCursor[cell]++;
                        if (dst < _cellEntries.Length)
                            _cellEntries[dst] = i;
                    }
        }
    }

    public static float SignedClearance(Vec3 p, float probeRadiusCm, in SpatialVolume v, out Vec3 pushDir)
    {
        if (v.Kind is VolumeKind.StemCapsule or VolumeKind.FrondCapsule)
        {
            Vec3 ab = v.PointB - v.PointA;
            float abSq = ab.LengthSquared();
            float t = abSq > 1e-6f ? System.Math.Clamp(Vec3.Dot(p - v.PointA, ab) / abSq, 0f, 1f) : 0f;
            Vec3 closest = v.PointA + ab * t;
            Vec3 diff = p - closest;
            float dist = diff.Length();
            pushDir = dist > 1e-5f ? diff * (1f / dist) : Vec3.Up;
            return dist - (v.RadiusCm + probeRadiusCm);
        }

        if (v.Kind == VolumeKind.LeafDisc)
        {
            Vec3 n = v.PointB;
            Vec3 d = p - v.PointA;
            float axial = Vec3.Dot(d, n);
            Vec3 radialVec = d - n * axial;
            float radialDist = radialVec.Length();

            float axialExcess = MathF.Max(0f, MathF.Abs(axial) - (v.ThicknessCm * 0.5f + probeRadiusCm * 0.35f));
            float radialExcess = MathF.Max(0f, radialDist - (v.RadiusCm + probeRadiusCm));

            if (axialExcess > 0f || radialExcess > 0f)
            {
                float outside = MathF.Sqrt(axialExcess * axialExcess + radialExcess * radialExcess);
                pushDir = (radialVec + n * axial).Normalized();
                return outside;
            }

            float penAxial = (v.ThicknessCm * 0.5f + probeRadiusCm * 0.35f) - MathF.Abs(axial);
            float penRadial = (v.RadiusCm + probeRadiusCm) - radialDist;
            if (penAxial < penRadial * 0.65f)
            {
                pushDir = axial >= 0f ? n : -1f * n;
                return -penAxial;
            }
            pushDir = radialDist > 1e-5f ? radialVec * (1f / radialDist) : new Vec3(1f, 0f, 0f);
            return -penRadial;
        }

        Vec3 sd = p - v.PointA;
        float sdist = sd.Length();
        pushDir = sdist > 1e-5f ? sd * (1f / sdist) : Vec3.Up;
        return sdist - (v.RadiusCm + probeRadiusCm);
    }

    public Vec3 ComputeStemRepulsion(Vec3 tipCm, float stemRadiusCm, int plantId, int nodeId, int parentId,
        OccupancyLayer avoidMask, float selfWeight, float neighborWeight)
    {
        Vec3 sum = Vec3.Zero;
        int stamp = NextStamp();
        int cx = System.Math.Clamp((int)(tipCm.X / CellCm), 0, Nx - 1);
        int cy = System.Math.Clamp((int)(tipCm.Y / CellCm), 0, Ny - 1);
        int cz = System.Math.Clamp((int)(tipCm.Z / CellCm), 0, Nz - 1);

        for (int y = System.Math.Max(0, cy - 1); y <= System.Math.Min(Ny - 1, cy + 1); y++)
            for (int z = System.Math.Max(0, cz - 1); z <= System.Math.Min(Nz - 1, cz + 1); z++)
                for (int x = System.Math.Max(0, cx - 1); x <= System.Math.Min(Nx - 1, cx + 1); x++)
                {
                    int cell = (y * Nz + z) * Nx + x;
                    int end = System.Math.Min(_cellOffsets[cell + 1], _cellEntries.Length);
                    for (int e = _cellOffsets[cell]; e < end; e++)
                    {
                        int vi = _cellEntries[e];
                        if (_seenStamp[vi] == stamp) continue;
                        _seenStamp[vi] = stamp;
                        var v = _volumes[vi];
                        if ((v.Layer & avoidMask) == 0) continue;
                        if (v.PlantId == plantId && v.Kind is VolumeKind.StemCapsule or VolumeKind.FrondCapsule
                            && (v.PartId == parentId || v.PartId == nodeId)) continue;

                        float clearance = SignedClearance(tipCm, stemRadiusCm, v, out Vec3 push);
                        float penetration = MathF.Max(0f, -clearance);
                        if (penetration <= 0f) continue;

                        float weight = v.PlantId == plantId ? selfWeight : neighborWeight;
                        weight *= System.Math.Clamp(v.Shyness, 0f, 1f);
                        sum += push * (penetration * weight);
                    }
                }

        return sum;
    }

    public float ScoreOrganPose(in SpatialVolume candidate, OccupancyLayer avoidMask, out Vec3 escapeDir, out float maxOverlap)
    {
        escapeDir = Vec3.Zero;
        maxOverlap = 0f;
        float worstClearance = float.MaxValue;
        int stamp = NextStamp();
        Vec3 probe = candidate.Kind is VolumeKind.StemCapsule or VolumeKind.FrondCapsule
            ? (candidate.PointA + candidate.PointB) * 0.5f
            : candidate.PointA;

        int cx = System.Math.Clamp((int)(probe.X / CellCm), 0, Nx - 1);
        int cy = System.Math.Clamp((int)(probe.Y / CellCm), 0, Ny - 1);
        int cz = System.Math.Clamp((int)(probe.Z / CellCm), 0, Nz - 1);
        int rCells = System.Math.Clamp((int)MathF.Ceiling((candidate.RadiusCm + 0.35f) / CellCm), 1, 2);

        for (int y = System.Math.Max(0, cy - rCells); y <= System.Math.Min(Ny - 1, cy + rCells); y++)
            for (int z = System.Math.Max(0, cz - rCells); z <= System.Math.Min(Nz - 1, cz + rCells); z++)
                for (int x = System.Math.Max(0, cx - rCells); x <= System.Math.Min(Nx - 1, cx + rCells); x++)
                {
                    int cell = (y * Nz + z) * Nx + x;
                    int end = System.Math.Min(_cellOffsets[cell + 1], _cellEntries.Length);
                    for (int e = _cellOffsets[cell]; e < end; e++)
                    {
                        int vi = _cellEntries[e];
                        if (_seenStamp[vi] == stamp) continue;
                        _seenStamp[vi] = stamp;
                        var v = _volumes[vi];
                        if ((v.Layer & avoidMask) == 0) continue;
                        if (v.PlantId == candidate.PlantId && v.Kind == candidate.Kind && v.PartId == candidate.PartId) continue;
                        if (v.PlantId == candidate.PlantId && v.Kind is VolumeKind.StemCapsule or VolumeKind.FrondCapsule && v.PartId == candidate.ParentPartId) continue;

                        float clearance = SignedClearance(probe, candidate.RadiusCm, v, out Vec3 push);
                        if (clearance < worstClearance)
                        {
                            worstClearance = clearance;
                            escapeDir = push;
                        }
                        maxOverlap = MathF.Max(maxOverlap, MathF.Max(0f, -clearance));
                    }
                }

        if (worstClearance == float.MaxValue) escapeDir = Vec3.Up;
        return maxOverlap;
    }

    public bool TryFindNearestSupport(Vec3 tipCm, float detectCm, int plantId, OccupancyLayer climbMask,
        out Vec3 closestPt, out Vec3 normal)
    {
        closestPt = Vec3.Zero;
        normal = Vec3.Up;
        float best = detectCm;
        bool found = false;

        int stamp = NextStamp();
        int cx = System.Math.Clamp((int)(tipCm.X / CellCm), 0, Nx - 1);
        int cy = System.Math.Clamp((int)(tipCm.Y / CellCm), 0, Ny - 1);
        int cz = System.Math.Clamp((int)(tipCm.Z / CellCm), 0, Nz - 1);
        int reach = System.Math.Clamp((int)MathF.Ceiling(detectCm / CellCm), 1, 3);

        for (int y = System.Math.Max(0, cy - reach); y <= System.Math.Min(Ny - 1, cy + reach); y++)
            for (int z = System.Math.Max(0, cz - reach); z <= System.Math.Min(Nz - 1, cz + reach); z++)
                for (int x = System.Math.Max(0, cx - reach); x <= System.Math.Min(Nx - 1, cx + reach); x++)
                {
                    int cell = (y * Nz + z) * Nx + x;
                    int end = System.Math.Min(_cellOffsets[cell + 1], _cellEntries.Length);
                    for (int e = _cellOffsets[cell]; e < end; e++)
                    {
                        int vi = _cellEntries[e];
                        if (_seenStamp[vi] == stamp) continue;
                        _seenStamp[vi] = stamp;
                        var v = _volumes[vi];
                        if (v.PlantId == plantId) continue;
                        if ((v.Layer & climbMask) == 0) continue;

                        Vec3 p;
                        if (v.Kind is VolumeKind.StemCapsule or VolumeKind.FrondCapsule)
                        {
                            Vec3 ab = v.PointB - v.PointA;
                            float abSq = ab.LengthSquared();
                            float t = abSq > 1e-6f ? System.Math.Clamp(Vec3.Dot(tipCm - v.PointA, ab) / abSq, 0f, 1f) : 0f;
                            p = v.PointA + ab * t;
                        }
                        else
                        {
                            p = v.PointA;
                        }
                        float clearance = SignedClearance(tipCm, 0f, v, out Vec3 push);
                        float surfaceDist = MathF.Max(0f, clearance);
                        if (surfaceDist < best)
                        {
                            best = surfaceDist;
                            closestPt = p;
                            normal = push;
                            found = true;
                        }
                    }
                }

        return found;
    }

    private static void GetCellBounds(in SpatialVolume v, out int x0, out int x1, out int y0, out int y1, out int z0, out int z1)
    {
        float r = v.RadiusCm + 0.5f;
        Vec3 minP = v.Kind is VolumeKind.StemCapsule or VolumeKind.FrondCapsule
            ? new Vec3(MathF.Min(v.PointA.X, v.PointB.X) - r, MathF.Min(v.PointA.Y, v.PointB.Y) - r, MathF.Min(v.PointA.Z, v.PointB.Z) - r)
            : new Vec3(v.PointA.X - r, v.PointA.Y - r, v.PointA.Z - r);
        Vec3 maxP = v.Kind is VolumeKind.StemCapsule or VolumeKind.FrondCapsule
            ? new Vec3(MathF.Max(v.PointA.X, v.PointB.X) + r, MathF.Max(v.PointA.Y, v.PointB.Y) + r, MathF.Max(v.PointA.Z, v.PointB.Z) + r)
            : new Vec3(v.PointA.X + r, v.PointA.Y + r, v.PointA.Z + r);

        x0 = System.Math.Clamp((int)(minP.X / CellCm), 0, Nx - 1);
        x1 = System.Math.Clamp((int)(maxP.X / CellCm), 0, Nx - 1);
        y0 = System.Math.Clamp((int)(minP.Y / CellCm), 0, Ny - 1);
        y1 = System.Math.Clamp((int)(maxP.Y / CellCm), 0, Ny - 1);
        z0 = System.Math.Clamp((int)(minP.Z / CellCm), 0, Nz - 1);
        z1 = System.Math.Clamp((int)(maxP.Z / CellCm), 0, Nz - 1);
    }
}
