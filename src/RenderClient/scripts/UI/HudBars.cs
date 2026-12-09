using System;
using System.Collections.Generic;
using Godot;
using VivariumMk2.SimCore.Microclimate;

namespace VivariumMk2.RenderClient.UI;

/// <summary>
/// Top-left World & View Strip: World Menu pill (with popover), Camera preset pills, and Ecological Lens switcher.
/// </summary>
public partial class WorldLensBar : HBoxContainer
{
    public VivariumController Controller { get; set; } = null!;
    public UiRoot Ui { get; set; } = null!;

    private Button _worldBtn = null!;
    private GlassPanel _worldPopover = null!;
    private readonly List<Button> _camBtns = new();
    private readonly List<Button> _lensBtns = new();
    private int _activeCam = 1;

    public bool IsPopoverOpen => _worldPopover != null && _worldPopover.Visible;

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 8);
        MouseFilter = MouseFilterEnum.Ignore;

        // World Menu Pill
        _worldBtn = UiKit.Button("WorldMenuButton", "Cloud Forest · 0 flora ▾", TogglePopover, "Vivarium menu");
        UiKit.StylePillButton(_worldBtn, false, UiKit.Accent, 999, 13, 6);
        var worldPill = new GlassPanel(4, 3, SurfaceTier.Perimeter) { Name = "WorldPill", Corner = 999 };
        worldPill.AddChild(_worldBtn);
        AddChild(worldPill);

        // Camera Presets Pill
        var camRow = UiKit.Row();
        camRow.AddThemeConstantOverride("separation", 2);
        var camDefs = new (int Id, string Label, string Tip)[]
        {
            (1, "Island", "Island overview (F5)"),
            (2, "Creek", "Creek macro (F6)"),
            (3, "Tree", "Pilot tree close-up (F7)"),
            (4, "Rim", "Island rim & strata (F8)")
        };
        foreach (var (id, label, tip) in camDefs)
        {
            int preset = id;
            var b = UiKit.Button($"Cam_{id}", label, () => SelectCamera(preset), tip);
            _camBtns.Add(b);
            camRow.AddChild(b);
        }
        var camPill = new GlassPanel(5, 3, SurfaceTier.Perimeter) { Name = "CamPill", Corner = 999 };
        camPill.AddChild(camRow);
        AddChild(camPill);

        // Ecological Lens Switcher
        var lensRow = UiKit.Row(UiKit.Label("Lens", 11, UiKit.Muted));
        lensRow.AddThemeConstantOverride("separation", 2);
        var lensDefs = new (int Mode, string Label, Color Accent, string Tip)[]
        {
            (0, "Off", UiKit.Accent, "Disable heatmap overlay"),
            (1, "Light", UiKit.Gold, "PAR light heatmap"),
            (2, "Moist", UiKit.Water, "Soil moisture heatmap"),
            (3, "N₂", UiKit.Accent, "Dissolved nitrogen heatmap")
        };
        foreach (var (mode, label, accent, tip) in lensDefs)
        {
            int m = mode;
            var b = UiKit.Button($"Lens_{mode}", label, () => Controller.SetOverlayMode(m), tip);
            _lensBtns.Add(b);
            lensRow.AddChild(b);
        }
        var lensPill = new GlassPanel(8, 3, SurfaceTier.Perimeter) { Name = "LensPill", Corner = 999 };
        lensPill.AddChild(lensRow);
        AddChild(lensPill);

        // Popover menu (parented to UiRoot later or positioned below WorldPill)
        BuildPopover();
        RefreshCameraButtons();
        RefreshLensButtons();
    }

    private void BuildPopover()
    {
        var items = UiKit.Column();
        items.AddThemeConstantOverride("separation", 2);

        void Item(string name, string label, string shortcut, Action action, Color? col = null)
        {
            var lbl = UiKit.Label(label, 13, col ?? UiKit.Text);
            var key = UiKit.Label(shortcut, 11, UiKit.Subtle);
            var row = UiKit.Row(lbl, UiKit.Spacer(), key);
            row.MouseFilter = MouseFilterEnum.Ignore;
            var btn = new Button
            {
                Name = name,
                FocusMode = FocusModeEnum.None,
                CustomMinimumSize = new Vector2(215, 30)
            };
            UiKit.StylePillButton(btn, false, UiKit.Accent, 8, 10, 4);
            btn.AddChild(row);
            row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.KeepSize, 8);
            btn.Pressed += () => { ClosePopover(); action(); };
            items.AddChild(btn);
        }

        Item("Pop_New", "New Vivarium…", "", () => Ui.Windows.Open("NewWorld"));
        Item("Pop_Save", "Save / Load…", "Ctrl+S", () => Ui.Windows.Open("SaveLoad"));
        items.AddChild(new HSeparator());
        Item("Pop_Showroom", "Potted Flora Showroom", "F9", () => Controller.ToggleShowroom(), UiKit.AccentSoft);
        Item("Pop_MapDesigner", "Map Designer", "F10", () => Controller.ToggleMapDesigner(), UiKit.AccentSoft);
        Item("Pop_Analytics", "Ecosystem Analytics", "T", () => Ui.SideDrawer.Toggle("Analytics"));
        items.AddChild(new HSeparator());
        Item("Pop_Settings", "Settings", "", () => Ui.Windows.Open("Settings"));
        Item("Pop_Debug", "Developer Diagnostics", "F3", () => Ui.Windows.Open("Debug"));
        Item("Pop_Help", "Controls & Help", "F1", () => Ui.Windows.Open("Help"));

        _worldPopover = new GlassPanel(6, 6, SurfaceTier.Drawer) { Name = "WorldPopover", Corner = 12, Visible = false };
        _worldPopover.AddChild(items);
        _worldPopover.TopLevel = true;
        AddChild(_worldPopover);
    }

    public void TogglePopover()
    {
        if (_worldPopover.Visible)
        {
            ClosePopover();
            return;
        }
        var rect = _worldBtn.GetGlobalRect();
        _worldPopover.Position = new Vector2(rect.Position.X - 4f, rect.End.Y + 8f);
        _worldPopover.Visible = true;
    }

    public void ClosePopover()
    {
        if (_worldPopover != null) _worldPopover.Visible = false;
    }

    public void SelectCamera(int preset)
    {
        _activeCam = preset;
        Controller.CameraRig.SetPreset(preset);
        RefreshCameraButtons();
    }

    public void RefreshCameraButtons()
    {
        for (int i = 0; i < _camBtns.Count; i++)
            UiKit.StyleSegmentedButton(_camBtns[i], (i + 1) == _activeCam, UiKit.Accent);
    }

    public void RefreshLensButtons()
    {
        if (Controller == null) return;
        int mode = Controller.OverlayMode;
        Color[] accents = { UiKit.Accent, UiKit.Gold, UiKit.Water, UiKit.Accent };
        for (int i = 0; i < _lensBtns.Count; i++)
            UiKit.StyleSegmentedButton(_lensBtns[i], i == mode, accents[i]);
    }

    public void RefreshWorldSummary()
    {
        if (Controller?.Sim == null || _worldBtn == null) return;
        var sim = Controller.Sim;
        int flora = sim.VascularPlants.Count;
        int fauna = Controller.Bridge.Curr.FaunaCount;
        _worldBtn.Text = $"{sim.ActivePreset.Name} · {flora} flora · {fauna} fauna ▾";
    }
}

