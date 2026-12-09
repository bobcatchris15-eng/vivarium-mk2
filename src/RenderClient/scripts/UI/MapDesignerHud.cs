using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using VivariumMk2.SimCore.Microclimate;

namespace VivariumMk2.RenderClient.UI;

/// <summary>
/// Dedicated In-App Map Designer HUD (F10) for sculpting the live 3D hex island,
/// testing real-time water flow, and saving 1:1 baked heightmap presets to data/presets/*.json.
/// </summary>
public partial class MapDesignerHud : Control
{
    public VivariumController Controller { get; set; } = null!;

    private OptionButton _presetPicker = null!;
    private readonly List<string> _presetIds = new();
    private Button _undoBtn = null!;
    private Button _redoBtn = null!;
    private Button _bareBtn = null!;
    private Button _liveWaterBtn = null!;

    private readonly Dictionary<CaretakerToolKind, Button> _toolBtns = new();
    private readonly Dictionary<RockStyleKind, Button> _rockStyleBtns = new();
    private HSlider _brushSlider = null!;
    private HSlider _strengthSlider = null!;
    private HSlider _creekDepthSlider = null!;
    private HSlider _springFlowSlider = null!;
    private HSlider _waterTableSlider = null!;
    private HSlider _rockScaleSlider = null!;
    private HSlider _rockExpSlider = null!;

    private Label _brushVal = null!;
    private Label _strengthVal = null!;
    private Label _creekDepthVal = null!;
    private Label _springFlowVal = null!;
    private Label _waterTableVal = null!;
    private Label _rockScaleVal = null!;
    private Label _rockExpVal = null!;

    private LineEdit _presetIdEdit = null!;
    private LineEdit _displayNameEdit = null!;
    private Label _cursorReadout = null!;

    private bool _suppressEvents;
    private bool _wasVisible;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;

