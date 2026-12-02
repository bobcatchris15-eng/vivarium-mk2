using System;
using System.Collections.Generic;
using Godot;
using VivariumMk2.SimCore.Schema;
using VivariumMk2.SimCore.Snapshot;
using VivariumMk2.SimCore.World;

namespace VivariumMk2.RenderClient;

public enum CaretakerToolMode
{
    Inspect,
    SculptRaise,
    SculptLower,
    SculptSmooth,
    PlantFlora,
    AddFauna,
    PlaceRock
}

/// <summary>
/// Full Caretaker HUD: 19-biome preset switcher, tool palette, searchable 130-flora / 20-fauna
/// selector, save/load, time-lapse controls, and live ecological telemetry.
/// </summary>
public partial class HudInspector : CanvasLayer
{
    public event Action<float>? SpeedChanged;
    public event Action? MistRequested;
    public event Action? DayNightToggled;
    public event Action<int>? OverlayModeChanged;
    public event Action<int>? CameraPresetRequested;
    public event Action<string>? PresetSelected;
    public event Action<CaretakerToolMode>? ToolModeChanged;
    public event Action<string>? FloraSpeciesSelected;
    public event Action<string>? FaunaSpeciesSelected;
    public event Action? SaveRequested;
    public event Action? LoadRequested;
    public event Action<string>? PilotTreeSelected;
    public event Action? NewSeedRequested;

    private Label _statsLabel = null!;
    private Label _ecoLabel = null!;
    private Label _inspectLabel = null!;
    private Button _dayNightBtn = null!;
    private OptionButton _presetDropdown = null!;
    private OptionButton _pilotTreeDropdown = null!;
    private OptionButton _speciesDropdown = null!;
    private CaretakerToolMode _activeTool = CaretakerToolMode.Inspect;
    private int _overlayMode;
    private bool _isDay = true;

    private readonly List<string> _presetIds = new();
    private readonly List<string> _pilotTreeIds = new();
    private readonly List<string> _floraIds = new();
    private readonly List<string> _faunaIds = new();
    private int _selectedFloraIdx;
    private int _selectedFaunaIdx;

    public void PopulateCatalogs(IReadOnlyList<BiomePresetDef> presets, SpeciesRegistry species, IReadOnlyList<PilotTreeDef> pilotTrees, string activePilotId)
    {
        _presetIds.Clear();
        _presetDropdown.Clear();
        int defaultIdx = 0;
        for (int i = 0; i < presets.Count; i++)
        {
            var p = presets[i];
            _presetIds.Add(p.PresetId);
            _presetDropdown.AddItem($"{p.Name} ({p.PresetId})");
            if (p.PresetId == "default") defaultIdx = i;
        }
        if (_presetIds.Count > 0) _presetDropdown.Select(defaultIdx);

        _pilotTreeIds.Clear();
        _pilotTreeDropdown.Clear();
        int treeIdx = 0;
        for (int i = 0; i < pilotTrees.Count; i++)
        {
            var t = pilotTrees[i];
            _pilotTreeIds.Add(t.Id);
            _pilotTreeDropdown.AddItem($"{t.Name}");
            if (t.Id == activePilotId) treeIdx = i;
        }
        if (_pilotTreeIds.Count > 0) _pilotTreeDropdown.Select(treeIdx);

        _floraIds.Clear();
        foreach (var f in species.FloraList)
            _floraIds.Add(f.SpeciesId);

        _faunaIds.Clear();
        foreach (var fa in species.FaunaList)
            _faunaIds.Add(fa.SpeciesId);

        RefreshSpeciesDropdown(forFauna: false);
    }

    private void RefreshSpeciesDropdown(bool forFauna)
    {
        _speciesDropdown.Clear();
        if (forFauna)
        {
            foreach (var id in _faunaIds) _speciesDropdown.AddItem($"[Fauna] {id}");
            if (_faunaIds.Count > 0)
            {
                _selectedFaunaIdx = Mathf.Clamp(_selectedFaunaIdx, 0, _faunaIds.Count - 1);
                _speciesDropdown.Select(_selectedFaunaIdx);
                FaunaSpeciesSelected?.Invoke(_faunaIds[_selectedFaunaIdx]);
            }
        }
        else
        {
            foreach (var id in _floraIds) _speciesDropdown.AddItem($"[Flora] {id}");
            if (_floraIds.Count > 0)
            {
                _selectedFloraIdx = Mathf.Clamp(_selectedFloraIdx, 0, _floraIds.Count - 1);
                _speciesDropdown.Select(_selectedFloraIdx);
                FloraSpeciesSelected?.Invoke(_floraIds[_selectedFloraIdx]);
            }
        }
    }

