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

    private readonly Dictionary<int, int> _prevInternodeLookup = new(12288);
    private readonly Dictionary<int, int> _prevOrganLookup = new(16384);
    private readonly Dictionary<int, int> _prevFaunaLookup = new(64);
    private readonly Dictionary<int, int> _prevPlantLookup = new(1024);

    public InternodeSnap[] InterpInternodes { get; } = new InternodeSnap[12288];
    public int InterpInternodeCount { get; private set; }

    public bool HasBothSnapshots { get; private set; }

    public void Reset()
    {
        HasBothSnapshots = false;
        _prevInternodeLookup.Clear();
        _prevOrganLookup.Clear();
        _prevFaunaLookup.Clear();
        _prevPlantLookup.Clear();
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

        _prevPlantLookup.Clear();
        for (int i = 0; i < Prev.PlantCount; i++)
            _prevPlantLookup[Prev.Plants[i].PlantId] = i;
    }

    public void InterpolateInternodes(float alpha)
    {
        float t = Mathf.Clamp(alpha, 0f, 1f);
        int count = System.Math.Min(Curr.InternodeCount, InterpInternodes.Length);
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
                    Lignification = Mathf.Lerp(p.Lignification, c.Lignification, t),
                    StemColorR = c.StemColorR,
                    StemColorG = c.StemColorG,
                    StemColorB = c.StemColorB,
                    StemWoodiness = c.StemWoodiness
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
                    Lignification = c.Lignification,
                    StemColorR = c.StemColorR,
                    StemColorG = c.StemColorG,
                    StemColorB = c.StemColorB,
                    StemWoodiness = c.StemWoodiness
                };
            }
        }
    }

    private readonly Dictionary<int, string> _kitPlantSpecies = new(1024);

    public void PackFaunaMultiMeshes(
        float alpha,
        Func<string, MultiMesh?> getOrCreateFaunaMultiMesh,
        Action resetFaunaVisibleCounts)
    {
        resetFaunaVisibleCounts();
        float t = Mathf.Clamp(alpha, 0f, 1f);
        float S = Curr.IslandDiameterM / 60.0f;

        for (int i = 0; i < Curr.FaunaCount; i++)
        {
            var c = Curr.Fauna[i];
            if (string.IsNullOrEmpty(c.SpeciesId)) continue;
            var mm = getOrCreateFaunaMultiMesh(c.SpeciesId);
            if (mm == null) continue;

            int instIdx = mm.VisibleInstanceCount;
            if (instIdx >= mm.InstanceCount) continue;

            var posCm = c.PositionCm;
            float yaw = c.YawRad;
            if (_prevFaunaLookup.TryGetValue(c.AgentId, out int pi))
            {
                var p = Prev.Fauna[pi];
                posCm = VivariumMk2.SimCore.Math.Vec3.Lerp(p.PositionCm, c.PositionCm, t);
                yaw = Mathf.LerpAngle(p.YawRad, c.YawRad, t);
            }

            Vector3 posM = new((posCm.X - 30f) * S, posCm.Y * S, (posCm.Z - 30f) * S);
            float sM = c.ScaleCm * S * 0.45f;
            Vector3 up = new(c.SurfaceNormal.X, c.SurfaceNormal.Y, c.SurfaceNormal.Z);
            if (up.LengthSquared() < 1e-4f) up = Vector3.Up;
            up = up.Normalized();
            Vector3 refAx = Mathf.Abs(up.Y) < 0.92f ? Vector3.Up : Vector3.Right;
            Vector3 right = refAx.Cross(up).Normalized();
            Vector3 fwd = up.Cross(right).Normalized();
            Basis basis = new Basis(right, up, fwd).Rotated(up, yaw).Scaled(new Vector3(sM, sM, sM));
            mm.SetInstanceTransform(instIdx, new Transform3D(basis, posM));
            if (mm.UseColors)
                mm.SetInstanceColor(instIdx, new Color(c.ColorR, c.ColorG, c.ColorB, 1.0f));
            float faunaSeed = Mathf.Abs((c.AgentId * 0.6180339887f) % 1.0f);
            mm.SetInstanceCustomData(instIdx, new Color(c.GaitPhase, faunaSeed, 0f, 1f));
            mm.VisibleInstanceCount = instIdx + 1;
        }
    }

    public void PackLitterMultiMesh(MultiMesh litterMm)
    {
        int count = Mathf.Min(Curr.LitterCount, litterMm.InstanceCount);
        for (int i = 0; i < count; i++)
        {
            float S = Curr.IslandDiameterM / 60.0f;
            var l = Curr.Litter[i];
            // Seat visually flush at +0.015 sim units above terrain (SimCore keeps +0.04f for contract/tests)
            Vector3 posM = new((l.PositionCm.X - 30f) * S, (l.PositionCm.Y - 0.025f) * S, (l.PositionCm.Z - 30f) * S);
            float sM = l.ScaleCm * S * 1.1f;
            float yaw = (l.LitterId * 1.618f) % Mathf.Tau;
            float pitch = ((l.LitterId * 37) % 10 - 5) * 0.03f;
            float roll = ((l.LitterId * 73) % 10 - 5) * 0.04f;
            Vector3 up = new(l.SurfaceNormal.X, l.SurfaceNormal.Y, l.SurfaceNormal.Z);
            if (up.LengthSquared() < 1e-4f) up = Vector3.Up;
            up = up.Normalized();
            Vector3 refAx = Mathf.Abs(up.Y) < 0.92f ? Vector3.Up : Vector3.Right;
            Vector3 right = refAx.Cross(up).Normalized();
            Vector3 fwd = up.Cross(right).Normalized();
            Basis basis = new Basis(right, up, fwd)
                .Rotated(up, yaw)
                .Rotated(right, pitch)
                .Rotated(fwd, roll)
                .Scaled(new Vector3(sM, sM, sM));
            litterMm.SetInstanceTransform(i, new Transform3D(basis, posM));
        }
        litterMm.VisibleInstanceCount = count;
    }

    /// <summary>
    /// Shared per-plant placement (world position + orientation basis + packed instance custom data)
    /// for the organ-kit crown path.
    /// </summary>
    public static (Vector3 PosM, Basis Basis, float MatSigned, float InstSeed) PlantPlacement(
        PlantSnap c, VivariumMk2.SimCore.Math.Vec3 posCm, float maturity, float scale,
        VivariumMk2.SimCore.Schema.FloraSpeciesDef? def = null,
        float unitsToMeters = VivariumMk2.SimCore.World.HexDomain.SimUnitsToMeters)
    {
        float S = unitsToMeters;
        bool isFloating = def != null
            && (def.Guild.Contains("floating", StringComparison.OrdinalIgnoreCase) || def.Organs.ArchetypeId == "aquatic_floating_pad")
            && c.WaterSurfaceCm > posCm.Y + 0.05f;
        bool isGroundMat = def != null
            && (def.Tropisms.ProstrateWhenUnsupported
                || def.PlacementGroup == "moss_lichen"
                || def.Guild.StartsWith("groundcover_", StringComparison.Ordinal));
        float rootTuck = (c.IsElevated || isFloating || isGroundMat) ? 0.0f : 0.004f;
        float yM = isFloating
            ? c.WaterSurfaceCm * S + 0.002f
            : posCm.Y * S - rootTuck;

        Vector3 posM = new((posCm.X - 30f) * S, yM, (posCm.Z - 30f) * S);
        Basis basis;

        bool isBarkShelfOrTank = c.IsElevated && def != null
            && (def.Archetype == "fungus" || def.Guild.Contains("tank", StringComparison.OrdinalIgnoreCase));
        bool isBarkMoss = c.IsElevated && def != null && def.Archetype == "moss";

        if (isBarkShelfOrTank)
        {
            Vector3 outX = new Vector3(c.AttachNormal.X, 0f, c.AttachNormal.Z);
            if (outX.LengthSquared() < 1e-4f) outX = Vector3.Right;
            outX = outX.Normalized();
            bool isTank = def!.Guild.Contains("tank", StringComparison.OrdinalIgnoreCase);
            Vector3 upY = isTank ? (Vector3.Up + outX * 0.16f).Normalized() : Vector3.Up;
            Vector3 fwdZ = outX.Cross(upY).Normalized();
            outX = upY.Cross(fwdZ).Normalized();
            if (def.Archetype == "fungus")
                posM -= outX * (0.032f * scale);
            basis = new Basis(outX, upY, fwdZ).Scaled(new Vector3(scale, scale, scale));
        }
        else if (isBarkMoss)
        {
            Vector3 up = new(c.AttachNormal.X, c.AttachNormal.Y, c.AttachNormal.Z);
            if (up.LengthSquared() < 1e-4f) up = Vector3.Right;
            up = up.Normalized();
            Vector3 right = Vector3.Up.Cross(up);
            if (right.LengthSquared() < 1e-4f) right = Vector3.Right;
            else right = right.Normalized();
            Vector3 fwd = up.Cross(right).Normalized();
            basis = new Basis(right, up, fwd).Scaled(new Vector3(scale, scale, scale));
        }
        else if (c.IsElevated)
        {
            Vector3 up = new(c.AttachNormal.X, c.AttachNormal.Y, c.AttachNormal.Z);
            if (up.LengthSquared() < 1e-4f) up = Vector3.Up;
            up = up.Normalized();
            Vector3 refAx = Mathf.Abs(up.Y) < 0.92f ? Vector3.Up : Vector3.Right;
            Vector3 right = refAx.Cross(up).Normalized();
            Vector3 fwd = up.Cross(right).Normalized();
            basis = new Basis(right, up, fwd).Rotated(up, c.YawRad).Scaled(new Vector3(scale, scale, scale));
        }
        else if (c.IsAquatic && !isFloating)
        {
            bool isFlowing = def != null && def.Guild.Contains("flowing", StringComparison.OrdinalIgnoreCase);
            float depthM = Mathf.Max(0.025f, (c.WaterSurfaceCm - posCm.Y) * S);
            float maxVertScale = isFlowing ? depthM * 1.85f : depthM * 3.2f;
            float hScale = Mathf.Min(scale, Mathf.Max(0.28f * scale, maxVertScale));
            if (isFlowing && (c.FlowDir.X * c.FlowDir.X + c.FlowDir.Y * c.FlowDir.Y) > 1e-4f)
            {
                Vector3 flow = new(c.FlowDir.X, 0f, c.FlowDir.Y);
                Vector3 tiltUp = (Vector3.Up + flow.Normalized() * 0.35f).Normalized();
                Vector3 right = Vector3.Up.Cross(tiltUp).LengthSquared() > 1e-4f ? Vector3.Up.Cross(tiltUp).Normalized() : Vector3.Right;
                Vector3 fwd = tiltUp.Cross(right).Normalized();
                basis = new Basis(right, tiltUp, fwd).Rotated(tiltUp, c.YawRad).Scaled(new Vector3(scale, hScale, scale));
            }
            else
            {
                basis = Basis.Identity.Rotated(Vector3.Up, c.YawRad).Scaled(new Vector3(scale, hScale, scale));
            }
        }
        else
        {
            basis = Basis.Identity.Rotated(Vector3.Up, c.YawRad).Scaled(new Vector3(scale, scale, scale));
        }

        float matSigned = (c.IsElevated || isFloating) ? -Mathf.Max(0.01f, maturity) : Mathf.Max(0.01f, maturity);
        float instSeed = Mathf.PosMod(c.PlantId * 0.6180339887f + c.PigmentShift * 0.37f, 1.0f);
        return (posM, basis, matSigned, instSeed);
    }

    /// <summary>
    /// Milestone 3/4 binding: packs per-species organ-kit MultiMeshes (crown / leaf_* / organ_* GLBs from
    /// tools/organ_kit_generator.py). One crown instance per plant at the root, plus every attached
    /// OrganSnap (including colony moss/lichen tufts via SpeciesLutIndex) bound to leaf or organ slots.
    /// </summary>
    public void PackOrganKitMultiMeshes(
        float alpha,
        VivariumMk2.SimCore.Schema.SpeciesRegistry species,
        Func<string, string, MultiMesh?> getOrCreateKitMultiMesh,
        Action resetKitVisibleCounts)
    {
        resetKitVisibleCounts();
        float t = Mathf.Clamp(alpha, 0f, 1f);
        float S = Curr.IslandDiameterM / 60.0f;

        _kitPlantSpecies.Clear();
        for (int i = 0; i < Curr.PlantCount; i++)
            _kitPlantSpecies[Curr.Plants[i].PlantId] = Curr.Plants[i].SpeciesId;

        // 1) Crown kit: one instance per plant, seated at the root with the shared plant placement (skip when blueprint parts emit crown).
        for (int i = 0; i < Curr.PlantCount; i++)
        {
            var c = Curr.Plants[i];
            if (string.IsNullOrEmpty(c.SpeciesId)) continue;
            if (species.Manifest.GetOrDefault(c.SpeciesId).BlueprintParts.Count > 0) continue;
            species.Flora.TryGetValue(c.SpeciesId, out var def);

            var posCm = c.RootPosCm;
            float maturity = c.Maturity;
            float turgor = c.Turgor;
            float senescence = c.Senescence;

            if (_prevPlantLookup.TryGetValue(c.PlantId, out int pi))
            {
                var p = Prev.Plants[pi];
                posCm = VivariumMk2.SimCore.Math.Vec3.Lerp(p.RootPosCm, c.RootPosCm, t);
                maturity = Mathf.Lerp(p.Maturity, c.Maturity, t);
                turgor = Mathf.Lerp(p.Turgor, c.Turgor, t);
                senescence = Mathf.Lerp(p.Senescence, c.Senescence, t);
            }

            var mm = getOrCreateKitMultiMesh(c.SpeciesId, "crown");
            if (mm == null) continue;
            EnsureInstanceCapacity(mm);

            float scale = Mathf.Lerp(0.55f, 0.85f, maturity) * c.SizeScale;
            var (posM, basis, matSigned, instSeed) = PlantPlacement(c, posCm, maturity, scale, def, S);

            int instIdx = mm.VisibleInstanceCount;
            mm.SetInstanceTransform(instIdx, new Transform3D(basis, posM));
            mm.SetInstanceCustomData(instIdx, new Color(matSigned, turgor, senescence, instSeed));
            mm.VisibleInstanceCount = instIdx + 1;
        }

        // 2) Organ kits: every attached organ bound to its species' leaf, reproductive/fruiting organ, or colony cushion at 1:1 physical scale.
        for (int i = 0; i < Curr.OrganCount; i++)
        {
            var c = Curr.Organs[i];
            int plantId = c.OrganId / 100_000;
            VivariumMk2.SimCore.Schema.FloraSpeciesDef? def = null;
            if (plantId > 0 && c.OrganId < 1_000_000_000 && _kitPlantSpecies.TryGetValue(plantId, out var sid))
                species.Flora.TryGetValue(sid, out def);
            else if (c.SpeciesLutIndex >= 0 && c.SpeciesLutIndex < species.FloraList.Count)
                def = species.FloraList[c.SpeciesLutIndex];
            if (def == null) continue;

            string speciesId = def.SpeciesId;
            var man = species.Manifest.GetOrDefault(speciesId);
            var kind = c.Kind;
            string slot;
            bool isBlueprint = c.BlueprintPartIdx >= 0 && c.BlueprintPartIdx < man.BlueprintParts.Count;
            if (isBlueprint)
            {
                slot = man.BlueprintParts[c.BlueprintPartIdx].Slot;
            }
            else
            {
                if (kind == VivariumMk2.SimCore.Flora.OrganKind.Leaf && !man.HasLeaves)
                    kind = VivariumMk2.SimCore.Flora.OrganKind.FruitingBody;

                slot = kind switch
                {
                    VivariumMk2.SimCore.Flora.OrganKind.ColonyCushion => "crown",
                    VivariumMk2.SimCore.Flora.OrganKind.Reproductive or VivariumMk2.SimCore.Flora.OrganKind.FruitingBody =>
                        $"organ_{System.Math.Abs(c.OrganId / 7) % 2}",
                    _ => $"leaf_{System.Math.Abs(c.OrganId / 7) % 3}"
                };
            }

            var mm = getOrCreateKitMultiMesh(speciesId, slot);
            if (mm == null) continue;
            EnsureInstanceCapacity(mm);

            var posCm = c.PositionCm;
            var upDir = c.UpDir;
            float yaw = c.YawRad;
            float pitch = c.PitchRad;
            float scaleCm = c.ScaleCm;
            float mat = c.Maturity;
            float tur = c.Turgor;
            float sen = c.Senescence;

            if (_prevOrganLookup.TryGetValue(c.OrganId, out int pi))
            {
                var p = Prev.Organs[pi];
                posCm = VivariumMk2.SimCore.Math.Vec3.Lerp(p.PositionCm, c.PositionCm, t);
                upDir = VivariumMk2.SimCore.Math.Vec3.Lerp(p.UpDir, c.UpDir, t).Normalized();
                yaw = Mathf.LerpAngle(p.YawRad, c.YawRad, t);
                pitch = Mathf.Lerp(p.PitchRad, c.PitchRad, t);
                scaleCm = Mathf.Lerp(p.ScaleCm, c.ScaleCm, t);
                mat = Mathf.Lerp(p.Maturity, c.Maturity, t);
                tur = Mathf.Lerp(p.Turgor, c.Turgor, t);
                sen = Mathf.Lerp(p.Senescence, c.Senescence, t);
            }
            else
            {
                mat *= t;
            }

            Vector3 posM = new((posCm.X - 30f) * S, posCm.Y * S, (posCm.Z - 30f) * S);
            Vector3 outDir = new(upDir.X, upDir.Y, upDir.Z);
            if (outDir.LengthSquared() < 1e-4f)
                outDir = new Vector3(Mathf.Cos(yaw), 0.20f, Mathf.Sin(yaw));
            outDir = outDir.Normalized();

            Basis basis;
            float sM;
            if (isBlueprint)
            {
                // Bespoke extracted organs are authored in Godot Y-up space; SimCore RotateYSim(+yaw) == Godot Rotated(+Y, -yaw).
                // Keep geotropically upright so child sockets computed in SimSnapshot stay locked to their parent on sloped terrain.
                basis = Basis.Identity.Rotated(Vector3.Up, -yaw);
                sM = scaleCm;
            }
            else
            {
                if (kind == VivariumMk2.SimCore.Flora.OrganKind.ColonyCushion)
                {
                    Vector3 up = outDir;
                    Vector3 refAx = Mathf.Abs(up.Y) < 0.92f ? Vector3.Up : Vector3.Right;
                    Vector3 right = refAx.Cross(up).Normalized();
                    Vector3 fwd = up.Cross(right).Normalized();
                    basis = new Basis(right, up, fwd).Rotated(up, yaw);
                }
                else if (kind is VivariumMk2.SimCore.Flora.OrganKind.Reproductive or VivariumMk2.SimCore.Flora.OrganKind.FruitingBody)
                {
                    if (man.OrganAxis == "+X")
                    {
                        Vector3 outX = new(c.AttachNormal.X, c.AttachNormal.Y, c.AttachNormal.Z);
                        if (outX.LengthSquared() < 1e-4f) outX = outDir;
                        outX = outX.Normalized();
                        Vector3 upY = Vector3.Up;
                        Vector3 fwdZ = outX.Cross(upY);
                        if (fwdZ.LengthSquared() < 1e-4f) fwdZ = Vector3.Forward;
                        fwdZ = fwdZ.Normalized();
                        upY = fwdZ.Cross(outX).Normalized();
                        basis = new Basis(outX, upY, fwdZ);
                    }
                    else
                    {
                        Vector3 up = (Vector3.Up + outDir * 0.22f).Normalized();
                        Vector3 refAxis = Mathf.Abs(up.Y) < 0.92f ? Vector3.Up : Vector3.Right;
                        Vector3 right = refAxis.Cross(up).Normalized();
                        Vector3 forward = up.Cross(right).Normalized();
                        basis = new Basis(right, up, forward).Rotated(up, yaw);
                    }
                }
                else if (man.LeafAxis == "+Y")
                {
                    Vector3 up = c.ArchMode == 1 ? outDir : (Vector3.Up + outDir * 0.14f).Normalized();
                    Vector3 refAxis = Mathf.Abs(up.Y) < 0.92f ? Vector3.Up : Vector3.Right;
                    Vector3 right = refAxis.Cross(up).Normalized();
                    Vector3 forward = up.Cross(right).Normalized();
                    basis = new Basis(right, up, forward).Rotated(up, yaw);
                }
                else
                {
                    // Kit leaf blades are authored with -Z = outward blade length and +Y = upper surface.
                    Vector3 zAxis = -outDir;
                    Vector3 yAxis = Vector3.Up - zAxis * Vector3.Up.Dot(zAxis);
                    if (yAxis.LengthSquared() < 1e-4f)
                        yAxis = Vector3.Right - zAxis * Vector3.Right.Dot(zAxis);
                    yAxis = yAxis.Normalized();
                    Vector3 xAxis = yAxis.Cross(zAxis).Normalized();
                    basis = new Basis(xAxis, yAxis, zAxis).Rotated(xAxis, pitch * 0.35f);
                }

                float organScaleRef = Mathf.Max(0.5f, def.Organs.OrganScaleCm);
                sM = kind == VivariumMk2.SimCore.Flora.OrganKind.ColonyCushion
                    ? 0.42f * Mathf.Lerp(0.6f, 1.0f, Mathf.Clamp(mat, 0f, 1f))
                    : (scaleCm / organScaleRef) * Mathf.Lerp(0.55f, 1.0f, Mathf.Clamp(mat, 0f, 1f));
            }
            basis = basis.Scaled(new Vector3(sM, sM, sM));

            int instIdx = mm.VisibleInstanceCount;
            mm.SetInstanceTransform(instIdx, new Transform3D(basis, posM));
            float instSeed = Mathf.PosMod(c.OrganId * 0.6180339887f + c.PigmentShift * 0.37f, 1.0f);
            bool allowGroundConform = isBlueprint && (kind is VivariumMk2.SimCore.Flora.OrganKind.RootCrown or VivariumMk2.SimCore.Flora.OrganKind.MatTuft);
            float signedMat = allowGroundConform ? Mathf.Max(0.01f, mat) : -Mathf.Max(0.01f, mat);
            mm.SetInstanceCustomData(instIdx, new Color(signedMat, tur, sen, instSeed));
            mm.VisibleInstanceCount = instIdx + 1;
        }
    }

    private static void EnsureInstanceCapacity(MultiMesh mm)
    {
        if (mm.VisibleInstanceCount < mm.InstanceCount) return;
        int oldCount = mm.InstanceCount;
        var oldTf = new Transform3D[oldCount];
        var oldData = new Color[oldCount];
        for (int k = 0; k < oldCount; k++)
        {
            oldTf[k] = mm.GetInstanceTransform(k);
            oldData[k] = mm.GetInstanceCustomData(k);
        }
        mm.InstanceCount = System.Math.Max(256, oldCount * 2);
        for (int k = 0; k < oldCount; k++)
        {
            mm.SetInstanceTransform(k, oldTf[k]);
            mm.SetInstanceCustomData(k, oldData[k]);
        }
    }

    private static void CopySnapshotData(SimSnapshot src, SimSnapshot dst)
    {
        dst.TickNumber = src.TickNumber;
        dst.SimulatedDays = src.SimulatedDays;
        dst.ActivePresetId = src.ActivePresetId;
        dst.IslandDiameterM = src.IslandDiameterM;
        dst.InternodeCount = src.InternodeCount;
        dst.OrganCount = src.OrganCount;
        dst.FaunaCount = src.FaunaCount;
        dst.LitterCount = src.LitterCount;
        dst.PlantCount = src.PlantCount;
        Array.Copy(src.Internodes, dst.Internodes, src.InternodeCount);
        Array.Copy(src.Organs, dst.Organs, src.OrganCount);
        Array.Copy(src.Fauna, dst.Fauna, src.FaunaCount);
        Array.Copy(src.Litter, dst.Litter, src.LitterCount);
        Array.Copy(src.Plants, dst.Plants, src.PlantCount);
    }
}