/// <summary>
/// Top-center Time & Atmosphere Capsule: Day readout, Day/Night toggle, Pause, segmented speed pills, Mist.
/// </summary>
public partial class TopTimeBar : GlassPanel
{
    public VivariumController Controller { get; set; } = null!;
    public UiRoot Ui { get; set; } = null!;

    private Label _dayLabel = null!;
    private Button _dayNightBtn = null!;
    private Button _pauseBtn = null!;
    private readonly List<(float Mult, Button Btn)> _speedBtns = new();

    public TopTimeBar() : base(10, 4, SurfaceTier.Perimeter)
    {
        Corner = 999;
    }

    public override void _Ready()
    {
        base._Ready();
        _dayLabel = UiKit.Label("Day 0.0", 13, UiKit.Text);
        _dayLabel.CustomMinimumSize = new Vector2(68, 0);

        _dayNightBtn = UiKit.Button("DayNightBtn", "☀ Day", () => { Controller.ToggleDayNight(); Refresh(); }, "Toggle day / night");
        UiKit.StylePillButton(_dayNightBtn, false, UiKit.Gold, 999, 9, 3);

        _pauseBtn = UiKit.Button("PauseBtn", "⏸", () => { Controller.TogglePause(); Refresh(); }, "Pause / resume (P)");
        UiKit.StylePillButton(_pauseBtn, false, UiKit.Accent, 999, 9, 3);

        var speedRow = UiKit.Row();
        speedRow.AddThemeConstantOverride("separation", 2);
        foreach (float mult in new[] { 1f, 10f, 50f, 100f })
        {
            float m = mult;
            var b = UiKit.Button($"Speed_{m:0}x", $"{m:0}×", () => { Controller.SetSpeedMultiplier(m); Refresh(); }, $"Set speed {m:0}×");
            _speedBtns.Add((m, b));
            speedRow.AddChild(b);
        }
        var speedPill = UiKit.PillContainer();
        speedPill.AddChild(speedRow);

        var mistBtn = UiKit.Button("MistBtn", "Mist", () =>
        {
            Controller.TriggerMistEvent();
            Ui.Toast("Misted the vivarium · Humidity boosted", false);
        }, "Trigger mist event (M)");
        UiKit.StylePillButton(mistBtn, true, UiKit.Water, 999, 10, 3);

        var row = UiKit.Row(_dayLabel, _dayNightBtn, UiKit.VDivider(16), _pauseBtn, speedPill, UiKit.VDivider(16), mistBtn);
        row.AddThemeConstantOverride("separation", 6);
        AddChild(row);
        Refresh();
    }

