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

    private readonly Dictionary<int, int> _prevInternodeLookup = new(4096);
    private readonly Dictionary<int, int> _prevOrganLookup = new(8192);
    private readonly Dictionary<int, int> _prevFaunaLookup = new(64);
    private readonly Dictionary<int, int> _prevPlantLookup = new(1024);

    public InternodeSnap[] InterpInternodes { get; } = new InternodeSnap[4096];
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

    public void PackFaunaMultiMeshes(
        float alpha,
        Func<string, MultiMesh?> getOrCreateFaunaMultiMesh,
        Action resetFaunaVisibleCounts)
    {
        resetFaunaVisibleCounts();
        float t = Mathf.Clamp(alpha, 0f, 1f);
        const float S = VivariumMk2.SimCore.World.HexDomain.SimUnitsToMeters;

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
            const float S = VivariumMk2.SimCore.World.HexDomain.SimUnitsToMeters;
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

    public void PackSpeciesFloraMultiMeshes(
        float alpha,
        Func<string, int, int, MultiMesh?> getOrCreateSpeciesMultiMesh,
        Action resetVisibleCounts)
    {
        resetVisibleCounts();
        float t = Mathf.Clamp(alpha, 0f, 1f);
        const float S = VivariumMk2.SimCore.World.HexDomain.SimUnitsToMeters;

        for (int i = 0; i < Curr.PlantCount; i++)
        {
            var c = Curr.Plants[i];
            if (string.IsNullOrEmpty(c.SpeciesId)) continue;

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

            int stage = maturity >= 0.68f ? 2 : 1;
            int variantIdx = stage >= 2 ? (System.Math.Abs(c.PlantId) % 3) : 0;
            var mm = getOrCreateSpeciesMultiMesh(c.SpeciesId, stage, variantIdx);
            if (mm == null) continue;

            int instIdx = mm.VisibleInstanceCount;
            if (instIdx >= mm.InstanceCount)
            {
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

            float scale = Mathf.Lerp(0.84f, 1.06f, maturity) * c.SizeScale;
            bool isFloating = c.SpeciesId == "coin_pelt_floating_mat" && c.WaterSurfaceCm > posCm.Y + 0.05f;
            float rootTuck = (c.IsElevated || isFloating || c.SpeciesId is
                "wire_stitch_runner" or "silt_cress_creeper" or "calcifying_drip_moss" or
                "turgor_bladder_lichen" or "bristle_mat_turf" or "dew_lens_puddle_violet" or
                "pebble_toe_succulent" or "glass_bead_mist_lichen" or "cleft_ear_herb" or
                "litter_tongue_sedge" or "spore_quill_lawn_rush" or "pebble_clasp_river_pod" or
                "bubble_comb_creek_moss" or "rust_comb_bark_moss" or "siphon_bulb_air_vine" or
                "jade_shamrock_sorrel_mat" or "creeping_garnet_cotoneaster" or "peacock_scale_spikemoss" or
                "copper_rim_pennywort_mat" or "frost_vein_deadnettle_patch" or "black_wire_maidenhair_patch" or
                "sunstone_thyme_cushion" or "velvet_lobelia_trail_mat" or "silver_awn_meadow_sward" or
                "ruby_bead_stonecrop_mat" or "fen_pearl_cranberry_weave" or "emerald_velvet_bolster_moss" or
                "velvet_spur_knucklewort")
                ? 0.0f : 0.004f;
            // Rebuilt coin_pelt_floating_mat pads sit directly at local z = 0.0 -> zero magic -0.172f offset!
            float yM = isFloating
                ? c.WaterSurfaceCm * S + 0.002f
                : posCm.Y * S - rootTuck;

            Vector3 posM = new((posCm.X - 30f) * S, yM, (posCm.Z - 30f) * S);
            Basis basis;

            if (c.SpeciesId is "chalk_plate_shelf_cluster" or "tank_cradle_rosette" && c.IsElevated)
            {
                // Keep shelf conks & water-holding bromeliad funnel upright with -X clasp/holdfast roots anchored into trunk bark!
                Vector3 outX = new Vector3(c.AttachNormal.X, 0f, c.AttachNormal.Z);
                if (outX.LengthSquared() < 1e-4f) outX = Vector3.Right;
                outX = outX.Normalized();
                Vector3 upY = c.SpeciesId == "tank_cradle_rosette"
                    ? (Vector3.Up + outX * 0.16f).Normalized()
                    : Vector3.Up;
                Vector3 fwdZ = outX.Cross(upY).Normalized();
                outX = upY.Cross(fwdZ).Normalized();
                if (c.SpeciesId == "chalk_plate_shelf_cluster")
                {
                    // Seat shelf cluster slightly deeper into host bark contour so flat mycelial back pad is never exposed
                    posM -= outX * (0.032f * scale);
                }
                basis = new Basis(outX, upY, fwdZ).Scaled(new Vector3(scale, scale, scale));
            }
            else if (c.SpeciesId == "rust_comb_bark_moss" && c.IsElevated)
            {
                // Keep trunk-curved moss cushion aligned horizontally around vertical trunk circumference (no random spin!)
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
            else if (c.SpeciesId == "ribbon_vein_current_weed" && (c.FlowDir.X * c.FlowDir.X + c.FlowDir.Y * c.FlowDir.Y) > 1e-4f)
            {
                Vector3 flow = new(c.FlowDir.X, 0f, c.FlowDir.Y);
                Vector3 tiltUp = (Vector3.Up + flow.Normalized() * 0.35f).Normalized();
                Vector3 right = Vector3.Up.Cross(tiltUp).LengthSquared() > 1e-4f ? Vector3.Up.Cross(tiltUp).Normalized() : Vector3.Right;
                Vector3 fwd = tiltUp.Cross(right).Normalized();
                float depthM = Mathf.Max(0.025f, (c.WaterSurfaceCm - posCm.Y) * S);
                float hScale = Mathf.Min(scale, depthM * 1.85f);
                basis = new Basis(right, tiltUp, fwd).Rotated(tiltUp, c.YawRad).Scaled(new Vector3(scale, hScale, scale));
            }
            else if (c.SpeciesId is "ribbon_vein_current_weed" or "lantern_bladder_wort" or "silt_curtain_horn_alga" or "bubble_comb_creek_moss")
            {
                float depthM = Mathf.Max(0.025f, (c.WaterSurfaceCm - posCm.Y) * S);
                float maxVertScale = c.SpeciesId switch
                {
                    "ribbon_vein_current_weed" => depthM * 1.85f,
                    "lantern_bladder_wort" or "silt_curtain_horn_alga" => depthM * 3.2f,
                    _ => depthM * 4.5f
                };
                float hScale = Mathf.Min(scale, Mathf.Max(0.28f * scale, maxVertScale));
                basis = Basis.Identity.Rotated(Vector3.Up, c.YawRad).Scaled(new Vector3(scale, hScale, scale));
            }
            else
            {
                basis = Basis.Identity.Rotated(Vector3.Up, c.YawRad).Scaled(new Vector3(scale, scale, scale));
            }

            mm.SetInstanceTransform(instIdx, new Transform3D(basis, posM));
            float matSigned = (c.IsElevated || isFloating) ? -Mathf.Max(0.01f, maturity) : Mathf.Max(0.01f, maturity);
            // Pack deterministic per-instance seed (PlantId golden-ratio hash + PigmentShift) into INSTANCE_CUSTOM.w
            float instSeed = Mathf.PosMod(c.PlantId * 0.6180339887f + c.PigmentShift * 0.37f, 1.0f);
            mm.SetInstanceCustomData(instIdx, new Color(matSigned, turgor, senescence, instSeed));
            mm.VisibleInstanceCount = instIdx + 1;
        }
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
        dst.PlantCount = src.PlantCount;
        Array.Copy(src.Internodes, dst.Internodes, src.InternodeCount);
        Array.Copy(src.Organs, dst.Organs, src.OrganCount);
        Array.Copy(src.Fauna, dst.Fauna, src.FaunaCount);
        Array.Copy(src.Litter, dst.Litter, src.LitterCount);
        Array.Copy(src.Plants, dst.Plants, src.PlantCount);
    }
}
