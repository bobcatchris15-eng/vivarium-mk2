using Godot;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.World;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Builds the 8.0 m Floating Hexagonal Island (top terrain, stratified hex rim cliff walls,
/// craggy rocky underside) and 3D water surface mesh directly from SimCore heightfields.
/// </summary>
public static class TerrainMeshBuilder
{
    private const float S = HexDomain.SimUnitsToMeters; // 8.0 / 60.0 = 0.133333 m per sim unit

    public static (ArrayMesh TopAndRim, ArrayMesh Underside) BuildFloatingHexIsland(
        float[] heightsCm,
        HexDomain hex,
        ulong seed)
    {
        int nx = MicroclimateGrid.Nx;
        int nz = MicroclimateGrid.Nz;
        float cellSim = 60.0f / nx;

        var stTop = new SurfaceTool();
        stTop.Begin(Mesh.PrimitiveType.Triangles);

        float SampleCornerM(int ix, int iz)
        {
            int cx = Mathf.Clamp(ix, 0, nx - 1);
            int cz = Mathf.Clamp(iz, 0, nz - 1);
            return heightsCm[cz * nx + cx] * S;
        }

        Vector3 ToWorld(int ix, int iz)
        {
            float xM = (ix * cellSim - 30f) * S;
            float zM = (iz * cellSim - 30f) * S;
            float sd = hex.SignedDistanceM(xM, zM);
            if (sd > 0f)
            {
                var clamped = HexDomain.WorldXZToSim(xM, zM);
                clamped = hex.ClampInsideSim(clamped.X, clamped.Y, 0.0f);
                var w = HexDomain.SimToWorldXZ(clamped.X, clamped.Y);
                xM = w.X; zM = w.Y;
            }
            return new Vector3(xM, SampleCornerM(ix, iz), zM);
        }

        Vector3 EvalNormal(int ix, int iz)
        {
            float hl = SampleCornerM(ix - 1, iz);
            float hr = SampleCornerM(ix + 1, iz);
            float hd = SampleCornerM(ix, iz - 1);
            float hu = SampleCornerM(ix, iz + 1);
            float stepM = cellSim * S;
            return new Vector3(hl - hr, 2f * stepM, hd - hu).Normalized();
        }

        // 1. Top terrain surface clipped to the 8.0m hexagon
        for (int iz = 0; iz < nz; iz++)
        {
            for (int ix = 0; ix < nx; ix++)
            {
                float cxM = ((ix + 0.5f) * cellSim - 30f) * S;
                float czM = ((iz + 0.5f) * cellSim - 30f) * S;
                if (!hex.ContainsM(cxM, czM, -0.18f)) continue;

                Vector3 p00 = ToWorld(ix, iz);
                Vector3 p10 = ToWorld(ix + 1, iz);
                Vector3 p01 = ToWorld(ix, iz + 1);
                Vector3 p11 = ToWorld(ix + 1, iz + 1);

                Vector3 n00 = EvalNormal(ix, iz);
                Vector3 n10 = EvalNormal(ix + 1, iz);
                Vector3 n01 = EvalNormal(ix, iz + 1);
                Vector3 n11 = EvalNormal(ix + 1, iz + 1);

                Vector2 u00 = new((float)ix / nx, (float)iz / nz);
                Vector2 u10 = new((float)(ix + 1) / nx, (float)iz / nz);
                Vector2 u01 = new((float)ix / nx, (float)(iz + 1) / nz);
                Vector2 u11 = new((float)(ix + 1) / nx, (float)(iz + 1) / nz);

                stTop.SetNormal(n00); stTop.SetUV(u00); stTop.AddVertex(p00);
                stTop.SetNormal(n10); stTop.SetUV(u10); stTop.AddVertex(p10);
                stTop.SetNormal(n11); stTop.SetUV(u11); stTop.AddVertex(p11);

                stTop.SetNormal(n00); stTop.SetUV(u00); stTop.AddVertex(p00);
                stTop.SetNormal(n11); stTop.SetUV(u11); stTop.AddVertex(p11);
                stTop.SetNormal(n01); stTop.SetUV(u01); stTop.AddVertex(p01);
            }
        }

        // 2. Stratified Hexagonal Rim Cut Faces (6 hex edges, 16 segments per edge, CW outward)
        float SampleAtWorldM(float xM, float zM)
        {
            var sim = HexDomain.WorldXZToSim(xM, zM);
            int ix = Mathf.Clamp((int)(sim.X / cellSim), 0, nx - 1);
            int iz = Mathf.Clamp((int)(sim.Y / cellSim), 0, nz - 1);
            return heightsCm[iz * nx + ix] * S;
        }

        const int edgeSegs = 16;
        const float rimDepthM = 0.85f;
        var rimBottomPts = new Vector3[6 * edgeSegs];

        for (int k = 0; k < 6; k++)
        {
            var a = hex.VerticesM[k];
            var b = hex.VerticesM[(k + 1) % 6];
            var nrm = hex.EdgeNormals[k];
            Vector3 normal = new(nrm.X, 0f, nrm.Y);

            for (int e = 0; e < edgeSegs; e++)
            {
                float t0 = (float)e / edgeSegs;
                float t1 = (float)(e + 1) / edgeSegs;

                float x0 = Mathf.Lerp(a.X, b.X, t0); float z0 = Mathf.Lerp(a.Y, b.Y, t0);
                float x1 = Mathf.Lerp(a.X, b.X, t1); float z1 = Mathf.Lerp(a.Y, b.Y, t1);

                float y0Top = SampleAtWorldM(x0 * 0.985f, z0 * 0.985f);
                float y1Top = SampleAtWorldM(x1 * 0.985f, z1 * 0.985f);
                float y0Bot = y0Top - rimDepthM;
                float y1Bot = y1Top - rimDepthM;

                Vector3 p0Top = new(x0, y0Top, z0);
                Vector3 p1Top = new(x1, y1Top, z1);
                Vector3 p0Bot = new(x0, y0Bot, z0);
                Vector3 p1Bot = new(x1, y1Bot, z1);

                rimBottomPts[k * edgeSegs + e] = p0Bot;

                // Outward-facing CW winding when viewing hex edge (a -> b goes CCW around Y, so right-to-left from outside)
                stTop.SetNormal(normal); stTop.SetUV(new Vector2(t0, 1f)); stTop.AddVertex(p0Top);
                stTop.SetNormal(normal); stTop.SetUV(new Vector2(t0, 0f)); stTop.AddVertex(p0Bot);
                stTop.SetNormal(normal); stTop.SetUV(new Vector2(t1, 0f)); stTop.AddVertex(p1Bot);

                stTop.SetNormal(normal); stTop.SetUV(new Vector2(t0, 1f)); stTop.AddVertex(p0Top);
                stTop.SetNormal(normal); stTop.SetUV(new Vector2(t1, 0f)); stTop.AddVertex(p1Bot);
                stTop.SetNormal(normal); stTop.SetUV(new Vector2(t1, 1f)); stTop.AddVertex(p1Top);
            }
        }

        // 3. Craggy Floating Rock Underside tapering from hex rim down to rocky keel
        var stUnder = new SurfaceTool();
        stUnder.Begin(Mesh.PrimitiveType.Triangles);

        int ringCount = rimBottomPts.Length;
        float[][] tierParams =
        [
            [0.82f, -1.05f, 0.28f],
            [0.54f, -2.15f, 0.36f],
            [0.24f, -3.15f, 0.24f],
        ];

        var rings = new Vector3[tierParams.Length + 1][];
        rings[0] = rimBottomPts;

        for (int r = 0; r < tierParams.Length; r++)
        {
            rings[r + 1] = new Vector3[ringCount];
            float radScale = tierParams[r][0];
            float yDrop = tierParams[r][1];
            float jitter = tierParams[r][2];
            for (int i = 0; i < ringCount; i++)
            {
                float ang = (float)i / ringCount * Mathf.Tau;
                float n1 = Mathf.Sin(ang * 5f + seed * 0.013f + r * 2.1f) * Mathf.Cos(ang * 3f - r * 1.4f);
                float n2 = Mathf.Sin(ang * 11f - seed * 0.007f) * 0.45f;
                float rMul = radScale + (n1 + n2) * 0.06f;
                Vector3 baseP = rimBottomPts[i];
                rings[r + 1][i] = new Vector3(
                    baseP.X * rMul,
                    baseP.Y + yDrop + (n1 + n2) * jitter,
                    baseP.Z * rMul);
            }
        }

        for (int r = 0; r < rings.Length - 1; r++)
        {
            for (int i = 0; i < ringCount; i++)
            {
                int next = (i + 1) % ringCount;
                Vector3 a = rings[r][i];
                Vector3 b = rings[r][next];
                Vector3 c = rings[r + 1][next];
                Vector3 d = rings[r + 1][i];

                stUnder.SetUV(new Vector2((float)i / ringCount * 4f, r * 0.5f)); stUnder.AddVertex(a);
                stUnder.SetUV(new Vector2((float)(i + 1) / ringCount * 4f, r * 0.5f)); stUnder.AddVertex(b);
                stUnder.SetUV(new Vector2((float)(i + 1) / ringCount * 4f, (r + 1) * 0.5f)); stUnder.AddVertex(c);

                stUnder.SetUV(new Vector2((float)i / ringCount * 4f, r * 0.5f)); stUnder.AddVertex(a);
                stUnder.SetUV(new Vector2((float)(i + 1) / ringCount * 4f, (r + 1) * 0.5f)); stUnder.AddVertex(c);
                stUnder.SetUV(new Vector2((float)i / ringCount * 4f, (r + 1) * 0.5f)); stUnder.AddVertex(d);
            }
        }

        // Bottom keel cap
        Vector3 keel = new(0f, -3.75f, 0f);
        var lastRing = rings[^1];
        for (int i = 0; i < ringCount; i++)
        {
            int next = (i + 1) % ringCount;
            stUnder.SetUV(new Vector2(0.5f, 0.5f)); stUnder.AddVertex(lastRing[i]);
            stUnder.SetUV(new Vector2(0.8f, 0.5f)); stUnder.AddVertex(lastRing[next]);
            stUnder.SetUV(new Vector2(0.5f, 1.0f)); stUnder.AddVertex(keel);
        }

        stUnder.GenerateNormals();
        return (stTop.Commit(), stUnder.Commit());
    }

    public static ArrayMesh BuildWaterSurfaceMesh(float[] heightsCm, float[] waterDepthCm, HexDomain hex)
    {
        int nx = MicroclimateGrid.Nx;
        int nz = MicroclimateGrid.Nz;
        float cellSim = 60.0f / nx;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        Vector3 SampleWaterWorld(int ix, int iz)
        {
            int cx = Mathf.Clamp(ix, 0, nx - 1);
            int cz = Mathf.Clamp(iz, 0, nz - 1);
            int idx = cz * nx + cx;
            float xM = (ix * cellSim - 30f) * S;
            float zM = (iz * cellSim - 30f) * S;
            float yM = (heightsCm[idx] + waterDepthCm[idx]) * S;
            return new Vector3(xM, yM, zM);
        }

        for (int iz = 0; iz < nz; iz++)
        {
            for (int ix = 0; ix < nx; ix++)
            {
                float cxM = ((ix + 0.5f) * cellSim - 30f) * S;
                float czM = ((iz + 0.5f) * cellSim - 30f) * S;
                if (!hex.ContainsM(cxM, czM, 0.04f)) continue;

                int i00 = iz * nx + ix;
                int i10 = iz * nx + Mathf.Min(nx - 1, ix + 1);
                int i01 = Mathf.Min(nz - 1, iz + 1) * nx + ix;
                int i11 = Mathf.Min(nz - 1, iz + 1) * nx + Mathf.Min(nx - 1, ix + 1);

                if (waterDepthCm[i00] < 0.02f && waterDepthCm[i10] < 0.02f && waterDepthCm[i01] < 0.02f && waterDepthCm[i11] < 0.02f)
                    continue;

                Vector3 p00 = SampleWaterWorld(ix, iz);
                Vector3 p10 = SampleWaterWorld(ix + 1, iz);
                Vector3 p01 = SampleWaterWorld(ix, iz + 1);
                Vector3 p11 = SampleWaterWorld(ix + 1, iz + 1);

                Vector2 u00 = new((float)ix / nx, (float)iz / nz);
                Vector2 u10 = new((float)(ix + 1) / nx, (float)iz / nz);
                Vector2 u01 = new((float)ix / nx, (float)(iz + 1) / nz);
                Vector2 u11 = new((float)(ix + 1) / nx, (float)(iz + 1) / nz);

                st.SetNormal(Vector3.Up); st.SetUV(u00); st.AddVertex(p00);
                st.SetNormal(Vector3.Up); st.SetUV(u10); st.AddVertex(p10);
                st.SetNormal(Vector3.Up); st.SetUV(u11); st.AddVertex(p11);

                st.SetNormal(Vector3.Up); st.SetUV(u00); st.AddVertex(p00);
                st.SetNormal(Vector3.Up); st.SetUV(u11); st.AddVertex(p11);
                st.SetNormal(Vector3.Up); st.SetUV(u01); st.AddVertex(p01);
            }
        }

        return st.Commit();
    }
}