    public void Refresh()
    {
        if (Controller?.Sim == null || _dayLabel == null) return;
        var sim = Controller.Sim;
        _dayLabel.Text = $"Day {sim.SimulatedDays:0.0}";
        _dayNightBtn.Text = sim.IsDaylight ? "☀ Day" : "☾ Night";
        _dayNightBtn.AddThemeColorOverride("font_color", sim.IsDaylight ? UiKit.Gold : new Color(0.65f, 0.80f, 1.0f));
        _pauseBtn.Text = Controller.Paused ? "▶" : "⏸";
        UiKit.StylePillButton(_pauseBtn, Controller.Paused, UiKit.Gold, 999, 9, 3);

        foreach (var (m, btn) in _speedBtns)
        {
            bool active = !Controller.Paused && MathF.Abs(Controller.SpeedMultiplier - m) < 0.25f;
            UiKit.StyleSegmentedButton(btn, active, UiKit.Accent);
        }
    }
}

/// <summary>
/// Bottom-center Caretaker Tool Dock + Contextual Options Bar (live sliders, sub-mode pills, species chip).
/// </summary>
public partial class ToolDock : VBoxContainer
{
    public VivariumController Controller { get; set; } = null!;
    public UiRoot Ui { get; set; } = null!;

    private GlassPanel _optionsPanel = null!;
    private Label _optLabel = null!;
    private HSlider _optSlider = null!;
    private Label _optValue = null!;
    private HBoxContainer _optExtra = null!;
    private bool _syncingSlider;

