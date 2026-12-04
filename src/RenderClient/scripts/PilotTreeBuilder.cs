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
/// Generates monumental old-growth corner Pilot Tree geometry for all 7 Mk 2 archetypes:
/// shared trunk/bough geometry contract with PilotTreeState, organic gnarled branches with
/// bark-surface collars, displaced burls/flutes/lenticels, recessed amber pith seams,
/// frayed copper bark ribbons, braided banyan aerial roots with splayed feet, and fibrous palm armor.
/// </summary>
public static class PilotTreeBuilder
{
    private readonly record struct Vtx(Vector3 Pos, Vector3 Nrm, Color Col, Vector2 Uv, Vector2 Uv2);

    public static PilotTreeBuildResult BuildPilotTree(
        PilotTreeState tree,
        Func<float, float, float> sampleHeightM,
        HexDomain hex,
        bool fullRound = true)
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
        private readonly (float T, float A, float RadT, float RadA, float Amp)[] _burls;

        public PilotSprigType SprigType { get; }
        public float MossAmount { get; }
        public List<PilotSprigInstance> Sprigs { get; } = new(1024);
        private readonly List<Vector3> _boughAnchors = new(24);

        public Builder(SurfaceTool st, PilotTreeState tree, Func<float, float, float> ground, HexDomain hex, bool fullRound)
        {
            _st = st;
            _tree = tree;
            _ground = ground;
            _hex = hex;
            _fullRound = fullRound;
            _rng = new DeterministicRng(tree.Seed ^ 0x50177233CAFEUL);

            var def = tree.Def;
            _r = tree.ScaledTrunkRadiusM;
            _h = tree.ScaledTrunkHeightM;
            _canopyR = tree.ScaledCanopyRadiusM;
            _origin = new Vector3(tree.AnchorM.X, tree.BaseHeightM, tree.AnchorM.Y);
            _facing = tree.FacingRad;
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
                "gutter_frond_crown_palm" => 0.48f,
                _ => 0.22f
            };

            _scars = new (float, float, float, float, float)[4];
            for (int i = 0; i < _scars.Length; i++)
            {
                _scars[i] = (
                    _rng.Range(0.12f, 0.62f),
                    _facing + _rng.Range(-1.4f, 1.4f),
                    _rng.Range(0.18f, 0.30f),
                    _rng.Range(0.035f, 0.062f),
                    _rng.Range(0.055f, 0.105f));
            }

            // Species-specific displaced organic burls / lenticel swells directly in trunk vertices (zero stuck-on ellipsoids!)
            int burlCount = def.Id switch
            {
                "chalk_knuckle_ironbough" => 18,
                "bellow_bark_anchorwood" => 22,
                _ => 6
            };
            _burls = new (float, float, float, float, float)[burlCount];
            for (int i = 0; i < burlCount; i++)
            {
                _burls[i] = (
                    _rng.Range(0.10f, 0.74f),
                    _rng.Range(0f, Mathf.Tau),
                    def.Id == "chalk_knuckle_ironbough" ? _rng.Range(0.045f, 0.085f) : _rng.Range(0.028f, 0.052f),
                    def.Id == "chalk_knuckle_ironbough" ? _rng.Range(0.24f, 0.42f) : _rng.Range(0.18f, 0.30f),
                    def.Id == "chalk_knuckle_ironbough" ? _rng.Range(0.14f, 0.24f) : _rng.Range(0.08f, 0.14f));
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
            var c = _tree.TrunkCenterM(t);
            return new Vector3(c.X, c.Y, c.Z);
        }

        private float Radius(float t) => _tree.TrunkRadiusM(t);

        private static float WrapAngle(float a)
        {
            a = (a + Mathf.Pi) % Mathf.Tau;
            if (a < 0f) a += Mathf.Tau;
            return a - Mathf.Pi;
        }

