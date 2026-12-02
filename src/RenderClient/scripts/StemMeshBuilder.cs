using System.Collections.Generic;
using Godot;
using VivariumMk2.SimCore.Snapshot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Builds smooth 3-subdivision Hermite tubular meshes for FSPM vascular stems with fixed-anchor
/// cumulative arc-length V UVs, plus dirty-hash caching so static frames skip mesh rebuilds.
/// </summary>
public sealed class StemMeshBuilder
{
    private readonly SurfaceTool _st = new();
    private readonly Dictionary<int, float> _cumulativeArcLen = new(1024);
    private readonly Dictionary<int, InternodeSnap> _nodeById = new(1024);
    private ArrayMesh? _cachedMesh;
    private long _lastSignature = long.MinValue;

    public ArrayMesh BuildStemMesh(InternodeSnap[] nodes, int count)
    {
        long sig = ComputeSignature(nodes, count);
        if (_cachedMesh != null && sig == _lastSignature)
            return _cachedMesh;
        _lastSignature = sig;

        _st.Clear();
        _st.Begin(Mesh.PrimitiveType.Triangles);
        _cumulativeArcLen.Clear();
        _nodeById.Clear();

        for (int i = 0; i < count; i++)
            _nodeById[nodes[i].NodeId] = nodes[i];

        const int sides = 7;
        const int subSegs = 3;

        const float S = VivariumMk2.SimCore.World.HexDomain.SimUnitsToMeters;
        for (int i = 0; i < count; i++)
        {
            var n = nodes[i];
            Vector3 p0 = new((n.BasePosCm.X - 30f) * S, n.BasePosCm.Y * S, (n.BasePosCm.Z - 30f) * S);
            Vector3 p1 = new((n.TipPosCm.X - 30f) * S, n.TipPosCm.Y * S, (n.TipPosCm.Z - 30f) * S);
            Vector3 seg = p1 - p0;
            float len = seg.Length();
            if (len < 1e-4f) continue;

            float vStart = n.ParentId > 0 && _cumulativeArcLen.TryGetValue(n.ParentId, out float pLen) ? pLen : 0f;
            float vEnd = vStart + len;
            _cumulativeArcLen[n.NodeId] = vEnd;

            Vector3 dir1 = seg / len;
            Vector3 dir0 = dir1;
            float rBase = Mathf.Max(0.004f, n.RadiusCm * S * 0.7f);
            float rTip = Mathf.Max(0.003f, rBase * 0.88f);

            if (n.ParentId > 0 && _nodeById.TryGetValue(n.ParentId, out var par))
            {
                Vector3 pDir = new(par.TipPosCm.X - par.BasePosCm.X, par.TipPosCm.Y - par.BasePosCm.Y, par.TipPosCm.Z - par.BasePosCm.Z);
                if (pDir.LengthSquared() > 1e-5f) dir0 = ((pDir.Normalized() + dir1) * 0.5f).Normalized();
            }

            Vector3 m0 = dir0 * len;
            Vector3 m1 = dir1 * len;

            for (int sub = 0; sub < subSegs; sub++)
            {
                float t0 = (float)sub / subSegs;
                float t1 = (float)(sub + 1) / subSegs;

                Vector3 aPos = EvalHermite(p0, p1, m0, m1, t0);
                Vector3 bPos = EvalHermite(p0, p1, m0, m1, t1);
                Vector3 tanA = EvalHermiteTangent(p0, p1, m0, m1, t0).Normalized();
                Vector3 tanB = EvalHermiteTangent(p0, p1, m0, m1, t1).Normalized();

                float ra = Mathf.Lerp(rBase, rTip, t0);
                float rb = Mathf.Lerp(rBase, rTip, t1);
                float va = Mathf.Lerp(vStart, vEnd, t0);
                float vb = Mathf.Lerp(vStart, vEnd, t1);

                Color ca = new(Mathf.Lerp(n.Lignification, Mathf.Max(0f, n.Lignification - 0.1f), t0), 0f, 0f, 1f);
                Color cb = new(Mathf.Lerp(n.Lignification, Mathf.Max(0f, n.Lignification - 0.1f), t1), 0f, 0f, 1f);

                GetBasis(tanA, out var uA, out var vA);
                GetBasis(tanB, out var uB, out var vB);

                for (int s = 0; s < sides; s++)
                {
                    float ang0 = (float)s / sides * Mathf.Tau;
                    float ang1 = (float)(s + 1) / sides * Mathf.Tau;

                    Vector3 na0 = uA * Mathf.Cos(ang0) + vA * Mathf.Sin(ang0);
                    Vector3 na1 = uA * Mathf.Cos(ang1) + vA * Mathf.Sin(ang1);
                    Vector3 nb0 = uB * Mathf.Cos(ang0) + vB * Mathf.Sin(ang0);
                    Vector3 nb1 = uB * Mathf.Cos(ang1) + vB * Mathf.Sin(ang1);

                    float ux0 = (float)s / sides;
                    float ux1 = (float)(s + 1) / sides;

                    _st.SetNormal(na0); _st.SetColor(ca); _st.SetUV(new Vector2(ux0, va)); _st.AddVertex(aPos + na0 * ra);
                    _st.SetNormal(na1); _st.SetColor(ca); _st.SetUV(new Vector2(ux1, va)); _st.AddVertex(aPos + na1 * ra);
                    _st.SetNormal(nb1); _st.SetColor(cb); _st.SetUV(new Vector2(ux1, vb)); _st.AddVertex(bPos + nb1 * rb);

                    _st.SetNormal(na0); _st.SetColor(ca); _st.SetUV(new Vector2(ux0, va)); _st.AddVertex(aPos + na0 * ra);
                    _st.SetNormal(nb1); _st.SetColor(cb); _st.SetUV(new Vector2(ux1, vb)); _st.AddVertex(bPos + nb1 * rb);
                    _st.SetNormal(nb0); _st.SetColor(cb); _st.SetUV(new Vector2(ux0, vb)); _st.AddVertex(bPos + nb0 * rb);
                }
            }
        }

        _cachedMesh = _st.Commit();
        return _cachedMesh;
    }

    private static long ComputeSignature(InternodeSnap[] nodes, int count)
    {
        unchecked
        {
            long h = count * 397L;
            for (int i = 0; i < count; i++)
            {
                ref readonly var n = ref nodes[i];
                h = h * 31L + n.NodeId;
                h = h * 31L + (long)(n.TipPosCm.X * 100f + n.TipPosCm.Y * 1000f + n.RadiusCm * 10000f);
            }
            return h;
        }
    }

    private static Vector3 EvalHermite(Vector3 p0, Vector3 p1, Vector3 m0, Vector3 m1, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;
        return (2f * t3 - 3f * t2 + 1f) * p0
             + (t3 - 2f * t2 + t) * m0
             + (-2f * t3 + 3f * t2) * p1
             + (t3 - t2) * m1;
    }

    private static Vector3 EvalHermiteTangent(Vector3 p0, Vector3 p1, Vector3 m0, Vector3 m1, float t)
    {
        float t2 = t * t;
        return (6f * t2 - 6f * t) * p0
             + (3f * t2 - 4f * t + 1f) * m0
             + (-6f * t2 + 6f * t) * p1
             + (3f * t2 - 2f * t) * m1;
    }

    private static void GetBasis(Vector3 dir, out Vector3 uAxis, out Vector3 vAxis)
    {
        Vector3 refUp = Mathf.Abs(dir.Y) < 0.92f ? Vector3.Up : Vector3.Right;
        uAxis = refUp.Cross(dir).Normalized();
        vAxis = dir.Cross(uAxis).Normalized();
    }
}