    private readonly Dictionary<string, Button> _dockBtns = new();

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 8);
        Alignment = AlignmentMode.End;
        MouseFilter = MouseFilterEnum.Ignore;

        // Contextual Tool Options Bar
        _optLabel = UiKit.Label("Brush Radius", 12, UiKit.Muted);
        _optSlider = UiKit.Slider("ToolOptionSlider", 0.2, 1.8, 0.05, 0.5, OnSliderChanged, 130f);
        _optValue = UiKit.Label("0.50 m", 12, UiKit.Text);
        _optValue.CustomMinimumSize = new Vector2(48, 0);
        _optExtra = UiKit.Row();
        _optExtra.AddThemeConstantOverride("separation", 4);

        var optRow = UiKit.Row(_optLabel, _optSlider, _optValue, _optExtra);
        optRow.AddThemeConstantOverride("separation", 8);
        _optionsPanel = new GlassPanel(14, 5, SurfaceTier.Perimeter) { Name = "ToolOptionsBar", Corner = 999, Visible = false };
        _optionsPanel.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        _optionsPanel.AddChild(optRow);
        AddChild(_optionsPanel);

        // Primary Tool Dock
        var dockRow = UiKit.Row();
        dockRow.AddThemeConstantOverride("separation", 4);

        void AddDockBtn(string key, string label, string tip, Action onPress)
        {
            var b = UiKit.Button("Dock_" + key, label, onPress, tip);
            _dockBtns[key] = b;
            dockRow.AddChild(b);
        }

        AddDockBtn("inspect", "Inspect", "Inspect organism or terrain (1)", () => Controller.SetTool(CaretakerToolKind.Inspect));
        dockRow.AddChild(UiKit.VDivider(20));
        AddDockBtn("flora", "Plant Flora", "Introduce flora (6)", () =>
        {
            Controller.SetTool(CaretakerToolKind.IntroduceFlora);
            Ui.SideDrawer.Open("Species", "flora");
        });
        AddDockBtn("fauna", "Add Fauna", "Introduce fauna (7)", () =>
        {
            Controller.SetTool(CaretakerToolKind.IntroduceFauna);
            Ui.SideDrawer.Open("Species", "fauna");
        });
        AddDockBtn("pick", "Prune", "Pick / remove plant or moss (2)", () => Controller.SetTool(CaretakerToolKind.PickPlant));
        AddDockBtn("poke", "Poke", "Startle nearby fauna (4)", () => Controller.SetTool(CaretakerToolKind.Poke));
        dockRow.AddChild(UiKit.VDivider(20));
        AddDockBtn("terrain", "Terrain", "Sculpt terrain or dig creek (G)", () =>
        {
            if (IsTerrainTool(Controller.ActiveTool))
            {
                var next = Controller.ActiveTool switch
                {
                    CaretakerToolKind.TerrainRaise => CaretakerToolKind.TerrainLower,
                    CaretakerToolKind.TerrainLower => CaretakerToolKind.TerrainSmooth,
                    CaretakerToolKind.TerrainSmooth => CaretakerToolKind.DigCreek,
                    _ => CaretakerToolKind.TerrainRaise
                };
                Controller.SetTool(next);
            }
            else Controller.SetTool(CaretakerToolKind.TerrainRaise);
        });
        AddDockBtn("water", "Water", "Pour, drain, or place spring (H)", () =>
        {
            if (IsWaterTool(Controller.ActiveTool))
            {
                var next = Controller.ActiveTool switch
                {
                    CaretakerToolKind.PourWater => CaretakerToolKind.DrainWater,
                    CaretakerToolKind.DrainWater => CaretakerToolKind.PlaceSpring,
                    _ => CaretakerToolKind.PourWater
                };
                Controller.SetTool(next);
            }
            else Controller.SetTool(CaretakerToolKind.PourWater);
        });
        AddDockBtn("nutrients", "Nutrients", "Enrich soil nitrogen (3)", () => Controller.SetTool(CaretakerToolKind.Nutrients));
        AddDockBtn("rock", "Rock", "Place mossy boulder (5)", () => Controller.SetTool(CaretakerToolKind.PlaceRock));

        var dockPanel = new GlassPanel(8, 6, SurfaceTier.Perimeter) { Name = "PrimaryToolDock", Corner = 16 };
        dockPanel.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        dockPanel.AddChild(dockRow);
        AddChild(dockPanel);

        Refresh();
    }

    private static bool IsTerrainTool(CaretakerToolKind k) =>
        k is CaretakerToolKind.TerrainRaise or CaretakerToolKind.TerrainLower or CaretakerToolKind.TerrainSmooth or CaretakerToolKind.DigCreek;

    private static bool IsWaterTool(CaretakerToolKind k) =>
        k is CaretakerToolKind.PourWater or CaretakerToolKind.DrainWater or CaretakerToolKind.PlaceSpring;

    private void OnSliderChanged(double v)
    {
        if (_syncingSlider || Controller == null) return;
        float val = (float)v;
        var k = Controller.ActiveTool;
        if (IsTerrainTool(k)) Controller.SetSculptRadius(val);
        else if (k is CaretakerToolKind.PourWater or CaretakerToolKind.DrainWater) Controller.SetWaterRadius(val);
        else if (k == CaretakerToolKind.PlaceSpring) Controller.SetSpringFlowRate(val);
        else if (k == CaretakerToolKind.Nutrients) Controller.SetNutrientRadius(val);
        else if (k == CaretakerToolKind.PlaceRock) Controller.SetRockScale(val);
    }

    public void Refresh()
    {
        if (Controller?.Sim == null) return;
        var k = Controller.ActiveTool;

        string activeKey = k switch
        {
            CaretakerToolKind.Inspect => "inspect",
            CaretakerToolKind.IntroduceFlora => "flora",
            CaretakerToolKind.IntroduceFauna => "fauna",
            CaretakerToolKind.PickPlant => "pick",
            CaretakerToolKind.Poke => "poke",
            CaretakerToolKind.TerrainRaise or CaretakerToolKind.TerrainLower or CaretakerToolKind.TerrainSmooth or CaretakerToolKind.DigCreek => "terrain",
            CaretakerToolKind.PourWater or CaretakerToolKind.DrainWater or CaretakerToolKind.PlaceSpring => "water",
            CaretakerToolKind.Nutrients => "nutrients",
            CaretakerToolKind.PlaceRock => "rock",
            _ => "inspect"
        };

        foreach (var (key, btn) in _dockBtns)
        {
            Color accent = key switch
            {
                "fauna" => UiKit.Gold,
                "water" => UiKit.Water,
                "pick" => UiKit.Warn,
                _ => UiKit.Accent
            };
            UiKit.StylePillButton(btn, key == activeKey, accent, 10, 10, 6);
        }

        // Contextual Options Bar
        foreach (var c in _optExtra.GetChildren()) c.QueueFree();

        if (k is CaretakerToolKind.Inspect or CaretakerToolKind.PickPlant or CaretakerToolKind.Poke)
        {
            _optionsPanel.Visible = false;
            return;
        }

        _optionsPanel.Visible = true;
        _syncingSlider = true;

        if (k is CaretakerToolKind.IntroduceFlora or CaretakerToolKind.IntroduceFauna)
        {
            bool fauna = k == CaretakerToolKind.IntroduceFauna;
            _optLabel.Text = fauna ? "Introducing:" : "Planting:";
            _optSlider.Visible = false;
            _optValue.Visible = false;

            string spName = fauna
                ? (Controller.Sim.Species.Fauna.TryGetValue(Controller.SelectedFaunaId, out var fa) ? fa.DisplayName : "Pick animal")
                : (Controller.Sim.Species.Flora.TryGetValue(Controller.SelectedFloraId, out var fl) ? fl.DisplayName : "Pick plant");
            _optExtra.AddChild(UiKit.Label(spName, 12, fauna ? UiKit.Gold : UiKit.AccentSoft));
            var changeBtn = UiKit.Button("ChangeSpeciesBtn", "Change…", () => Ui.SideDrawer.Open("Species", fauna ? "fauna" : "all"));
            UiKit.StylePillButton(changeBtn, false, UiKit.Accent, 999, 9, 2);
            _optExtra.AddChild(changeBtn);
        }
        else if (IsTerrainTool(k))
        {
            _optLabel.Text = "Sculpt Radius";
            _optSlider.Visible = true;
            _optValue.Visible = true;
            _optSlider.MinValue = 0.25;
            _optSlider.MaxValue = 1.80;
            _optSlider.Step = 0.05;
            _optSlider.Value = Controller.SculptRadiusM;
            _optValue.Text = $"{Controller.SculptRadiusM:0.00} m";

            var subPill = UiKit.PillContainer();
            var subRow = UiKit.Row();
            subRow.AddThemeConstantOverride("separation", 2);
            var modes = new (CaretakerToolKind Kind, string Label)[]
            {
                (CaretakerToolKind.TerrainRaise, "Raise"),
                (CaretakerToolKind.TerrainLower, "Lower"),
                (CaretakerToolKind.TerrainSmooth, "Smooth"),
                (CaretakerToolKind.DigCreek, "Creek")
            };
            foreach (var (mk, ml) in modes)
            {
                var target = mk;
                var b = UiKit.Button("Sub_" + mk, ml, () => Controller.SetTool(target));
                UiKit.StyleSegmentedButton(b, k == mk, UiKit.Accent);
                subRow.AddChild(b);
            }
            subPill.AddChild(subRow);
            _optExtra.AddChild(subPill);
        }
        else if (IsWaterTool(k))
        {
            bool isSpring = k == CaretakerToolKind.PlaceSpring;
            _optLabel.Text = isSpring ? "Spring Flow" : "Water Radius";
            _optSlider.Visible = true;
            _optValue.Visible = true;
            _optSlider.MinValue = isSpring ? 1.0 : 0.20;
            _optSlider.MaxValue = isSpring ? 12.0 : 1.50;
            _optSlider.Step = isSpring ? 0.5 : 0.05;
            _optSlider.Value = isSpring ? Controller.SpringFlowRate : Controller.WaterRadiusM;
            _optValue.Text = isSpring ? $"{Controller.SpringFlowRate:0.0} cm/s" : $"{Controller.WaterRadiusM:0.00} m";

            var subPill = UiKit.PillContainer();
            var subRow = UiKit.Row();
            subRow.AddThemeConstantOverride("separation", 2);
            var modes = new (CaretakerToolKind Kind, string Label)[]
            {
                (CaretakerToolKind.PourWater, "Pour"),
                (CaretakerToolKind.DrainWater, "Drain"),
                (CaretakerToolKind.PlaceSpring, "Spring")
            };
            foreach (var (mk, ml) in modes)
            {
                var target = mk;
                var b = UiKit.Button("Sub_" + mk, ml, () => Controller.SetTool(target));
                UiKit.StyleSegmentedButton(b, k == mk, UiKit.Water);
                subRow.AddChild(b);
            }
            subPill.AddChild(subRow);
            _optExtra.AddChild(subPill);
        }
        else if (k == CaretakerToolKind.Nutrients)
        {
            _optLabel.Text = "Nutrient Radius";
            _optSlider.Visible = true;
            _optValue.Visible = true;
            _optSlider.MinValue = 0.20;
            _optSlider.MaxValue = 1.50;
            _optSlider.Step = 0.05;
            _optSlider.Value = Controller.NutrientRadiusM;
            _optValue.Text = $"{Controller.NutrientRadiusM:0.00} m";
        }
        else if (k == CaretakerToolKind.PlaceRock)
        {
            _optLabel.Text = "Rock Scale";
            _optSlider.Visible = true;
            _optValue.Visible = true;
            _optSlider.MinValue = 0.30;
            _optSlider.MaxValue = 2.20;
            _optSlider.Step = 0.05;
            _optSlider.Value = Controller.RockScale;
            _optValue.Text = $"×{Controller.RockScale:0.00}";

            var styles = new (RockStyleKind Style, string Label)[]
            {
                (RockStyleKind.SmoothCobble, "Cobble"),
                (RockStyleKind.VolcanicAngular, "Volcanic"),
                (RockStyleKind.FlatSlateShale, "Slate/Shale")
            };
            foreach (var (st, lbl) in styles)
            {
                var sKind = st;
                var b = UiKit.Button($"RockStyle_{st}", lbl, () => Controller.SetRockStyle(sKind));
                UiKit.StyleSegmentedButton(b, Controller.SelectedRockStyle == sKind, UiKit.Accent);
                _optExtra.AddChild(b);
            }

            var varBtn = UiKit.Button("VariantRockBtn", "Shape (V)", () => Controller.CycleRockVariant());
            UiKit.StylePillButton(varBtn, false, UiKit.AccentSoft, 999, 9, 2);
            _optExtra.AddChild(varBtn);

            var rotBtn = UiKit.Button("RotateRockBtn", "Rotate (R)", () => Controller.RotateProp());
            UiKit.StylePillButton(rotBtn, false, UiKit.Accent, 999, 9, 2);
            _optExtra.AddChild(rotBtn);
        }

        _syncingSlider = false;
    }
}

