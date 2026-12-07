using System.Collections.Generic;
using Godot;
using VivariumMk2.SimCore.Snapshot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Layer 3 helper: builds one merged smooth tubular mesh for all FSPM vascular stems.
/// Segments are sampled from a uniform Catmull-Rom spline (central-difference tangents through
/// parent-tip / base / tip / child-base) with a swollen collar at every branch junction, a full
/// COLOR_0 quadruple (R lignification for the stem shader, G anatomical tag, B wart propensity,
/// A sub-organ id), UV2 growth coordinates, and a dirty flag + signature cache so static frames
/// skip mesh rebuilds entirely.
/// </summary>
public sealed class StemMeshBuilder
{
    private readonly SurfaceTool _st = new();
    private readonly Dictionary<int, float> _cumulativeArcLen = new(1024);
    private readonly Dictionary<int, InternodeSnap> _nodeById = new(1024);
    private readonly Dictionary<int, InternodeSnap> _firstChildByParent = new(1024);
    private ArrayMesh? _cachedMesh;
    private long _lastSignature = long.MinValue;

    /// <summary>External dirty flag: set when the sim stepped so the next build cannot be skipped.</summary>
    public bool Dirty { get; set; } = true;

    public void MarkDirty() => Dirty = true;

    public ArrayMesh BuildStemMesh(InternodeSnap[] nodes, int count, float unitsToMeters = VivariumMk2.SimCore.World.HexDomain.SimUnitsToMeters)
    {
        long sig = ComputeSignature(nodes, count);
        if (!Dirty && _cachedMesh != null && sig == _lastSignature)
            return _cachedMesh;
        _lastSignature = sig;
        Dirty = false;

        _st.Clear();
        _st.Begin(Mesh.PrimitiveType.Triangles);
        _cumulativeArcLen.Clear();
        _nodeById.Clear();
        _firstChildByParent.Clear();

        for (int i = 0; i < count; i++)
        {
            _nodeById[nodes[i].NodeId] = nodes[i];
            if (nodes[i].ParentId > 0 && !_firstChildByParent.ContainsKey(nodes[i].ParentId))
                _firstChildByParent[nodes[i].ParentId] = nodes[i];
        }

        const int sides = 8;
        const int subSegs = 4;

        float S = unitsToMeters;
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

            // Catmull-Rom control points: previous point, base, tip, next point.
            Vector3 pPrev = p0 - dir1 * len;
            if (n.ParentId > 0 && _nodeById.TryGetValue(n.ParentId, out var par))
                pPrev = new((par.BasePosCm.X - 30f) * S, par.BasePosCm.Y * S, (par.BasePosCm.Z - 30f) * S);
            Vector3 pNext = p1 + dir1 * len;
            if (_firstChildByParent.TryGetValue(n.NodeId, out var child))
                pNext = new((child.TipPosCm.X - 30f) * S, child.TipPosCm.Y * S, (child.TipPosCm.Z - 30f) * S);

            // Uniform Catmull-Rom tangents (clamped so sharp branch angles never loop).
            Vector3 m0 = (p1 - pPrev) * 0.5f;
            Vector3 m1 = (pNext - p0) * 0.5f;
            float maxTan = len * 1.15f;
            if (m0.LengthSquared() > maxTan * maxTan) m0 = m0.Normalized() * maxTan;
            if (m1.LengthSquared() > maxTan * maxTan) m1 = m1.Normalized() * maxTan;

            float rBase = Mathf.Clamp(n.RadiusCm * S * 0.62f, 0.0018f, 0.032f);
            float rTip = Mathf.Clamp(rBase * 0.85f, 0.0012f, 0.028f);
            bool hasJunction = n.ParentId > 0;
            float wart = ((uint)(n.NodeId * 2654435761u) >> 13 & 0xFF) / 255f; // deterministic wart propensity

            for (int sub = 0; sub < subSegs; sub++)
            {
                float t0 = (float)sub / subSegs;
                float t1 = (float)(sub + 1) / subSegs;

                Vector3 aPos = EvalHermite(p0, p1, m0, m1, t0);
                Vector3 bPos = EvalHermite(p0, p1, m0, m1, t1);
                Vector3 tanA = EvalHermiteTangent(p0, p1, m0, m1, t0).Normalized();
                Vector3 tanB = EvalHermiteTangent(p0, p1, m0, m1, t1).Normalized();

                // Pipe-model taper with a swollen collar ring at each branch junction.
                float ra = StemRadius(rBase, rTip, t0, hasJunction);
                float rb = StemRadius(rBase, rTip, t1, hasJunction);
                float va = Mathf.Lerp(vStart, vEnd, t0);
                float vb = Mathf.Lerp(vStart, vEnd, t1);

                Color ca = new(n.StemColorR, n.StemColorG, n.StemColorB, n.StemWoodiness);
                Color cb = ca;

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
                    Vector2 uv20 = new(1f, t0); // GrowthUV: part_tag 1 = stem, y = along-segment 0..1
                    Vector2 uv21 = new(1f, t1);

                    _st.SetNormal(na0); _st.SetColor(ca); _st.SetUV(new Vector2(ux0, va)); _st.SetUV2(uv20); _st.AddVertex(aPos + na0 * ra);
                    _st.SetNormal(na1); _st.SetColor(ca); _st.SetUV(new Vector2(ux1, va)); _st.SetUV2(uv20); _st.AddVertex(aPos + na1 * ra);
                    _st.SetNormal(nb1); _st.SetColor(cb); _st.SetUV(new Vector2(ux1, vb)); _st.SetUV2(uv21); _st.AddVertex(bPos + nb1 * rb);

                    _st.SetNormal(na0); _st.SetColor(ca); _st.SetUV(new Vector2(ux0, va)); _st.SetUV2(uv20); _st.AddVertex(aPos + na0 * ra);
                    _st.SetNormal(nb1); _st.SetColor(cb); _st.SetUV(new Vector2(ux1, vb)); _st.SetUV2(uv21); _st.AddVertex(bPos + nb1 * rb);
                    _st.SetNormal(nb0); _st.SetColor(cb); _st.SetUV(new Vector2(ux0, vb)); _st.SetUV2(uv21); _st.AddVertex(bPos + nb0 * rb);
                }
            }
        }

        _cachedMesh = _st.Commit();
        return _cachedMesh;
    }

    private static float StemRadius(float rBase, float rTip, float t, bool hasJunction)
    {
        float r = Mathf.Lerp(rBase, rTip, t);
        if (hasJunction)
        {
            // Collar: swollen ring hugging the junction, decaying over the first ~9% of the segment.
            float k = t / 0.09f;
            r *= 1f + 0.34f * Mathf.Exp(-k * k);
        }
        return r;
    }

    private static Color StemColor(float lignification, float t, float wart, int nodeId, bool hasJunction)
    {
        // COLOR_0 quadruple for species_pbr_flora.gdshader:
        // R = JointAO (0.25 at branch forks -> 1.0 exposed), G = AnatomicalTag (0.30..0.55 stem woodiness),
        // B = WartPropensity, A = SubOrganID.
        float jointAo = hasJunction ? Mathf.Lerp(0.25f, 1.0f, Mathf.Clamp(t / 0.25f, 0f, 1f)) : 1.0f;
        float anatTag = Mathf.Lerp(0.30f, 0.55f, Mathf.Clamp(lignification, 0f, 1f));
        float subId = 0.04f + 0.92f * ((((uint)nodeId * 2654435761u) >> 24) / 255f);
        return new Color(jointAo, anatTag, 0.15f + 0.65f * wart, subId);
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
                h = h * 31L + (long)(n.BasePosCm.X * 100f + n.TipPosCm.Y * 1000f + n.TipPosCm.Z * 100f + n.RadiusCm * 10000f);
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
