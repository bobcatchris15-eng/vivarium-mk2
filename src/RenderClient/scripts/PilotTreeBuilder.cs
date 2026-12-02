using System;
using System.Collections.Generic;
using Godot;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.World;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Generates the monumental old-growth corner Pilot Tree wood mesh (fluted trunk, sprawling buttress
/// & interior roots, arching boughs) and packs GPU-instanced canopy foliage clusters.
/// </summary>
public static class PilotTreeBuilder
{
    public static (ArrayMesh WoodMesh, List<Transform3D> CanopyLeafTransforms) BuildPilotTree(PilotTreeState tree)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        var def = tree.Def;
        Vector3 anchor = new(tree.AnchorM.X * 0.84f, tree.BaseHeightM, tree.AnchorM.Y * 0.84f);
        Vector2 inward2D = new Vector2(-tree.AnchorM.X, -tree.AnchorM.Y).Normalized();
        Vector3 inward = new(inward2D.X, 0f, inward2D.Y);

        // 1. Massive fluted trunk leaning slightly inward over the island
        var trunkPts = new List<Vector3>
        {
            anchor + new Vector3(0f, -0.35f, 0f),
            anchor + inward * 0.15f + new Vector3(0f, def.TrunkHeightM * 0.30f, 0f),
            anchor + inward * 0.55f + new Vector3(0f, def.TrunkHeightM * 0.65f, 0f),
            anchor + inward * 1.05f + new Vector3(0f, def.TrunkHeightM * 0.92f, 0f),
        };
        AddFlutedTube(st, trunkPts, def.TrunkRadiusM * 1.15f, def.TrunkRadiusM * 0.36f, segs: 14, sides: 12, fluteAmp: 0.18f);

        // 2. Sprawling buttress & interior roots
        foreach (var root in tree.Roots)
        {
            if (root.Samples.Count < 2) continue;
            var pts = new List<Vector3>(root.Samples.Count);
            foreach (var s in root.Samples)
                pts.Add(new Vector3(s.PosM.X, s.GroundYM + s.HeightM * 0.32f, s.PosM.Y));
            AddFlutedTube(st, pts, root.Samples[0].WidthM * 0.95f, root.Samples[^1].WidthM * 0.45f, segs: root.Samples.Count - 1, sides: 8, fluteAmp: 0.10f);
        }

        // 3. Primary & secondary arching boughs + canopy foliage cluster anchors
        var leafTransforms = new List<Transform3D>(256);
        var rng = new DeterministicRng(tree.Seed ^ 0xCAFEBABEUL);
        Vector3 crownOrigin = trunkPts[2];
        Vector3 crownTop = trunkPts[3];

        int boughCount = 7;
        for (int b = 0; b < boughCount; b++)
        {
            float frac = (float)b / (boughCount - 1);
            float yaw = Mathf.Atan2(inward.X, inward.Z) + (frac - 0.5f) * 1.75f;
            Vector3 bDir = new Vector3(Mathf.Sin(yaw), 0.25f + 0.35f * ((b % 3) / 2f), Mathf.Cos(yaw)).Normalized();
            Vector3 start = b < 4 ? crownOrigin.Lerp(crownTop, 0.35f + 0.15f * b) : crownTop;
            float bLen = def.CanopyRadiusM * rng.Range(0.75f, 1.08f);

            var bPts = new List<Vector3>
            {
                start,
                start + bDir * (bLen * 0.42f) + new Vector3(0f, 0.45f, 0f),
                start + bDir * (bLen * 0.78f) + new Vector3(0f, 0.25f, 0f),
                start + bDir * bLen + new Vector3(0f, -0.15f, 0f)
            };
            AddFlutedTube(st, bPts, def.TrunkRadiusM * 0.26f, def.TrunkRadiusM * 0.06f, segs: 8, sides: 7, fluteAmp: 0.06f);

            // Spawn dense foliage clusters along outer 60% of each bough
            for (int f = 0; f < 22; f++)
            {
                float bt = rng.Range(0.35f, 1.02f);
                Vector3 center = EvalPolyline(bPts, bt);
                Vector3 pos = center + new Vector3(rng.Range(-0.95f, 0.95f), rng.Range(-0.45f, 0.65f), rng.Range(-0.95f, 0.95f));
                float scale = rng.Range(0.55f, 1.15f);
                Basis basis = Basis.Identity
                    .Rotated(Vector3.Up, rng.Range(0f, Mathf.Tau))
                    .Rotated(Vector3.Right, rng.Range(-0.45f, 0.45f))
                    .Scaled(new Vector3(scale, scale, scale));
                leafTransforms.Add(new Transform3D(basis, pos));
            }
        }

        return (st.Commit(), leafTransforms);
    }

    private static Vector3 EvalPolyline(List<Vector3> pts, float t)
    {
        float scaled = Mathf.Clamp(t, 0f, 1f) * (pts.Count - 1);
        int i = Mathf.Min(pts.Count - 2, (int)scaled);
        return pts[i].Lerp(pts[i + 1], scaled - i);
    }

    private static void AddFlutedTube(SurfaceTool st, List<Vector3> pts, float rStart, float rEnd, int segs, int sides, float fluteAmp)
    {
        float arcLen = 0f;
        Vector3 prevC = EvalPolyline(pts, 0f);
        var rings = new List<Vector3[]>(segs + 1);
        var ringNorms = new List<Vector3[]>(segs + 1);
        var ringVs = new List<float>(segs + 1);

        for (int i = 0; i <= segs; i++)
        {
            float t = (float)i / segs;
            Vector3 c = EvalPolyline(pts, t);
            if (i > 0) arcLen += (c - prevC).Length();
            prevC = c;

            Vector3 cNext = EvalPolyline(pts, Mathf.Min(1f, t + 0.04f));
            Vector3 cPrev = EvalPolyline(pts, Mathf.Max(0f, t - 0.04f));
            Vector3 tan = (cNext - cPrev);
            tan = tan.LengthSquared() > 1e-6f ? tan.Normalized() : Vector3.Up;

            Vector3 refV = Mathf.Abs(tan.Y) < 0.92f ? Vector3.Up : Vector3.Right;
            Vector3 uAx = refV.Cross(tan).Normalized();
            Vector3 vAx = tan.Cross(uAx).Normalized();

            float baseR = Mathf.Lerp(rStart, rEnd, t);
            var ring = new Vector3[sides + 1];
            var norms = new Vector3[sides + 1];
            for (int s = 0; s <= sides; s++)
            {
                float ang = (float)s / sides * Mathf.Tau;
                float flute = 1f + fluteAmp * Mathf.Sin(ang * 5f + t * 3f);
                Vector3 dir = uAx * Mathf.Cos(ang) + vAx * Mathf.Sin(ang);
                ring[s] = c + dir * (baseR * flute);
                norms[s] = dir;
            }
            rings.Add(ring);
            ringNorms.Add(norms);
            ringVs.Add(arcLen * 0.45f);
        }

        for (int i = 0; i < segs; i++)
        {
            for (int s = 0; s < sides; s++)
            {
                float u0 = (float)s / sides;
                float u1 = (float)(s + 1) / sides;
                float v0 = ringVs[i];
                float v1 = ringVs[i + 1];

                st.SetNormal(ringNorms[i][s]); st.SetUV(new Vector2(u0, v0)); st.AddVertex(rings[i][s]);
                st.SetNormal(ringNorms[i][s + 1]); st.SetUV(new Vector2(u1, v0)); st.AddVertex(rings[i][s + 1]);
                st.SetNormal(ringNorms[i + 1][s + 1]); st.SetUV(new Vector2(u1, v1)); st.AddVertex(rings[i + 1][s + 1]);

                st.SetNormal(ringNorms[i][s]); st.SetUV(new Vector2(u0, v0)); st.AddVertex(rings[i][s]);
                st.SetNormal(ringNorms[i + 1][s + 1]); st.SetUV(new Vector2(u1, v1)); st.AddVertex(rings[i + 1][s + 1]);
                st.SetNormal(ringNorms[i + 1][s]); st.SetUV(new Vector2(u0, v1)); st.AddVertex(rings[i + 1][s]);
            }
        }
    }
}
