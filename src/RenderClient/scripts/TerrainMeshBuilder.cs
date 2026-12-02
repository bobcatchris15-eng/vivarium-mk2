using Godot;
using VivariumMk2.SimCore.Microclimate;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Dynamically builds the 64x64 terrain surface, outward-wound layered perimeter cross-section
/// skirt, and 3D water surface mesh directly from SimCore heightfields.
/// </summary>
public static class TerrainMeshBuilder
{
    public static ArrayMesh BuildFromHeightfield(float[] heightsCm)
    {
        int nx = MicroclimateGrid.Nx;
        int nz = MicroclimateGrid.Nz;
        float cellX = 0.60f / nx;
        float cellZ = 0.60f / nz;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        float SampleCorner(int ix, int iz)
        {
            int cx = Mathf.Clamp(ix, 0, nx - 1);
            int cz = Mathf.Clamp(iz, 0, nz - 1);
            return heightsCm[cz * nx + cx] * 0.01f;
        }

        Vector3 EvalNormal(int ix, int iz)
        {
            float hl = SampleCorner(ix - 1, iz);
            float hr = SampleCorner(ix + 1, iz);
            float hd = SampleCorner(ix, iz - 1);
            float hu = SampleCorner(ix, iz + 1);
            return new Vector3(hl - hr, 2f * cellX, hd - hu).Normalized();
        }

        for (int iz = 0; iz < nz; iz++)
        {
            for (int ix = 0; ix < nx; ix++)
            {
                Vector3 p00 = new(ix * cellX, SampleCorner(ix, iz), iz * cellZ);
                Vector3 p10 = new((ix + 1) * cellX, SampleCorner(ix + 1, iz), iz * cellZ);
                Vector3 p01 = new(ix * cellX, SampleCorner(ix, iz + 1), (iz + 1) * cellZ);
                Vector3 p11 = new((ix + 1) * cellX, SampleCorner(ix + 1, iz + 1), (iz + 1) * cellZ);

                Vector3 n00 = EvalNormal(ix, iz);
                Vector3 n10 = EvalNormal(ix + 1, iz);
                Vector3 n01 = EvalNormal(ix, iz + 1);
                Vector3 n11 = EvalNormal(ix + 1, iz + 1);

                Vector2 u00 = new((float)ix / nx, (float)iz / nz);
                Vector2 u10 = new((float)(ix + 1) / nx, (float)iz / nz);
                Vector2 u01 = new((float)ix / nx, (float)(iz + 1) / nz);
                Vector2 u11 = new((float)(ix + 1) / nx, (float)(iz + 1) / nz);

                st.SetNormal(n00); st.SetUV(u00); st.AddVertex(p00);
                st.SetNormal(n10); st.SetUV(u10); st.AddVertex(p10);
                st.SetNormal(n11); st.SetUV(u11); st.AddVertex(p11);

                st.SetNormal(n00); st.SetUV(u00); st.AddVertex(p00);
                st.SetNormal(n11); st.SetUV(u11); st.AddVertex(p11);
                st.SetNormal(n01); st.SetUV(u01); st.AddVertex(p01);
            }
        }

        // Clockwise outward-facing winding when viewed from outside the tank
        void AddSkirtQuad(Vector3 t0, Vector3 t1, Vector3 normal, float u0, float u1)
        {
            Vector3 b0 = new(t0.X, 0f, t0.Z);
            Vector3 b1 = new(t1.X, 0f, t1.Z);
            st.SetNormal(normal); st.SetUV(new Vector2(u0, t0.Y / 0.15f)); st.AddVertex(t0);
            st.SetNormal(normal); st.SetUV(new Vector2(u1, t1.Y / 0.15f)); st.AddVertex(t1);
            st.SetNormal(normal); st.SetUV(new Vector2(u1, 0f)); st.AddVertex(b1);

            st.SetNormal(normal); st.SetUV(new Vector2(u0, t0.Y / 0.15f)); st.AddVertex(t0);
            st.SetNormal(normal); st.SetUV(new Vector2(u1, 0f)); st.AddVertex(b1);
            st.SetNormal(normal); st.SetUV(new Vector2(u0, 0f)); st.AddVertex(b0);
        }

        for (int ix = 0; ix < nx; ix++)
        {
            float x0 = ix * cellX; float x1 = (ix + 1) * cellX;
            float u0 = (float)ix / nx; float u1 = (float)(ix + 1) / nx;
            // Front (z = 0.60, facing +Z): t0=(x0), t1=(x1) -> CW from +Z is t0 -> t1 -> b1
            AddSkirtQuad(new(x0, SampleCorner(ix, nz), 0.60f), new(x1, SampleCorner(ix + 1, nz), 0.60f), Vector3.Back, u0, u1);
            // Back (z = 0, facing -Z): t0=(x1), t1=(x0) -> CW from -Z is t0 -> t1 -> b1
            AddSkirtQuad(new(x1, SampleCorner(ix + 1, 0), 0f), new(x0, SampleCorner(ix, 0), 0f), Vector3.Forward, u1, u0);
        }

        for (int iz = 0; iz < nz; iz++)
        {
            float z0 = iz * cellZ; float z1 = (iz + 1) * cellZ;
            float u0 = (float)iz / nz; float u1 = (float)(iz + 1) / nz;
            // Left (x = 0, facing -X): t0=(z0), t1=(z1) -> CW from -X is t0 -> t1 -> b1
            AddSkirtQuad(new(0f, SampleCorner(0, iz), z0), new(0f, SampleCorner(0, iz + 1), z1), Vector3.Left, u0, u1);
            // Right (x = 0.60, facing +X): t0=(z1), t1=(z0) -> CW from +X is t0 -> t1 -> b1
            AddSkirtQuad(new(0.60f, SampleCorner(nx, iz + 1), z1), new(0.60f, SampleCorner(nx, iz), z0), Vector3.Right, u1, u0);
        }

        return st.Commit();
    }

