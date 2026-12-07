using Godot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// 3D tool cursor (terrain-aligned, depth-aware shader reticle), placement ghost mesh,
/// and animated Canopy Gold selection brackets.
/// Display-only: reads world/controller state, never mutates SimCore.
/// </summary>
public partial class ToolOverlayRenderer : Node3D
{
    private MeshInstance3D _ring = null!;
    private MeshInstance3D _ghost = null!;
    private MeshInstance3D _selection = null!;
    private ShaderMaterial _ringMat = null!;
    private ShaderMaterial _selMat = null!;
    private StandardMaterial3D _ghostMat = null!;

    public static readonly Color Valid = new(0.36f, 0.78f, 0.59f, 0.92f);         // Botanical Sage
    public static readonly Color Invalid = new(0.91f, 0.47f, 0.41f, 0.92f);       // Terracotta
    public static readonly Color SelectionGold = new(0.90f, 0.71f, 0.35f, 0.95f); // Canopy Gold

    private bool _cursorTargetVisible;
    private Vector3 _cursorTargetPos;
    private Vector3 _cursorTargetNormal = Vector3.Up;
    private float _cursorTargetRadius = 0.25f;
    private bool _cursorValid = true;

    private Vector3 _cursorPos;
    private Vector3 _cursorNormal = Vector3.Up;
    private float _cursorRadius = 0.25f;
    private bool _cursorHasInit;

    private bool _selTargetVisible;
    private Vector3 _selTargetPos;
    private Vector3 _selTargetNormal = Vector3.Up;
    private float _selTargetRadius = 0.22f;

    private Vector3 _selPos;
    private Vector3 _selNormal = Vector3.Up;
    private float _selRadius = 0.22f;
    private float _selPopScale = 1.0f;
    private bool _selHasInit;

    private float _pulseTime;

    public override void _Ready()
    {
        var shader = GD.Load<Shader>("res://assets/shaders/tool_ring.gdshader");
        var quad = new PlaneMesh { Size = new Vector2(2.4f, 2.4f) };

        _ringMat = new ShaderMaterial { Shader = shader };
        _ringMat.SetShaderParameter("ring_color", Valid);
        _ringMat.SetShaderParameter("is_selection", 0.0f);
        _ringMat.SetShaderParameter("radius_m", 0.25f);

        _ring = new MeshInstance3D
        {
            Name = "CursorRing",
            Mesh = quad,
            MaterialOverride = _ringMat,
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_ring);

        _ghostMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(0.36f, 0.78f, 0.59f, 0.32f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            NoDepthTest = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RenderPriority = 10
        };
        _ghost = new MeshInstance3D
        {
            Name = "PlacementGhost",
            MaterialOverride = _ghostMat,
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_ghost);

        _selMat = new ShaderMaterial { Shader = shader };
        _selMat.SetShaderParameter("ring_color", SelectionGold);
        _selMat.SetShaderParameter("is_selection", 1.0f);
        _selMat.SetShaderParameter("radius_m", 0.22f);

        _selection = new MeshInstance3D
        {
            Name = "SelectionRing",
            Mesh = quad,
            MaterialOverride = _selMat,
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_selection);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _pulseTime += dt;
        float k = 1f - Mathf.Exp(-20f * dt);

        if (_cursorTargetVisible)
        {
            if (!_cursorHasInit)
            {
                _cursorPos = _cursorTargetPos;
                _cursorNormal = _cursorTargetNormal;
                _cursorRadius = _cursorTargetRadius;
                _cursorHasInit = true;
            }
            else
            {
                _cursorPos = _cursorPos.Lerp(_cursorTargetPos, k);
                _cursorNormal = _cursorNormal.Lerp(_cursorTargetNormal, k).Normalized();
                _cursorRadius = Mathf.Lerp(_cursorRadius, _cursorTargetRadius, k);
            }

            _ring.Visible = true;
            _ring.GlobalTransform = BuildAlignedTransform(_cursorPos, _cursorNormal, _cursorRadius);
            _ringMat.SetShaderParameter("radius_m", _cursorRadius);
            _ringMat.SetShaderParameter("ring_color", _cursorValid ? Valid : Invalid);
        }
        else
        {
            _ring.Visible = false;
            _cursorHasInit = false;
        }

        if (_selTargetVisible)
        {
            if (!_selHasInit)
            {
                _selPos = _selTargetPos;
                _selNormal = _selTargetNormal;
                _selRadius = _selTargetRadius;
                _selPopScale = 0.72f;
                _selHasInit = true;
            }
            else
            {
                _selPos = _selPos.Lerp(_selTargetPos, k);
                _selNormal = _selNormal.Lerp(_selTargetNormal, k).Normalized();
                _selRadius = Mathf.Lerp(_selRadius, _selTargetRadius, k);
            }
            _selPopScale = Mathf.Lerp(_selPopScale, 1.0f, 1f - Mathf.Exp(-14f * dt));

            float r = _selRadius * _selPopScale;
            _selection.Visible = true;
            _selection.GlobalTransform = BuildAlignedTransform(_selPos, _selNormal, r);
            _selMat.SetShaderParameter("radius_m", r);
            _selMat.SetShaderParameter("pulse_time", _pulseTime);
        }
        else
        {
            _selection.Visible = false;
            _selHasInit = false;
        }
    }

    private static Transform3D BuildAlignedTransform(Vector3 pos, Vector3 normal, float radiusM)
    {
        Vector3 up = normal.LengthSquared() > 0.001f ? normal.Normalized() : Vector3.Up;
        Vector3 refVec = Mathf.Abs(up.Dot(Vector3.Forward)) > 0.95f ? Vector3.Right : Vector3.Forward;
        Vector3 right = up.Cross(refVec).Normalized();
        Vector3 forward = right.Cross(up).Normalized();
        var basis = new Basis(right * radiusM, up, forward * radiusM);
        return new Transform3D(basis, pos + up * 0.025f);
    }

    public void ShowCursor(Vector3 at, float radiusM, bool valid, Vector3? normal = null)
    {
        _cursorTargetVisible = true;
        _cursorTargetPos = at;
        _cursorTargetRadius = Mathf.Max(0.08f, radiusM);
        _cursorValid = valid;
        _cursorTargetNormal = normal ?? Vector3.Up;
    }

    public void HideCursor()
    {
        _cursorTargetVisible = false;
        _ring.Visible = false;
        _ghost.Visible = false;
    }

    public void ShowGhost(Mesh mesh, Transform3D xform, bool valid)
    {
        _ghost.Mesh = mesh;
        _ghost.GlobalTransform = xform;
        _ghost.Visible = true;
        _ghostMat.AlbedoColor = valid
            ? new Color(0.36f, 0.78f, 0.59f, 0.32f)
            : new Color(0.91f, 0.47f, 0.41f, 0.36f);
    }

    public void HideGhost()
    {
        _ghost.Visible = false;
    }

    public void ShowSelection(Vector3? at, float radiusM, Vector3? normal = null)
    {
        if (!at.HasValue)
        {
            _selTargetVisible = false;
            _selection.Visible = false;
            _selHasInit = false;
            return;
        }

        if (!_selTargetVisible || _selTargetPos.DistanceSquaredTo(at.Value) > 0.04f)
            _selPopScale = 0.76f;

        _selTargetVisible = true;
        _selTargetPos = at.Value;
        _selTargetRadius = Mathf.Max(0.10f, radiusM);
        _selTargetNormal = normal ?? Vector3.Up;
    }
}
