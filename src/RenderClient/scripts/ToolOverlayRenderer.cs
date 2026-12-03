using Godot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// 3D tool cursor (footprint torus + validity colour), placement ghost mesh, and golden selection ring.
/// Display-only: reads world/controller state, never mutates SimCore.
/// </summary>
public partial class ToolOverlayRenderer : Node3D
{
    private MeshInstance3D _ring = null!;
    private MeshInstance3D _ghost = null!;
    private MeshInstance3D _selection = null!;
    private StandardMaterial3D _ringMat = null!;
    private StandardMaterial3D _ghostMat = null!;
    private StandardMaterial3D _selMat = null!;

    public static readonly Color Valid = new(0.25f, 0.95f, 0.45f, 0.78f);
    public static readonly Color Invalid = new(1.00f, 0.30f, 0.25f, 0.82f);

    public override void _Ready()
    {
        _ringMat = Unlit(Valid);
        _ring = new MeshInstance3D
        {
            Name = "CursorRing",
            Mesh = new TorusMesh { InnerRadius = 0.92f, OuterRadius = 1.0f, Rings = 48, RingSegments = 6 },
            MaterialOverride = _ringMat,
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_ring);

        _ghostMat = Unlit(new Color(0.6f, 1.0f, 0.7f, 0.35f));
        _ghost = new MeshInstance3D
        {
            Name = "PlacementGhost",
            MaterialOverride = _ghostMat,
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_ghost);

        _selMat = Unlit(new Color(1.0f, 0.90f, 0.30f, 0.90f));
        _selection = new MeshInstance3D
        {
            Name = "SelectionRing",
            Mesh = new TorusMesh { InnerRadius = 0.85f, OuterRadius = 1.0f, Rings = 32, RingSegments = 6 },
            MaterialOverride = _selMat,
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_selection);
    }

    private static StandardMaterial3D Unlit(Color c) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        AlbedoColor = c,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        NoDepthTest = true,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        RenderPriority = 10
    };

    public void ShowCursor(Vector3 at, float radiusM, bool valid)
    {
        _ring.Visible = true;
        _ring.GlobalPosition = at + new Vector3(0f, 0.015f, 0f);
        _ring.Scale = new Vector3(radiusM, radiusM, radiusM);
        _ringMat.AlbedoColor = valid ? Valid : Invalid;
    }

    public void HideCursor()
    {
        _ring.Visible = false;
        _ghost.Visible = false;
    }

    public void ShowGhost(Mesh mesh, Transform3D xform, bool valid)
    {
        _ghost.Mesh = mesh;
        _ghost.GlobalTransform = xform;
        _ghost.Visible = true;
        _ghostMat.AlbedoColor = valid ? new Color(0.6f, 1.0f, 0.7f, 0.35f) : new Color(1.0f, 0.48f, 0.42f, 0.40f);
    }

    public void HideGhost()
    {
        _ghost.Visible = false;
    }

    public void ShowSelection(Vector3? at, float radiusM)
    {
        _selection.Visible = at.HasValue;
        if (at.HasValue)
        {
            _selection.GlobalPosition = at.Value + new Vector3(0f, 0.01f, 0f);
            _selection.Scale = new Vector3(radiusM, radiusM, radiusM);
        }
    }
}
