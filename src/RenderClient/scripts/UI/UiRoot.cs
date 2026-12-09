using Godot;

namespace VivariumMk2.RenderClient.UI;

/// <summary>
/// Glasshouse Observatory UI coordinator:
/// Top-left WorldLensBar, top-center TopTimeBar, bottom-center ToolDock,
/// bottom-left MicroProbe, right-hand collapsible SideDrawer, ShowroomHud,
/// ToastStack, centered Windows modals, and streamlined RadialMenu.
/// </summary>
public partial class UiRoot : Control
{
    public VivariumController Controller { get; set; } = null!;

    public WorldLensBar WorldLensBar { get; private set; } = null!;
    public TopTimeBar TopTimeBar { get; private set; } = null!;
    public ToolDock ToolDock { get; private set; } = null!;
    public MicroProbe MicroProbe { get; private set; } = null!;
    public SideDrawer SideDrawer { get; private set; } = null!;
    public ShowroomHud ShowroomHud { get; private set; } = null!;
    public MapDesignerHud MapDesignerHud { get; private set; } = null!;
    public RadialMenu Radial { get; private set; } = null!;
    public Windows Windows { get; private set; } = null!;
    public Inspector Inspector => SideDrawer.Inspector;

    private Control _vivariumHud = null!;
    private VBoxContainer _toasts = null!;
    private bool _zenHidden;
    private double _refresh;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Theme = UiKit.BuildTheme(1.0f);