    public static ArrayMesh BuildWaterSurfaceMesh(float[] heightsCm, float[] waterDepthCm)
    {
        int nx = MicroclimateGrid.Nx;
        int nz = MicroclimateGrid.Nz;
        float cellX = 0.60f / nx;
        float cellZ = 0.60f / nz;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        float SampleWaterY(int ix, int iz)
        {
            int cx = Mathf.Clamp(ix, 0, nx - 1);
            int cz = Mathf.Clamp(iz, 0, nz - 1);
            int idx = cz * nx + cx;
            return (heightsCm[idx] + waterDepthCm[idx]) * 0.01f;
        }

        for (int iz = 0; iz < nz; iz++)
        {
            for (int ix = 0; ix < nx; ix++)
            {
                int i00 = Mathf.Clamp(iz, 0, nz - 1) * nx + Mathf.Clamp(ix, 0, nx - 1);
                int i10 = Mathf.Clamp(iz, 0, nz - 1) * nx + Mathf.Clamp(ix + 1, 0, nx - 1);
                int i01 = Mathf.Clamp(iz + 1, 0, nz - 1) * nx + Mathf.Clamp(ix, 0, nx - 1);
                int i11 = Mathf.Clamp(iz + 1, 0, nz - 1) * nx + Mathf.Clamp(ix + 1, 0, nx - 1);

                if (waterDepthCm[i00] < 0.02f && waterDepthCm[i10] < 0.02f && waterDepthCm[i01] < 0.02f && waterDepthCm[i11] < 0.02f)
                    continue;

                Vector3 p00 = new(ix * cellX, SampleWaterY(ix, iz), iz * cellZ);
                Vector3 p10 = new((ix + 1) * cellX, SampleWaterY(ix + 1, iz), iz * cellZ);
                Vector3 p01 = new(ix * cellX, SampleWaterY(ix, iz + 1), (iz + 1) * cellZ);
                Vector3 p11 = new((ix + 1) * cellX, SampleWaterY(ix + 1, iz + 1), (iz + 1) * cellZ);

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
