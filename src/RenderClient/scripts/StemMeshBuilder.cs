using System.Collections.Generic;
using Godot;
using VivariumMk2.SimCore.Snapshot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Builds smooth tubular meshes for FSPM vascular stems with fixed-anchor cumulative arc-length V UVs
/// so bark textures never slide as stems elongate, and encodes lignification in vertex COLOR.r.
/// </summary>
public sealed class StemMeshBuilder
{
    private readonly SurfaceTool _st = new();
    private readonly Dictionary<int, float> _cumulativeArcLen = new(1024);

    public ArrayMesh BuildStemMesh(InternodeSnap[] nodes, int count)
    {
        _st.Clear();
        _st.Begin(Mesh.PrimitiveType.Triangles);
        _cumulativeArcLen.Clear();

        const int sides = 7;

        for (int i = 0; i < count; i++)
        {
            var n = nodes[i];
            Vector3 p0 = new(n.BasePosCm.X * 0.01f, n.BasePosCm.Y * 0.01f, n.BasePosCm.Z * 0.01f);
            Vector3 p1 = new(n.TipPosCm.X * 0.01f, n.TipPosCm.Y * 0.01f, n.TipPosCm.Z * 0.01f);
            Vector3 seg = p1 - p0;
            float len = seg.Length();
            if (len < 1e-4f) continue;

            float vStart = n.ParentId > 0 && _cumulativeArcLen.TryGetValue(n.ParentId, out float pLen) ? pLen : 0f;
            float vEnd = vStart + len;
            _cumulativeArcLen[n.NodeId] = vEnd;

            Vector3 dir = seg / len;
            Vector3 refUp = Mathf.Abs(dir.Y) < 0.92f ? Vector3.Up : Vector3.Right;
            Vector3 uAxis = refUp.Cross(dir).Normalized();
            Vector3 vAxis = dir.Cross(uAxis).Normalized();

            float r0 = Mathf.Max(0.0005f, n.RadiusCm * 0.01f);
            float r1 = Mathf.Max(0.0004f, r0 * 0.86f);
            Color c0 = new(n.Lignification, 0f, 0f, 1f);
            Color c1 = new(Mathf.Max(0f, n.Lignification - 0.1f), 0f, 0f, 1f);

            for (int s = 0; s < sides; s++)
            {
                float a0 = (float)s / sides * Mathf.Tau;
                float a1 = (float)(s + 1) / sides * Mathf.Tau;

                Vector3 n0 = uAxis * Mathf.Cos(a0) + vAxis * Mathf.Sin(a0);
                Vector3 n1 = uAxis * Mathf.Cos(a1) + vAxis * Mathf.Sin(a1);

                Vector3 b0 = p0 + n0 * r0;
                Vector3 b1 = p0 + n1 * r0;
                Vector3 t0 = p1 + n0 * r1;
                Vector3 t1 = p1 + n1 * r1;

                float ux0 = (float)s / sides;
                float ux1 = (float)(s + 1) / sides;

                // Tri 1
                _st.SetNormal(n0); _st.SetColor(c0); _st.SetUV(new Vector2(ux0, vStart)); _st.AddVertex(b0);
                _st.SetNormal(n1); _st.SetColor(c0); _st.SetUV(new Vector2(ux1, vStart)); _st.AddVertex(b1);
                _st.SetNormal(n1); _st.SetColor(c1); _st.SetUV(new Vector2(ux1, vEnd)); _st.AddVertex(t1);

                // Tri 2
                _st.SetNormal(n0); _st.SetColor(c0); _st.SetUV(new Vector2(ux0, vStart)); _st.AddVertex(b0);
                _st.SetNormal(n1); _st.SetColor(c1); _st.SetUV(new Vector2(ux1, vEnd)); _st.AddVertex(t1);
                _st.SetNormal(n0); _st.SetColor(c1); _st.SetUV(new Vector2(ux0, vEnd)); _st.AddVertex(t0);
            }
        }

        return _st.Commit();
    }
}
