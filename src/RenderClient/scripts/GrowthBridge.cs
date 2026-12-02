using System;
using System.Collections.Generic;
using Godot;
using VivariumMk2.SimCore.Snapshot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Layer 2: Continuous Morphological Interpolator.
/// Smoothly interpolates internodes, Pipe Model radii, 18-family organ physiology + Species Optical LUT
/// indices, and 8-mesh fauna positions/colors at render framerate (24-30+ Hz).
/// </summary>
public sealed class GrowthBridge
{
    public SimSnapshot Prev { get; } = new();
    public SimSnapshot Curr { get; } = new();

    private readonly Dictionary<int, int> _prevInternodeLookup = new(2048);
    private readonly Dictionary<int, int> _prevOrganLookup = new(4096);
    private readonly Dictionary<int, int> _prevFaunaLookup = new(64);

    public InternodeSnap[] InterpInternodes { get; } = new InternodeSnap[2048];
    public int InterpInternodeCount { get; private set; }

    public bool HasBothSnapshots { get; private set; }

    public void Reset()
    {
        HasBothSnapshots = false;
        _prevInternodeLookup.Clear();
        _prevOrganLookup.Clear();
        _prevFaunaLookup.Clear();
    }

    public void PushSnapshot(Action<SimSnapshot> captureAction)
    {
        CopySnapshotData(Curr, Prev);
        captureAction(Curr);

        if (!HasBothSnapshots)
        {
            CopySnapshotData(Curr, Prev);
            HasBothSnapshots = true;
        }

        _prevInternodeLookup.Clear();
        for (int i = 0; i < Prev.InternodeCount; i++)
            _prevInternodeLookup[Prev.Internodes[i].NodeId] = i;

        _prevOrganLookup.Clear();
        for (int i = 0; i < Prev.OrganCount; i++)
            _prevOrganLookup[Prev.Organs[i].OrganId] = i;

        _prevFaunaLookup.Clear();
        for (int i = 0; i < Prev.FaunaCount; i++)
            _prevFaunaLookup[Prev.Fauna[i].AgentId] = i;
    }

    public void InterpolateInternodes(float alpha)
    {
        float t = Mathf.Clamp(alpha, 0f, 1f);
        int count = Curr.InternodeCount;
        InterpInternodeCount = count;

        for (int i = 0; i < count; i++)
        {
            var c = Curr.Internodes[i];
            if (_prevInternodeLookup.TryGetValue(c.NodeId, out int pi))
            {
                var p = Prev.Internodes[pi];
                InterpInternodes[i] = new InternodeSnap
                {
                    PlantId = c.PlantId,
                    NodeId = c.NodeId,
                    ParentId = c.ParentId,
                    BasePosCm = VivariumMk2.SimCore.Math.Vec3.Lerp(p.BasePosCm, c.BasePosCm, t),
                    TipPosCm = VivariumMk2.SimCore.Math.Vec3.Lerp(p.TipPosCm, c.TipPosCm, t),
                    RadiusCm = Mathf.Lerp(p.RadiusCm, c.RadiusCm, t),
                    Lignification = Mathf.Lerp(p.Lignification, c.Lignification, t)
                };
            }
            else
            {
                InterpInternodes[i] = new InternodeSnap
                {
                    PlantId = c.PlantId,
                    NodeId = c.NodeId,
                    ParentId = c.ParentId,
                    BasePosCm = c.BasePosCm,
                    TipPosCm = VivariumMk2.SimCore.Math.Vec3.Lerp(c.BasePosCm, c.TipPosCm, t),
                    RadiusCm = c.RadiusCm * t,
                    Lignification = c.Lignification
                };
            }
        }
    }

    public void PackOrganMultiMeshes(float alpha, MultiMesh[] archetypeMeshes)
    {
        float t = Mathf.Clamp(alpha, 0f, 1f);
        Span<int> counts = stackalloc int[archetypeMeshes.Length];

        for (int i = 0; i < Curr.OrganCount; i++)
        {
            var c = Curr.Organs[i];
            int arch = c.ArchetypeIndex;
            if ((uint)arch >= (uint)archetypeMeshes.Length) continue;

            int instIdx = counts[arch];
            if (instIdx >= archetypeMeshes[arch].InstanceCount) continue;
            counts[arch]++;

            var posCm = c.PositionCm;
            var upDir = c.UpDir;
            float yaw = c.YawRad;
            float scaleCm = c.ScaleCm;
            float mat = c.Maturity;
            float tur = c.Turgor;
            float chl = c.Chlorophyll;
            float sen = c.Senescence;

            if (_prevOrganLookup.TryGetValue(c.OrganId, out int pi))
            {
                var p = Prev.Organs[pi];
                posCm = VivariumMk2.SimCore.Math.Vec3.Lerp(p.PositionCm, c.PositionCm, t);
                upDir = VivariumMk2.SimCore.Math.Vec3.Lerp(p.UpDir, c.UpDir, t).Normalized();
                yaw = Mathf.LerpAngle(p.YawRad, c.YawRad, t);
                scaleCm = Mathf.Lerp(p.ScaleCm, c.ScaleCm, t);
                mat = Mathf.Lerp(p.Maturity, c.Maturity, t);
                tur = Mathf.Lerp(p.Turgor, c.Turgor, t);
                chl = Mathf.Lerp(p.Chlorophyll, c.Chlorophyll, t);
                sen = Mathf.Lerp(p.Senescence, c.Senescence, t);
            }
            else
            {
                mat *= t;
            }

            const float S = VivariumMk2.SimCore.World.HexDomain.SimUnitsToMeters;
            Vector3 posM = new((posCm.X - 30f) * S, posCm.Y * S, (posCm.Z - 30f) * S);
            Vector3 up = new(upDir.X, upDir.Y, upDir.Z);
            if (up.LengthSquared() < 1e-4f) up = Vector3.Up;
            up = up.Normalized();

            Vector3 refAxis = Mathf.Abs(up.Y) < 0.92f ? Vector3.Up : Vector3.Right;
            Vector3 right = refAxis.Cross(up).Normalized();
            Vector3 forward = up.Cross(right).Normalized();
            Basis basis = new Basis(right, up, forward).Rotated(up, yaw);
            float sM = scaleCm * S * 0.65f;
            basis = basis.Scaled(new Vector3(sM, sM, sM));

            archetypeMeshes[arch].SetInstanceTransform(instIdx, new Transform3D(basis, posM));
            archetypeMeshes[arch].SetInstanceCustomData(instIdx, new Color(mat, tur, chl, sen));
            int lutIdx = Mathf.Clamp(c.SpeciesLutIndex, 0, 255);
            archetypeMeshes[arch].SetInstanceColor(instIdx, new Color(
                (lutIdx + 0.5f) / 256.0f,
                c.PigmentShift,
                c.IsAquatic ? 1.0f : 0.0f,
                1.0f));
        }

        for (int a = 0; a < archetypeMeshes.Length; a++)
            archetypeMeshes[a].VisibleInstanceCount = counts[a];
    }

