using System;
using System.Collections.Generic;
using Godot;

namespace VivariumMk2.RenderClient.UI;

/// <summary>
/// Frosted-glass perimeter HUD for Vivarium Mk 2: top bar, active tool chip,
/// bottom-left live environment probe, right-side inspector, toasts, modal windows, and radial wheel.
/// </summary>
public partial class UiRoot : Control
{
    public VivariumController Controller { get; set; } = null!;
    public const float TopBarHeight = 52f;

    public RadialMenu Radial { get; private set; } = null!;
    public Inspector Inspector { get; private set; } = null!;
    public Windows Windows { get; private set; } = null!;

    private Label _clock = null!, _speed = null!, _status = null!, _toolChip = null!, _toolInfo = null!;
    private Button _pause = null!, _dayNight = null!;
    private RichTextLabel _probe = null!;
    private VBoxContainer _toasts = null!;
    private double _refresh;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Theme = UiKit.BuildTheme(1.0f);

        // ---- top bar (frosted glass)
        _clock = UiKit.Label("Day 0.0", 18);
        _clock.Name = "ClockLabel";
        _pause = UiKit.Button("PauseButton", "⏸ Pause", () => { Controller.TogglePause(); RefreshClock(); }, "Pause / resume (P)");
        var slower = UiKit.Button("SlowerButton", "◀◀", () => { Controller.Slower(); RefreshClock(); }, "Slower (,)");
        _speed = UiKit.Label("1×", 16);
        _speed.Name = "SpeedLabel";
        _speed.CustomMinimumSize = new Vector2(60, 0);
        _speed.HorizontalAlignment = HorizontalAlignment.Center;
        var faster = UiKit.Button("FasterButton", "▶▶", () => { Controller.Faster(); RefreshClock(); }, "Faster (.)");
        var mistBtn = UiKit.Button("MistButton", "💧 Mist", () => { Controller.TriggerMistEvent(); Toast("Misted the vivarium", false); }, "Trigger mist event (M)");
        _dayNight = UiKit.Button("DayNightButton", "☀ Day", () => { Controller.ToggleDayNight(); RefreshClock(); }, "Toggle day / night");

        _status = UiKit.Label("", 13, UiKit.Muted);
        _status.Name = "StatusLabel";
        _status.ClipText = true;
        _status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _status.CustomMinimumSize = new Vector2(80, 0);
        _status.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;

        var menus = UiKit.Row(
            UiKit.Button("CatalogButton", "Species", () => Windows.Toggle("Catalog"), "Species catalog (C)"),
            UiKit.Button("StatsButton", "Stats", () => Windows.Toggle("Stats"), "Ecosystem statistics (T)"),
            UiKit.Button("SaveButton", "Save", () => Windows.Toggle("SaveLoad"), "Save / load (Ctrl+S)"),
            UiKit.Button("NewWorldButton", "New", () => Windows.Toggle("NewWorld"), "Create a new vivarium"),
            UiKit.Button("SettingsButton", "Settings", () => Windows.Toggle("Settings")),
            UiKit.Button("DebugButton", "Debug", () => Windows.Toggle("Debug"), "Developer overlays (F3)"),
            UiKit.Button("HelpButton", "Help", () => Windows.Toggle("Help"), "Controls (F1)"));

        foreach (var c in menus.GetChildren()) if (c is Button mb) UiKit.GlassButton(mb);
        foreach (var bt in new[] { _pause, slower, faster, mistBtn, _dayNight }) UiKit.GlassButton(bt);

        var top = UiKit.Row(_clock, _pause, slower, _speed, faster, mistBtn, _dayNight, _status, menus);
        top.AddThemeConstantOverride("separation", 8);
        var topPanel = new GlassPanel(14, 7) { Name = "TopBar", Corner = 14 };
        topPanel.AddChild(top);
        topPanel.SetAnchorsPreset(LayoutPreset.TopWide);
        topPanel.OffsetLeft = 10;
        topPanel.OffsetRight = -10;
        topPanel.OffsetTop = 8;
        AddChild(topPanel);

        // ---- active tool chip (top-left)
        _toolChip = UiKit.Label("", 14);
        _toolChip.Name = "ToolChip";
        _toolInfo = UiKit.Label("", 12, UiKit.Muted);
        _toolInfo.Name = "ToolInfo";
        var chip = new GlassPanel(12, 6) { Name = "ToolChipPanel", Corner = 12 };
        chip.AddChild(UiKit.Column(_toolChip, _toolInfo));
        chip.SetAnchorsPreset(LayoutPreset.TopLeft);
        chip.OffsetLeft = 10;
        chip.OffsetTop = TopBarHeight + 8;
        AddChild(chip);

        // ---- inspector (top-right)
        Inspector = new Inspector { Name = "Inspector", Controller = Controller };
        Inspector.SetAnchorsPreset(LayoutPreset.TopRight);
        Inspector.OffsetRight = -10;
        Inspector.OffsetTop = TopBarHeight + 8;
        Inspector.OffsetLeft = -360;
        AddChild(Inspector);

