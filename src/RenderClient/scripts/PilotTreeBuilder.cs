using System;
using System.Collections.Generic;
using Godot;
using VivariumMk2.SimCore.Math;
using VivariumMk2.SimCore.World;

namespace VivariumMk2.RenderClient;

public enum PilotSprigType
{
    Hemlock,
    Spruce,
    Broadleaf,
    Weeping,
    RosetteFrond
}

public readonly record struct PilotSprigInstance(Transform3D Transform, Color CustomData);

public readonly record struct PilotTreeBuildResult(
    ArrayMesh WoodMesh,
    PilotSprigType SprigType,
    List<PilotSprigInstance> Sprigs,
    float MossAmount);

/// <summary>
/// Generates monumental old-growth corner Pilot Tree geometry (120-degree fluted cutaway bole,
/// annual-ring cutaway planes, terrain-embedded buttress & feeder roots, 3-order branch skeletons)
/// and tightly anchored 3D botanical sprig instances for all 10 archetypes.
/// </summary>
public static class PilotTreeBuilder
{
    private readonly record struct Vtx(Vector3 Pos, Vector3 Nrm, Color Col, Vector2 Uv, Vector2 Uv2);

    public static PilotTreeBuildResult BuildPilotTree(
        PilotTreeState tree,
        Func<float, float, float> sampleHeightM,
        HexDomain hex,
        bool fullRound = false)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        var b = new Builder(st, tree, sampleHeightM, hex, fullRound);
        b.BuildRoots();
        b.BuildTrunk();
        b.BuildCrown();