        private float BarkRelief(float a, float t, out bool isAmberSeam)
        {
            isAmberSeam = false;
            float fade = Mathf.Pow(Mathf.Max(0f, 1f - t), 1.15f);
            float drift = 0.85f * Mathf.Sin(t * 3.4f + _phase * 1.7f) + 0.32f * Mathf.Sin(t * 7.8f);
            float flute = Mathf.Pow(0.5f + 0.5f * Mathf.Cos(a * 14f + _phase + drift), 0.65f) - 0.5f;
            float fine = 0.5f + 0.5f * Mathf.Sin(a * 37f - _phase * 2.1f + t * 11.4f);
            float baseFlare = Mathf.Exp(-t * 7.5f) * (0.5f + 0.5f * Mathf.Sin(a * 5f + _phase * 2.3f));
            float relief = flute * (0.048f * fade + 0.016f) + (fine - 0.5f) * 0.012f * fade + baseFlare * 0.075f;

            string id = _tree.Def.Id;
            if (id == "gutter_frond_crown_palm")
            {
                // Ringed fibrous palm leaf-scar bands
                float ring = Mathf.Sin(t * 58f + Mathf.Sin(a * 3f + _phase) * 0.8f);
                relief = relief * 0.30f + 0.024f * ring;
            }
            else if (id == "spindle_flute_cloud_fig")
            {
                // Deep organ-pipe rainwater flutes sculpted directly into trunk geometry
                float pipeWave = Mathf.Cos(a * 11f + _phase + 0.35f * Mathf.Sin(t * 4.2f));
                relief += pipeWave * (0.115f * fade + 0.045f);
            }
            else if (id == "glass_pith_lantern_banyan")
            {
                // Deep sinuous vertical pith flutes (amber resin ribbons are emitted as separate geometry so ZERO vertex-alpha interpolation occurs!)
                float pithWave = Mathf.Cos(a * 7f + _phase + 0.65f * Mathf.Sin(t * 5.0f));
                relief += pithWave * 0.085f;
                if (pithWave < -0.78f && t > 0.08f && t < 0.78f)
                    relief -= 0.035f;
            }
            else if (id == "bellow_bark_anchorwood")
            {
                // Pronounced fluted buttress channels + spongy lenticel swells
                float buttress = Mathf.Cos(a * 6f + _phase + 0.25f * Mathf.Sin(t * 3.0f));
                relief += buttress * (0.085f * Mathf.Exp(-t * 2.2f) + 0.025f);
            }

            // Organic displaced burls / lenticel knuckles (smoothly blended normals, zero pasted eggs)
            foreach (var b in _burls)
            {
                float dt = (t - b.T) / b.RadT;
                float da = WrapAngle(a - b.A) / b.RadA;
                float d2 = dt * dt + da * da;
                if (d2 >= 1f) continue;
                float w = 1f - d2;
                float irregular = 0.85f + 0.15f * Mathf.Sin(a * 19f + t * 29f);
                relief += b.Amp * w * w * irregular;
            }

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

        private Vector3 BarkPoint(float t, float a, out bool isAmberSeam)
        {
            float rad = Radius(t) * (1f + BarkRelief(a, t, out isAmberSeam) + Callus(a, t));
            return Centre(t) + new Vector3(Mathf.Cos(a) * rad, 0f, Mathf.Sin(a) * rad);
        }

        private Vector3 BarkNormal(float t, float a, float da, float dt)
        {
            Vector3 alongT = BarkPoint(Mathf.Min(1f, t + dt), a, out _) - BarkPoint(Mathf.Max(0f, t - dt), a, out _);
            Vector3 alongA = BarkPoint(t, a + da, out _) - BarkPoint(t, a - da, out _);
            Vector3 n = alongT.Cross(alongA);
            return n.LengthSquared() > 1e-10f ? n.Normalized() : new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
        }

        private float BarkShade(float a, float t)
        {
            float band = 0.5f + 0.5f * Mathf.Sin(a * 14f + _phase + 0.85f * Mathf.Sin(t * 3.4f + _phase * 1.7f));
            float fine = 0.5f + 0.5f * Mathf.Sin(a * 37f - _phase * 2.1f + t * 11.4f);
            float weather = 0.5f + 0.5f * Mathf.Sin(t * 19f + _phase * 3.1f);
            return 0.72f + 0.22f * band + 0.08f * fine + 0.06f * weather;
        }

        public void BuildTrunk()
        {
            bool isPalm = _tree.Def.Id == "gutter_frond_crown_palm";
            bool isBranchingCrown = !isPalm && _tree.Def.Id != "copper_peel_shagbark";
            float boleTop = _tree.GetBoleTopT();
            // Branching crowns terminate in a low rounded dome tucked cleanly inside the primary scaffold fork (zero flat cap or pointy spire!)
            float trunkTopT = isBranchingCrown ? (boleTop - 0.055f) : boleTop;

            const int rows = 60;
            const int sides = 48;
            float startAngle = _fullRound ? 0f : _facing - Mathf.Pi / 3f;
            float sweep = _fullRound ? Mathf.Tau : 2f * Mathf.Pi / 3f;
            float dA = 0.08f * sweep / sides;
            float dT = 0.5f / rows;

            var rings = new Vtx[rows + 1, sides + 1];
            float minRing0Y = float.MaxValue;
            for (int i = 0; i <= rows; i++)
            {
                float t = trunkTopT * i / rows;
                for (int j = 0; j <= sides; j++)
                {
                    float a = startAngle + sweep * j / sides;
                    Vector3 p = BarkPoint(t, a, out bool isAmber);
                    Vector3 n = BarkNormal(t, a, dA, dT);
                    float sh = BarkShade(a, t);
                    float gY = _ground(p.X, p.Z);
                    if (t <= 0.14f)
                    {
                        float targetBotY = Mathf.Min(p.Y, gY - 0.16f);
                        float w = 1f - Mathf.SmoothStep(0f, 0.14f, t);
                        p.Y = Mathf.Lerp(p.Y, targetBotY, w);
                    }
                    if (i == 0 && p.Y < minRing0Y) minRing0Y = p.Y;
                    float gFrac = Mathf.Clamp((p.Y - gY) / 0.48f, 0f, 1f);
                    // All trunk bark stays strictly alpha = 1.0f (zero interpolated alpha artifacts!)
                    Color col = new(sh, sh, sh, 1.0f);
                    rings[i, j] = new Vtx(
                        p,
                        n,
                        col,
                        new Vector2(a * _r, p.Y - _origin.Y),
                        new Vector2(0f, gFrac));
                }
            }

            for (int i = 0; i < rows; i++)
            {
                for (int j = 0; j < sides; j++)
                {
                    Vector3 outN = (rings[i, j].Nrm + rings[i, j + 1].Nrm + rings[i + 1, j + 1].Nrm + rings[i + 1, j].Nrm).Normalized();
                    AddQuadFacing(rings[i, j], rings[i, j + 1], rings[i + 1, j + 1], rings[i + 1, j], outN);
                }
            }

            // Low rounded crown-fork saddle tucked inside primary scaffold split (ZERO flat cylinder cap or pointy spire!)
            Vector3 topC = isBranchingCrown
                ? Centre(trunkTopT)
                : Centre(trunkTopT) + Vector3.Up * (Radius(trunkTopT) * 0.18f);
            float topShade = isBranchingCrown ? 0.78f : 0.76f;
            Vector3 botC = new(_origin.X, minRing0Y - 0.25f, _origin.Z);
            for (int j = 0; j < sides; j++)
            {
                var t0 = rings[rows, j];
                var t1 = rings[rows, j + 1];
                var tc = new Vtx(topC, Vector3.Up, new Color(topShade, topShade, topShade, 1.0f), new Vector2(0.5f, topC.Y - _origin.Y), Vector2.One);
                AddTriFacing(tc, t0, t1, Vector3.Up);

                var b0 = rings[0, j];
                var b1 = rings[0, j + 1];
                var bc = new Vtx(botC, Vector3.Down, new Color(0.55f, 0.55f, 0.55f, 1.0f), Vector2.Zero, Vector2.Zero);
                AddTriFacing(bc, b1, b0, Vector3.Down);
            }

            // Two cutaway back planes only when not fullRound
            if (!_fullRound)
            {
                Vector3 cutN0 = new(Mathf.Cos(startAngle - Mathf.Pi * 0.5f), 0f, Mathf.Sin(startAngle - Mathf.Pi * 0.5f));
                Vector3 cutN1 = new(Mathf.Cos(startAngle + sweep + Mathf.Pi * 0.5f), 0f, Mathf.Sin(startAngle + sweep + Mathf.Pi * 0.5f));
                for (int i = 0; i < rows; i++)
                {
                    float t0 = trunkTopT * i / rows;
                    float t1 = trunkTopT * (i + 1) / rows;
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

            if (isPalm) BuildCycadArmor();
        }

        private void BuildCycadArmor()
        {
            // Fibrous overlapping leaf-scar rings wrapping 360 degrees around gutter_frond_crown_palm
            for (int row = 0; row < 22; row++)
            {
                for (int j = 0; j < 15; j++)
                {
                    float t = 0.04f + row * 0.041f;
                    float a = Mathf.Tau * (j + (row % 2) * 0.5f) / 15f + _phase + _rng.Range(-0.06f, 0.06f);
                    float delta = WrapAngle(a - _facing);
                    if (!_fullRound && Mathf.Abs(delta) > Mathf.Pi / 3f - 0.14f) continue;

                    Vector3 n = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vector3 side = new(-n.Z, 0f, n.X);
                    Vector3 c = Centre(t) + n * (Radius(t) * 0.98f);
                    float w = _r * 0.17f * _rng.Range(0.78f, 1.22f);
                    float hh = _h * 0.025f * _rng.Range(0.80f, 1.18f);
                    Vector3 tip = c + n * (_r * 0.075f) + Vector3.Up * (hh * 0.28f);
                    Vector3 top = c + Vector3.Up * hh;
                    Vector3 bot = c - Vector3.Up * hh + n * (_r * 0.02f);
                    Vector3 lft = c - side * w;
                    Vector3 rgt = c + side * w;

                    float sh = _rng.Range(0.70f, 1.12f);
                    Color colTip = new(sh, sh, sh, 1.0f);
                    Color colCrevice = new(sh * 0.55f, sh * 0.55f, sh * 0.55f, 1.0f);
                    Vtx Vt(Vector3 p, Vector3 vn, Color vc) => new(p, vn, vc, new Vector2(p.X + p.Z, p.Y), Vector2.One);
                    AddTriFacing(Vt(tip, n, colTip), Vt(top, n, colCrevice), Vt(rgt, n, colCrevice), n);
                    AddTriFacing(Vt(tip, n, colTip), Vt(rgt, n, colCrevice), Vt(bot, n, colCrevice), n);
                    AddTriFacing(Vt(tip, n, colTip), Vt(bot, n, colCrevice), Vt(lft, n, colCrevice), n);
                    AddTriFacing(Vt(tip, n, colTip), Vt(lft, n, colCrevice), Vt(top, n, colCrevice), n);
                }
            }
        }

        public void BuildRoots()
        {
            if (_tree.Def.Id == "gutter_frond_crown_palm")
            {
                // Dense fibrous adventitious palm root mound gripping soil organically (zero star-fin spikes)
                int strands = _fullRound ? 18 : 10;
                for (int r = 0; r < strands; r++)
                {
                    float a = _fullRound
                        ? (r * (Mathf.Tau / strands) + _rng.Range(-0.15f, 0.15f))
                        : (_facing + (r - (strands - 1) * 0.5f) * 0.22f);
                    float len = Mathf.Max(_r * 1.85f, 0.72f) * _rng.Range(0.75f, 1.25f);
                    var samples = new List<PilotRootSample>(9);
                    for (int k = 0; k <= 8; k++)
                    {
                        float t = k / 8f;
                        float ang = a + Mathf.Sin(t * 4.2f + r) * 0.16f;
                        var p = _tree.AnchorM + new Vec2(Mathf.Cos(ang), Mathf.Sin(ang)) * (len * t);
                        if (k >= 2 && !_hex.ContainsM(p.X, p.Y, 0.08f)) break;
                        float taper = MathF.Pow(1f - t, 0.65f);
                        float sink = t > 0.72f ? -0.045f * ((t - 0.72f) / 0.28f) : 0f;
                        samples.Add(new PilotRootSample(p, _ground(p.X, p.Y) + sink, _r * 0.22f * taper, _r * 0.24f * taper));
                    }
                    if (samples.Count >= 3)
                        EmitTerrainRootRibbon(samples, widthScale: 0.92f, heightScale: 0.78f);
                }
                return;
            }

            if (_fullRound)
            {
                // Rounded, undulating root buttresses gripping ground organically (zero sharp triangular fins)
                int nRoots = 7;
                for (int r = 0; r < nRoots; r++)
                {
                    float a = r * (Mathf.Tau / nRoots) + _rng.Range(-0.22f, 0.22f);
                    float len = Mathf.Max(_r * 2.65f, 1.05f) * _rng.Range(0.82f, 1.22f);
                    var samples = new List<PilotRootSample>(13);
                    for (int k = 0; k <= 12; k++)
                    {
                        float t = k / 12f;
                        float ang = a + Mathf.Sin(t * 3.8f + r * 1.4f) * 0.22f;
                        var p = _tree.AnchorM + new Vec2(Mathf.Cos(ang), Mathf.Sin(ang)) * (len * t);
                        if (k >= 2 && !_hex.ContainsM(p.X, p.Y, 0.08f)) break;
                        float taper = MathF.Pow(1f - t, 0.72f);
                        float sink = t > 0.72f ? -0.05f * ((t - 0.72f) / 0.28f) : 0f;
                        samples.Add(new PilotRootSample(p, _ground(p.X, p.Y) + sink, _r * 0.54f * taper, _r * 0.44f * taper));
                    }
                    if (samples.Count >= 3)
                        EmitTerrainRootRibbon(samples, widthScale: 1.0f, heightScale: 0.76f);
                }
                return;
            }

            foreach (var path in _tree.Roots)
            {
                var samples = path.Samples;
                if (samples.Count < 3) continue;
                EmitTerrainRootRibbon(samples, widthScale: 0.74f, heightScale: 0.62f);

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
            const int sides = 14;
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
                float buttressBoost = Mathf.Exp(-frac * 3.8f) * 0.22f;

                for (int j = 0; j <= sides; j++)
                {
                    float a = Mathf.Pi * j / sides;
                    float ca = Mathf.Cos(a);
                    float sa = Mathf.Sin(a);
                    // Soft rounded cross-section (power 0.82 avoids sharp triangular crest!)
                    float archProfile = Mathf.Pow(Mathf.Max(0f, sa), 0.82f);
                    Vec2 p2 = s.PosM + side * (ca * w);
                    float gY = _ground(p2.X, p2.Y);
                    float archY = gY - 0.048f + archProfile * (hh + buttressBoost + 0.048f);
                    Vector3 pos = new(p2.X, archY, p2.Y);
                    Vector3 nrm = new Vector3(side.X * ca, sa * 1.15f, side.Y * ca).Normalized();
                    float sh = (0.72f + 0.24f * Mathf.Sin(j * 0.75f + i * 0.35f + _phase)) * (0.65f + 0.35f * archProfile);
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

        private void AddBranchTube(
            IReadOnlyList<Vector3> pts,
            float rStart,
            float rEnd,
            int sides = 8,
            float rootAo = 0.45f,
            float collarExitQ = 0.12f,
            bool closeTip = true)
        {
            int nPts = pts.Count;
            if (nPts < 2) return;
            var rings = new Vtx[nPts, sides + 1];
            float arcLen = 0f;
            float branchPhase = (pts[0].X * 13.7f + pts[0].Z * 17.3f) % Mathf.Tau;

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

                // Gentle organic branch-collar flare seated at parent bark exit (ZERO bulbous downward overhang outside trunk!)
                float dq = q - collarExitQ;
                float exitFlare = collarExitQ > 0.001f ? Mathf.Exp(-(dq * dq) / 0.0055f) : 0f;
                float baseFlare = Mathf.Exp(-q * 12f);
                float collar = 1f + 0.18f * exitFlare + 0.20f * baseFlare;
                float rad = Mathf.Lerp(rStart, rEnd, Mathf.Pow(q, 0.85f)) * collar;

                // Subtle crevice AO at trunk-to-limb fork (seamless bark tone match without dark collar seam!)
                float crease = Mathf.Exp(-Mathf.Pow((q - collarExitQ * 0.65f) / 0.055f, 2f));
                float shade = Mathf.Lerp(rootAo, 0.96f, Mathf.Clamp(q * 2.8f, 0f, 1f)) * (1f - 0.08f * crease);

                for (int s = 0; s <= sides; s++)
                {
                    float ang = (float)s / sides * Mathf.Tau;
                    Vector3 dir = uAx * Mathf.Cos(ang) + vAx * Mathf.Sin(ang);
                    // Subtle organic bark fluting around limb (no sharp downward prong under trunk shoulder)
                    float ridge = 1f + 0.06f * Mathf.Sin(ang * 3f + arcLen * 6f + branchPhase);
                    Vector3 pos = pts[i] + dir * (rad * ridge);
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

            if (closeTip && sides >= 4)
            {
                Vector3 endTan = (pts[^1] - pts[^2]).Normalized();
                Vector3 tipApex = pts[^1] + endTan * (rEnd * 1.25f);
                var tipV = new Vtx(tipApex, endTan, new Color(0.88f, 0.88f, 0.88f, 1.0f), new Vector2(0.5f, arcLen * 0.7f + 0.05f), new Vector2(1f, 1f));
                for (int s = 0; s < sides; s++)
                    AddTriFacing(tipV, rings[nPts - 1, s], rings[nPts - 1, s + 1], endTan);
            }
        }

        private Vector3[] MakeBranchPath(Vector3 start, float angle, float length, float rise, float droop, int ptsCount = 10)
        {
            Vector3 dir = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 side = new(-dir.Z, 0f, dir.X);
            float sweep = Mathf.Sin(angle * 3.1f + _phase) * length * 0.12f;
            float gnarl = Mathf.Cos(angle * 5.3f - _phase) * length * 0.055f;
            var path = new Vector3[ptsCount];
            for (int i = 0; i < ptsCount; i++)
            {
                float q = (float)i / (ptsCount - 1);
                // Smooth initial radial acceleration so limbs rise cleanly inside upper bole before arching outward
                float rFrac = Mathf.Pow(q, 1.12f);
                float wiggle = Mathf.Sin(q * Mathf.Pi * 2.0f + angle * 2.7f) * gnarl * q;
                float yWob = Mathf.Sin(q * Mathf.Pi * 2.5f + _phase) * length * 0.025f * q;
                path[i] = start
                    + dir * (rFrac * length)
                    + side * (sweep * q * q + wiggle)
                    + Vector3.Up * (rise * q - droop * q * q + yWob);
            }
            return path;
        }

        private Vector3[] MakeGnarledSegment(Vector3 start, Vector3 end, float archUp, float swayAmp, int count = 6)
        {
            Vector3 delta = end - start;
            float len = Mathf.Max(0.01f, delta.Length());
            Vector3 dir = delta / len;
            Vector3 side = dir.Cross(Vector3.Up);
            if (side.LengthSquared() < 1e-4f) side = Vector3.Right;
            else side = side.Normalized();
            float ph = (start.X * 11.3f + start.Z * 17.7f + end.Y * 5.1f);
            var pts = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                float q = (float)i / (count - 1);
                float hump = Mathf.Sin(q * Mathf.Pi);
                float sCurve = Mathf.Sin(q * Mathf.Pi * 2f + ph) * swayAmp * hump;
                pts[i] = start.Lerp(end, q) + Vector3.Up * (archUp * hump) + side * sCurve;
            }
            return pts;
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
                    BuildBroadleaf(isBaobab: false);
                    break;
                case "glass_pith_lantern_banyan":
                    BuildGlassPithSeams();
                    BuildBanyan();
                    break;
                case "chalk_knuckle_ironbough":
                    BuildCinnabar();
                    break;
                case "censer_pod_weeping_alder":
                    BuildWillow();
                    break;
                case "spindle_flute_cloud_fig":
                    BuildBanyan();
                    break;
                case "copper_peel_shagbark":
                    BuildCopperPeelRibbons();
                    BuildRedwood();
                    break;
                case "gutter_frond_crown_palm":
                    BuildGutterFrondCrownshaft();
                    BuildCycad();
                    break;
                default:
                    BuildBroadleaf();
                    break;
            }
        }

        private void BuildGlassPithSeams()
        {
            // Recessed narrow glossy amber-resin veins nestled strictly INSIDE the 7 deep trunk bark flutes (never protruding past silhouette!)
            Color amberCol = new(0.92f, 0.52f, 0.10f, 0.15f);
            const int flutes = 7;
            const int segs = 26;
            for (int f = 0; f < flutes; f++)
            {
                float aBase = ((f * 2f + 1f) * Mathf.Pi - _phase) / flutes;
                float tStart = 0.10f + (f % 3) * 0.04f;
                float tEnd = 0.70f - (f % 2) * 0.05f;
                var grid = new Vtx[segs + 1, 3];
                for (int s = 0; s <= segs; s++)
                {
                    float q = (float)s / segs;
                    float t = Mathf.Lerp(tStart, tEnd, q);
                    // Stay strictly inside the BarkRelief flute trough (tiny micro-meander <= 0.008 rad)
                    float meander = 0.006f * Mathf.Sin(t * 11.5f + f * 2.1f);
                    float aCenter = aBase - (0.65f * Mathf.Sin(t * 5.0f)) / flutes + meander;
                    float pinch = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(q * Mathf.Pi)), 0.85f);
                    float halfDa = (0.011f + 0.004f * Mathf.Sin(q * 13f + f * 1.7f)) * pinch;
                    float rBase = Radius(t) * (1f + BarkRelief(aCenter, t, out _) + Callus(aCenter, t));
                    for (int c = 0; c < 3; c++)
                    {
                        float cf = c - 1f; // -1, 0, +1
                        float ca = aCenter + cf * halfDa;
                        // Tuck cleanly inside bark flute walls (center sits +1.5mm in deepened groove, edges buried -10mm under bark)
                        float rOut = rBase + (c == 1 ? 0.0015f * pinch : -0.010f);
                        Vector3 n = new(Mathf.Cos(ca), 0f, Mathf.Sin(ca));
                        Vector3 pos = Centre(t) + n * rOut;
                        grid[s, c] = new Vtx(pos, n, amberCol, new Vector2(c * 0.5f, q * 4f), new Vector2(0f, 1f));
                    }
                }
                for (int s = 0; s < segs; s++)
                {
                    for (int c = 0; c < 2; c++)
                        AddQuadFacing(grid[s, c], grid[s, c + 1], grid[s + 1, c + 1], grid[s + 1, c], grid[s, c].Nrm);
                }
            }
        }

        private void BuildCopperPeelRibbons()
        {
            // Sculpted tapered, frayed, double-sided curling metallic-copper bark strips (alpha strictly 1.0f!)
            Color outerCol = new(0.76f, 0.42f, 0.24f, 1.0f);
            Color innerCol = new(0.36f, 0.18f, 0.10f, 1.0f);
            float spread = _fullRound ? Mathf.Pi : 0.82f;
            int count = _fullRound ? 34 : 20;
            for (int i = 0; i < count; i++)
            {
                float t0 = _rng.Range(0.10f, 0.78f);
                float tLen = _rng.Range(0.06f, 0.13f);
                float a = _facing + _rng.Range(-spread, spread);
                float daBase = _rng.Range(0.045f, 0.095f);
                float curlSign = _rng.NextFloat() < 0.5f ? 1f : -1f;
                const int segs = 6;
                const int arcCols = 3;
                var outerGrid = new Vtx[segs + 1, arcCols + 1];
                var innerGrid = new Vtx[segs + 1, arcCols + 1];

                for (int s = 0; s <= segs; s++)
                {
                    float q = (float)s / segs;
                    float t = Mathf.Clamp(t0 + curlSign * tLen * q, 0.04f, 0.90f);
                    float wTaper = (1f - 0.88f * q * q) * (0.82f + 0.18f * Mathf.Sin(q * 11f + i));
                    float da = daBase * wTaper;
                    float curlOut = Radius(t) * (1.012f + 0.30f * Mathf.Pow(q, 1.85f));
                    float curlTwist = 0.11f * q * q * Mathf.Sin(i * 2.3f + 0.7f);

                    for (int c = 0; c <= arcCols; c++)
                    {
                        float cf = (float)c / arcCols;
                        float ca = a + Mathf.Lerp(-da, da, cf) + curlTwist;
                        float edgeLift = (cf - 0.5f) * (cf - 0.5f) * 0.045f * q;
                        Vector3 n = new(Mathf.Cos(ca), 0.12f * q * curlSign, Mathf.Sin(ca));
                        n = n.Normalized();
                        Vector3 pos = Centre(t) + new Vector3(Mathf.Cos(ca), 0f, Mathf.Sin(ca)) * (curlOut + edgeLift);
                        float ao = Mathf.Lerp(0.50f, 1.0f, q);
                        float ia = 0.55f + 0.35f * q;
                        // Keep alpha strictly 1.0f so pilot_tree_wood.gdshader never misclassifies ribbon vertices!
                        outerGrid[s, c] = new Vtx(pos, n, new Color(outerCol.R * ao, outerCol.G * ao, outerCol.B * ao, 1.0f), new Vector2(cf, q), new Vector2(0f, 1f));
                        innerGrid[s, c] = new Vtx(pos - n * 0.004f, -n, new Color(innerCol.R * ia, innerCol.G * ia, innerCol.B * ia, 1.0f), new Vector2(cf, q), new Vector2(0f, 1f));
                    }
                }
                for (int s = 0; s < segs; s++)
                {
                    for (int c = 0; c < arcCols; c++)
                    {
                        AddQuadFacing(outerGrid[s, c], outerGrid[s, c + 1], outerGrid[s + 1, c + 1], outerGrid[s + 1, c], outerGrid[s, c].Nrm);
                        AddQuadFacing(innerGrid[s, c], innerGrid[s + 1, c], innerGrid[s + 1, c + 1], innerGrid[s, c + 1], innerGrid[s, c].Nrm);
                    }
                }
            }
        }

        private void BuildGutterFrondCrownshaft()
        {
            // Organic fibrous overlapping palm crownshaft sheathing the upper trunk (ZERO glued smooth cream egg!)
            int sheaths = 9;
            Vector3 crownBase = Centre(0.84f);
            Vector3 crownTop = Centre(0.98f);
            AddBranchTube(
                new[] { crownBase, crownBase.Lerp(crownTop, 0.5f), crownTop },
                _r * 0.88f, _r * 0.42f, sides: 12, rootAo: 0.55f, collarExitQ: 0.05f, closeTip: true);
            for (int s = 0; s < sheaths; s++)
            {
                float a = s * (Mathf.Tau / sheaths) + _phase;
                Vector3 dir = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 p0 = Centre(0.86f) + dir * (_r * 0.62f);
                Vector3 p1 = Centre(0.95f) + dir * (_r * 0.48f);
                Vector3 p2 = Centre(1.02f) + dir * (_r * 0.24f);
                AddBranchTube(new[] { p0, p1, p2 }, _r * 0.16f, _r * 0.04f, sides: 6, rootAo: 0.45f, collarExitQ: 0.10f);
            }
        }

        private void AddSculptedCenserPod(Vector3 hangTop, Vector3 podCenter, float rad, float height, int seed)
        {
            // Curved fibrous drooping pedicel + fluted perforated woody seed censer (zero smooth ellipsoid)
            Vector3 mid = hangTop.Lerp(podCenter + Vector3.Up * (height * 0.5f), 0.5f)
                + new Vector3(Mathf.Sin(seed * 1.9f) * 0.03f, 0f, Mathf.Cos(seed * 2.3f) * 0.03f);
            AddBranchTube(
                new[] { hangTop, mid, podCenter + Vector3.Up * (height * 0.48f) },
                _r * 0.018f, _r * 0.022f, sides: 6, rootAo: 0.55f, collarExitQ: 0.10f, closeTip: false);

            const int stacks = 8;
            const int slices = 12;
            var grid = new Vtx[stacks + 1, slices + 1];
            Color podCol = new(0.50f, 0.39f, 0.25f, 0.42f); // alpha < 0.50 -> organic cone/pod wood branch
            for (int i = 0; i <= stacks; i++)
            {
                float vt = (float)i / stacks;
                float phi = Mathf.Pi * vt;
                // Urn/lantern censer silhouette: cinched neck -> wide ribbed belly -> flared bottom mist-lip
                float urn = Mathf.Sin(phi) * (0.78f + 0.36f * Mathf.Sin(vt * Mathf.Pi * 1.6f));
                for (int j = 0; j <= slices; j++)
                {
                    float th = Mathf.Tau * j / slices;
                    float flute = 1f + 0.20f * Mathf.Cos(th * 6f + seed);
                    float rr = rad * Mathf.Max(0.12f, urn * flute);
                    float y = podCenter.Y + Mathf.Cos(phi) * (height * 0.55f);
                    Vector3 n = new Vector3(Mathf.Cos(th), Mathf.Cos(phi) * 0.5f, Mathf.Sin(th)).Normalized();
                    Vector3 p = new(podCenter.X + Mathf.Cos(th) * rr, y, podCenter.Z + Mathf.Sin(th) * rr);
                    float sh = 0.72f + 0.28f * (0.5f + 0.5f * Mathf.Cos(th * 6f + seed));
                    grid[i, j] = new Vtx(p, n, new Color(podCol.R * sh, podCol.G * sh, podCol.B * sh, podCol.A), new Vector2((float)j / slices, vt), Vector2.One);
                }
            }
            for (int i = 0; i < stacks; i++)
                for (int j = 0; j < slices; j++)
                    AddQuadFacing(grid[i, j], grid[i, j + 1], grid[i + 1, j + 1], grid[i + 1, j], grid[i, j].Nrm);
        }

        private float CrownAngle(int index, float arcFraction)
        {
            if (_fullRound)
                return _facing + ((index * 2.3999632f) % Mathf.Tau);
            float half = Mathf.Pi / 3f * arcFraction;
            float golden = (index * 0.6180339887f) % 1f;
            return _facing - half + golden * (2f * half);
        }

        private void BuildCycad()
        {
            for (int tier = 0; tier < 3; tier++)
            {
                int fronds = 12;
                for (int f = 0; f < fronds; f++)
                {
                    float a = _phase + Mathf.Tau * (f + tier * 0.37f) / fronds + _rng.Range(-0.08f, 0.08f);
                    if (!_fullRound && Mathf.Abs(WrapAngle(a - _facing)) > Mathf.Pi * 0.42f) continue;
                    float len = _canopyR * _rng.Range(0.76f, 1.04f) * (tier == 0 ? 0.80f : 1.0f);
                    Vector3 dir = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vector3 start = Centre(0.93f - tier * 0.04f) + dir * (_r * 0.26f);
                    float rise = tier == 0 ? 0.88f : tier == 1 ? 0.58f : 0.28f;
                    float droop = tier == 0 ? 0.62f : tier == 1 ? 0.72f : 0.90f;
                    var path = MakeBranchPath(start, a, len * 0.68f, len * rise * 0.5f, len * droop * 0.5f, ptsCount: 8);
                    AddBranchTube(path, _r * 0.052f, _r * 0.012f, sides: 6, rootAo: 0.48f, collarExitQ: 0.10f);

                    for (int sp = 0; sp < 4; sp++)
                    {
                        float q = 0.22f + 0.26f * sp;
                        Vector3 p = EvalPath(path, q);
                        Vector3 sDir = (EvalPath(path, Mathf.Min(1f, q + 0.1f)) - EvalPath(path, Mathf.Max(0f, q - 0.1f))).Normalized();
                        EmitSprig(p, sDir, _rng.Range(0.85f, 1.15f), 0.65f + (2 - tier) * 0.15f, 0.80f);
                    }
                }
            }
        }

        private void BuildRedwood()
        {
            // Copper-peel shagbark: gnarled ascending crown shelves with bark-surface collars (no 90-deg dowel pegs!)
            for (int tier = 0; tier < 5; tier++)
            {
                int limbs = 5 + tier % 2;
                for (int c = 0; c < limbs; c++)
                {
                    float a = _fullRound ? CrownAngle(tier * 7 + c, 0.90f) : _facing + _rng.Range(-0.78f, 0.78f);
                    float t = 0.48f + tier * 0.105f;
                    float len = _canopyR * _rng.Range(0.76f, 1.08f) * (1f - 0.11f * tier);
                    Vector3 dir = new(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vector3 start = Centre(t) + dir * (Radius(t) * 0.22f);
                    var bPath = MakeBranchPath(start, a, len, len * 0.34f, len * 0.15f, ptsCount: 10);
                    AddBranchTube(bPath, _r * 0.145f * (1f - 0.10f * tier), _r * 0.024f, sides: 7, rootAo: 0.78f, collarExitQ: 0.06f);

                    for (int k = 0; k < 5; k++)
                    {
                        float q = 0.35f + 0.16f * k;
                        Vector3 p = EvalPath(bPath, q);
                        Vector3 bDir = (EvalPath(bPath, Mathf.Min(1f, q + 0.1f)) - EvalPath(bPath, Mathf.Max(0f, q - 0.1f))).Normalized();
                        Vector3 side = bDir.Cross(Vector3.Up).Normalized();
                        EmitSprig(p, (bDir + side * (k % 2 == 0 ? 0.38f : -0.38f)).Normalized(), _rng.Range(0.82f, 1.12f), 0.55f + 0.09f * tier, 0.75f);
                    }
                    for (int tw = 0; tw < 2; tw++)
                    {
                        Vector3 at = EvalPath(bPath, 0.45f + 0.30f * tw);
                        for (int s = -1; s <= 1; s += 2)
                        {
                            float ta = a + s * 0.65f;
                            Vector3 end = at + new Vector3(Mathf.Cos(ta), 0.14f, Mathf.Sin(ta)) * (len * 0.35f);
                            var twPath = MakeGnarledSegment(at, end, len * 0.04f, len * 0.03f, count: 6);
                            AddBranchTube(twPath, _r * 0.048f, _r * 0.012f, sides: 5, rootAo: 0.50f, collarExitQ: 0.12f);
                            EmitSprig(EvalPath(twPath, 0.52f), (end - at).Normalized(), _rng.Range(0.78f, 1.02f), 0.62f + 0.08f * tier, 0.70f);
                            EmitSprig(end, (end - at).Normalized(), _rng.Range(0.78f, 1.02f), 0.72f + 0.08f * tier, 0.85f);
                        }
                    }
                }
            }
            // Ascending gnarled leader spire crowning the redwood apex
            for (int l = 0; l < 3; l++)
            {
                float la = _facing + (l - 1) * 0.85f;
                Vector3 ld = new(Mathf.Cos(la), 0f, Mathf.Sin(la));
                Vector3 baseP = Centre(0.90f) + ld * (_r * 0.06f);
                Vector3 top = Centre(0.95f) + Vector3.Up * (_h * (l == 1 ? 0.16f : 0.11f)) + ld * _rng.Range(0.18f, 0.36f);
                var lPath = MakeGnarledSegment(baseP, top, 0.04f, 0.05f, count: 6);
                AddBranchTube(lPath, _r * 0.085f, _r * 0.014f, sides: 6, rootAo: 0.52f, collarExitQ: 0.10f);
                for (int sp = 0; sp < 4; sp++)
                    EmitSprig(EvalPath(lPath, 0.35f + 0.20f * sp), (ld * 0.45f + Vector3.Up * 0.85f).Normalized(), _rng.Range(0.72f, 0.96f), 0.85f, 0.95f);
            }
        }

        private void BuildBroadleaf(bool isBaobab = false)
        {
            _boughAnchors.Clear();
            int primaryCount = isBaobab ? 6 : 7;
            float baseT = _tree.GetBoleTopT() - 0.12f;
            for (int p = 0; p < primaryCount; p++)
            {
                float a = CrownAngle(p * 3 + 1, 0.90f) + _rng.Range(-0.10f, 0.10f);
                float len = _canopyR * (isBaobab ? _rng.Range(0.62f, 0.88f) : _rng.Range(0.76f, 1.04f));
                float rise = len * (isBaobab ? _rng.Range(0.45f, 0.68f) : _rng.Range(0.38f, 0.68f));
                float droop = len * (isBaobab ? 0.14f : 0.16f);
                float tStart = Mathf.Clamp(baseT + _rng.Range(-0.025f, 0.045f), 0.66f, _tree.GetBoleTopT() - 0.065f);
                var pPath = MakeBranchPath(Centre(tStart), a, len, rise, droop, ptsCount: 10);
                AddBranchTube(pPath, _r * (isBaobab ? 0.27f : 0.25f), _r * 0.085f, sides: 9, rootAo: 0.84f, collarExitQ: 0.06f);
                _boughAnchors.Add(EvalPath(pPath, 0.48f));
                _boughAnchors.Add(EvalPath(pPath, 0.72f));

                for (int s = 0; s < 3; s++)
                {
                    float q = 0.40f + 0.28f * s;
                    Vector3 sStart = EvalPath(pPath, q);
                    float sa = a + (s - 1) * _rng.Range(0.55f, 0.85f);
                    float sLen = len * _rng.Range(0.45f, 0.62f);
                    var sPath = MakeBranchPath(sStart, sa, sLen, sLen * _rng.Range(0.28f, 0.52f), sLen * 0.14f, ptsCount: 8);
                    AddBranchTube(sPath, _r * 0.115f, _r * 0.028f, sides: 7, rootAo: 0.72f, collarExitQ: 0.06f);

                    for (int tw = 0; tw < 3; tw++)
                    {
                        float tq = 0.35f + 0.30f * tw;
                        Vector3 tStartP = EvalPath(sPath, tq);
                        float ta = sa + (tw - 1) * _rng.Range(0.52f, 0.88f);
                        float tLen = sLen * _rng.Range(0.42f, 0.62f);
                        Vector3 tEnd = tStartP + new Vector3(Mathf.Cos(ta), _rng.Range(0.08f, 0.45f), Mathf.Sin(ta)).Normalized() * tLen;
                        var twPath = MakeGnarledSegment(tStartP, tEnd, tLen * 0.08f, tLen * 0.06f, count: 6);
                        AddBranchTube(twPath, _r * 0.038f, _r * 0.010f, sides: 5, rootAo: 0.52f, collarExitQ: 0.12f);

                        Vector3 tDir = (tEnd - tStartP).Normalized();
                        Vector3 tSide = tDir.Cross(Vector3.Up).Normalized();
                        EmitSprig(EvalPath(twPath, 0.35f), (tDir + tSide * 0.55f + Vector3.Up * 0.18f).Normalized(), _rng.Range(0.85f, 1.15f), 0.48f, 0.50f);
                        EmitSprig(EvalPath(twPath, 0.68f), (tDir - tSide * 0.55f + Vector3.Up * 0.25f).Normalized(), _rng.Range(0.85f, 1.15f), 0.68f, 0.75f);
                        EmitSprig(tEnd, (tDir + Vector3.Up * 0.32f).Normalized(), _rng.Range(0.92f, 1.24f), 0.88f, 0.92f);
                        EmitSprig(tEnd, (tDir + tSide * 0.35f + Vector3.Up * 0.55f).Normalized(), _rng.Range(0.80f, 1.05f), 0.92f, 0.96f);
                    }
                }
            }
        }

        private void BuildCinnabar()
        {
            // Chalk-Knuckle Ironbough: gnarled 6-point organic dichotomous limbs merging seamlessly out of tapered trunk apex
            void Fork(Vector3 start, float angle, float pitch, float len, float rad, int depth)
            {
                Vector3 dir = new Vector3(Mathf.Cos(angle) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Sin(angle) * Mathf.Cos(pitch)).Normalized();
                Vector3 end = start + dir * len;
                var seg = MakeGnarledSegment(start, end, len * 0.08f, len * 0.07f, count: 7);
                AddBranchTube(
                    seg,
                    rad,
                    rad * 0.62f,
                    sides: depth == 0 ? 9 : 6,
                    rootAo: depth == 0 ? 0.86f : 0.80f,
                    collarExitQ: depth == 0 ? 0.06f : 0.04f,
                    closeTip: depth >= 2);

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
                    Fork(end - dir * (rad * 0.35f), angle + s * _rng.Range(0.42f, 0.64f), Mathf.Clamp(pitch + _rng.Range(-0.10f, 0.14f), 0.18f, 0.78f),
                        len * 0.72f, rad * 0.64f, depth + 1);
                }
            }

            int arms = _fullRound ? 6 : 4;
            float baseT = _tree.GetBoleTopT() - 0.11f;
            for (int i = 0; i < arms; i++)
            {
                float a = _fullRound ? CrownAngle(i, 0.90f) : _facing + (i - 1.5f) * 0.48f;
                Fork(Centre(baseT), a, 0.50f, _canopyR * 0.48f, _r * 0.25f, 0);
            }
        }

        private void BuildBanyan()
        {
            BuildBroadleaf(isBaobab: false);

            // Braided/forked aerial prop roots with upper branch-junction collars & splayed ground buttress feet!
            int placed = 0;
            for (int d = 0; d < _boughAnchors.Count && placed < 6; d++)
            {
                Vector3 top = _boughAnchors[d];
                if (!_hex.ContainsM(top.X, top.Z, 0.32f)) continue;
                float botY = _ground(top.X, top.Z) - 0.06f;
                if (top.Y - botY < 1.2f) continue;

                // Braided twin strands descending organically from upper branch collar all the way into the soil!
                for (int strand = 0; strand < 2; strand++)
                {
                    var pts = new Vector3[9];
                    float baseR = _r * (strand == 0 ? 0.082f : 0.052f);
                    float twistDir = strand == 0 ? 1f : -1f;
                    for (int k = 0; k < 9; k++)
                    {
                        float q = k / 8f;
                        float ang = q * Mathf.Pi * 2.4f + d * 1.7f + strand * Mathf.Pi;
                        float helix = (0.036f + 0.048f * Mathf.Sin(q * Mathf.Pi)) * twistDir;
                        float driftX = Mathf.Cos(ang) * helix + 0.06f * Mathf.Sin(q * Mathf.Pi + d);
                        float driftZ = Mathf.Sin(ang) * helix;
                        // Both strands dive cleanly into ground (no floating strand == 1!)
                        pts[k] = new Vector3(top.X + driftX, Mathf.Lerp(top.Y + 0.04f, botY - 0.04f, q), top.Z + driftZ);
                    }
                    AddBranchTube(pts, baseR, baseR * 1.05f, sides: 7, rootAo: 0.62f, collarExitQ: 0.08f, closeTip: true);

                    // Gently curved soil-gripping buttress rootlets without a rigid tripod ankle bulge
                    if (strand == 0)
                    {
                        Vector3 anchorTop = new(pts[^1].X, _ground(pts[^1].X, pts[^1].Z) + 0.26f, pts[^1].Z);
                        for (int f = 0; f < 3; f++)
                        {
                            float fa = f * (Mathf.Tau / 3f) + d * 1.1f + _rng.Range(-0.28f, 0.28f);
                            float spread = _rng.Range(0.24f, 0.42f);
                            float mx = anchorTop.X + Mathf.Cos(fa) * spread * 0.42f;
                            float mz = anchorTop.Z + Mathf.Sin(fa) * spread * 0.42f;
                            float ex = anchorTop.X + Mathf.Cos(fa) * spread;
                            float ez = anchorTop.Z + Mathf.Sin(fa) * spread;
                            Vector3 fShoulder = new(anchorTop.X + Mathf.Cos(fa) * spread * 0.14f, _ground(mx, mz) + 0.14f, anchorTop.Z + Mathf.Sin(fa) * spread * 0.14f);
                            Vector3 fMid = new(mx, _ground(mx, mz) + 0.04f, mz);
                            Vector3 fEnd = new(ex, _ground(ex, ez) - 0.07f, ez);
                            AddBranchTube(new[] { anchorTop, fShoulder, fMid, fEnd }, baseR * 0.62f, baseR * 0.14f, sides: 6, rootAo: 0.62f, collarExitQ: 0.0f);
                        }
                    }
                }
                placed++;
            }
        }

        private void BuildWillow()
        {
            float baseT = _tree.GetBoleTopT() - 0.11f;
            for (int p = 0; p < 7; p++)
            {
                float a = CrownAngle(p * 4 + 2, 0.90f);
                float len = _canopyR * _rng.Range(0.76f, 1.05f);
                float archRise = len * _rng.Range(0.42f, 0.74f);
                var pPath = MakeBranchPath(Centre(baseT + _rng.Range(-0.02f, 0.035f)), a, len, archRise, len * 0.26f, ptsCount: 10);
                AddBranchTube(pPath, _r * 0.24f, _r * 0.045f, sides: 8, rootAo: 0.84f, collarExitQ: 0.06f);

                for (int s = 0; s < 5; s++)
                {
                    float q = 0.30f + 0.16f * s;
                    Vector3 sStart = EvalPath(pPath, q);
                    float sa = a + _rng.Range(-0.75f, 0.75f);
                    float sLen = len * _rng.Range(0.35f, 0.55f);
                    Vector3 sEnd = sStart + new Vector3(Mathf.Cos(sa), -0.45f, Mathf.Sin(sa)) * sLen;
                    var sPath = MakeGnarledSegment(sStart, sEnd, sLen * 0.14f, sLen * 0.06f, count: 6);
                    AddBranchTube(sPath, _r * 0.058f, _r * 0.015f, sides: 6, rootAo: 0.50f, collarExitQ: 0.12f);

                    if (_tree.Def.Id == "censer_pod_weeping_alder" && s % 2 == 1)
                    {
                        Vector3 podCenter = sEnd + Vector3.Down * _rng.Range(0.20f, 0.32f);
                        AddSculptedCenserPod(sEnd, podCenter, _r * 0.11f, _r * 0.26f, p * 17 + s);
                    }

                    for (int k = 0; k < 3; k++)
                    {
                        float u = 0.35f + 0.30f * k;
                        Vector3 spPos = EvalPath(sPath, u);
                        Vector3 spDir = new Vector3(Mathf.Cos(sa), -0.35f, Mathf.Sin(sa)).Normalized();
                        EmitSprig(spPos, spDir, _rng.Range(0.90f, 1.25f), 0.60f + 0.25f * u, 0.75f);
                    }
                }
            }
        }
    }
}