        // ---- environment probe (bottom-left)
        _probe = UiKit.Rich("ProbeText");
        _probe.CustomMinimumSize = new Vector2(310, 0);
        var probePanel = new GlassPanel(12, 8) { Name = "ProbePanel", Corner = 12 };
        probePanel.AddChild(UiKit.Column(UiKit.Label("Environment probe", 15, UiKit.Accent), _probe));
        probePanel.SetAnchorsPreset(LayoutPreset.BottomLeft);
        probePanel.OffsetLeft = 10;
        probePanel.OffsetBottom = -10;
        probePanel.GrowVertical = GrowDirection.Begin;
        AddChild(probePanel);

        // ---- toasts (bottom-center)
        _toasts = new VBoxContainer
        {
            Name = "Toasts",
            MouseFilter = MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.End
        };
        _toasts.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _toasts.OffsetBottom = -16;
        _toasts.GrowVertical = GrowDirection.Begin;
        _toasts.GrowHorizontal = GrowDirection.Both;
        AddChild(_toasts);

        Windows = new Windows { Name = "Windows", Controller = Controller, Ui = this };
        AddChild(Windows);

        Radial = new RadialMenu { Name = "Radial", Controller = Controller, Ui = this };
        AddChild(Radial);

        Controller.CameraRig.RightClicked += pos => { if (!Windows.AnyOpen) Radial.Open(pos); };
        Controller.ToolChanged += _ => RefreshToolChip();
        Controller.SelectionChanged += hit => Inspector.ShowHit(hit);
        Controller.WorldChanged += () => { Inspector.ShowHit(WorldHit.None); RefreshToolChip(); Windows.OnWorldChanged(); };