        _vivariumHud = new Control { Name = "VivariumHud", MouseFilter = MouseFilterEnum.Ignore };
        _vivariumHud.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_vivariumHud);

        // Zone A: Top-Left World & View Strip
        WorldLensBar = new WorldLensBar { Name = "WorldLensBar", Controller = Controller, Ui = this };
        WorldLensBar.SetAnchorsPreset(LayoutPreset.TopLeft);
        WorldLensBar.OffsetLeft = 14;
        WorldLensBar.OffsetTop = 12;
        _vivariumHud.AddChild(WorldLensBar);

        // Zone B: Top-Center Time & Atmosphere Capsule
        TopTimeBar = new TopTimeBar { Name = "TopTimeBar", Controller = Controller, Ui = this };
        TopTimeBar.SetAnchorsPreset(LayoutPreset.CenterTop);
        TopTimeBar.OffsetTop = 12;
        TopTimeBar.GrowHorizontal = GrowDirection.Both;
        _vivariumHud.AddChild(TopTimeBar);

        // Zone D: Right-Hand Collapsible Side Drawer
        SideDrawer = new SideDrawer { Name = "SideDrawer", Controller = Controller, Ui = this };
        _vivariumHud.AddChild(SideDrawer);

        // Zone E: Bottom-Left Minimal Micro-Probe
        MicroProbe = new MicroProbe { Name = "MicroProbe", Controller = Controller };
        MicroProbe.SetAnchorsPreset(LayoutPreset.BottomLeft);
        MicroProbe.OffsetLeft = 14;
        MicroProbe.OffsetBottom = -14;
        MicroProbe.GrowVertical = GrowDirection.Begin;
        _vivariumHud.AddChild(MicroProbe);

        // Zone C: Bottom-Center Tool Dock + Contextual Options Bar
        ToolDock = new ToolDock { Name = "ToolDock", Controller = Controller, Ui = this };
        ToolDock.SetAnchorsPreset(LayoutPreset.CenterBottom);
        ToolDock.OffsetBottom = -14;
        ToolDock.GrowHorizontal = GrowDirection.Both;
        ToolDock.GrowVertical = GrowDirection.Begin;
        _vivariumHud.AddChild(ToolDock);

        // Dedicated Showroom HUD
        ShowroomHud = new ShowroomHud { Name = "ShowroomHud", Controller = Controller };
        AddChild(ShowroomHud);

        // Dedicated Map Designer HUD
        MapDesignerHud = new MapDesignerHud { Name = "MapDesignerHud", Controller = Controller };
        AddChild(MapDesignerHud);

        // Toast Stack (bottom-center above ToolDock)
        _toasts = new VBoxContainer
        {
            Name = "Toasts",
            MouseFilter = MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.End
        };
        _toasts.AddThemeConstantOverride("separation", 6);
        _toasts.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _toasts.OffsetBottom = -108;
        _toasts.GrowVertical = GrowDirection.Begin;
        _toasts.GrowHorizontal = GrowDirection.Both;
        AddChild(_toasts);

        // Centered Modals
        Windows = new Windows { Name = "Windows", Controller = Controller, Ui = this };
        AddChild(Windows);

        // Streamlined Radial Menu
        Radial = new RadialMenu { Name = "Radial", Controller = Controller, Ui = this };
        AddChild(Radial);

        // Event wiring
        Controller.CameraRig.RightClicked += pos =>
        {
            WorldLensBar.ClosePopover();
            if (!Windows.AnyOpen && !Controller.IsShowroomMode) Radial.Open(pos);
        };
        Controller.ShowroomModeChanged += _ => RefreshShowroomState();
        Controller.ShowroomStateChanged += () => ShowroomHud.Refresh();
        Controller.MapDesignerModeChanged += _ => RefreshShowroomState();
        Controller.MapDesignerStateChanged += () => MapDesignerHud.Refresh();
        Controller.OverlayModeChanged += _ => WorldLensBar.RefreshLensButtons();
        Controller.ToolChanged += _ =>
        {
            ToolDock.Refresh();
            MicroProbe.Refresh();
            MapDesignerHud.Refresh();
        };
        Controller.SelectionChanged += hit =>
        {
            Inspector.ShowHit(hit);
            if (hit.IsHit) SideDrawer.Open("Inspector");
        };
        Controller.WorldChanged += () =>
        {
            SideDrawer.OnWorldChanged();
            ToolDock.Refresh();
            WorldLensBar.RefreshWorldSummary();
            TopTimeBar.Refresh();
            Windows.OnWorldChanged();
        };

        RefreshShowroomState();
        WorldLensBar.RefreshWorldSummary();
    }

    private void RefreshShowroomState()
    {
        bool showroom = Controller.IsShowroomMode;
        bool mapDesigner = Controller.IsMapDesignerMode;
        _vivariumHud.Visible = !showroom && !mapDesigner && !_zenHidden;
        ShowroomHud.Refresh();
        MapDesignerHud.Refresh();
        if (showroom || mapDesigner)
        {
            WorldLensBar.ClosePopover();
            Radial.Close();
        }
    }

    public void ApplyScale(float scale)
    {
        if (!IsInsideTree()) return;
        GetTree().Root.ContentScaleFactor = scale;
        Theme = UiKit.BuildTheme(1.0f);
    }

    public void Toast(string message, bool isError)
    {
        if (_toasts == null) return;
        var l = UiKit.Label(message, 13, isError ? UiKit.Warn : UiKit.AccentSoft);
        var p = new GlassPanel(14, 6, SurfaceTier.Drawer) { Name = "Toast", Corner = 999, MouseFilter = MouseFilterEnum.Ignore };
        p.SetAccentRim(isError ? new Color(UiKit.Warn, 0.55f) : new Color(UiKit.Accent, 0.45f));
        p.AddChild(l);
        _toasts.AddChild(p);
        while (_toasts.GetChildCount() > 4)
        {
            var old = _toasts.GetChild(0);
            _toasts.RemoveChild(old);
            old.QueueFree();
        }
        p.Modulate = new Color(1, 1, 1, 0);
        var tw = CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(p, "modulate:a", 1.0f, 0.14);
        GetTree().CreateTimer(isError ? 3.8 : 2.2).Timeout += () =>
        {
            if (IsInstanceValid(p)) p.QueueFree();
        };
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey k || !k.Pressed || k.Echo) return;

        // Predictable Escape unwind stack
        if (k.Keycode == Key.Escape)
        {
            if (Radial.IsOpen) { Radial.Close(); GetViewport().SetInputAsHandled(); return; }
            if (WorldLensBar.IsPopoverOpen) { WorldLensBar.ClosePopover(); GetViewport().SetInputAsHandled(); return; }
            if (Windows.AnyOpen) { Windows.CloseAll(); GetViewport().SetInputAsHandled(); return; }
            if (SideDrawer.IsOpen) { SideDrawer.Close(); GetViewport().SetInputAsHandled(); return; }
            if (Controller.SelectedHit.IsHit) { Controller.ClearSelection(); GetViewport().SetInputAsHandled(); return; }
            return;
        }

        if (Controller.CameraRig.KeyboardBlocked) return;

        switch (k.Keycode)
        {
            case Key.P: Controller.TogglePause(); break;
            case Key.Comma: Controller.Slower(); break;
            case Key.Period: Controller.Faster(); break;
            case Key.M: Controller.TriggerMistEvent(); Toast("Misted the vivarium · Humidity boosted", false); break;
            case Key.F1: Windows.Toggle("Help"); break;
            case Key.F3: Windows.Toggle("Debug"); break;
            case Key.C: SideDrawer.Toggle("Species"); break;
            case Key.T: SideDrawer.Toggle("Analytics"); break;
            case Key.S when k.CtrlPressed: Windows.QuickSave(); break;
            case Key.Tab:
                _zenHidden = !_zenHidden;
                RefreshShowroomState();
                ShowroomHud.Visible = Controller.IsShowroomMode && !_zenHidden;
                break;
            default: return;
        }
        TopTimeBar.Refresh();
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        _refresh += delta;
        if (_refresh < 0.22) return;
        _refresh = 0;

        if (Controller.IsShowroomMode)
        {
            ShowroomHud.Refresh();
            return;
        }
        if (Controller.IsMapDesignerMode)
        {
            MapDesignerHud.RefreshCursorReadout();
            return;
        }

        TopTimeBar.Refresh();
        WorldLensBar.RefreshWorldSummary();
        MicroProbe.Refresh();
        SideDrawer.Refresh();
        Windows.Refresh();
    }
}