        return new PilotTreeBuildResult(st.Commit(), b.SprigType, b.Sprigs, b.MossAmount);
    }

    private sealed class Builder
    {
        private readonly SurfaceTool _st;
        private readonly PilotTreeState _tree;
        private readonly Func<float, float, float> _ground;
        private readonly HexDomain _hex;
        private readonly DeterministicRng _rng;
        private readonly bool _fullRound;

        private readonly float _r;
        private readonly float _h;
        private readonly float _canopyR;
        private readonly Vector3 _origin;
        private readonly float _facing;
        private readonly float _phase;
        private readonly (float T, float A, float Hw, float Aw, float Amp)[] _scars;

        public PilotSprigType SprigType { get; }
        public float MossAmount { get; }
        public List<PilotSprigInstance> Sprigs { get; } = new(768);

        public Builder(SurfaceTool st, PilotTreeState tree, Func<float, float, float> ground, HexDomain hex, bool fullRound)
        {
            _st = st;
            _tree = tree;
            _ground = ground;
            _hex = hex;
            _fullRound = fullRound;
            _rng = new DeterministicRng(tree.Seed ^ 0x50177233CAFEUL);

            var def = tree.Def;
            _r = def.TrunkRadiusM * 0.74f;
            _h = def.TrunkHeightM * 0.68f;
            _canopyR = def.CanopyRadiusM * 0.86f;
            _origin = new Vector3(tree.AnchorM.X, tree.BaseHeightM, tree.AnchorM.Y);
            _facing = Mathf.Atan2(-tree.AnchorM.Y, -tree.AnchorM.X);
            _phase = _rng.Range(0f, Mathf.Tau);

            SprigType = def.Id switch
            {
                "censer_pod_weeping_alder" => PilotSprigType.Weeping,
                "gutter_frond_crown_palm" => PilotSprigType.RosetteFrond,
                "copper_peel_shagbark" => PilotSprigType.Hemlock,
                _ => PilotSprigType.Broadleaf
            };

            MossAmount = def.Id switch
            {
                "bellow_bark_anchorwood" or "censer_pod_weeping_alder" => 0.78f,
                "glass_pith_lantern_banyan" or "spindle_flute_cloud_fig" => 0.68f,
                "gutter_frond_crown_palm" => 0.45f,
                _ => 0.16f
            };

            _scars = new (float, float, float, float, float)[3];
            for (int i = 0; i < _scars.Length; i++)
            {
                _scars[i] = (
                    _rng.Range(0.14f, 0.58f),
                    _facing + _rng.Range(-0.55f, 0.55f),
                    _rng.Range(0.16f, 0.28f),
                    _rng.Range(0.035f, 0.060f),
                    _rng.Range(0.05f, 0.09f));
            }
        }

        private void AddVertex(in Vtx v)
        {
            _st.SetNormal(v.Nrm);
            _st.SetColor(v.Col);
            _st.SetUV(v.Uv);
            _st.SetUV2(v.Uv2);
            _st.AddVertex(v.Pos);
        }

        private void AddTriFacing(Vtx a, Vtx b, Vtx c, Vector3 outwardHint)
        {
            Vector3 cross = (b.Pos - a.Pos).Cross(c.Pos - a.Pos);
            if (cross.LengthSquared() < 1e-12f) return;
            // Godot front-face winding is CW viewed from outside:
            // (b - a) x (c - a) points inward when front-facing, so if it aligns with outwardHint, flip b & c.
            if (cross.Dot(outwardHint) > 0f)
                (b, c) = (c, b);
            AddVertex(a);
            AddVertex(b);
            AddVertex(c);
        }

        private void AddQuadFacing(Vtx a, Vtx b, Vtx c, Vtx d, Vector3 outwardHint)
        {
            AddTriFacing(a, b, c, outwardHint);
            AddTriFacing(a, c, d, outwardHint);
        }

        private Vector3 Centre(float t)
        {
            // Subtle organic lean inward over the island
            float lean = t * t * _r * 0.42f;
            return _origin + new Vector3(Mathf.Cos(_facing) * lean, _h * t, Mathf.Sin(_facing) * lean);
        }

        private float Radius(float t)
        {
            float baseR = _tree.Def.Id switch
            {
                "gutter_frond_crown_palm" => _r * (0.82f + 0.18f * (1f - t)) * (1f + 0.14f * Mathf.Exp(-t * 14f)),
                "spindle_flute_cloud_fig" => _r * (0.68f + 0.52f * Mathf.Sin(Mathf.Pi * Mathf.Pow(t, 0.72f))) * (1f + 0.18f * Mathf.Exp(-t * 11f)),
                "chalk_knuckle_ironbough" => _r * (0.14f + 0.86f * Mathf.Pow(1f - t, 0.80f)) * (1f + 0.24f * Mathf.Exp(-t * 15f)),
                "glass_pith_lantern_banyan" => _r * (0.30f + 0.70f * Mathf.Pow(1f - t, 0.65f)) * (1f + 0.34f * Mathf.Exp(-t * 13f)),
                "censer_pod_weeping_alder" => _r * (0.22f + 0.78f * Mathf.Pow(1f - t, 0.70f)) * (1f + 0.30f * Mathf.Exp(-t * 15f)),
                _ => _r * (0.20f + 0.80f * Mathf.Pow(1f - t, 0.74f)) * (1f + 0.30f * Mathf.Exp(-t * 15f))
            };
            // Taper smoothly into upper crown leader so no flat sawed-off stump cap protrudes
            if (t > 0.70f)
            {
                float u = (t - 0.70f) / 0.30f;
                baseR *= 1.0f - 0.72f * Mathf.Pow(u, 1.35f);
            }
            return baseR;
        }

        private static float WrapAngle(float a)
        {
            a = (a + Mathf.Pi) % Mathf.Tau;
            if (a < 0f) a += Mathf.Tau;
            return a - Mathf.Pi;
        }

        private float BarkRelief(float a, float t)
        {
            float fade = Mathf.Pow(Mathf.Max(0f, 1f - t), 1.25f);
            float drift = 0.85f * Mathf.Sin(t * 3.4f + _phase * 1.7f) + 0.32f * Mathf.Sin(t * 7.8f);
            float flute = Mathf.Pow(0.5f + 0.5f * Mathf.Cos(a * 16f + _phase + drift), 0.62f) - 0.5f;
            float fine = 0.5f + 0.5f * Mathf.Sin(a * 41f - _phase * 2.1f + t * 11.4f);
            float baseFlare = Mathf.Exp(-t * 8.5f) * (0.5f + 0.5f * Mathf.Sin(a * 5f + _phase * 2.3f));
            float relief = flute * (0.042f * fade + 0.015f) + (fine - 0.5f) * 0.010f * fade + baseFlare * 0.045f;
            if (_tree.Def.Id == "crowncoil") relief *= 0.45f;
            else if (_tree.Def.Id == "cisternvault") relief = relief * 0.38f + 0.020f * Mathf.Sin(t * 16f + Mathf.Sin(a * 4f));
            return relief;
        }

        private float Callus(float a, float t)
        {
            float bump = 0f;
            foreach (var s in _scars)
            {
                float dt = (t - s.T) / s.Aw;
                float da = WrapAngle(a - s.A) / s.Hw;
                float d2 = dt * dt + da * da;
                if (d2 >= 1f) continue;
                float d = Mathf.Sqrt(d2);
                float win = 1f - d2;
                bump += s.Amp * win * win * (1.85f * Mathf.Exp(-Mathf.Pow((d - 0.66f) / 0.30f, 2f)) - 0.55f);
            }
            return bump;
        }

        private Vector3 BarkPoint(float t, float a)
        {
            float rad = Radius(t) * (1f + BarkRelief(a, t) + Callus(a, t));
            float yOff = t >= 0.99f && _tree.Def.Id == "palehollow"
                ? -0.045f * _h * (0.5f + 0.5f * Mathf.Sin(a * 7f + _phase))
                : 0f;
            return Centre(t) + new Vector3(Mathf.Cos(a) * rad, yOff, Mathf.Sin(a) * rad);
        }

        private Vector3 BarkNormal(float t, float a, float da, float dt)
        {
            Vector3 alongT = BarkPoint(Mathf.Min(1f, t + dt), a) - BarkPoint(Mathf.Max(0f, t - dt), a);
            Vector3 alongA = BarkPoint(t, a + da) - BarkPoint(t, a - da);
            Vector3 n = alongT.Cross(alongA);
            return n.LengthSquared() > 1e-10f ? n.Normalized() : new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
        }

        private float BarkShade(float a, float t)
        {
            float band = 0.5f + 0.5f * Mathf.Sin(a * 16f + _phase + 0.85f * Mathf.Sin(t * 3.4f + _phase * 1.7f));
            float fine = 0.5f + 0.5f * Mathf.Sin(a * 41f - _phase * 2.1f + t * 11.4f);
            float weather = 0.5f + 0.5f * Mathf.Sin(t * 19f + _phase * 3.1f);
            return 0.72f + 0.22f * band + 0.08f * fine + 0.06f * weather;
        }

        public void BuildTrunk()
        {
            bool pale = _tree.Def.Id == "palehollow";
            bool cycad = _tree.Def.Id == "crowncoil";
            float boleTop = _tree.Def.Id switch
            {
                "cinnabarcrest" => 0.76f,
                "rootcloister" => 0.80f,
                "silkcascade" => 0.84f,
                "basinwarden" => 0.84f,
                _ => 1.0f
            };

            const int rows = 56;
            const int sides = 44;
            float startAngle = _fullRound ? 0f : _facing - Mathf.Pi / 3f;
            float sweep = _fullRound ? Mathf.Tau : 2f * Mathf.Pi / 3f;
            float dA = 0.08f * sweep / sides;
            float dT = 0.5f / rows;

            var rings = new Vtx[rows + 1, sides + 1];
            for (int i = 0; i <= rows; i++)
            {
                float t = boleTop * i / rows;
                for (int j = 0; j <= sides; j++)
                {
                    float a = startAngle + sweep * j / sides;
                    Vector3 p = BarkPoint(t, a);
                    Vector3 n = BarkNormal(t, a, dA, dT);
                    float sh = BarkShade(a, t);
                    float gY = _ground(p.X, p.Z);
                    float gFrac = Mathf.Clamp((p.Y - gY) / 0.45f, 0f, 1f);
                    rings[i, j] = new Vtx(
                        p,
                        n,
                        new Color(sh, sh, sh, 1.0f),
                        new Vector2(a * _r, p.Y - _origin.Y),
                        new Vector2(0f, gFrac));
                }
            }

            bool IsHole(int i, int j)
            {
                if (!pale) return false;
                float t = (i + 0.5f) / rows;
                float a = startAngle + sweep * (j + 0.5f) / sides;
                float delta = Mathf.Abs(WrapAngle(a - _facing));
                float r2 = Mathf.Pow((t - 0.13f) / 0.12f, 2f);
                return t > 0.025f && t < 0.25f && delta < 0.36f * Mathf.Sqrt(Mathf.Max(0f, 1f - r2));
            }

            for (int i = 0; i < rows; i++)
            {
                for (int j = 0; j < sides; j++)
                {
                    if (IsHole(i, j)) continue;
                    Vector3 outN = (rings[i, j].Nrm + rings[i, j + 1].Nrm + rings[i + 1, j + 1].Nrm + rings[i + 1, j].Nrm).Normalized();
                    AddQuadFacing(rings[i, j], rings[i, j + 1], rings[i + 1, j + 1], rings[i + 1, j], outN);
                }
            }

            // Palehollow dark inner cavity
            if (pale)
            {
                Vtx Inner(in Vtx v)
                {
                    Vector3 ip = new(_origin.X + (v.Pos.X - _origin.X) * 0.62f, v.Pos.Y, _origin.Z + (v.Pos.Z - _origin.Z) * 0.62f);
                    return v with { Pos = ip, Col = new Color(0.24f, 0.20f, 0.16f, 1.0f) };
                }

                for (int i = 0; i < rows; i++)
                {
                    for (int j = 0; j < sides; j++)
                    {
                        if (!IsHole(i, j)) continue;
                        float midA = startAngle + sweep * (j + 0.5f) / sides;
                        Vector3 inN = new(-Mathf.Cos(midA), 0f, -Mathf.Sin(midA));
                        var a0 = Inner(rings[i, j]);
                        var b0 = Inner(rings[i, j + 1]);
                        var c0 = Inner(rings[i + 1, j + 1]);
                        var d0 = Inner(rings[i + 1, j]);
                        AddQuadFacing(a0, b0, c0, d0, inN);

                        if (i == 0 || !IsHole(i - 1, j)) AddQuadFacing(rings[i, j], rings[i, j + 1], b0, a0, Vector3.Up);
                        if (i == rows - 1 || !IsHole(i + 1, j)) AddQuadFacing(rings[i + 1, j], d0, c0, rings[i + 1, j + 1], Vector3.Down);
                        if (j > 0 && !IsHole(i, j - 1)) AddQuadFacing(rings[i, j], a0, d0, rings[i + 1, j], inN);
                        if (j < sides - 1 && !IsHole(i, j + 1)) AddQuadFacing(rings[i, j + 1], rings[i + 1, j + 1], c0, b0, inN);
                    }
                }
            }

            // Top & bottom sector caps (tag 0.95 = cutwood)
            Vector3 topC = Centre(boleTop);
            Vector3 botC = _origin - new Vector3(0f, 0.25f, 0f);
            for (int j = 0; j < sides; j++)
            {
                var t0 = rings[rows, j];
                var t1 = rings[rows, j + 1];
                float r0 = new Vector2(t0.Pos.X - topC.X, t0.Pos.Z - topC.Z).Length();
                float r1 = new Vector2(t1.Pos.X - topC.X, t1.Pos.Z - topC.Z).Length();
                var tc = new Vtx(topC, Vector3.Up, new Color(0.95f, 0.95f, 0.95f, 0.95f), new Vector2(0f, topC.Y - _origin.Y), Vector2.One);
                AddTriFacing(tc,
                    t0 with { Col = new Color(0.95f, 0.95f, 0.95f, 0.95f), Uv = new Vector2(r0, t0.Pos.Y - _origin.Y) },
                    t1 with { Col = new Color(0.95f, 0.95f, 0.95f, 0.95f), Uv = new Vector2(r1, t1.Pos.Y - _origin.Y) },
                    Vector3.Up);

                var b0 = rings[0, j];
                var b1 = rings[0, j + 1];
                var bc = new Vtx(botC, Vector3.Down, new Color(0.95f, 0.95f, 0.95f, 0.95f), Vector2.Zero, Vector2.Zero);
                AddTriFacing(bc, b1 with { Col = new Color(0.95f, 0.95f, 0.95f, 0.95f) }, b0 with { Col = new Color(0.95f, 0.95f, 0.95f, 0.95f) }, Vector3.Down);
            }

            // Two flat cutaway back planes along the hex edges meeting at the corner
            if (!_fullRound)
            {
                Vector3 cutN0 = new(Mathf.Cos(startAngle - Mathf.Pi * 0.5f), 0f, Mathf.Sin(startAngle - Mathf.Pi * 0.5f));
                Vector3 cutN1 = new(Mathf.Cos(startAngle + sweep + Mathf.Pi * 0.5f), 0f, Mathf.Sin(startAngle + sweep + Mathf.Pi * 0.5f));
                for (int i = 0; i < rows; i++)
                {
                    float t0 = boleTop * i / rows;
                    float t1 = boleTop * (i + 1) / rows;
                    Vector3 c0 = Centre(t0);
                    Vector3 c1 = Centre(t1);

                    var p0a = rings[i, 0];
                    var p1a = rings[i + 1, 0];
                    float d0a = new Vector2(p0a.Pos.X - c0.X, p0a.Pos.Z - c0.Z).Length();
                    float d1a = new Vector2(p1a.Pos.X - c1.X, p1a.Pos.Z - c1.Z).Length();
                    AddQuadFacing(
                        new Vtx(c0, cutN0, new Color(0.95f, 0.95f, 0.95f, 0.95f), new Vector2(0f, c0.Y - _origin.Y), Vector2.One),
                        p0a with { Nrm = cutN0, Col = new Color(0.95f, 0.95f, 0.95f, 0.95f), Uv = new Vector2(d0a, p0a.Pos.Y - _origin.Y) },
                        p1a with { Nrm = cutN0, Col = new Color(0.95f, 0.95f, 0.95f, 0.95f), Uv = new Vector2(d1a, p1a.Pos.Y - _origin.Y) },
                        new Vtx(c1, cutN0, new Color(0.95f, 0.95f, 0.95f, 0.95f), new Vector2(0f, c1.Y - _origin.Y), Vector2.One),
                        cutN0);

                    var p0b = rings[i, sides];
                    var p1b = rings[i + 1, sides];
                    float d0b = new Vector2(p0b.Pos.X - c0.X, p0b.Pos.Z - c0.Z).Length();
                    float d1b = new Vector2(p1b.Pos.X - c1.X, p1b.Pos.Z - c1.Z).Length();
                    AddQuadFacing(
                        new Vtx(c0, cutN1, new Color(0.95f, 0.95f, 0.95f, 0.95f), new Vector2(0f, c0.Y - _origin.Y), Vector2.One),
                        new Vtx(c1, cutN1, new Color(0.95f, 0.95f, 0.95f, 0.95f), new Vector2(0f, c1.Y - _origin.Y), Vector2.One),
                        p1b with { Nrm = cutN1, Col = new Color(0.95f, 0.95f, 0.95f, 0.95f), Uv = new Vector2(d1b, p1b.Pos.Y - _origin.Y) },
                        p0b with { Nrm = cutN1, Col = new Color(0.95f, 0.95f, 0.95f, 0.95f), Uv = new Vector2(d0b, p0b.Pos.Y - _origin.Y) },
                        cutN1);
                }
            }

            if (cycad) BuildCycadArmor();
            if (pale) BuildBracketFungi();
        }

        private void BuildCycadArmor()
        {
            for (int row = 0; row < 20; row++)
            {
                for (int j = 0; j < 14; j++)
                {
                    float t = 0.04f + row * 0.045f;
                    float a = Mathf.Tau * (j + (row % 2) * 0.5f) / 14f + _phase;
                    float delta = WrapAngle(a - _facing);
                    if (Mathf.Abs(delta) > Mathf.Pi / 3f - 0.14f) continue;

                    Vector3 n = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vector3 side = new(-n.Z, 0f, n.X);
                    Vector3 c = Centre(t) + n * Radius(t);
                    float w = _r * 0.16f * _rng.Range(0.8f, 1.15f);
                    float hh = _h * 0.025f * _rng.Range(0.8f, 1.15f);
                    Vector3 tip = c + n * (_r * 0.07f) + Vector3.Up * (hh * 0.25f);
                    Vector3 top = c + Vector3.Up * hh;
                    Vector3 bot = c - Vector3.Up * hh + n * (_r * 0.02f);
                    Vector3 lft = c - side * w;
                    Vector3 rgt = c + side * w;

                    float sh = _rng.Range(0.76f, 1.14f);
                    Color col = new(sh, sh, sh, 1.0f);
                    Vtx Vt(Vector3 p, Vector3 vn) => new(p, vn, col, new Vector2(p.X + p.Z, p.Y), Vector2.One);
                    AddTriFacing(Vt(tip, n), Vt(top, n), Vt(rgt, n), n);
                    AddTriFacing(Vt(tip, n), Vt(rgt, n), Vt(bot, n), n);
                    AddTriFacing(Vt(tip, n), Vt(bot, n), Vt(lft, n), n);
                    AddTriFacing(Vt(tip, n), Vt(lft, n), Vt(top, n), n);
                }
            }
        }

        private void BuildBracketFungi()
        {
            for (int f = 0; f < 7; f++)
            {
                float t = 0.12f + f * 0.09f;
                float a = _facing + _rng.Range(-0.55f, 0.55f);
                Vector3 dir = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 side = new(-dir.Z, 0f, dir.X);
                Vector3 root = Centre(t) + dir * (Radius(t) * 0.94f);
                float rad = _r * _rng.Range(0.18f, 0.34f);
                float thick = rad * 0.16f;
                Color col = new(0.68f, 0.58f, 0.44f, 0.40f);
                const int segs = 8;
                for (int s = 0; s < segs; s++)
                {
                    float a0 = -Mathf.Pi * 0.48f + Mathf.Pi * 0.96f * s / segs;
                    float a1 = -Mathf.Pi * 0.48f + Mathf.Pi * 0.96f * (s + 1) / segs;
                    Vector3 e0 = root + (dir * Mathf.Cos(a0) + side * Mathf.Sin(a0)) * rad;
                    Vector3 e1 = root + (dir * Mathf.Cos(a1) + side * Mathf.Sin(a1)) * rad;
                    AddTriFacing(
                        new Vtx(root + Vector3.Up * thick, Vector3.Up, col, Vector2.Zero, Vector2.One),
                        new Vtx(e0, Vector3.Up, col, new Vector2(1f, 0f), Vector2.One),
                        new Vtx(e1, Vector3.Up, col, new Vector2(1f, 1f), Vector2.One),
                        Vector3.Up);
                    AddTriFacing(
                        new Vtx(root - Vector3.Up * thick, Vector3.Down, col * 0.72f, Vector2.Zero, Vector2.One),
                        new Vtx(e1, Vector3.Down, col * 0.72f, new Vector2(1f, 1f), Vector2.One),
                        new Vtx(e0, Vector3.Down, col * 0.72f, new Vector2(1f, 0f), Vector2.One),
                        Vector3.Down);
                }
            }
        }

        private void AddEllipsoid(Vector3 center, Vector3 radii, Color col)
        {
            const int stacks = 6;
            const int slices = 8;
            var grid = new Vtx[stacks + 1, slices + 1];
            for (int i = 0; i <= stacks; i++)
            {
                float phi = Mathf.Pi * i / stacks;
                for (int j = 0; j <= slices; j++)
                {
                    float th = Mathf.Tau * j / slices;
                    Vector3 unit = new(Mathf.Sin(phi) * Mathf.Cos(th), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(th));
                    Vector3 p = center + new Vector3(unit.X * radii.X, unit.Y * radii.Y, unit.Z * radii.Z);
                    Vector3 n = new Vector3(unit.X / radii.X, unit.Y / radii.Y, unit.Z / radii.Z).Normalized();
                    grid[i, j] = new Vtx(p, n, col, new Vector2((float)j / slices, (float)i / stacks), Vector2.One);
                }
            }
            for (int i = 0; i < stacks; i++)
            {
                for (int j = 0; j < slices; j++)
                {
                    Vector3 outN = (grid[i, j].Nrm + grid[i + 1, j + 1].Nrm).Normalized();
                    AddQuadFacing(grid[i, j], grid[i, j + 1], grid[i + 1, j + 1], grid[i + 1, j], outN);
                }
            }
        }

        public void BuildRoots()
        {
            if (_fullRound)
            {
                for (int r = 0; r < 6; r++)
                {
                    float a = r * (Mathf.Tau / 6f) + _rng.Range(-0.22f, 0.22f);
                    float len = Mathf.Max(_r * 2.5f, 0.92f) * _rng.Range(0.85f, 1.15f);
                    var samples = new List<PilotRootSample>(11);
                    for (int k = 0; k <= 10; k++)
                    {
                        float t = k / 10f;
                        float ang = a + Mathf.Sin(t * 3.4f + r * 1.3f) * 0.18f;
                        var p = _tree.AnchorM + new Vec2(Mathf.Cos(ang), Mathf.Sin(ang)) * (len * t);
                        float taper = MathF.Pow(1f - t, 0.70f);
                        float sink = t > 0.75f ? -0.04f * ((t - 0.75f) / 0.25f) : 0f;
                        samples.Add(new PilotRootSample(p, _ground(p.X, p.Y) + sink, _r * 0.58f * taper, _r * 0.42f * taper));
                    }
                    EmitTerrainRootRibbon(samples, widthScale: 1.05f, heightScale: 0.72f);
                }
                return;
            }

            foreach (var path in _tree.Roots)
            {
                var samples = path.Samples;
                if (samples.Count < 3) continue;
                EmitTerrainRootRibbon(samples, widthScale: 0.92f, heightScale: 0.78f);

                // Spawn 1-2 sinuous branching secondary feeder roots off interior roots
                if (!path.AlongSide && samples.Count >= 8)
                {
                    for (int fork = 0; fork < 2; fork++)
                    {
                        int idx = Mathf.Clamp((int)(samples.Count * (0.35f + fork * 0.28f)), 2, samples.Count - 3);
                        var originS = samples[idx];
                        Vec2 tan = (samples[idx + 1].PosM - samples[idx - 1].PosM).Normalized();
                        float sign = fork % 2 == 0 ? 1f : -1f;
                        float ang = _rng.Range(0.45f, 0.85f) * sign;
                        float ca = Mathf.Cos(ang);
                        float sa = Mathf.Sin(ang);
                        Vec2 dir = new(tan.X * ca - tan.Y * sa, tan.X * sa + tan.Y * ca);
                        float flen = _rng.Range(0.75f, 1.35f);
                        var feeder = new List<PilotRootSample>(7);
                        for (int k = 0; k <= 6; k++)
                        {
                            float t = k / 6f;
                            Vec2 p = originS.PosM + dir * (flen * t);
                            if (!_hex.ContainsM(p.X, p.Y, 0.06f)) break;
                            float taper = (1f - t * 0.85f) * 0.55f;
                            feeder.Add(new PilotRootSample(p, _ground(p.X, p.Y), originS.WidthM * taper, originS.HeightM * taper));
                        }
                        if (feeder.Count >= 3)
                            EmitTerrainRootRibbon(feeder, widthScale: 0.85f, heightScale: 0.70f);
                    }
                }
            }
        }

        private void EmitTerrainRootRibbon(IReadOnlyList<PilotRootSample> samples, float widthScale, float heightScale)
        {
            const int sides = 12;
            var rings = new Vtx[samples.Count, sides + 1];
            for (int i = 0; i < samples.Count; i++)
            {
                var s = samples[i];
                Vec2 tan = i == 0 ? samples[1].PosM - s.PosM
                    : i == samples.Count - 1 ? s.PosM - samples[i - 1].PosM
                    : samples[i + 1].PosM - samples[i - 1].PosM;
                if (tan.LengthSquared() < 1e-8f) tan = new Vec2(1f, 0f);
                tan = tan.Normalized();
                Vec2 side = new(-tan.Y, tan.X);

                float w = s.WidthM * widthScale;
                float hh = s.HeightM * heightScale;
                float frac = (float)i / (samples.Count - 1);
                float buttressBoost = Mathf.Exp(-frac * 4.5f) * 0.16f;

                for (int j = 0; j <= sides; j++)
                {
                    float a = Mathf.Pi * j / sides;
                    float ca = Mathf.Cos(a);
                    float sa = Mathf.Sin(a);
                    Vec2 p2 = s.PosM + side * (ca * w);
                    float gY = _ground(p2.X, p2.Y);
                    // Embed outer edges -0.045m below ground so roots never float
                    float archY = gY - 0.045f + sa * (hh + buttressBoost + 0.045f);
                    Vector3 pos = new(p2.X, archY, p2.Y);
                    Vector3 nrm = new Vector3(side.X * ca, sa * 1.1f, side.Y * ca).Normalized();
                    float sh = 0.78f + 0.20f * Mathf.Sin(j * 0.75f + i * 0.35f + _phase);
                    float gFrac = Mathf.Clamp((archY - gY) / 0.45f, 0f, 1f);
                    rings[i, j] = new Vtx(pos, nrm, new Color(sh, sh, sh, 0.80f), new Vector2(pos.X + pos.Z, pos.Y), new Vector2(0f, gFrac));
                }
            }

            for (int i = 0; i < samples.Count - 1; i++)
            {
                for (int j = 0; j < sides; j++)
                {
                    Vector3 outN = (rings[i, j].Nrm + rings[i + 1, j + 1].Nrm).Normalized();
                    AddQuadFacing(rings[i, j], rings[i + 1, j], rings[i + 1, j + 1], rings[i, j + 1], outN);
                }
            }
        }

        private static Vector3 EvalPath(IReadOnlyList<Vector3> pts, float t)
        {
            float scaled = Mathf.Clamp(t, 0f, 1f) * (pts.Count - 1);
            int i = Mathf.Min(pts.Count - 2, (int)scaled);
            return pts[i].Lerp(pts[i + 1], scaled - i);
        }

        private void AddBranchTube(IReadOnlyList<Vector3> pts, float rStart, float rEnd, int sides = 8, float rootAo = 0.82f)
        {
            int nPts = pts.Count;
            if (nPts < 2) return;
            var rings = new Vtx[nPts, sides + 1];
            float arcLen = 0f;
            for (int i = 0; i < nPts; i++)
            {
                if (i > 0) arcLen += (pts[i] - pts[i - 1]).Length();
                float q = (float)i / (nPts - 1);
                Vector3 tan = i == 0 ? pts[1] - pts[0]
                    : i == nPts - 1 ? pts[nPts - 1] - pts[nPts - 2]
                    : pts[i + 1] - pts[i - 1];
                tan = tan.LengthSquared() > 1e-8f ? tan.Normalized() : Vector3.Up;
                Vector3 refV = Mathf.Abs(tan.Y) < 0.92f ? Vector3.Up : Vector3.Right;
                Vector3 uAx = refV.Cross(tan).Normalized();
                Vector3 vAx = tan.Cross(uAx).Normalized();

                // Flared branch collar at q == 0 for organic trunk-to-limb fork
                float collar = 1f + 0.55f * Mathf.Exp(-q * 9f);
                float rad = Mathf.Lerp(rStart, rEnd, Mathf.Pow(q, 0.85f)) * collar;
                float shade = Mathf.Lerp(rootAo, 0.96f, Mathf.Clamp(q * 2.5f, 0f, 1f));

                for (int s = 0; s <= sides; s++)
                {
                    float ang = (float)s / sides * Mathf.Tau;
                    Vector3 dir = uAx * Mathf.Cos(ang) + vAx * Mathf.Sin(ang);
                    Vector3 pos = pts[i] + dir * rad;
                    rings[i, s] = new Vtx(
                        pos,
                        dir,
                        new Color(shade, shade, shade, 1.0f),
                        new Vector2((float)s / sides * (rad * 8f), arcLen * 0.7f),
                        new Vector2(1f, 1f));
                }
            }

            for (int i = 0; i < nPts - 1; i++)
            {
                for (int s = 0; s < sides; s++)
                {
                    Vector3 outN = (rings[i, s].Nrm + rings[i + 1, s + 1].Nrm).Normalized();
                    AddQuadFacing(rings[i, s], rings[i, s + 1], rings[i + 1, s + 1], rings[i + 1, s], outN);
                }
            }
        }

        private Vector3[] MakeBranchPath(Vector3 start, float angle, float length, float rise, float droop)
        {
            Vector3 dir = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 side = new(-dir.Z, 0f, dir.X);
            float sweep = Mathf.Sin(angle * 3.1f + _phase) * length * 0.08f;
            var path = new Vector3[7];
            for (int i = 0; i < path.Length; i++)
            {
                float q = (float)i / (path.Length - 1);
                path[i] = start + dir * (q * length) + side * (sweep * q * q) + Vector3.Up * (rise * q - droop * q * q);
            }
            return path;
        }

        private void EmitSprig(Vector3 attachPos, Vector3 dir, float scale, float crownAo, float sunlit)
        {
            Vector3 fwd = dir.LengthSquared() > 1e-6f ? dir.Normalized() : Vector3.Forward;
            Vector3 upRef = Mathf.Abs(fwd.Y) < 0.92f ? Vector3.Up : Vector3.Right;
            Vector3 right = upRef.Cross(fwd).Normalized();
            Vector3 up = fwd.Cross(right).Normalized();

            float roll = _rng.Range(-0.42f, 0.42f);
            Basis basis = new Basis(right, up, fwd)
                .Rotated(fwd, roll)
                .Scaled(new Vector3(scale, scale, scale));

            // Embed base 3cm into the woody twig so zero floating gap can appear
            Vector3 pos = attachPos - fwd * (0.03f * scale);
            Color custom = new(
                Mathf.Clamp(crownAo, 0.2f, 1.0f),
                Mathf.Clamp(sunlit, 0.0f, 1.0f),
                _rng.Range(0.15f, 0.85f),
                _rng.Range(0f, Mathf.Tau));
            Sprigs.Add(new PilotSprigInstance(new Transform3D(basis, pos), custom));
        }

        public void BuildCrown()
        {
            switch (_tree.Def.Id)
            {
                case "bellow_bark_anchorwood":
                    BuildLenticelBlisters();
                    BuildBroadleaf(isBaobab: false);
                    break;
                case "glass_pith_lantern_banyan":
                    BuildGlassPithSeams();
                    BuildBanyan();
                    break;
                case "chalk_knuckle_ironbough":
                    BuildBurlKnuckles();
                    BuildCinnabar();
                    break;
                case "censer_pod_weeping_alder":
                    BuildWillow();
                    break;
                case "spindle_flute_cloud_fig":
                    BuildSpindleFluteRidges();
                    BuildBanyan();
                    break;
                case "copper_peel_shagbark":
                    BuildCopperPeelRibbons();
                    BuildRedwood();
                    break;
                case "gutter_frond_crown_palm":
                    BuildGutterFrondSpouts();
                    BuildCycad();
                    break;
                default:
                    BuildBroadleaf();
                    break;
            }
        }

        private void BuildLenticelBlisters()
        {
            Color blisterCol = new(0.62f, 0.58f, 0.42f, 1.0f);
            float spread = _fullRound ? Mathf.Pi : 0.78f;
            int count = _fullRound ? 28 : 16;
            for (int i = 0; i < count; i++)
            {
                float t = _rng.Range(0.10f, 0.68f);
                float a = _facing + _rng.Range(-spread, spread);
                Vector3 n = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 pos = Centre(t) + n * (Radius(t) * 0.96f);
                AddEllipsoid(pos, new Vector3(_r * 0.08f, _r * 0.05f, _r * 0.08f), blisterCol);
            }
        }

        private void BuildBurlKnuckles()
        {
            Color burlCol = new(0.92f, 0.91f, 0.88f, 1.0f);
            float spread = _fullRound ? Mathf.Pi : 0.70f;
            int count = _fullRound ? 18 : 10;
            for (int i = 0; i < count; i++)
            {
                float t = _rng.Range(0.18f, 0.76f);
                float a = _facing + _rng.Range(-spread, spread);
                Vector3 n = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 pos = Centre(t) + n * (Radius(t) * 0.92f);
                float sz = _r * _rng.Range(0.16f, 0.28f);
                AddEllipsoid(pos, new Vector3(sz, sz * 0.82f, sz), burlCol);
            }
        }

        private void BuildGlassPithSeams()
        {
            Color amberCol = new(0.95f, 0.58f, 0.14f, 1.0f);
            float spread = _fullRound ? Mathf.Pi : 0.72f;
            int count = _fullRound ? 14 : 8;
            for (int i = 0; i < count; i++)
            {
                float a = _facing + _rng.Range(-spread, spread);
                Vector3 n = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                for (int s = 0; s < 5; s++)
                {
                    float t = 0.12f + s * 0.14f + _rng.Range(-0.02f, 0.02f);
                    Vector3 pos = Centre(t) + n * (Radius(t) * 0.95f);
                    AddEllipsoid(pos, new Vector3(_r * 0.045f, _r * 0.20f, _r * 0.045f), amberCol);
                }
            }
        }

        private void BuildCenserPods()
        {
            Color podCol = new(0.46f, 0.36f, 0.24f, 1.0f);
            int count = _fullRound ? 20 : 14;
            for (int i = 0; i < count; i++)
            {
                float a = CrownAngle(i, 0.85f);
                float dist = _canopyR * _rng.Range(0.45f, 0.92f);
                float y = _h * _rng.Range(0.55f, 0.86f);
                Vector3 top = _origin + new Vector3(Mathf.Cos(a) * dist, y, Mathf.Sin(a) * dist);
                Vector3 bot = top + Vector3.Down * _rng.Range(0.24f, 0.42f);
                AddBranchTube([top, bot], _r * 0.015f, _r * 0.010f, sides: 5);
                AddEllipsoid(bot, new Vector3(_r * 0.11f, _r * 0.16f, _r * 0.11f), podCol);
            }
        }

        private void BuildSpindleFluteRidges()
        {
            Color ridgeCol = new(0.82f, 0.80f, 0.72f, 1.0f);
            int count = _fullRound ? 16 : 10;
            for (int i = 0; i < count; i++)
            {
                float a = _fullRound ? (i * Mathf.Tau / count) : (_facing + (i - 4.5f) * 0.16f);
                Vector3 n = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                for (int s = 0; s < 6; s++)
                {
                    float t = 0.08f + s * 0.12f;
                    Vector3 pos = Centre(t) + n * (Radius(t) * 0.96f);
                    AddEllipsoid(pos, new Vector3(_r * 0.07f, _r * 0.22f, _r * 0.07f), ridgeCol);
                }
            }
        }

        private void BuildCopperPeelRibbons()
        {
            Color copperCol = new(0.76f, 0.36f, 0.18f, 1.0f);
            float spread = _fullRound ? Mathf.Pi : 0.80f;
            int count = _fullRound ? 28 : 16;
            for (int i = 0; i < count; i++)
            {
                float t0 = _rng.Range(0.10f, 0.72f);
                float t1 = t0 + _rng.Range(0.06f, 0.12f);
                float a = _facing + _rng.Range(-spread, spread);
                float da = _rng.Range(0.18f, 0.30f);
                Vector3 n0 = new(Mathf.Cos(a - da), 0f, Mathf.Sin(a - da));
                Vector3 n1 = new(Mathf.Cos(a + da), 0f, Mathf.Sin(a + da));
                float r0 = Radius(t0) * 1.01f;
                float r1 = Radius(t1) * 1.14f; // curls outward at top edge
                Vector3 p0 = Centre(t0) + n0 * r0;
                Vector3 p1 = Centre(t0) + n1 * r0;
                Vector3 p2 = Centre(t1) + n1 * r1;
                Vector3 p3 = Centre(t1) + n0 * r1;
                Vector3 outN = (n0 + n1).Normalized();
                AddQuadFacing(
                    new Vtx(p0, outN, copperCol, new Vector2(0, 0), new Vector2(0, 1)),
                    new Vtx(p1, outN, copperCol, new Vector2(1, 0), new Vector2(0, 1)),
                    new Vtx(p2, outN, copperCol, new Vector2(1, 1), new Vector2(0, 1)),
                    new Vtx(p3, outN, copperCol, new Vector2(0, 1), new Vector2(0, 1)),
                    outN);
            }
        }

        private void BuildGutterFrondSpouts()
        {
            // Organic fibrous crownshaft collar at upper trunk where fronds emerge
            Color shaftCol = new(0.32f, 0.40f, 0.22f, 1.0f);
            Vector3 topC = Centre(0.96f);
            Vector3 botC = Centre(0.78f);
            AddBranchTube(new[] { botC, botC.Lerp(topC, 0.5f), topC }, _r * 0.98f, _r * 0.62f, sides: 12);
            AddEllipsoid(topC, new Vector3(_r * 0.42f, _r * 0.30f, _r * 0.42f), shaftCol);
        }

        private float CrownAngle(int index, float arcFraction)
        {
            if (_fullRound)
                return _facing + ((index * 2.3999632f) % Mathf.Tau);
            float half = Mathf.Pi / 3f * arcFraction;
            float golden = (index * 0.6180339887f) % 1f;
            return _facing - half + golden * (2f * half);
        }

        private void BuildConifer(bool spruce, bool broken)
        {
            int levels = broken ? 7 : spruce ? 10 : 9;
            for (int level = 0; level < levels; level++)
            {
                float t = 0.28f + (broken ? 0.58f : 0.68f) * (level + _rng.Range(0.1f, 0.85f)) / levels;
                float hf = Mathf.Clamp((t - 0.28f) / 0.68f, 0f, 1f);
                int branches = broken ? 3 : 4 + (level % 2);
                for (int j = 0; j < branches; j++)
                {
                    bool dead = broken && (j == 0 || (level > 3 && _rng.NextFloat() < 0.45f));
                    float a = CrownAngle(level * 7 + j, broken ? 0.68f : 0.85f) + _rng.Range(-0.08f, 0.08f);
                    float crownShape = broken ? 0.65f - 0.28f * hf : spruce ? 0.82f * Mathf.Pow(1f - hf, 0.72f) + 0.10f : 0.74f * Mathf.Pow(1f - hf, 0.48f) + 0.14f;
                    float len = _canopyR * crownShape * _rng.Range(0.80f, 1.10f);
                    float rise = len * (broken ? 0.16f : spruce ? 0.22f + 0.48f * hf : 0.20f + 0.40f * hf);
                    float droop = len * (broken ? 0.40f : spruce ? 0.20f - 0.18f * hf : 0.26f - 0.18f * hf);

                    Vector3 start = Centre(t) + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (Radius(t) * 0.65f);
                    var bPath = MakeBranchPath(start, a, len, rise, droop);
                    AddBranchTube(bPath, _r * (0.14f - 0.07f * hf), _r * 0.025f, sides: 7);

                    if (!dead)
                    {
                        // Sprigs along outer main bough
                        for (int k = 0; k < 4; k++)
                        {
                            float q = 0.42f + 0.18f * k;
                            Vector3 p = EvalPath(bPath, q);
                            Vector3 dir = (EvalPath(bPath, Mathf.Min(1f, q + 0.08f)) - EvalPath(bPath, Mathf.Max(0f, q - 0.08f))).Normalized();
                            Vector3 side = dir.Cross(Vector3.Up).Normalized();
                            float ao = 0.50f + 0.45f * hf;
                            EmitSprig(p, (dir + side * (k % 2 == 0 ? 0.45f : -0.45f)).Normalized(), _rng.Range(0.75f, 1.05f), ao, hf);
                        }
                        Vector3 tip = bPath[^1];
                        EmitSprig(tip, (tip - bPath[^2]).Normalized(), _rng.Range(0.80f, 1.05f), 0.75f + 0.25f * hf, 0.85f);
                    }

                    // Secondary twigs
                    int twigs = dead ? 2 : 3;
                    for (int tw = 0; tw < twigs; tw++)
                    {
                        float q = 0.30f + 0.24f * tw;
                        Vector3 at = EvalPath(bPath, q);
                        for (int s = -1; s <= 1; s += 2)
                        {
                            float ta = a + s * _rng.Range(0.58f, 1.10f);
                            float tl = len * _rng.Range(0.28f, 0.42f);
                            Vector3 td = new(Mathf.Cos(ta), broken ? -0.35f : spruce ? -0.10f : -0.20f, Mathf.Sin(ta));
                            Vector3 end = at + td.Normalized() * tl;
                            var tPath = new[] { at, at.Lerp(end, 0.55f) + Vector3.Up * (tl * 0.06f), end };
                            AddBranchTube(tPath, _r * 0.042f, _r * 0.010f, sides: 5);
                            if (dead) continue;
                            for (int sp = 0; sp < 3; sp++)
                            {
                                float u = 0.35f + 0.32f * sp;
                                EmitSprig(EvalPath(tPath, u), (end - at).Normalized(), _rng.Range(0.68f, 0.95f), 0.55f + 0.40f * hf, hf * 0.8f);
                            }
                        }
                    }
                }
            }

            if (!broken)
            {
                // Crown spire leaders
                for (int l = 0; l < 3; l++)
                {
                    float a = _facing + (l - 1) * 0.45f;
                    Vector3 d = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vector3 baseP = Centre(0.90f) + d * (_r * 0.08f);
                    Vector3 top = Centre(l == 1 ? 1.08f : 1.00f) + d * _rng.Range(0.12f, 0.28f);
                    AddBranchTube(new[] { baseP, baseP.Lerp(top, 0.55f) + d * (_r * 0.05f), top }, _r * 0.075f, _r * 0.012f, sides: 6);
                    for (int sp = 0; sp < 5; sp++)
                    {
                        float u = 0.25f + 0.18f * sp;
                        Vector3 sDir = (d * 0.55f + Vector3.Up * 0.75f).Normalized();
                        EmitSprig(baseP.Lerp(top, u), sDir, _rng.Range(0.65f, 0.90f), 0.85f, 0.95f);
                    }
                }
            }
        }

        private void BuildCycad()
        {
            for (int tier = 0; tier < 3; tier++)
            {
                int fronds = 11;
                for (int f = 0; f < fronds; f++)
                {
                    float a = _phase + Mathf.Tau * (f + tier * 0.37f) / fronds + _rng.Range(-0.08f, 0.08f);
                    if (Mathf.Abs(WrapAngle(a - _facing)) > Mathf.Pi * 0.42f) continue;
                    float len = _canopyR * _rng.Range(0.74f, 1.02f) * (tier == 0 ? 0.78f : 1.0f);
                    Vector3 dir = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vector3 start = Centre(0.92f - tier * 0.05f) + dir * (_r * 0.22f);
                    float rise = tier == 0 ? 0.88f : tier == 1 ? 0.58f : 0.28f;
                    float droop = tier == 0 ? 0.62f : tier == 1 ? 0.72f : 0.90f;
                    var path = MakeBranchPath(start, a, len * 0.65f, len * rise * 0.5f, len * droop * 0.5f);
                    AddBranchTube(path, _r * 0.045f, _r * 0.012f, sides: 5);

                    for (int sp = 0; sp < 4; sp++)
                    {
                        float q = 0.22f + 0.26f * sp;
                        Vector3 p = EvalPath(path, q);
                        Vector3 sDir = (EvalPath(path, Mathf.Min(1f, q + 0.1f)) - EvalPath(path, Mathf.Max(0f, q - 0.1f))).Normalized();
                        EmitSprig(p, sDir, _rng.Range(0.85f, 1.15f), 0.65f + (2 - tier) * 0.15f, 0.80f);
                    }
                }
            }
            // Central cycad ovulate cone built from clean tube rings (zero pole artifacts)
            Vector3 coneBase = Centre(0.95f);
            float coneH = _r * 0.92f;
            float coneR = _r * 0.26f;
            const int cStacks = 7;
            const int cSides = 12;
            var cRings = new Vtx[cStacks + 1, cSides + 1];
            Color coneCol = new(0.66f, 0.42f, 0.18f, 0.40f);
            for (int i = 0; i <= cStacks; i++)
            {
                float vt = (float)i / cStacks;
                float rad = coneR * Mathf.Sin(Mathf.Pi * Mathf.Clamp(0.08f + 0.88f * vt, 0.04f, 0.98f));
                float y = coneBase.Y + vt * coneH;
                for (int j = 0; j <= cSides; j++)
                {
                    float a = Mathf.Tau * j / cSides;
                    Vector3 n = new(Mathf.Cos(a), (vt - 0.5f) * 0.6f, Mathf.Sin(a));
                    n = n.Normalized();
                    Vector3 p = new(coneBase.X + Mathf.Cos(a) * rad, y, coneBase.Z + Mathf.Sin(a) * rad);
                    cRings[i, j] = new Vtx(p, n, coneCol, new Vector2((float)j / cSides, vt), Vector2.One);
                }
            }
            for (int i = 0; i < cStacks; i++)
                for (int j = 0; j < cSides; j++)
                    AddQuadFacing(cRings[i, j], cRings[i, j + 1], cRings[i + 1, j + 1], cRings[i + 1, j], cRings[i, j].Nrm);
        }

        private void BuildRedwood()
        {
            // Lower gnarled upward-sweeping limbs (no 90° dowel pegs)
            for (int j = 0; j < 4; j++)
            {
                float a = _fullRound ? CrownAngle(j, 0.90f) : _facing + _rng.Range(-0.75f, 0.75f);
                var stub = MakeBranchPath(Centre(0.44f + j * 0.05f), a, _r * _rng.Range(1.6f, 2.4f), _r * 0.95f, _r * 0.12f);
                AddBranchTube(stub, _r * 0.12f, _r * 0.025f, sides: 7);
            }
            // High tiered redwood crown shelves
            for (int tier = 0; tier < 5; tier++)
            {
                int limbs = 4 + tier % 2;
                for (int c = 0; c < limbs; c++)
                {
                    float a = _fullRound ? CrownAngle(tier * 7 + c, 0.90f) : _facing + _rng.Range(-0.78f, 0.78f);
                    float t = 0.56f + tier * 0.09f;
                    float len = _canopyR * _rng.Range(0.80f, 1.12f) * (1f - 0.10f * tier);
                    var bPath = MakeBranchPath(Centre(t), a, len, len * 0.32f, len * 0.14f);
                    AddBranchTube(bPath, _r * 0.14f * (1f - 0.12f * tier), _r * 0.025f, sides: 7);

                    for (int k = 0; k < 5; k++)
                    {
                        float q = 0.35f + 0.16f * k;
                        Vector3 p = EvalPath(bPath, q);
                        Vector3 dir = (EvalPath(bPath, Mathf.Min(1f, q + 0.1f)) - EvalPath(bPath, Mathf.Max(0f, q - 0.1f))).Normalized();
                        Vector3 side = dir.Cross(Vector3.Up).Normalized();
                        EmitSprig(p, (dir + side * (k % 2 == 0 ? 0.38f : -0.38f)).Normalized(), _rng.Range(0.82f, 1.12f), 0.55f + 0.09f * tier, 0.75f);
                    }
                    for (int tw = 0; tw < 2; tw++)
                    {
                        Vector3 at = EvalPath(bPath, 0.45f + 0.30f * tw);
                        for (int s = -1; s <= 1; s += 2)
                        {
                            float ta = a + s * 0.65f;
                            Vector3 end = at + new Vector3(Mathf.Cos(ta), 0.12f, Mathf.Sin(ta)) * (len * 0.34f);
                            AddBranchTube(new[] { at, end }, _r * 0.045f, _r * 0.012f, sides: 5);
                            EmitSprig(at.Lerp(end, 0.5f), (end - at).Normalized(), _rng.Range(0.78f, 1.02f), 0.62f + 0.08f * tier, 0.70f);
                            EmitSprig(end, (end - at).Normalized(), _rng.Range(0.78f, 1.02f), 0.72f + 0.08f * tier, 0.85f);
                        }
                    }
                }
            }
        }

        private void BuildBroadleaf(bool isBaobab = false)
        {
            int primaryCount = isBaobab ? 6 : 6;
            float baseT = isBaobab ? 0.88f : 0.76f;
            for (int p = 0; p < primaryCount; p++)
            {
                float a = CrownAngle(p * 3 + 1, 0.90f) + _rng.Range(-0.10f, 0.10f);
                float len = _canopyR * (isBaobab ? _rng.Range(0.62f, 0.88f) : _rng.Range(0.76f, 1.04f));
                float rise = len * (isBaobab ? _rng.Range(0.45f, 0.68f) : _rng.Range(0.32f, 0.66f));
                float droop = len * (isBaobab ? 0.14f : 0.16f);
                var pPath = MakeBranchPath(Centre(baseT + _rng.Range(-0.08f, 0.06f)), a, len, rise, droop);
                AddBranchTube(pPath, _r * (isBaobab ? 0.26f : 0.24f), _r * 0.085f, sides: 8, rootAo: 0.72f);

                // 3 secondary limbs per primary
                for (int s = 0; s < 3; s++)
                {
                    float q = 0.40f + 0.28f * s;
                    Vector3 sStart = EvalPath(pPath, q);
                    float sa = a + (s - 1) * _rng.Range(0.55f, 0.85f);
                    float sLen = len * _rng.Range(0.45f, 0.62f);
                    var sPath = MakeBranchPath(sStart, sa, sLen, sLen * _rng.Range(0.28f, 0.52f), sLen * 0.14f);
                    AddBranchTube(sPath, _r * 0.11f, _r * 0.028f, sides: 6, rootAo: 0.78f);

                    // 3 tertiary twigs per secondary -> dense layered broadleaf crown dome
                    for (int tw = 0; tw < 3; tw++)
                    {
                        float tq = 0.35f + 0.30f * tw;
                        Vector3 tStart = EvalPath(sPath, tq);
                        float ta = sa + (tw - 1) * _rng.Range(0.52f, 0.88f);
                        float tLen = sLen * _rng.Range(0.42f, 0.62f);
                        Vector3 tEnd = tStart + new Vector3(Mathf.Cos(ta), _rng.Range(0.08f, 0.45f), Mathf.Sin(ta)).Normalized() * tLen;
                        AddBranchTube(new[] { tStart, tStart.Lerp(tEnd, 0.5f) + Vector3.Up * (tLen * 0.08f), tEnd }, _r * 0.036f, _r * 0.010f, sides: 5);

                        Vector3 tDir = (tEnd - tStart).Normalized();
                        Vector3 tSide = tDir.Cross(Vector3.Up).Normalized();
                        EmitSprig(tStart.Lerp(tEnd, 0.35f), (tDir + tSide * 0.55f + Vector3.Up * 0.18f).Normalized(), _rng.Range(0.85f, 1.15f), 0.48f, 0.50f);
                        EmitSprig(tStart.Lerp(tEnd, 0.68f), (tDir - tSide * 0.55f + Vector3.Up * 0.25f).Normalized(), _rng.Range(0.85f, 1.15f), 0.68f, 0.75f);
                        EmitSprig(tEnd, (tDir + Vector3.Up * 0.32f).Normalized(), _rng.Range(0.92f, 1.24f), 0.88f, 0.92f);
                        EmitSprig(tEnd, (tDir + tSide * 0.35f + Vector3.Up * 0.55f).Normalized(), _rng.Range(0.80f, 1.05f), 0.92f, 0.96f);
                    }
                }
            }
        }

        private void BuildBaobab() => BuildBroadleaf(isBaobab: true);

        private void BuildCinnabar()
        {
            // Repeatedly dichotomous candelabra branching terminating in stiff rosette tufts
            void Fork(Vector3 start, float angle, float pitch, float len, float rad, int depth)
            {
                Vector3 dir = new Vector3(Mathf.Cos(angle) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Sin(angle) * Mathf.Cos(pitch)).Normalized();
                Vector3 mid = start + dir * (len * 0.52f) + Vector3.Up * (len * 0.06f);
                Vector3 end = start + dir * len;
                AddBranchTube(new[] { start, mid, end }, rad, rad * 0.62f, sides: depth == 0 ? 8 : 6);

                if (depth >= 2)
                {
                    for (int r = 0; r < 5; r++)
                    {
                        float ra = angle + Mathf.Tau * r / 5f;
                        Vector3 rDir = new Vector3(Mathf.Cos(ra) * 0.78f, 0.58f, Mathf.Sin(ra) * 0.78f).Normalized();
                        EmitSprig(end, rDir, _rng.Range(0.75f, 1.02f), 0.72f + 0.05f * r, 0.85f);
                    }
                    return;
                }
                for (int s = -1; s <= 1; s += 2)
                {
                    Fork(end, angle + s * _rng.Range(0.42f, 0.62f), Mathf.Clamp(pitch + _rng.Range(-0.10f, 0.14f), 0.18f, 0.78f),
                        len * 0.72f, rad * 0.64f, depth + 1);
                }
            }

            int arms = _fullRound ? 6 : 4;
            for (int i = 0; i < arms; i++)
            {
                float a = _fullRound ? CrownAngle(i, 0.90f) : _facing + (i - 1.5f) * 0.48f;
                Fork(Centre(0.74f), a, 0.48f, _canopyR * 0.46f, _r * 0.22f, 0);
            }
        }

        private void BuildBanyan()
        {
            BuildBroadleaf(isBaobab: false);

            // 5 braided aerial drop-roots descending from inner boughs into the island floor
            for (int d = 0; d < 5; d++)
            {
                float a = _facing + (d - 2.0f) * 0.34f;
                float dist = _canopyR * _rng.Range(0.24f, 0.48f);
                float topY = _origin.Y + _h * _rng.Range(0.70f, 0.82f);
                float x = _origin.X + Mathf.Cos(a) * dist;
                float z = _origin.Z + Mathf.Sin(a) * dist;
                if (!_hex.ContainsM(x, z, 0.25f)) continue;
                float botY = _ground(x, z) - 0.06f;
                var pts = new Vector3[6];
                for (int k = 0; k < 6; k++)
                {
                    float q = k / 5f;
                    float sway = 0.09f * Mathf.Sin(q * Mathf.Pi * 2.5f + d);
                    pts[k] = new Vector3(x + sway, Mathf.Lerp(topY, botY, q), z - sway * 0.6f);
                }
                AddBranchTube(pts, _r * 0.065f, _r * 0.045f, sides: 7, rootAo: 0.74f);
            }
        }

        private void BuildWillow()
        {
            for (int p = 0; p < 7; p++)
            {
                float a = CrownAngle(p * 4 + 2, 0.90f);
                float len = _canopyR * _rng.Range(0.76f, 1.05f);
                float archRise = len * _rng.Range(0.38f, 0.72f);
                var pPath = MakeBranchPath(Centre(0.78f + _rng.Range(-0.06f, 0.06f)), a, len, archRise, len * 0.24f);
                AddBranchTube(pPath, _r * 0.20f, _r * 0.045f, sides: 7);

                for (int s = 0; s < 5; s++)
                {
                    float q = 0.30f + 0.16f * s;
                    Vector3 sStart = EvalPath(pPath, q);
                    float sa = a + _rng.Range(-0.75f, 0.75f);
                    float sLen = len * _rng.Range(0.35f, 0.55f);
                    Vector3 sMid = sStart + new Vector3(Mathf.Cos(sa), 0.15f, Mathf.Sin(sa)) * (sLen * 0.5f);
                    Vector3 sEnd = sStart + new Vector3(Mathf.Cos(sa), -0.45f, Mathf.Sin(sa)) * sLen;
                    AddBranchTube(new[] { sStart, sMid, sEnd }, _r * 0.055f, _r * 0.015f, sides: 5);

                    if (_tree.Def.Id == "censer_pod_weeping_alder" && s % 2 == 1)
                    {
                        Vector3 podBot = sEnd + Vector3.Down * _rng.Range(0.16f, 0.28f);
                        AddBranchTube(new[] { sEnd, sEnd.Lerp(podBot, 0.5f), podBot }, _r * 0.014f, _r * 0.010f, sides: 5);
                        AddEllipsoid(podBot, new Vector3(_r * 0.10f, _r * 0.15f, _r * 0.10f), new Color(0.46f, 0.36f, 0.24f, 1.0f));
                    }

                    for (int k = 0; k < 3; k++)
                    {
                        float u = 0.35f + 0.30f * k;
                        Vector3 spPos = EvalPath(new[] { sStart, sMid, sEnd }, u);
                        Vector3 spDir = new Vector3(Mathf.Cos(sa), -0.35f, Mathf.Sin(sa)).Normalized();
                        EmitSprig(spPos, spDir, _rng.Range(0.90f, 1.25f), 0.60f + 0.25f * u, 0.75f);
                    }
                }
            }
        }
    }
}
