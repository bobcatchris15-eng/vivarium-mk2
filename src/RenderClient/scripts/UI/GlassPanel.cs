using Godot;

namespace VivariumMk2.RenderClient.UI;

public enum SurfaceTier
{
    Perimeter,
    Drawer,
    Modal
}

/// <summary>
/// PanelContainer drawn as frosted dark glass (blurred backdrop + tier tint + rounded rim).
/// Children are laid out inside the given padding like a normal panel.
/// </summary>
public partial class GlassPanel : PanelContainer
{
    private readonly ColorRect _glass;
    private readonly ShaderMaterial _mat;
    private static Shader? _cachedShader;

    private SurfaceTier _tier = SurfaceTier.Perimeter;
    private Color? _accentRim;

    public float Corner { get; set; } = 14f;
    public bool Circle { get; set; }

    public SurfaceTier Tier
    {
        get => _tier;
        set
        {
            _tier = value;
            ApplyTier();
        }
    }

    public GlassPanel(float padH = 12f, float padV = 8f, SurfaceTier tier = SurfaceTier.Perimeter)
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
        _tier = tier;
        ApplyTier();
        ItemRectChanged += Sync;
    }

    public void SetAccentRim(Color? color)
    {
        _accentRim = color;
        ApplyTier();
    }

    private void ApplyTier()
    {
        var (tint, blurLod, defaultBorder) = _tier switch
        {
            SurfaceTier.Perimeter => (new Color(0.043f, 0.063f, 0.078f, 0.56f), 3.2f, new Color(1f, 1f, 1f, 0.13f)),
            SurfaceTier.Drawer => (new Color(0.043f, 0.063f, 0.078f, 0.78f), 4.0f, new Color(1f, 1f, 1f, 0.14f)),
            _ => (new Color(0.039f, 0.059f, 0.075f, 0.88f), 4.5f, new Color(1f, 1f, 1f, 0.17f))
        };
        _mat.SetShaderParameter("tint", tint);
        _mat.SetShaderParameter("blur_lod", blurLod);
        _mat.SetShaderParameter("border_color", _accentRim ?? defaultBorder);
        _mat.SetShaderParameter("border_width", _accentRim.HasValue ? 1.4f : 1.0f);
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