/// <summary>
/// Bottom-left minimal 2-line telemetry pill tracking the hovered terrain spot.
/// </summary>
public partial class MicroProbe : GlassPanel
{
    public VivariumController Controller { get; set; } = null!;

    private Label _subElev = null!, _waterLbl = null!;
    private Label _parVal = null!, _moistVal = null!, _nitroVal = null!;
    private MeterBar _parBar = null!, _moistBar = null!, _nitroBar = null!;
    private HBoxContainer _suitRow = null!;
    private Label _suitLabel = null!;

    public MicroProbe() : base(12, 8, SurfaceTier.Perimeter)
    {
        Corner = 14;
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(268, 0);
    }

    public override void _Ready()
    {
        base._Ready();
        _subElev = UiKit.Label("Hover island to probe", 12, UiKit.Text);
        _waterLbl = UiKit.Label("", 12, UiKit.Water);
        var topRow = UiKit.Row(_subElev, UiKit.Spacer(), _waterLbl);

        (VBoxContainer Box, Label Val, MeterBar Bar) MiniMeter(string title, Color col)
        {
            var l = UiKit.Label(title, 11, UiKit.Muted);
            var v = UiKit.Label("—", 11, UiKit.Text);
            var b = new MeterBar(4f, col) { CustomMinimumSize = new Vector2(68, 4) };
            var box = UiKit.Column(UiKit.Row(l, UiKit.Spacer(), v), b);
            box.AddThemeConstantOverride("separation", 3);
            box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            return (box, v, b);
        }

        var mPar = MiniMeter("PAR", UiKit.Gold);
        var mMoist = MiniMeter("Moist", UiKit.Water);
        var mNitro = MiniMeter("N₂", UiKit.Accent);
        _parVal = mPar.Val; _parBar = mPar.Bar;
        _moistVal = mMoist.Val; _moistBar = mMoist.Bar;
        _nitroVal = mNitro.Val; _nitroBar = mNitro.Bar;

        var metersRow = UiKit.Row(mPar.Box, mMoist.Box, mNitro.Box);
        metersRow.AddThemeConstantOverride("separation", 10);

        _suitLabel = UiKit.Label("", 11, UiKit.AccentSoft);
        _suitRow = UiKit.Row(_suitLabel);
        _suitRow.Visible = false;

        var col = UiKit.Column(topRow, metersRow, _suitRow);
        col.AddThemeConstantOverride("separation", 6);
        AddChild(col);
    }

