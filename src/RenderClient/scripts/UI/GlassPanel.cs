using Godot;

namespace VivariumMk2.RenderClient.UI;

/// <summary>
/// PanelContainer drawn as frosted dark glass (blurred backdrop + tint + rounded rim).
/// Children are laid out inside the given padding like a normal panel.
/// </summary>
public partial class GlassPanel : PanelContainer
{
    private readonly ColorRect _glass;
    private readonly ShaderMaterial _mat;
    private static Shader? _cachedShader;

    public float Corner { get; set; } = 12f;
    public bool Circle { get; set; }

    public GlassPanel(float padH = 12f, float padV = 8f)
    {
        MouseFilter = MouseFilterEnum.Stop;
        var box = new StyleBoxEmpty
        {
            ContentMarginLeft = padH,
            ContentMarginRight = padH,
            ContentMarginTop = padV,
            ContentMarginBottom = padV
        };
        AddThemeStyleboxOverride("panel", box);

        _cachedShader ??= GD.Load<Shader>("res://assets/shaders/ui_glass.gdshader");
        _mat = new ShaderMaterial { Shader = _cachedShader };
        _glass = new ColorRect
        {
            Name = "Glass",
            Material = _mat,
            MouseFilter = MouseFilterEnum.Ignore,
            ShowBehindParent = true
        };
        AddChild(_glass, false, InternalMode.Front);
        ItemRectChanged += Sync;
    }

    public override void _Ready() => Sync();

    private void Sync()
    {
        _glass.Position = Vector2.Zero;
        _glass.Size = Size;
        _mat.SetShaderParameter("rect_size", Size);
        _mat.SetShaderParameter("corner", Corner);
        _mat.SetShaderParameter("circle", Circle ? 1.0f : 0.0f);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationSortChildren)
            CallDeferred(MethodName.Sync);
    }
}