        RefreshToolChip();
        RefreshClock();
    }

    public void ApplyScale(float scale)
    {
        if (IsInsideTree())
            Theme = UiKit.BuildTheme(scale);
    }

    public void RefreshToolChip()
    {
        if (_toolChip == null || Controller?.Sim == null) return;
        var k = Controller.ActiveTool;
        string species = k switch
        {
            CaretakerToolKind.IntroduceFlora => " · " + (Controller.Sim.Species.Flora.TryGetValue(Controller.SelectedFloraId, out var fl) ? fl.DisplayName : "pick a plant"),
            CaretakerToolKind.IntroduceFauna => " · " + (Controller.Sim.Species.Fauna.TryGetValue(Controller.SelectedFaunaId, out var fa) ? fa.DisplayName : "pick an animal"),
            _ => ""
        };
        _toolChip.Text = $"{RadialMenu.GlyphOf(k)}  {RadialMenu.NameOf(k)}{species}";

        string detail = k switch
        {
            CaretakerToolKind.Nutrients => $"hold & drag · radius {Controller.NutrientRadiusM:0.00} m · [ ] resize",
            CaretakerToolKind.PlaceRock => $"scale {Controller.RockScale:0.00} · [ ] resize, R rotate",
            CaretakerToolKind.TerrainRaise or CaretakerToolKind.TerrainLower or CaretakerToolKind.TerrainSmooth => $"hold & drag · radius {Controller.SculptRadiusM:0.00} m · [ ] resize, G next",
            CaretakerToolKind.DigCreek => $"click & drag shallow creekbed · radius {Controller.SculptRadiusM:0.00} m · [ ] resize, G next",
            CaretakerToolKind.PourWater or CaretakerToolKind.DrainWater => $"hold & drag · radius {Controller.WaterRadiusM:0.00} m · [ ] resize, H next",
            CaretakerToolKind.PlaceSpring => $"click to place or remove · flow {Controller.SpringFlowRate:0.0} · [ ] adjust, H next",
            CaretakerToolKind.IntroduceFlora => Controller.HoverHit.IsHit
                ? (Controller.HoverPreviewError == null
                    ? $"suitability {Controller.HoverSuitability * 100f:0}% · click to plant"
                    : Controller.HoverPreviewError)
                : "point at the island to plant",
            CaretakerToolKind.IntroduceFauna => Controller.HoverHit.IsHit
                ? (Controller.HoverPreviewError ?? "click to introduce")
                : "point at the island to place",
            CaretakerToolKind.PickPlant => "click a plant or moss patch to remove",
            CaretakerToolKind.Poke => "click near fauna to startle them",
            _ => "click anything to inspect"
        };
        _toolInfo.Text = $"{detail}\nright-click tap for tool wheel";
        _toolInfo.AddThemeColorOverride("font_color",
            k is CaretakerToolKind.IntroduceFlora or CaretakerToolKind.IntroduceFauna && Controller.HoverHit.IsHit && Controller.HoverPreviewError != null
                ? UiKit.Warn
                : UiKit.Muted);
    }

    public void Toast(string message, bool isError)
    {
        if (_toasts == null) return;
        var l = UiKit.Label(message, 15, isError ? UiKit.Warn : UiKit.Good);
        var p = new GlassPanel(12, 6) { Name = "Toast", Corner = 10, MouseFilter = MouseFilterEnum.Ignore };
        p.AddChild(l);
        _toasts.AddChild(p);
        while (_toasts.GetChildCount() > 4)
        {
            var old = _toasts.GetChild(0);
            _toasts.RemoveChild(old);
            old.QueueFree();
        }
        GetTree().CreateTimer(isError ? 4.0 : 2.5).Timeout += () => { if (IsInstanceValid(p)) p.QueueFree(); };
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey k || !k.Pressed || k.Echo || Controller.CameraRig.KeyboardBlocked) return;
        switch (k.Keycode)
        {
            case Key.P: Controller.TogglePause(); break;
            case Key.Comma: Controller.Slower(); break;
            case Key.Period: Controller.Faster(); break;
            case Key.M: Controller.TriggerMistEvent(); Toast("Misted the vivarium", false); break;
            case Key.F1: Windows.Toggle("Help"); break;
            case Key.F3: Windows.Toggle("Debug"); break;
            case Key.C: Windows.Toggle("Catalog"); break;
            case Key.T: Windows.Toggle("Stats"); break;
            case Key.S when k.CtrlPressed: Windows.QuickSave(); break;
            case Key.Tab:
                foreach (var c in GetChildren())
                    if (c is Control ctl && ctl.Name != "Windows" && ctl.Name != "Toasts")
                        ctl.Visible = !ctl.Visible;
                break;
            default: return;
        }
        RefreshClock();
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        _refresh += delta;
        if (_refresh < 0.2) return;
        _refresh = 0;
        RefreshClock();
        RefreshToolChip();
        RefreshProbe();
        Inspector.Refresh();
        Windows.Refresh();
    }

    private void RefreshClock()
    {
        if (Controller?.Sim == null || _clock == null) return;
        var sim = Controller.Sim;
        _clock.Text = $"Day {sim.SimulatedDays:0.0}";
        _pause.Text = Controller.Paused ? "▶ Resume" : "⏸ Pause";
        _speed.Text = Controller.Paused ? "paused" : $"{Controller.SpeedMultiplier:0.#}×";
        _dayNight.Text = sim.IsDaylight ? "☀ Day" : "☾ Night";
        _status.Text = $"{sim.ActivePreset.Name} · {sim.VascularPlants.Count} plants · {Controller.Bridge.Curr.FaunaCount} fauna · {Engine.GetFramesPerSecond()} fps";
    }

    private void RefreshProbe()
    {
        if (_probe == null || Controller?.Sim == null) return;
        var sim = Controller.Sim;
        var hit = Controller.HoverHit.IsHit ? Controller.HoverHit : Controller.SelectedHit;
        if (!hit.IsHit)
        {
            _probe.Text = "[color=#9ab]Point at the island to probe it.[/color]";
            return;
        }
        var p = hit.SimPosCm;
        if (!sim.Microclimate.Hex.ContainsSim(p.X, p.Z, 0f))
        {
            _probe.Text = "[color=#9ab]Outside the island[/color]";
            return;
        }
        int x = Math.Clamp((int)(p.X / sim.Microclimate.CellXCm), 0, SimCore.Microclimate.MicroclimateGrid.Nx - 1);
        int z = Math.Clamp((int)(p.Z / sim.Microclimate.CellZCm), 0, SimCore.Microclimate.MicroclimateGrid.Nz - 1);
        int idx = z * SimCore.Microclimate.MicroclimateGrid.Nx + x;

        string sub = sim.Microclimate.GetSubstrateNameAt(p.X, p.Z);
        float par = sim.Microclimate.SamplePar(p);
        float moist = sim.Hydrology.CapillaryMoisture[idx];
        float nitro = sim.Substrate.DissolvedNitrogen[idx];
        float depth = sim.Hydrology.WaterDepthCm[idx];
        float moss = sim.Colonies.MossCoverage[idx];
        float lichen = sim.Colonies.LichenCoverage[idx];

        string suitLine = Controller.ActiveTool == CaretakerToolKind.IntroduceFlora
            ? (Controller.HoverPreviewError == null
                ? $"\n[color=#7fa]Planting suitability  {Controller.HoverSuitability * 100f:0}%  {UiKit.Bar(Controller.HoverSuitability)}[/color]"
                : $"\n[color=#f88]{Controller.HoverPreviewError}[/color]")
            : "";

        _probe.Text =
            $"Substrate [b]{sub}[/b] · Water {depth:0.0} cm (table {sim.Hydrology.WaterTableCm:0.0} cm)\n" +
            $"Light PAR  {par:0.00}  {UiKit.Bar(par)}\n" +
            $"Moisture   {moist:0.00}  {UiKit.Bar(moist)}\n" +
            $"Nitrogen   {nitro:0.00}  {UiKit.Bar(nitro / 1.5)}\n" +
            $"Moss {moss * 100f:0}% · Lichen {lichen * 100f:0}% · Elev {p.Y:0.0} cm" +
            suitLine;
    }
}