        BuildTopBar();
        BuildLeftSculptPanel();
        BuildRightSavePanel();
    }

    private void BuildTopBar()
    {
        var title = UiKit.Label("Map Designer", 13, UiKit.AccentSoft);

        _presetPicker = new OptionButton { Name = "MdPresetPicker", CustomMinimumSize = new Vector2(180, 28) };
        var loadBtn = UiKit.Button("MdLoadPreset", "Load", () =>
        {
            if (_presetIds.Count == 0) return;
            int idx = Math.Clamp(_presetPicker.Selected, 0, _presetIds.Count - 1);
            string id = _presetIds[idx];
            Controller.MapDesignerLoadPreset(id);
            SyncPresetMetaFields();
        }, "Load selected preset into designer");
        UiKit.StylePillButton(loadBtn, false, UiKit.Accent, 999, 10, 3);

        var flatBtn = UiKit.Button("MdFlat", "Flat", () => Controller.MapDesignerResetFlat(6.5f), "Reset terrain to flat 6.5 cm");
        var slopeBtn = UiKit.Button("MdSlope", "Gentle Slope", () => Controller.MapDesignerResetGentleSlope(), "Reset terrain to gentle natural slope");
        var smoothAllBtn = UiKit.Button("MdSmoothAll", "Smooth All", () => Controller.MapDesignerSmoothAll(), "Soften entire terrain");
        UiKit.StylePillButton(flatBtn, false, UiKit.Accent, 999, 9, 3);
        UiKit.StylePillButton(slopeBtn, false, UiKit.Accent, 999, 9, 3);
        UiKit.StylePillButton(smoothAllBtn, false, UiKit.Accent, 999, 9, 3);

        _undoBtn = UiKit.Button("MdUndo", "Undo", () => Controller.MapDesignerUndo(), "Undo last sculpt/spring edit (Ctrl+Z)");
        _redoBtn = UiKit.Button("MdRedo", "Redo", () => Controller.MapDesignerRedo(), "Redo sculpt/spring edit (Ctrl+Y)");
        UiKit.StylePillButton(_undoBtn, false, UiKit.Accent, 999, 9, 3);
        UiKit.StylePillButton(_redoBtn, false, UiKit.Accent, 999, 9, 3);

        var topViewBtn = UiKit.Button("MdTopView", "Top View", () => Controller.CameraRig.SetMapDesignerTopView(), "Snap camera to top-down editing view");
        _bareBtn = UiKit.Button("MdBare", "Bare Terrain", () => Controller.SetMapDesignerBareTerrain(!Controller.MapDesignerBareTerrain), "Hide/show flora, props & pilot tree");
        _liveWaterBtn = UiKit.Button("MdLiveWater", "Live Water", () => Controller.SetMapDesignerLiveWater(!Controller.MapDesignerLiveWater), "Simulate water flow while sculpting");
        var resetWaterBtn = UiKit.Button("MdResetWater", "Reset Water", () => Controller.MapDesignerResetWater(), "Re-seed water table and prewarm springs");
        var reseedBtn = UiKit.Button("MdReseedFlora", "Re-seed Flora", () => Controller.MapDesignerReseedPropsAndFlora(), "Re-place rocks/props and propagate condition-aware flora onto sculpted terrain");
        var exitBtn = UiKit.Button("MdExit", "Exit", () => Controller.ExitMapDesigner(), "Exit Map Designer (F10)");

        UiKit.StylePillButton(topViewBtn, false, UiKit.Accent, 999, 9, 3);
        UiKit.StylePillButton(resetWaterBtn, false, UiKit.Water, 999, 9, 3);
        UiKit.StylePillButton(reseedBtn, false, UiKit.AccentSoft, 999, 9, 3);
        UiKit.StylePillButton(exitBtn, true, UiKit.Warn, 999, 10, 3);

        var bar = new GlassPanel(12, 5, SurfaceTier.Perimeter) { Name = "MdTopBar", Corner = 999 };
        bar.AddChild(UiKit.Row(
            title, UiKit.VDivider(16),
            _presetPicker, loadBtn, UiKit.VDivider(16),
            flatBtn, slopeBtn, smoothAllBtn, UiKit.VDivider(16),
            _undoBtn, _redoBtn, UiKit.VDivider(16),
            topViewBtn, _bareBtn, _liveWaterBtn, resetWaterBtn, reseedBtn, UiKit.VDivider(16),
            exitBtn));
        bar.SetAnchorsPreset(LayoutPreset.CenterTop);
        bar.OffsetTop = 12;
        bar.GrowHorizontal = GrowDirection.Both;
        AddChild(bar);
    }

    private void BuildLeftSculptPanel()
    {
        var col = UiKit.Column();
        col.AddThemeConstantOverride("separation", 8);
        col.AddChild(UiKit.Label("Sculpt & Hydrology", 13, UiKit.AccentSoft));

        var toolGrid = new GridContainer { Columns = 2 };
        toolGrid.AddThemeConstantOverride("h_separation", 6);
        toolGrid.AddThemeConstantOverride("v_separation", 6);

        var tools = new (CaretakerToolKind Kind, string Label)[]
        {
            (CaretakerToolKind.TerrainRaise, "Raise"),
            (CaretakerToolKind.TerrainLower, "Lower"),
            (CaretakerToolKind.TerrainSmooth, "Smooth"),
            (CaretakerToolKind.TerrainFlatten, "Flatten"),
            (CaretakerToolKind.DigCreek, "Dig Creek"),
            (CaretakerToolKind.PlaceSpring, "Spring"),
            (CaretakerToolKind.PourWater, "Pour"),
            (CaretakerToolKind.DrainWater, "Drain"),
            (CaretakerToolKind.PlaceRock, "Rock"),
        };

        foreach (var (kind, label) in tools)
        {
            var k = kind;
            var btn = UiKit.Button($"MdTool_{kind}", label, () =>
            {
                Controller.SetTool(k);
                RefreshToolButtons();
            });
            btn.CustomMinimumSize = new Vector2(104, 28);
            _toolBtns[k] = btn;
            toolGrid.AddChild(btn);
        }
        col.AddChild(toolGrid);
        col.AddChild(new HSeparator());

        (_brushSlider, _brushVal) = AddSliderRow(col, "MdBrushSize", "Brush Size", 0.25, 2.50, 0.05, 0.85,
            v => { Controller.SculptRadiusM = (float)v; return $"{v:0.00} m"; });

        (_strengthSlider, _strengthVal) = AddSliderRow(col, "MdStrength", "Strength", 0.15, 1.50, 0.05, 0.65,
            v => { Controller.MapDesignerBrushStrength = (float)v; return $"{v:0.00}x"; });

        (_creekDepthSlider, _creekDepthVal) = AddSliderRow(col, "MdCreekDepth", "Creek Depth", 0.25, 2.00, 0.05, 0.75,
            v => { Controller.MapDesignerCreekDepth = (float)v; return $"{v:0.00} cm"; });

        (_springFlowSlider, _springFlowVal) = AddSliderRow(col, "MdSpringFlow", "Spring Flow", 0.5, 16.0, 0.5, 6.5,
            v => { Controller.SpringFlowRate = (float)v; return $"{v:0.0}"; });

        (_waterTableSlider, _waterTableVal) = AddSliderRow(col, "MdWaterTable", "Water Table", 2.0, 10.0, 0.1, 4.6,
            v =>
            {
                Controller.MapDesignerSetWaterTable((float)v);
                return $"{v:0.0} cm";
            });

        var clearSpringsBtn = UiKit.Button("MdClearSprings", "Clear Springs", () => Controller.MapDesignerClearSprings(), "Remove all water springs");
        UiKit.StylePillButton(clearSpringsBtn, false, UiKit.Warn, 8, 10, 4);
        col.AddChild(clearSpringsBtn);

        col.AddChild(new HSeparator());
        col.AddChild(UiKit.Label("Rock Props", 12, UiKit.AccentSoft));
        var styleRow = UiKit.Row();
        styleRow.AddThemeConstantOverride("separation", 4);
        foreach (var (st, lbl) in new (RockStyleKind, string)[]
        {
            (RockStyleKind.SmoothCobble, "Cobble"),
            (RockStyleKind.VolcanicAngular, "Volcanic"),
            (RockStyleKind.FlatSlateShale, "Slate")
        })
        {
            var sKind = st;
            var b = UiKit.Button($"MdRockStyle_{st}", lbl, () =>
            {
                Controller.SetRockStyle(sKind);
                Controller.SetTool(CaretakerToolKind.PlaceRock);
            });
            _rockStyleBtns[sKind] = b;
            styleRow.AddChild(b);
        }
        col.AddChild(styleRow);

        (_rockScaleSlider, _rockScaleVal) = AddSliderRow(col, "MdRockScale", "Rock Scale", 0.30, 2.20, 0.05, 0.90,
            v => { Controller.SetRockScale((float)v); return $"×{v:0.00}"; });

        var shapeBtn = UiKit.Button("MdRockShape", "Shape (V)", () => Controller.CycleRockVariant());
        var rotBtn = UiKit.Button("MdRockRot", "Rotate (R)", () => Controller.RotateProp());
        var clearRocksBtn = UiKit.Button("MdClearRocks", "Clear Rocks", () => Controller.ClearUserRocks(), "Remove all placed rocks");
        UiKit.StylePillButton(shapeBtn, false, UiKit.AccentSoft, 8, 8, 3);
        UiKit.StylePillButton(rotBtn, false, UiKit.Accent, 8, 8, 3);
        UiKit.StylePillButton(clearRocksBtn, false, UiKit.Warn, 8, 8, 3);
        col.AddChild(UiKit.Row(shapeBtn, rotBtn, clearRocksBtn));

        var panel = new GlassPanel(12, 12, SurfaceTier.Drawer) { Name = "MdLeftPanel", Corner = 14 };
        panel.AddChild(col);
        panel.SetAnchorsPreset(LayoutPreset.TopLeft);
        panel.OffsetLeft = 14;
        panel.OffsetTop = 64;
        AddChild(panel);
    }

    private void BuildRightSavePanel()
    {
        var col = UiKit.Column();
        col.AddThemeConstantOverride("separation", 8);
        col.CustomMinimumSize = new Vector2(236, 0);

        col.AddChild(UiKit.Label("Save Preset", 13, UiKit.AccentSoft));

        col.AddChild(UiKit.Label("Preset ID", 11, UiKit.Muted));
        _presetIdEdit = new LineEdit { Name = "MdPresetId", PlaceholderText = "e.g. whispering_creek" };
        _presetIdEdit.FocusEntered += () => Controller.CameraRig.KeyboardBlocked = true;
        _presetIdEdit.FocusExited += () => Controller.CameraRig.KeyboardBlocked = false;
        col.AddChild(_presetIdEdit);

        col.AddChild(UiKit.Label("Display Name", 11, UiKit.Muted));
        _displayNameEdit = new LineEdit { Name = "MdDisplayName", PlaceholderText = "e.g. Whispering Creek" };
        _displayNameEdit.FocusEntered += () => Controller.CameraRig.KeyboardBlocked = true;
        _displayNameEdit.FocusExited += () => Controller.CameraRig.KeyboardBlocked = false;
        col.AddChild(_displayNameEdit);

        (_rockExpSlider, _rockExpVal) = AddSliderRow(col, "MdRockExp", "Rock Exposure", 0.0, 0.60, 0.02, 0.20,
            v => $"{v:0.00}");

        var saveBtn = UiKit.Button("MdSavePreset", "Save Preset JSON", () =>
        {
            Controller.MapDesignerSavePreset(_presetIdEdit.Text, _displayNameEdit.Text, (float)_rockExpSlider.Value);
            PopulatePresetPicker();
        }, "Write baked 64x64 heightmap & springs to data/presets/<id>.json");
        UiKit.StylePillButton(saveBtn, true, UiKit.Accent, 8, 12, 6);
        col.AddChild(saveBtn);

        col.AddChild(new HSeparator());
        _cursorReadout = UiKit.Label("Hover island to inspect height", 11, UiKit.Muted, wrap: true);
        col.AddChild(_cursorReadout);

        var panel = new GlassPanel(12, 12, SurfaceTier.Drawer) { Name = "MdRightPanel", Corner = 14 };
        panel.AddChild(col);
        panel.SetAnchorsPreset(LayoutPreset.TopRight);
        panel.OffsetRight = -14;
        panel.OffsetTop = 64;
        panel.GrowHorizontal = GrowDirection.Begin;
        AddChild(panel);
    }

    private (HSlider Slider, Label ValueLabel) AddSliderRow(
        VBoxContainer parent,
        string name,
        string title,
        double min,
        double max,
        double step,
        double initial,
        Func<double, string> onChanged)
    {
        var valLbl = UiKit.Label(onChanged(initial), 11, UiKit.Text);
        var header = UiKit.Row(UiKit.Label(title, 11, UiKit.Muted), UiKit.Spacer(), valLbl);
        var slider = UiKit.Slider(name, min, max, step, initial, v =>
        {
            if (_suppressEvents) return;
            valLbl.Text = onChanged(v);
        });
        parent.AddChild(header);
        parent.AddChild(slider);
        return (slider, valLbl);
    }

    private void PopulatePresetPicker()
    {
        if (Controller == null) return;
        _presetPicker.Clear();
        _presetIds.Clear();
        var sorted = Controller.Sim.Presets.All
            .OrderBy(p => p.PresetId == "default" ? "" : p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        int activeIdx = 0;
        for (int i = 0; i < sorted.Count; i++)
        {
            var p = sorted[i];
            _presetIds.Add(p.PresetId);
            _presetPicker.AddItem($"{p.Name} ({p.PresetId})");
            if (string.Equals(p.PresetId, Controller.Sim.ActivePreset.PresetId, StringComparison.OrdinalIgnoreCase))
                activeIdx = i;
        }
        if (_presetIds.Count > 0)
            _presetPicker.Selected = activeIdx;
    }

    private void SyncPresetMetaFields()
    {
        var active = Controller.Sim.ActivePreset;
        _presetIdEdit.Text = active.PresetId;
        _displayNameEdit.Text = active.Name;
        _suppressEvents = true;
        _rockExpSlider.Value = Math.Clamp(active.RockExposure, 0f, 0.6f);
        _rockExpVal.Text = $"{_rockExpSlider.Value:0.00}";
        _suppressEvents = false;
    }

    public void Refresh()
    {
        if (Controller == null) return;
        Visible = Controller.IsMapDesignerMode;
        if (!Visible)
        {
            _wasVisible = false;
            return;
        }

        if (!_wasVisible)
        {
            _wasVisible = true;
            PopulatePresetPicker();
            SyncPresetMetaFields();
        }

        _undoBtn.Disabled = !Controller.CanUndoMap;
        _redoBtn.Disabled = !Controller.CanRedoMap;
        UiKit.StylePillButton(_bareBtn, Controller.MapDesignerBareTerrain, UiKit.Accent, 999, 9, 3);
        UiKit.StylePillButton(_liveWaterBtn, Controller.MapDesignerLiveWater, UiKit.Water, 999, 9, 3);

        _suppressEvents = true;
        _brushSlider.Value = Controller.SculptRadiusM;
        _brushVal.Text = $"{Controller.SculptRadiusM:0.00} m";
        _strengthSlider.Value = Controller.MapDesignerBrushStrength;
        _strengthVal.Text = $"{Controller.MapDesignerBrushStrength:0.00}x";
        _creekDepthSlider.Value = Controller.MapDesignerCreekDepth;
        _creekDepthVal.Text = $"{Controller.MapDesignerCreekDepth:0.00} cm";
        _springFlowSlider.Value = Controller.SpringFlowRate;
        _springFlowVal.Text = $"{Controller.SpringFlowRate:0.0}";
        _waterTableSlider.Value = Controller.WaterTableCm;
        _waterTableVal.Text = $"{Controller.WaterTableCm:0.0} cm";
        _rockScaleSlider.Value = Controller.RockScale;
        _rockScaleVal.Text = $"×{Controller.RockScale:0.00}";
        _suppressEvents = false;

        foreach (var (st, btn) in _rockStyleBtns)
            UiKit.StyleSegmentedButton(btn, st == Controller.SelectedRockStyle, UiKit.Accent);

        RefreshToolButtons();
        RefreshCursorReadout();
    }

    private void RefreshToolButtons()
    {
        var active = Controller.ActiveTool;
        foreach (var (kind, btn) in _toolBtns)
        {
            Color acc = kind is CaretakerToolKind.PlaceSpring or CaretakerToolKind.PourWater or CaretakerToolKind.DrainWater or CaretakerToolKind.DigCreek
                ? UiKit.Water
                : UiKit.Accent;
            UiKit.StyleSegmentedButton(btn, kind == active, acc);
        }
    }

    public void RefreshCursorReadout()
    {
        if (Controller == null || !Visible) return;
        var hit = Controller.HoverHit;
        if (!hit.IsHit)
        {
            _cursorReadout.Text = "Hover island to inspect height";
            return;
        }
        int x = Math.Clamp((int)(hit.SimPosCm.X / Controller.Sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
        int z = Math.Clamp((int)(hit.SimPosCm.Z / Controller.Sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
        int idx = z * MicroclimateGrid.Nx + x;
        float h = Controller.Sim.Microclimate.TerrainHeightCm[idx];
        float w = Controller.Sim.Hydrology.WaterDepthCm[idx];
        _cursorReadout.Text = $"Pos ({hit.SimPosCm.X:0.0}, {hit.SimPosCm.Z:0.0}) cm\nBed {h:0.2} cm · Water {w:0.2} cm";
    }
}
