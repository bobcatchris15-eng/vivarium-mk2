using Godot;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.World;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Builds the 8.0 m Floating Hexagonal Island (top terrain, organically weathered stratified hex rim cliff walls
/// with overhanging mossy lip, 6-tier craggy rocky underside, draping rim rootlet tendrils) and strictly hex-clipped
/// 3D water surface mesh directly from SimCore heightfields.
/// </summary>
public static class TerrainMeshBuilder
{

    private static float SampleBilinearM(float[] heightsCm, float xM, float zM, HexDomain hex)
    {
        int nx = MicroclimateGrid.Nx;
        int nz = MicroclimateGrid.Nz;
        float cellSim = 60.0f / nx;
        var sim = hex.WorldXZToSimScaled(xM, zM);
        float fx = Mathf.Clamp(sim.X / cellSim - 0.5f, 0f, nx - 1.001f);
        float fz = Mathf.Clamp(sim.Y / cellSim - 0.5f, 0f, nz - 1.001f);
        int x0 = (int)fx;
        int z0 = (int)fz;
        int x1 = Mathf.Min(nx - 1, x0 + 1);
        int z1 = Mathf.Min(nz - 1, z0 + 1);
        float tx = fx - x0;
        float tz = fz - z0;
        float h00 = heightsCm[z0 * nx + x0];
        float h10 = heightsCm[z0 * nx + x1];
        float h01 = heightsCm[z1 * nx + x0];
        float h11 = heightsCm[z1 * nx + x1];
        return ((h00 * (1f - tx) + h10 * tx) * (1f - tz) + (h01 * (1f - tx) + h11 * tx) * tz) * hex.UnitsToMeters;
    }

    public static (ArrayMesh TopAndRim, ArrayMesh Underside) BuildFloatingHexIsland(
        float[] heightsCm,
        HexDomain hex,
        ulong seed,
        float rockMinHeightCm = 9.5f)
    {
        int nx = MicroclimateGrid.Nx;
        int nz = MicroclimateGrid.Nz;
        float cellSim = 60.0f / nx;
        float s = hex.UnitsToMeters;
        float invDiam = 1.0f / hex.DiameterM;
        float rockMinYM = rockMinHeightCm * s;
        float seedF = (seed % 10000UL) * 0.017f;

        var stTop = new SurfaceTool();
        stTop.Begin(Mesh.PrimitiveType.Triangles);

        float SampleCornerM(int ix, int iz)
        {
            int cx = Mathf.Clamp(ix, 0, nx - 1);
            int cz = Mathf.Clamp(iz, 0, nz - 1);
            return heightsCm[cz * nx + cx] * s;
        }

        Vector3 ToWorld(int ix, int iz)
        {
            float xM = ((ix + 0.5f) * cellSim - 30f) * s;
            float zM = ((iz + 0.5f) * cellSim - 30f) * s;
            float yM;
            if (hex.SignedDistanceM(xM, zM) > 0f)
            {
                var clamped = hex.WorldXZToSimScaled(xM, zM);
                clamped = hex.ClampInsideSim(clamped.X, clamped.Y, 0.0f);
                var w = hex.SimToWorldXZScaled(clamped.X, clamped.Y);
                xM = w.X; zM = w.Y;
                yM = SampleBilinearM(heightsCm, xM, zM, hex);
            }
            else if (ix >= 0 && ix < nx && iz >= 0 && iz < nz)
            {
                yM = heightsCm[iz * nx + ix] * s;
            }
            else
            {
                yM = SampleBilinearM(heightsCm, xM, zM, hex);
            }
            return new Vector3(xM, yM, zM);
        }

        Vector3 EvalNormal(int ix, int iz)
        {
            float hl = SampleCornerM(ix - 1, iz);
            float hr = SampleCornerM(ix + 1, iz);
            float hd = SampleCornerM(ix, iz - 1);
            float hu = SampleCornerM(ix, iz + 1);
            float stepM = cellSim * s;
            return new Vector3(hl - hr, 2f * stepM, hd - hu).Normalized();
        }

        // 1. Top terrain surface aligned to cell centers and clipped to the floating hexagon
        // Precompute grid points & apply subtle stepped crag relief on steep elevated cliff faces
        var topPts = new Vector3[nx + 2, nz + 2];
        var topNrms = new Vector3[nx + 2, nz + 2];
        var topCragW = new float[nx + 2, nz + 2];
        for (int iz = -1; iz <= nz; iz++)
        {
            for (int ix = -1; ix <= nx; ix++)
            {
                Vector3 p = ToWorld(ix, iz);
                Vector3 n = EvalNormal(ix, iz);
                float sdf = hex.SignedDistanceM(p.X, p.Z);
                float cragW = 0f;
                if (n.Y < 0.78f && p.Y > rockMinYM && sdf < -0.25f)
                {
                    float slopeW = Mathf.Clamp((0.78f - n.Y) / 0.22f, 0f, 1f);
                    float heightW = Mathf.Clamp((p.Y - rockMinYM) / 0.25f, 0f, 1f);
                    float edgeW = Mathf.Clamp((-sdf - 0.25f) / 0.25f, 0f, 1f);
                    cragW = slopeW * heightW * edgeW;

                    float strataPhase = p.Y * 14.0f + Mathf.Sin(p.X * 2.3f + p.Z * 1.9f + seedF) * 0.6f;
                    float lateral = (Mathf.Sin(strataPhase * Mathf.Pi) * 0.018f
                        + Mathf.Cos(p.X * 6.5f - p.Z * 5.7f + seedF) * 0.012f) * cragW;
                    Vector3 horizN = new(n.X, 0f, n.Z);
                    if (horizN.LengthSquared() > 1e-6f) horizN = horizN.Normalized();
                    p = new Vector3(
                        p.X + horizN.X * lateral,
                        p.Y + Mathf.Sin(strataPhase * Mathf.Pi) * 0.012f * cragW,
                        p.Z + horizN.Z * lateral);
                }
                topPts[ix + 1, iz + 1] = p;
                topNrms[ix + 1, iz + 1] = n;
                topCragW[ix + 1, iz + 1] = cragW;
            }
        }

        for (int iz = 0; iz < nz; iz++)
        {
            for (int ix = 0; ix < nx; ix++)
            {
                int gx = ix + 1;
                int gz = iz + 1;
                if (topCragW[gx, gz] <= 0.001f) continue;
                Vector3 dxVec = topPts[gx + 1, gz] - topPts[gx - 1, gz];
                Vector3 dzVec = topPts[gx, gz + 1] - topPts[gx, gz - 1];
                Vector3 cn = dzVec.Cross(dxVec);
                if (cn.LengthSquared() > 1e-8f)
                {
                    cn = cn.Normalized();
                    if (cn.Y < 0f) cn = -cn;
                    topNrms[gx, gz] = topNrms[gx, gz].Lerp(cn, 0.72f * topCragW[gx, gz]).Normalized();
                }
            }
        }

        Color topColor = new(0f, 0f, 0f, 1f);
        for (int iz = -1; iz < nz; iz++)
        {
            for (int ix = -1; ix < nx; ix++)
            {
                float cxM = ((ix + 1.0f) * cellSim - 30f) * s;
                float czM = ((iz + 1.0f) * cellSim - 30f) * s;
                if (!hex.ContainsM(cxM, czM, -0.18f * (hex.DiameterM / 8.0f))) continue;

                Vector3 p00 = topPts[ix + 1, iz + 1];
                Vector3 p10 = topPts[ix + 2, iz + 1];
                Vector3 p01 = topPts[ix + 1, iz + 2];
                Vector3 p11 = topPts[ix + 2, iz + 2];

                Vector3 n00 = topNrms[ix + 1, iz + 1];
                Vector3 n10 = topNrms[ix + 2, iz + 1];
                Vector3 n01 = topNrms[ix + 1, iz + 2];
                Vector3 n11 = topNrms[ix + 2, iz + 2];

                Vector2 u00 = new(p00.X * invDiam + 0.5f, p00.Z * invDiam + 0.5f);
                Vector2 u10 = new(p10.X * invDiam + 0.5f, p10.Z * invDiam + 0.5f);
                Vector2 u01 = new(p01.X * invDiam + 0.5f, p01.Z * invDiam + 0.5f);
                Vector2 u11 = new(p11.X * invDiam + 0.5f, p11.Z * invDiam + 0.5f);

                stTop.SetColor(topColor); stTop.SetNormal(n00); stTop.SetUV(u00); stTop.AddVertex(p00);
                stTop.SetColor(topColor); stTop.SetNormal(n10); stTop.SetUV(u10); stTop.AddVertex(p10);
                stTop.SetColor(topColor); stTop.SetNormal(n11); stTop.SetUV(u11); stTop.AddVertex(p11);

                stTop.SetColor(topColor); stTop.SetNormal(n00); stTop.SetUV(u00); stTop.AddVertex(p00);
                stTop.SetColor(topColor); stTop.SetNormal(n11); stTop.SetUV(u11); stTop.AddVertex(p11);
                stTop.SetColor(topColor); stTop.SetNormal(n01); stTop.SetUV(u01); stTop.AddVertex(p01);
            }
        }

        // 2. Organically Weathered Stratified Hex Rim Cliff Walls + Overhanging Mossy Turf Lip
        const int edgeSegs = 20;
        const int vTiers = 5; // 5 vertical strata bands for realistic rock ledges & soil overhang
        const float rimDepthM = 0.92f;
        int ringCount = 6 * edgeSegs;
        var rimBottomPts = new Vector3[ringCount];
        Color rimColor = new(1f, 0f, 0f, 1f);

        for (int k = 0; k < 6; k++)
        {
            var a = hex.VerticesM[k];
            var b = hex.VerticesM[(k + 1) % 6];
            var nrm = hex.EdgeNormals[k];
            Vector3 edgeNormal = new(nrm.X, 0f, nrm.Y);

            var grid = new Vector3[edgeSegs + 1, vTiers + 1];
            for (int e = 0; e <= edgeSegs; e++)
            {
                float t = (float)e / edgeSegs;
                float x = Mathf.Lerp(a.X, b.X, t);
                float z = Mathf.Lerp(a.Y, b.Y, t);
                float yTop = SampleBilinearM(heightsCm, x, z, hex);
                // Fade lateral ledge displacement cleanly to 0 at hex corners so adjacent walls stay watertight
                float cornerFade = Mathf.Sin(t * Mathf.Pi);
                float wave1 = Mathf.Sin(x * 3.1f + z * 2.7f + seedF);
                float wave2 = Mathf.Cos(x * 7.4f - z * 6.2f - seedF * 1.3f);

                for (int vt = 0; vt <= vTiers; vt++)
                {
                    float frac = (float)vt / vTiers; // 0 = top rim, 1 = bottom of strata wall
                    float y = yTop - frac * rimDepthM;
                    // Overhanging mossy turf lip at vt=1, stepped rocky strata ledges below
                    float overhang = vt == 0 ? 0.0f
                        : vt == 1 ? (0.045f + 0.022f * wave1) * cornerFade
                        : ((vt % 2 == 0 ? -0.025f : 0.032f) + 0.038f * wave1 + 0.018f * wave2) * cornerFade;
                    grid[e, vt] = new Vector3(x + edgeNormal.X * overhang, y, z + edgeNormal.Z * overhang);
                }

                if (e < edgeSegs)
                    rimBottomPts[k * edgeSegs + e] = grid[e, vTiers];
            }

            // Emit weathered wall strips with face-accurate tilted normals
            for (int e = 0; e < edgeSegs; e++)
            {
                float t0 = (float)e / edgeSegs;
                float t1 = (float)(e + 1) / edgeSegs;
                for (int vt = 0; vt < vTiers; vt++)
                {
                    float v0 = 1f - (float)vt / vTiers;
                    float v1 = 1f - (float)(vt + 1) / vTiers;
                    Vector3 p00 = grid[e, vt];
                    Vector3 p10 = grid[e + 1, vt];
                    Vector3 p01 = grid[e, vt + 1];
                    Vector3 p11 = grid[e + 1, vt + 1];

                    Vector3 fn = (p01 - p00).Cross(p10 - p00);
                    if (fn.LengthSquared() < 1e-8f) fn = edgeNormal;
                    else fn = fn.Normalized();
                    if (fn.Dot(edgeNormal) < 0f) fn = -fn;
                    // Keep wall normals strictly in cut-wall band (abs(y) < 0.35) so no pale-green strip forms
                    Vector3 nUse = new Vector3(fn.X, Mathf.Clamp(fn.Y, -0.22f, 0.22f), fn.Z).Normalized();

                    stTop.SetColor(rimColor); stTop.SetNormal(nUse); stTop.SetUV(new Vector2(t0, v0)); stTop.AddVertex(p00);
                    stTop.SetColor(rimColor); stTop.SetNormal(nUse); stTop.SetUV(new Vector2(t0, v1)); stTop.AddVertex(p01);
                    stTop.SetColor(rimColor); stTop.SetNormal(nUse); stTop.SetUV(new Vector2(t1, v1)); stTop.AddVertex(p11);

                    stTop.SetColor(rimColor); stTop.SetNormal(nUse); stTop.SetUV(new Vector2(t0, v0)); stTop.AddVertex(p00);
                    stTop.SetColor(rimColor); stTop.SetNormal(nUse); stTop.SetUV(new Vector2(t1, v1)); stTop.AddVertex(p11);
                    stTop.SetColor(rimColor); stTop.SetNormal(nUse); stTop.SetUV(new Vector2(t1, v0)); stTop.AddVertex(p10);
                }
            }
        }

        // 3. 6-Tier Asymmetric Craggy Bedrock Underside Keel tapering organically into the void
        var stUnder = new SurfaceTool();
        stUnder.Begin(Mesh.PrimitiveType.Triangles);

        float[][] tierParams =
        [
            [0.93f, -0.58f, 0.22f],
            [0.80f, -1.24f, 0.34f],
            [0.64f, -1.96f, 0.42f],
            [0.46f, -2.74f, 0.38f],
            [0.29f, -3.48f, 0.30f],
            [0.14f, -4.15f, 0.20f],
        ];

        // Subtle off-center geological weight shift so keel reads as natural torn bedrock, not a symmetrical spinning top
        float keelShiftX = Mathf.Cos(seedF * 2.1f) * 0.38f;
        float keelShiftZ = Mathf.Sin(seedF * 2.1f) * 0.38f;

        var rings = new Vector3[tierParams.Length + 1][];
        rings[0] = rimBottomPts;

        for (int r = 0; r < tierParams.Length; r++)
        {
            rings[r + 1] = new Vector3[ringCount];
            float radScale = tierParams[r][0];
            float yDrop = tierParams[r][1];
            float jitter = tierParams[r][2];
            float tierT = (float)(r + 1) / tierParams.Length;
            for (int i = 0; i < ringCount; i++)
            {
                float ang = (float)i / ringCount * Mathf.Tau;
                float n1 = Mathf.Sin(ang * 5f + seedF + r * 1.9f) * Mathf.Cos(ang * 3f - r * 1.3f);
                float n2 = Mathf.Sin(ang * 11f - seedF * 0.7f + r * 2.7f) * 0.48f;
                float n3 = Mathf.Cos(ang * 19f + seedF * 1.4f - r * 1.1f) * 0.24f;
                float crag = n1 + n2 + n3;
                float rMul = Mathf.Max(0.06f, radScale + crag * 0.085f);
                Vector3 baseP = rimBottomPts[i];
                rings[r + 1][i] = new Vector3(
                    baseP.X * rMul + keelShiftX * tierT,
                    baseP.Y + yDrop + crag * jitter,
                    baseP.Z * rMul + keelShiftZ * tierT);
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

                stUnder.SetUV(new Vector2((float)i / ringCount * 5f, r * 0.45f)); stUnder.AddVertex(a);
                stUnder.SetUV(new Vector2((float)(i + 1) / ringCount * 5f, (r + 1) * 0.45f)); stUnder.AddVertex(c);
                stUnder.SetUV(new Vector2((float)(i + 1) / ringCount * 5f, r * 0.45f)); stUnder.AddVertex(b);

                stUnder.SetUV(new Vector2((float)i / ringCount * 5f, r * 0.45f)); stUnder.AddVertex(a);
                stUnder.SetUV(new Vector2((float)i / ringCount * 5f, (r + 1) * 0.45f)); stUnder.AddVertex(d);
                stUnder.SetUV(new Vector2((float)(i + 1) / ringCount * 5f, (r + 1) * 0.45f)); stUnder.AddVertex(c);
            }
        }

        Vector3 keel = new(keelShiftX, -4.65f, keelShiftZ);
        var lastRing = rings[^1];
        for (int i = 0; i < ringCount; i++)
        {
            int next = (i + 1) % ringCount;
            stUnder.SetUV(new Vector2(0.5f, 0.5f)); stUnder.AddVertex(lastRing[i]);
            stUnder.SetUV(new Vector2(0.5f, 1.0f)); stUnder.AddVertex(keel);
            stUnder.SetUV(new Vector2(0.8f, 0.5f)); stUnder.AddVertex(lastRing[next]);
        }

        stUnder.GenerateNormals();
        return (stTop.Commit(), stUnder.Commit());
    }

    /// <summary>
    /// Builds 52 exposed gnarled rootlet tendrils emerging from the upper soil rim & draping
    /// organically down along and below the floating hex cliff ledges.
    /// </summary>
    public static ArrayMesh BuildRimRootTendrilsMesh(float[] heightsCm, HexDomain hex, ulong seed)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var rng = new DeterministicRng(seed ^ 0x41870075UL);
        const int tendrils = 52;
        const int segs = 9;
        const int sides = 5;

        for (int t = 0; t < tendrils; t++)
        {
            int edge = t % 6;
            float u = rng.Range(0.06f, 0.94f);
            var a = hex.VerticesM[edge];
            var b = hex.VerticesM[(edge + 1) % 6];
            var n2 = hex.EdgeNormals[edge];
            Vector3 outN = new(n2.X, 0f, n2.Y);
            Vector3 along = new Vector3(b.X - a.X, 0f, b.Y - a.Y).Normalized();

            float x0 = Mathf.Lerp(a.X, b.X, u);
            float z0 = Mathf.Lerp(a.Y, b.Y, u);
            float yTop = SampleBilinearM(heightsCm, x0, z0, hex);

            float dropLen = rng.Range(0.65f, 2.35f);
            float rBase = rng.Range(0.018f, 0.044f);
            float wiggleAmp = rng.Range(0.06f, 0.18f);
            float ph = rng.Range(0f, Mathf.Tau);

            var pts = new Vector3[segs + 1];
            var rads = new float[segs + 1];
            for (int i = 0; i <= segs; i++)
            {
                float q = (float)i / segs;
                float outOff = i == 0 ? -0.05f : (0.04f + 0.06f * Mathf.Sin(q * Mathf.Pi) + 0.04f * Mathf.Sin(q * 7f + ph));
                float sideOff = Mathf.Sin(q * 5.2f + ph) * wiggleAmp * q;
                pts[i] = new Vector3(x0, yTop - 0.14f - dropLen * q, z0) + outN * outOff + along * sideOff;
                rads[i] = rBase * Mathf.Pow(1f - q, 0.72f) + 0.003f;
            }

            var ringPts = new Vector3[segs + 1, sides + 1];
            var ringNrm = new Vector3[segs + 1, sides + 1];
            for (int i = 0; i <= segs; i++)
            {
                Vector3 tan = i == 0 ? pts[1] - pts[0]
                    : i == segs ? pts[segs] - pts[segs - 1]
                    : pts[i + 1] - pts[i - 1];
                tan = tan.LengthSquared() > 1e-6f ? tan.Normalized() : Vector3.Down;
                Vector3 uAx = outN.Cross(tan);
                if (uAx.LengthSquared() < 1e-6f) uAx = Vector3.Right;
                else uAx = uAx.Normalized();
                Vector3 vAx = tan.Cross(uAx).Normalized();
                for (int s = 0; s <= sides; s++)
                {
                    float ang = (float)s / sides * Mathf.Tau;
                    Vector3 n = uAx * Mathf.Cos(ang) + vAx * Mathf.Sin(ang);
                    ringPts[i, s] = pts[i] + n * rads[i];
                    ringNrm[i, s] = n;
                }
            }

            for (int i = 0; i < segs; i++)
            {
                float v0 = (float)i / segs * 3f;
                float v1 = (float)(i + 1) / segs * 3f;
                for (int s = 0; s < sides; s++)
                {
                    float u0 = (float)s / sides;
                    float u1 = (float)(s + 1) / sides;
                    st.SetNormal(ringNrm[i, s]); st.SetUV(new Vector2(u0, v0)); st.AddVertex(ringPts[i, s]);
                    st.SetNormal(ringNrm[i + 1, s]); st.SetUV(new Vector2(u0, v1)); st.AddVertex(ringPts[i + 1, s]);
                    st.SetNormal(ringNrm[i + 1, s + 1]); st.SetUV(new Vector2(u1, v1)); st.AddVertex(ringPts[i + 1, s + 1]);

                    st.SetNormal(ringNrm[i, s]); st.SetUV(new Vector2(u0, v0)); st.AddVertex(ringPts[i, s]);
                    st.SetNormal(ringNrm[i + 1, s + 1]); st.SetUV(new Vector2(u1, v1)); st.AddVertex(ringPts[i + 1, s + 1]);
                    st.SetNormal(ringNrm[i, s + 1]); st.SetUV(new Vector2(u1, v0)); st.AddVertex(ringPts[i, s + 1]);
                }
            }
        }
        return st.Commit();
    }

    public static ArrayMesh BuildWaterSurfaceMesh(float[] heightsCm, float[] waterDepthCm, HexDomain hex, float[]? mineralDamCm = null)
    {
        int nx = MicroclimateGrid.Nx;
        int nz = MicroclimateGrid.Nz;
        float cellSim = 60.0f / nx;
        float s = hex.UnitsToMeters;
        const float minRenderDepthCm = 0.06f;

        // 1. Mark all active water cells (keep narrow downhill streams and steep cascades intact!)
        var validWet = new bool[nx * nz];
        var surfCm = new float[nx * nz];
        for (int i = 0; i < nx * nz; i++)
        {
            if (waterDepthCm[i] < minRenderDepthCm) continue;
            validWet[i] = true;
            surfCm[i] = heightsCm[i] + (mineralDamCm != null ? mineralDamCm[i] : 0f) + waterDepthCm[i];
        }

        // 2-pass edge-preserving bilateral smoothing so flat pools are mirror-smooth while cascades keep crisp steps
        var surfNext = new float[nx * nz];
        for (int pass = 0; pass < 2; pass++)
        {
            for (int z = 0; z < nz; z++)
            {
                for (int x = 0; x < nx; x++)
                {
                    int idx = z * nx + x;
                    if (!validWet[idx]) continue;
                    float cH = surfCm[idx];
                    float sum = cH;
                    float wSum = 1.0f;
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        int nzI = z + dz;
                        if (nzI < 0 || nzI >= nz) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dz == 0) continue;
                            int nxI = x + dx;
                            if (nxI < 0 || nxI >= nx) continue;
                            int nIdx = nzI * nx + nxI;
                            if (!validWet[nIdx]) continue;
                            float diff = surfCm[nIdx] - cH;
                            float w = Mathf.Exp(-(diff * diff) / 0.20f);
                            sum += surfCm[nIdx] * w;
                            wSum += w;
                        }
                    }
                    surfNext[idx] = sum / wSum;
                }
            }
            (surfCm, surfNext) = (surfNext, surfCm);
        }

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        float SampleCornerSurfCm(int ix, int iz)
        {
            int cx = Mathf.Clamp(ix, 0, nx - 1);
            int cz = Mathf.Clamp(iz, 0, nz - 1);
            int idx = cz * nx + cx;
            if (validWet[idx]) return surfCm[idx];
            return heightsCm[idx] + (mineralDamCm != null ? mineralDamCm[idx] : 0f);
        }

        Vector3 EvalWaterNormal(int ix, int iz)
        {
            float hl = SampleCornerSurfCm(ix - 1, iz) * s;
            float hr = SampleCornerSurfCm(ix + 1, iz) * s;
            float hd = SampleCornerSurfCm(ix, iz - 1) * s;
            float hu = SampleCornerSurfCm(ix, iz + 1) * s;
            float stepM = cellSim * s;
            Vector3 n = new Vector3(hl - hr, 2f * stepM, hd - hu).Normalized();
            if (n.Y < 0.65f)
                n = new Vector3(n.X, 0.65f, n.Z).Normalized();
            return n;
        }

        Vector3 SampleWaterWorld(int ix, int iz)
        {
            int cx = Mathf.Clamp(ix, 0, nx - 1);
            int cz = Mathf.Clamp(iz, 0, nz - 1);
            int idx = cz * nx + cx;

            // Clamp to exact hex boundary (matches BuildFloatingHexIsland)
            float xSim = (ix + 0.5f) * cellSim;
            float zSim = (iz + 0.5f) * cellSim;
            bool outsideHex = !hex.ContainsSim(xSim, zSim, 0.0f);
            var clampedSim = hex.ClampInsideSim(xSim, zSim, 0.0f);
            var wXZ = hex.SimToWorldXZScaled(clampedSim.X, clampedSim.Y);

            if (validWet[idx])
                return new Vector3(wXZ.X, surfCm[idx] * s, wXZ.Y);

            // For dry shoreline halo corners, match adjacent wet surface unless that would create a mid-air shelf over lower dry terrain
            float sumY = 0f;
            int wetN = 0;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int nxI = Mathf.Clamp(cx + dx, 0, nx - 1);
                    int nzI = Mathf.Clamp(cz + dz, 0, nz - 1);
                    int nIdx = nzI * nx + nxI;
                    if (validWet[nIdx])
                    {
                        sumY += surfCm[nIdx] * s;
                        wetN++;
                    }
                }
            }

            float dryBedM = heightsCm[idx] * s;
            if (wetN > 0)
            {
                float avgWetY = sumY / wetN;
                float yM = (!outsideHex && avgWetY > dryBedM + 0.04f) ? dryBedM - 0.004f : avgWetY;
                return new Vector3(wXZ.X, yM, wXZ.Y);
            }
            return new Vector3(wXZ.X, dryBedM - 0.02f, wXZ.Y);
        }

        // 2. Top water surface quads (extending cleanly to hex rim)
        for (int iz = -1; iz < nz; iz++)
        {
            for (int ix = -1; ix < nx; ix++)
            {
                float cxM = ((ix + 1.0f) * cellSim - 30f) * s;
                float czM = ((iz + 1.0f) * cellSim - 30f) * s;
                if (!hex.ContainsM(cxM, czM, -0.18f * (hex.DiameterM / 8.0f))) continue;

                int x0 = Mathf.Clamp(ix, 0, nx - 1);
                int x1 = Mathf.Clamp(ix + 1, 0, nx - 1);
                int z0 = Mathf.Clamp(iz, 0, nz - 1);
                int z1 = Mathf.Clamp(iz + 1, 0, nz - 1);

                int i00 = z0 * nx + x0;
                int i10 = z0 * nx + x1;
                int i01 = z1 * nx + x0;
                int i11 = z1 * nx + x1;

                bool hasWater = validWet[i00] || validWet[i10] || validWet[i01] || validWet[i11];
                if (!hasWater) continue;

                Vector3 p00 = SampleWaterWorld(ix, iz);
                Vector3 p10 = SampleWaterWorld(ix + 1, iz);
                Vector3 p01 = SampleWaterWorld(ix, iz + 1);
                Vector3 p11 = SampleWaterWorld(ix + 1, iz + 1);

                Vector3 n00 = EvalWaterNormal(ix, iz);
                Vector3 n10 = EvalWaterNormal(ix + 1, iz);
                Vector3 n01 = EvalWaterNormal(ix, iz + 1);
                Vector3 n11 = EvalWaterNormal(ix + 1, iz + 1);

                Vector2 u00 = new((ix + 0.5f) / nx, (iz + 0.5f) / nz);
                Vector2 u10 = new((ix + 1.5f) / nx, (iz + 0.5f) / nz);
                Vector2 u01 = new((ix + 0.5f) / nx, (iz + 1.5f) / nz);
                Vector2 u11 = new((ix + 1.5f) / nx, (iz + 1.5f) / nz);

                st.SetNormal(n00); st.SetUV(u00); st.AddVertex(p00);
                st.SetNormal(n10); st.SetUV(u10); st.AddVertex(p10);
                st.SetNormal(n11); st.SetUV(u11); st.AddVertex(p11);

                st.SetNormal(n00); st.SetUV(u00); st.AddVertex(p00);
                st.SetNormal(n11); st.SetUV(u11); st.AddVertex(p11);
                st.SetNormal(n01); st.SetUV(u01); st.AddVertex(p01);
            }
        }

        // 3. Clean transparent aquarium-wall cross-section along the 6 hex edges (no animated waterfall)
        float SampleWaterEdgeM(float xM, float zM, float yBedM)
        {
            var sim = hex.WorldXZToSimScaled(xM, zM);
            float fx = Mathf.Clamp(sim.X / cellSim - 0.5f, 0f, nx - 1.001f);
            float fz = Mathf.Clamp(sim.Y / cellSim - 0.5f, 0f, nz - 1.001f);
            int x0 = (int)fx;
            int z0 = (int)fz;
            int x1 = Mathf.Min(nx - 1, x0 + 1);
            int z1 = Mathf.Min(nz - 1, z0 + 1);
            float tx = fx - x0;
            float tz = fz - z0;

            int[] idxs = [z0 * nx + x0, z0 * nx + x1, z1 * nx + x0, z1 * nx + x1];
            float[] ws = [(1f - tx) * (1f - tz), tx * (1f - tz), (1f - tx) * tz, tx * tz];
            float sum = 0f;
            float wSum = 0f;
            for (int c = 0; c < 4; c++)
            {
                if (validWet[idxs[c]])
                {
                    sum += surfCm[idxs[c]] * s * ws[c];
                    wSum += ws[c];
                }
            }
            return wSum > 1e-4f ? sum / wSum : yBedM;
        }

        const int rimSegs = 40;
        for (int k = 0; k < 6; k++)
        {
            var a = hex.VerticesM[k];
            var b = hex.VerticesM[(k + 1) % 6];
            var nrm = hex.EdgeNormals[k];
            Vector3 edgeNormal = new(nrm.X, 0f, nrm.Y);

            for (int e = 0; e < rimSegs; e++)
            {
                float t0 = (float)e / rimSegs;
                float t1 = (float)(e + 1) / rimSegs;
                float x0 = Mathf.Lerp(a.X, b.X, t0);
                float z0 = Mathf.Lerp(a.Y, b.Y, t0);
                float x1 = Mathf.Lerp(a.X, b.X, t1);
                float z1 = Mathf.Lerp(a.Y, b.Y, t1);

                float yBed0 = SampleBilinearM(heightsCm, x0, z0, hex);
                float yBed1 = SampleBilinearM(heightsCm, x1, z1, hex);
                float ySurf0 = SampleWaterEdgeM(x0 - nrm.X * 0.05f, z0 - nrm.Y * 0.05f, yBed0);
                float ySurf1 = SampleWaterEdgeM(x1 - nrm.X * 0.05f, z1 - nrm.Y * 0.05f, yBed1);

                if (Mathf.Max(ySurf0 - yBed0, ySurf1 - yBed1) <= 0.006f) continue;

                float yTop0 = Mathf.Max(yBed0, ySurf0);
                float yTop1 = Mathf.Max(yBed1, ySurf1);

                Vector3 p00 = new(x0, yTop0, z0);
                Vector3 p10 = new(x1, yTop1, z1);
                Vector3 p01 = new(x0, yBed0, z0);
                Vector3 p11 = new(x1, yBed1, z1);

                st.SetNormal(edgeNormal); st.SetUV(new Vector2(t0, 1.0f)); st.AddVertex(p00);
                st.SetNormal(edgeNormal); st.SetUV(new Vector2(t0, 0.0f)); st.AddVertex(p01);
                st.SetNormal(edgeNormal); st.SetUV(new Vector2(t1, 0.0f)); st.AddVertex(p11);

                st.SetNormal(edgeNormal); st.SetUV(new Vector2(t0, 1.0f)); st.AddVertex(p00);
                st.SetNormal(edgeNormal); st.SetUV(new Vector2(t1, 0.0f)); st.AddVertex(p11);
                st.SetNormal(edgeNormal); st.SetUV(new Vector2(t1, 1.0f)); st.AddVertex(p10);
            }
        }

        return st.Commit();
    }
}