    public override void _Ready()
    {
        var panel = new PanelContainer
        {
            OffsetLeft = 14,
            OffsetTop = 14,
            OffsetRight = 435,
            OffsetBottom = 40
        };

        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.05f, 0.07f, 0.06f, 0.80f),
            BorderColor = new Color(0.28f, 0.44f, 0.30f, 0.70f),
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
            ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 10, ContentMarginBottom = 10
        };
        panel.AddThemeStyleboxOverride("panel", style);
        AddChild(panel);

        var vbox = new VBoxContainer { CustomMinimumSize = new Vector2(395, 0) };
        panel.AddChild(vbox);

        vbox.AddChild(new Label
        {
            Text = "VIVARIUM MK 2  •  CARETAKER & ECOLOGY STUDIO",
            Modulate = new Color(0.75f, 0.92f, 0.70f)
        });

        _statsLabel = new Label { Text = "Day 0.0  |  30.0 FPS (33.3 ms)" };
        vbox.AddChild(_statsLabel);

        _ecoLabel = new Label { Text = "Initializing SimCore..." };
        vbox.AddChild(_ecoLabel);

        // Biome Preset + Seed + Pilot Tree Selector
        var presetRow = new HBoxContainer();
        vbox.AddChild(presetRow);
        presetRow.AddChild(new Label { Text = "Biome:" });
        _presetDropdown = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _presetDropdown.ItemSelected += idx =>
        {
            if (idx >= 0 && idx < _presetIds.Count) PresetSelected?.Invoke(_presetIds[(int)idx]);
        };
        presetRow.AddChild(_presetDropdown);

        var seedBtn = new Button { Text = "New Seed" };
        seedBtn.Pressed += () => NewSeedRequested?.Invoke();
        presetRow.AddChild(seedBtn);

        var treeRow = new HBoxContainer();
        vbox.AddChild(treeRow);
        treeRow.AddChild(new Label { Text = "Pilot Tree:" });
        _pilotTreeDropdown = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _pilotTreeDropdown.ItemSelected += idx =>
        {
            if (idx >= 0 && idx < _pilotTreeIds.Count) PilotTreeSelected?.Invoke(_pilotTreeIds[(int)idx]);
        };
        treeRow.AddChild(_pilotTreeDropdown);

        // Time-lapse row
        var speedRow = new HBoxContainer();
        vbox.AddChild(speedRow);
        AddSpeedBtn(speedRow, "Pause", 0f);
        AddSpeedBtn(speedRow, "1x", 1f);
        AddSpeedBtn(speedRow, "10x", 10f);
        AddSpeedBtn(speedRow, "50x", 50f);
        AddSpeedBtn(speedRow, "100x", 100f);

        // Environment & Persistence row
        var actRow = new HBoxContainer();
        vbox.AddChild(actRow);
        var mistBtn = new Button { Text = "Mist" };
        mistBtn.Pressed += () => MistRequested?.Invoke();
        actRow.AddChild(mistBtn);

        _dayNightBtn = new Button { Text = "Day" };
        _dayNightBtn.Pressed += () =>
        {
            _isDay = !_isDay;
            _dayNightBtn.Text = _isDay ? "Day" : "Night";
            DayNightToggled?.Invoke();
        };
        actRow.AddChild(_dayNightBtn);

        var ovBtn = new Button { Text = "Field: Off" };
        ovBtn.Pressed += () =>
        {
            _overlayMode = (_overlayMode + 1) % 4;
            ovBtn.Text = _overlayMode switch
            {
                1 => "Field: PAR",
                2 => "Field: Moist",
                3 => "Field: N",
                _ => "Field: Off"
            };
            OverlayModeChanged?.Invoke(_overlayMode);
        };
        actRow.AddChild(ovBtn);

        var saveBtn = new Button { Text = "Save" };
        saveBtn.Pressed += () => SaveRequested?.Invoke();
        actRow.AddChild(saveBtn);

        var loadBtn = new Button { Text = "Load" };
        loadBtn.Pressed += () => LoadRequested?.Invoke();
        actRow.AddChild(loadBtn);

        // Caretaker Tool Mode row
        var toolRow = new HBoxContainer();
        vbox.AddChild(toolRow);
        AddToolBtn(toolRow, "Inspect", CaretakerToolMode.Inspect);
        AddToolBtn(toolRow, "Raise", CaretakerToolMode.SculptRaise);
        AddToolBtn(toolRow, "Lower", CaretakerToolMode.SculptLower);
        AddToolBtn(toolRow, "Smooth", CaretakerToolMode.SculptSmooth);
        AddToolBtn(toolRow, "Plant", CaretakerToolMode.PlantFlora);
        AddToolBtn(toolRow, "Fauna", CaretakerToolMode.AddFauna);
        AddToolBtn(toolRow, "Rock", CaretakerToolMode.PlaceRock);

        // Species selector for Plant / Fauna tools
        _speciesDropdown = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _speciesDropdown.ItemSelected += idx =>
        {
            if (_activeTool == CaretakerToolMode.AddFauna)
            {
                _selectedFaunaIdx = (int)idx;
                if (idx >= 0 && idx < _faunaIds.Count) FaunaSpeciesSelected?.Invoke(_faunaIds[(int)idx]);
            }
            else
            {
                _selectedFloraIdx = (int)idx;
                if (idx >= 0 && idx < _floraIds.Count) FloraSpeciesSelected?.Invoke(_floraIds[(int)idx]);
            }
        };
        vbox.AddChild(_speciesDropdown);

        // Camera presets row
        var camRow = new HBoxContainer();
        vbox.AddChild(camRow);
        AddCamBtn(camRow, "[1] Island", 1);
        AddCamBtn(camRow, "[2] Creek", 2);
        AddCamBtn(camRow, "[3] Tree", 3);
        AddCamBtn(camRow, "[4] Rim", 4);

        _inspectLabel = new Label
        {
            Text = "Click terrain in Inspect/Plant/Sculpt mode (drag to orbit).",
            Modulate = new Color(0.85f, 0.88f, 0.80f),
            AutowrapMode = TextServer.AutowrapMode.Word
        };
        vbox.AddChild(_inspectLabel);
    }

    private void AddSpeedBtn(HBoxContainer row, string label, float speed)
    {
        var btn = new Button { Text = label };
        btn.Pressed += () => SpeedChanged?.Invoke(speed);
        row.AddChild(btn);
    }

    private void AddToolBtn(HBoxContainer row, string label, CaretakerToolMode mode)
    {
        var btn = new Button { Text = label };
        btn.Pressed += () =>
        {
            _activeTool = mode;
            if (mode == CaretakerToolMode.AddFauna) RefreshSpeciesDropdown(forFauna: true);
            else if (mode == CaretakerToolMode.PlantFlora) RefreshSpeciesDropdown(forFauna: false);
            ToolModeChanged?.Invoke(mode);
        };
        row.AddChild(btn);
    }

    private void AddCamBtn(HBoxContainer row, string label, int preset)
    {
        var btn = new Button { Text = label };
        btn.Pressed += () => CameraPresetRequested?.Invoke(preset);
        row.AddChild(btn);
    }

    public void SetInspectText(string text)
    {
        if (_inspectLabel != null) _inspectLabel.Text = text;
    }

    public void UpdateTelemetry(SimSnapshot snap, float fps, float frameMs, float speedMultiplier)
    {
        if (_statsLabel == null) return;
        _statsLabel.Text = $"[{snap.ActivePresetId}] Day {snap.SimulatedDays:F1} ({speedMultiplier:0}x) | {fps:F1} FPS ({frameMs:F1} ms)";
        _ecoLabel.Text =
            $"Stems: {snap.InternodeCount} | Organs: {snap.OrganCount} | Fauna: {snap.FaunaCount} | Litter: {snap.ActiveLitterTokens}\n" +
            $"Moss: {snap.MeanMossCoverage * 100f:F1}% | N: {snap.MeanNitrogen:F2} | Propagules: {snap.PendingPropagules} | Water: {snap.TotalWaterVolumeCm3:F0} cm3";
    }
}