    public void Refresh()
    {
        if (Controller?.Sim == null || _subElev == null) return;
        var sim = Controller.Sim;
        var hit = Controller.HoverHit.IsHit ? Controller.HoverHit : Controller.SelectedHit;
        if (!hit.IsHit || !sim.Microclimate.Hex.ContainsSim(hit.SimPosCm.X, hit.SimPosCm.Z, 0f))
        {
            Modulate = new Color(1, 1, 1, 0.40f);
            _subElev.Text = "Point at island to probe";
            _waterLbl.Text = "";
            _parVal.Text = _moistVal.Text = _nitroVal.Text = "—";
            _parBar.Value = _moistBar.Value = _nitroBar.Value = 0f;
            _suitRow.Visible = false;
            return;
        }

        Modulate = Colors.White;
        var p = hit.SimPosCm;
        int x = Math.Clamp((int)(p.X / sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
        int z = Math.Clamp((int)(p.Z / sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
        int idx = z * MicroclimateGrid.Nx + x;

        string sub = sim.Microclimate.GetSubstrateNameAt(p.X, p.Z);
        float par = sim.Microclimate.SamplePar(p);
        float moist = sim.Hydrology.CapillaryMoisture[idx];
        float nitro = sim.Substrate.DissolvedNitrogen[idx];
        float depth = sim.Hydrology.WaterDepthCm[idx];

        _subElev.Text = $"{sub} · {p.Y:0.0} cm";
        _waterLbl.Text = depth > 0.1f ? $"{depth:0.0} cm water" : "";

        _parVal.Text = $"{par:0.00}";
        _parBar.Value = par;
        _moistVal.Text = $"{moist:0.00}";
        _moistBar.Value = moist;
        _nitroVal.Text = $"{nitro:0.00}";
        _nitroBar.Value = nitro / 1.5f;

        if (Controller.ActiveTool == CaretakerToolKind.IntroduceFlora && Controller.HoverHit.IsHit)
        {
            _suitRow.Visible = true;
            if (Controller.HoverPreviewError == null)
            {
                _suitLabel.Text = $"Planting suitability · {Controller.HoverSuitability * 100f:0}%";
                _suitLabel.AddThemeColorOverride("font_color", UiKit.AccentSoft);
            }
            else
            {
                _suitLabel.Text = Controller.HoverPreviewError;
                _suitLabel.AddThemeColorOverride("font_color", UiKit.Warn);
            }
        }
        else
        {
            _suitRow.Visible = false;
        }
    }
}

/// <summary>
/// Dedicated Potted Flora Showroom HUD (F9) that cleanly replaces the Vivarium HUD.
/// </summary>
public partial class ShowroomHud : Control
{
    public VivariumController Controller { get; set; } = null!;

    private Label _infoLabel = null!;
    private Button _pauseBtn = null!;
    private readonly List<(float Rate, Button Btn)> _speedBtns = new();
    private readonly Dictionary<string, Button> _catBtns = new();
    private Label _pageLabel = null!;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;

        // Top-Center Showroom Bar
        var title = UiKit.Label("Potted Flora Showroom", 13, UiKit.AccentSoft);
        _infoLabel = UiKit.Label("Day 0.0", 13, UiKit.Text);
        _pauseBtn = UiKit.Button("SrPause", "⏸", () => { Controller.ShowroomPaused = !Controller.ShowroomPaused; Refresh(); });
        UiKit.StylePillButton(_pauseBtn, false, UiKit.Accent, 999, 9, 3);

        var speedPill = UiKit.PillContainer();
        var speedRow = UiKit.Row();
        speedRow.AddThemeConstantOverride("separation", 2);
        foreach (float r in new[] { 2f, 12f, 40f })
        {
            float rate = r;
            var b = UiKit.Button($"SrSpeed_{rate:0}", $"{rate:0}×", () => { Controller.ShowroomGrowthRate = rate; Refresh(); });
            _speedBtns.Add((rate, b));
            speedRow.AddChild(b);
        }
        speedPill.AddChild(speedRow);

        var replantBtn = UiKit.Button("SrReplant", "Replant", () => Controller.ShowroomReplant());
        var matureBtn = UiKit.Button("SrMature", "Jump Mature", () => Controller.ShowroomJumpMature());
        var exitBtn = UiKit.Button("SrExit", "Exit Showroom", () => Controller.ExitShowroom());
        UiKit.StylePillButton(replantBtn, false, UiKit.Accent, 999, 10, 3);
        UiKit.StylePillButton(matureBtn, false, UiKit.Accent, 999, 10, 3);
        UiKit.StylePillButton(exitBtn, true, UiKit.Warn, 999, 10, 3);

        var topBar = new GlassPanel(14, 5, SurfaceTier.Perimeter) { Name = "ShowroomTopBar", Corner = 999 };
        topBar.AddChild(UiKit.Row(title, UiKit.VDivider(16), _infoLabel, _pauseBtn, speedPill, UiKit.VDivider(16), replantBtn, matureBtn, exitBtn));
        topBar.SetAnchorsPreset(LayoutPreset.CenterTop);
        topBar.OffsetTop = 12;
        topBar.GrowHorizontal = GrowDirection.Both;
        AddChild(topBar);

        // Bottom-Center Category & Pagination Bar
        var catRow = UiKit.Row();
        catRow.AddThemeConstantOverride("separation", 4);
        foreach (var cat in new[] { "All", "Shrubs", "Forbs", "Mats", "Moss", "Aquatic", "Fungi" })
        {
            string c = cat;
            var b = UiKit.Button("SrCat_" + c, c, () => Controller.ShowroomSetCategory(c));
            _catBtns[c] = b;
            catRow.AddChild(b);
        }
        catRow.AddChild(UiKit.VDivider(18));
        var prevBtn = UiKit.Button("SrPrev", "◀", () => Controller.ShowroomPrevPage());
        _pageLabel = UiKit.Label("Page 1 / 1", 12, UiKit.Muted);
        var nextBtn = UiKit.Button("SrNext", "▶", () => Controller.ShowroomNextPage());
        var randBtn = UiKit.Button("SrRand", "Random 12", () => Controller.ShowroomRandomSelection());
        UiKit.StylePillButton(prevBtn, false, UiKit.Accent, 999, 9, 4);
        UiKit.StylePillButton(nextBtn, false, UiKit.Accent, 999, 9, 4);
        UiKit.StylePillButton(randBtn, false, UiKit.Accent, 999, 10, 4);
        catRow.AddChild(prevBtn);
        catRow.AddChild(_pageLabel);
        catRow.AddChild(nextBtn);
        catRow.AddChild(randBtn);

        var bottomBar = new GlassPanel(10, 5, SurfaceTier.Perimeter) { Name = "ShowroomBottomBar", Corner = 999 };
        bottomBar.AddChild(catRow);
        bottomBar.SetAnchorsPreset(LayoutPreset.CenterBottom);
        bottomBar.OffsetBottom = -14;
        bottomBar.GrowHorizontal = GrowDirection.Both;
        bottomBar.GrowVertical = GrowDirection.Begin;
        AddChild(bottomBar);
    }

    public void Refresh()
    {
        if (Controller == null) return;
        Visible = Controller.IsShowroomMode;
        if (!Visible) return;

        _infoLabel.Text = $"Day {Controller.ShowroomDay:0.0}";
        _pauseBtn.Text = Controller.ShowroomPaused ? "▶" : "⏸";
        UiKit.StylePillButton(_pauseBtn, Controller.ShowroomPaused, UiKit.Gold, 999, 9, 3);

        foreach (var (r, btn) in _speedBtns)
            UiKit.StyleSegmentedButton(btn, MathF.Abs(Controller.ShowroomGrowthRate - r) < 0.5f, UiKit.Accent);

        foreach (var (cat, btn) in _catBtns)
            UiKit.StyleSegmentedButton(btn, string.Equals(Controller.ShowroomCategory, cat, StringComparison.OrdinalIgnoreCase), UiKit.Accent);

        _pageLabel.Text = $"Page {Controller.ShowroomPage + 1} / {Math.Max(1, Controller.ShowroomPageCount)}";
    }
}