    public void PackFaunaMultiMeshes(float alpha, MultiMesh[] guildMeshes)
    {
        float t = Mathf.Clamp(alpha, 0f, 1f);
        Span<int> counts = stackalloc int[guildMeshes.Length];

        for (int i = 0; i < Curr.FaunaCount; i++)
        {
            var c = Curr.Fauna[i];
            int g = c.GuildIndex;
            if ((uint)g >= (uint)guildMeshes.Length) continue;
            int instIdx = counts[g];
            if (instIdx >= guildMeshes[g].InstanceCount) continue;
            counts[g]++;

            var posCm = c.PositionCm;
            float yaw = c.YawRad;
            if (_prevFaunaLookup.TryGetValue(c.AgentId, out int pi))
            {
                var p = Prev.Fauna[pi];
                posCm = VivariumMk2.SimCore.Math.Vec3.Lerp(p.PositionCm, c.PositionCm, t);
                yaw = Mathf.LerpAngle(p.YawRad, c.YawRad, t);
            }

            const float S = VivariumMk2.SimCore.World.HexDomain.SimUnitsToMeters;
            Vector3 posM = new((posCm.X - 30f) * S, posCm.Y * S, (posCm.Z - 30f) * S);
            float sM = c.ScaleCm * S * 0.45f;
            Basis basis = Basis.Identity.Rotated(Vector3.Up, yaw).Scaled(new Vector3(sM, sM, sM));
            guildMeshes[g].SetInstanceTransform(instIdx, new Transform3D(basis, posM));
            guildMeshes[g].SetInstanceColor(instIdx, new Color(c.ColorR, c.ColorG, c.ColorB, 1.0f));
            guildMeshes[g].SetInstanceCustomData(instIdx, new Color(c.GaitPhase, 0f, 0f, 1f));
        }

        for (int g = 0; g < guildMeshes.Length; g++)
            guildMeshes[g].VisibleInstanceCount = counts[g];
    }

    public void PackLitterMultiMesh(MultiMesh litterMm)
    {
        int count = Mathf.Min(Curr.LitterCount, litterMm.InstanceCount);
        for (int i = 0; i < count; i++)
        {
            const float S = VivariumMk2.SimCore.World.HexDomain.SimUnitsToMeters;
            var l = Curr.Litter[i];
            Vector3 posM = new((l.PositionCm.X - 30f) * S, l.PositionCm.Y * S, (l.PositionCm.Z - 30f) * S);
            float sM = l.ScaleCm * S * 1.1f;
            float yaw = (l.LitterId * 1.618f) % Mathf.Tau;
            float pitch = ((l.LitterId * 37) % 10 - 5) * 0.03f;
            float roll = ((l.LitterId * 73) % 10 - 5) * 0.04f;
            Basis basis = Basis.Identity
                .Rotated(Vector3.Up, yaw)
                .Rotated(Vector3.Right, pitch)
                .Rotated(Vector3.Forward, roll)
                .Scaled(new Vector3(sM, sM, sM));
            litterMm.SetInstanceTransform(i, new Transform3D(basis, posM));
        }
        litterMm.VisibleInstanceCount = count;
    }

    private static void CopySnapshotData(SimSnapshot src, SimSnapshot dst)
    {
        dst.TickNumber = src.TickNumber;
        dst.SimulatedDays = src.SimulatedDays;
        dst.ActivePresetId = src.ActivePresetId;
        dst.InternodeCount = src.InternodeCount;
        dst.OrganCount = src.OrganCount;
        dst.FaunaCount = src.FaunaCount;
        dst.LitterCount = src.LitterCount;
        Array.Copy(src.Internodes, dst.Internodes, src.InternodeCount);
        Array.Copy(src.Organs, dst.Organs, src.OrganCount);
        Array.Copy(src.Fauna, dst.Fauna, src.FaunaCount);
        Array.Copy(src.Litter, dst.Litter, src.LitterCount);
    }
}
