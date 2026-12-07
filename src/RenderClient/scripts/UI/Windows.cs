using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using VivariumMk2.SimCore.World;

namespace VivariumMk2.RenderClient.UI;

/// <summary>
/// Centered Tier-3 frosted-glass modal dialogs (New Vivarium, Save/Load, Settings, Debug, Help)
/// with a click-outside dim scrim and CenterContainer layout (zero per-frame positioning).
/// Catalog and Stats route to the non-blocking SideDrawer.
/// </summary>
public partial class Windows : Control
{
    public VivariumController Controller { get; set; } = null!;
    public UiRoot Ui { get; set; } = null!;

    private ColorRect _scrim = null!;
    private CenterContainer _center = null!;
    private readonly Dictionary<string, GlassPanel> _w = new();

    // Save/Load
    private LineEdit _saveName = null!;
    private VBoxContainer _saveList = null!;

    // New World
    private OptionButton _presetPicker = null!;
    private OptionButton _pilotTreePicker = null!;
    private OptionButton _islandSizePicker = null!;
    private LineEdit _seedEdit = null!;
    private readonly List<string> _presetIds = new();
    private readonly List<string> _pilotTreeIds = new();
    private static readonly float[] IslandDiametersM = [4.0f, 6.0f, 8.0f, 12.0f, 16.0f];

    // Settings
    private CheckBox _ssaoCheck = null!, _glowCheck = null!;
    private OptionButton _fpsPicker = null!;

    // Debug
    private OptionButton _overlayPicker = null!;
    private RichTextLabel _debugInfo = null!;

    public bool AnyOpen => _w.Values.Any(p => p.Visible);
    public bool IsOpen(string name) => _w.TryGetValue(name, out var p) && p.Visible;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        _scrim = new ColorRect
        {
            Name = "ModalScrim",
            Color = new Color(0.02f, 0.03f, 0.05f, 0.52f),
            Visible = false,
            MouseFilter = MouseFilterEnum.Stop
        };
        _scrim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _scrim.GuiInput += e =>
        {
            if (e is InputEventMouseButton mb && mb.Pressed)
            {
                CloseAll();
                _scrim.AcceptEvent();
            }
        };
        AddChild(_scrim);

        _center = new CenterContainer
        {
            Name = "ModalCenter",
            MouseFilter = MouseFilterEnum.Ignore
        };
        _center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_center);

        BuildSaveLoad();
        BuildNewWorld();
        BuildSettings();
        BuildDebug();
        BuildHelp();
    }

    private VBoxContainer AddModal(string name, string title, Vector2 size)
    {
        var body = UiKit.Column();
        body.AddThemeConstantOverride("separation", 10);
        body.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        var scroll = new ScrollContainer
        {
            Name = name + "_Scroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(size.X - 32, size.Y - 76),
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        scroll.AddChild(body);

        var closeBtn = UiKit.Button($"Win_{name}_Close", "✕", () => Close(name), "Close (Esc)");
        UiKit.StylePillButton(closeBtn, false, UiKit.Accent, 8, 8, 4);
        var header = UiKit.Row(UiKit.Label(title, 18, UiKit.Text), UiKit.Spacer(), closeBtn);
        var col = UiKit.Column(header, new HSeparator(), scroll);
        col.AddThemeConstantOverride("separation", 10);

        var panel = new GlassPanel(16, 14, SurfaceTier.Modal)
        {
            Name = "Win_" + name,
            Corner = 16,
            Visible = false,
            CustomMinimumSize = size
        };
        panel.AddChild(col);
        _center.AddChild(panel);
        _w[name] = panel;
        return body;
    }

    public void Toggle(string name)
    {
        if (name == "Catalog") { Ui.SideDrawer.Toggle("Species"); return; }
        if (name == "Stats") { Ui.SideDrawer.Toggle("Analytics"); return; }
        if (!_w.TryGetValue(name, out var p)) return;

        bool open = !p.Visible;
        foreach (var other in _w.Values) other.Visible = false;
        p.Visible = open;
        _scrim.Visible = open;
        if (Controller?.CameraRig != null && !open)
            Controller.CameraRig.KeyboardBlocked = false;

        if (open)
        {
            p.Modulate = new Color(1, 1, 1, 0);
            var tw = CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            tw.TweenProperty(p, "modulate:a", 1.0f, 0.16);
            OnOpened(name);
        }
    }

    public void Open(string name)
    {
        if (name == "Catalog") { Ui.SideDrawer.Open("Species"); return; }
        if (name == "Stats") { Ui.SideDrawer.Open("Analytics"); return; }
        if (!IsOpen(name)) Toggle(name);
    }

    public void Close(string name)
    {
        if (_w.TryGetValue(name, out var p)) p.Visible = false;
        _scrim.Visible = AnyOpen;
        if (Controller?.CameraRig != null)
            Controller.CameraRig.KeyboardBlocked = false;
    }

    public void CloseAll()
    {
        foreach (var p in _w.Values) p.Visible = false;
        _scrim.Visible = false;
        if (Controller?.CameraRig != null)
            Controller.CameraRig.KeyboardBlocked = false;
    }

    private void OnOpened(string name)
    {
        if (name == "SaveLoad") RebuildSaves();
        if (name == "Debug") UpdateDebug();
    }

    public void OnWorldChanged() { }

    public void Refresh()
    {
        if (IsOpen("Debug")) UpdateDebug();
    }

    private void WireLineEditFocus(LineEdit edit)
    {
        edit.FocusEntered += () => { if (Controller?.CameraRig != null) Controller.CameraRig.KeyboardBlocked = true; };
        edit.FocusExited += () => { if (Controller?.CameraRig != null) Controller.CameraRig.KeyboardBlocked = false; };
    }

    // ------------------------------------------------------------------ save / load

    private void BuildSaveLoad()
    {
        var body = AddModal("SaveLoad", "Save & Load Vivarium", new Vector2(540, 440));
        _saveName = new LineEdit
        {
            Name = "SaveNameEdit",
            PlaceholderText = "Enter save name…",
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        WireLineEditFocus(_saveName);

        var saveBtn = UiKit.Button("SaveNowButton", "Save Snapshot", () => DoSave(_saveName.Text));
        UiKit.StylePillButton(saveBtn, true, UiKit.Accent, 10, 14, 6);
        body.AddChild(UiKit.Row(_saveName, saveBtn));
        body.AddChild(UiKit.Label("Saved snapshots (newest first):", 12, UiKit.Muted));
        _saveList = UiKit.Column();
        _saveList.AddThemeConstantOverride("separation", 6);
        body.AddChild(_saveList);
    }

    public void QuickSave() => DoSave(Controller.CurrentSaveName ?? Controller.Sim.ActivePreset.PresetId);

    public void DoSave(string name)
    {
        var (ok, msg) = Controller.SaveWorldNamed(name);
        Ui.Toast(msg, !ok);
        RebuildSaves();
    }

    private void RebuildSaves()
    {
        if (_saveList == null || Controller?.Sim == null) return;
        foreach (var c in _saveList.GetChildren()) c.QueueFree();
        _saveName.Text = Controller.CurrentSaveName ?? Controller.Sim.ActivePreset.PresetId;

        int i = 0;
        foreach (var (path, fileName, modifiedUtc, summary) in Controller.ListSaveFiles())
        {
            var p = path;
            var fn = fileName;
            string nameNoExt = System.IO.Path.GetFileNameWithoutExtension(fn);
            var titleLbl = UiKit.Label(nameNoExt, 13, UiKit.Text);
            var metaLbl = UiKit.Label($"{summary ?? "snapshot"} · {modifiedUtc.ToLocalTime():g}", 11, UiKit.Muted, wrap: true);
            var load = UiKit.Button($"LoadButton_{i++}", "Load", () =>
            {
                var (ok, msg) = Controller.LoadWorldFromPath(p);
                Ui.Toast(msg, !ok);
                if (ok) Close("SaveLoad");
            });
            UiKit.StylePillButton(load, false, UiKit.Accent, 8, 12, 4);
            var row = UiKit.Row(UiKit.Column(titleLbl, metaLbl), UiKit.Spacer(), load);
            _saveList.AddChild(UiKit.Card("SaveCard_" + i, row));
        }
        if (i == 0)
            _saveList.AddChild(UiKit.Label("No saved vivariums yet.", 13, UiKit.Muted));
    }

    // ------------------------------------------------------------------ new world

    private void BuildNewWorld()
    {
        var body = AddModal("NewWorld", "Create New Vivarium", new Vector2(540, 380));

        _presetPicker = new OptionButton { Name = "PresetPicker", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var p in Controller.Sim.Presets.All.OrderBy(p => p.PresetId == "default" ? "" : p.PresetId))
        {
            _presetPicker.AddItem($"{p.Name} ({p.PresetId})");
            _presetIds.Add(p.PresetId);
        }
        _presetPicker.ItemSelected += _ =>
        {
            int idx = Math.Clamp(_presetPicker.Selected, 0, _presetIds.Count - 1);
            var def = Controller.Sim.Presets.TryGet(_presetIds[idx]);
            if (def != null) _seedEdit.Text = def.Seed.ToString(CultureInfo.InvariantCulture);
        };

        _seedEdit = new LineEdit
        {
            Name = "SeedEdit",
            Text = Controller.Sim.WorldSeed.ToString(CultureInfo.InvariantCulture),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        WireLineEditFocus(_seedEdit);

        _pilotTreePicker = new OptionButton { Name = "PilotTreePicker", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _pilotTreePicker.AddItem("Random ancient tree");
        _pilotTreeIds.Add("");
        foreach (var t in PilotTreeCatalog.All)
        {
            _pilotTreePicker.AddItem(t.Name);
            _pilotTreeIds.Add(t.Id);
        }

        _islandSizePicker = new OptionButton { Name = "IslandSizePicker", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _islandSizePicker.AddItem("Compact (4 m)");
        _islandSizePicker.AddItem("Cozy (6 m)");
        _islandSizePicker.AddItem("Standard (8 m)");
        _islandSizePicker.AddItem("Expansive (12 m)");
        _islandSizePicker.AddItem("Grand (16 m)");
        _islandSizePicker.Selected = 2;

        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 10);
        void Row(string l, Control c, Control? extra)
        {
            grid.AddChild(UiKit.Label(l, 13, UiKit.Muted));
            grid.AddChild(c);
            grid.AddChild(extra ?? new Control());
        }
        var randSeedBtn = UiKit.Button("RandomSeedButton", "Randomize", () =>
            _seedEdit.Text = ((ulong)GD.Randi() * 7919UL % 1_000_000_000UL).ToString(CultureInfo.InvariantCulture), "Random seed");
        UiKit.StylePillButton(randSeedBtn, false, UiKit.Accent, 8, 10, 4);

        Row("Biome preset", _presetPicker, null);
        Row("Seed", _seedEdit, randSeedBtn);
        Row("Pilot tree", _pilotTreePicker, null);
        Row("Island size", _islandSizePicker, null);

        body.AddChild(grid);
        body.AddChild(UiKit.Label("Generates a fresh floating hexagonal island (4–16 m) with the selected biome, seed, size, and corner pilot tree.", 12, UiKit.Muted, wrap: true));

        var createBtn = UiKit.Button("CreateWorldButton", "Generate Vivarium", () =>
        {
            string presetId = _presetIds[Math.Clamp(_presetPicker.Selected, 0, _presetIds.Count - 1)];
            ulong seed = ulong.TryParse(_seedEdit.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : (ulong)Math.Abs(_seedEdit.Text.Trim().GetHashCode()) + 101UL;
            string? pilotId = _pilotTreeIds[Math.Clamp(_pilotTreePicker.Selected, 0, _pilotTreeIds.Count - 1)];
            float diamM = IslandDiametersM[Math.Clamp(_islandSizePicker.Selected, 0, IslandDiametersM.Length - 1)];
            Controller.CreateNewWorld(presetId, seed, string.IsNullOrEmpty(pilotId) ? null : pilotId, diamM);
            Close("NewWorld");
            Ui.Toast($"Created '{Controller.Sim.ActivePreset.Name}' ({diamM:0} m, seed {seed})", false);
        });
        UiKit.StylePillButton(createBtn, true, UiKit.Accent, 10, 16, 7);
        body.AddChild(UiKit.Row(UiKit.Spacer(), createBtn));
    }

    // ------------------------------------------------------------------ settings

    private void BuildSettings()
    {
        var body = AddModal("Settings", "Settings", new Vector2(500, 340));
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 16);
        grid.AddThemeConstantOverride("v_separation", 12);

        float scaleVal = 1.0f;
        var scaleLabel = UiKit.Label("×1.00", 13, UiKit.Text);
        var scaleSlider = UiKit.Slider("UiScaleSlider", 0.75, 1.5, 0.05, scaleVal, v =>
        {
            scaleLabel.Text = $"×{v:0.00}";
            Ui.ApplyScale((float)v);
        }, 170f);
        grid.AddChild(UiKit.Label("Interface scale", 13, UiKit.Muted));
        grid.AddChild(UiKit.Row(scaleSlider, scaleLabel));

        _fpsPicker = new OptionButton { Name = "FpsPicker" };
        _fpsPicker.AddItem("30 FPS");
        _fpsPicker.AddItem("60 FPS");
        _fpsPicker.AddItem("Uncapped");
        _fpsPicker.Selected = 1;
        _fpsPicker.ItemSelected += _ => ApplyGraphics();
        grid.AddChild(UiKit.Label("Frame rate cap", 13, UiKit.Muted));
        grid.AddChild(_fpsPicker);

        _ssaoCheck = new CheckBox { Name = "SsaoCheck", Text = "Contact shading (SSAO)", ButtonPressed = Controller.SsaoEnabled, FocusMode = FocusModeEnum.None };
        _ssaoCheck.Toggled += _ => ApplyGraphics();
        grid.AddChild(UiKit.Label("Ambient occlusion", 13, UiKit.Muted));
        grid.AddChild(_ssaoCheck);

        _glowCheck = new CheckBox { Name = "GlowCheck", Text = "Soft bloom / glow", ButtonPressed = Controller.GlowEnabled, FocusMode = FocusModeEnum.None };
        _glowCheck.Toggled += _ => ApplyGraphics();
        grid.AddChild(UiKit.Label("Post-processing", 13, UiKit.Muted));
        grid.AddChild(_glowCheck);

        body.AddChild(grid);
    }

    private void ApplyGraphics()
    {
        int fps = _fpsPicker.Selected switch { 0 => 30, 1 => 60, _ => 0 };
        Controller.SetGraphicsOptions(_ssaoCheck.ButtonPressed, _glowCheck.ButtonPressed, fps);
    }

    // ------------------------------------------------------------------ debug

    private void BuildDebug()
    {
        var body = AddModal("Debug", "Developer Diagnostics", new Vector2(480, 320));
        body.AddChild(UiKit.Label("Visual diagnostics only — toggling overlays never alters the simulation.", 12, UiKit.Muted, wrap: true));

        _overlayPicker = new OptionButton { Name = "OverlayModePicker" };
        foreach (var m in new[] { "None", "PAR Light", "Moisture", "Nitrogen" }) _overlayPicker.AddItem(m);
        _overlayPicker.Selected = Controller.OverlayMode;
        _overlayPicker.ItemSelected += i => Controller.SetOverlayMode((int)i);
        Controller.OverlayModeChanged += m => { if (_overlayPicker != null && _overlayPicker.Selected != m) _overlayPicker.Selected = m; };
        body.AddChild(UiKit.Row(UiKit.Label("Ground lens overlay", 13, UiKit.Muted), _overlayPicker));

        _debugInfo = UiKit.Rich("DebugInfo");
        body.AddChild(UiKit.Card("DebugInfoCard", _debugInfo));
    }

    private void UpdateDebug()
    {
        if (_debugInfo == null || Controller?.Sim == null) return;
        var sim = Controller.Sim;
        var snap = Controller.Bridge.Curr;
        _debugInfo.Text =
            $"Tick [b]{sim.TickNumber}[/b] · Day [b]{sim.SimulatedDays:0.00}[/b] · Preset [b]{sim.ActivePreset.PresetId}[/b]\n" +
            $"Internodes {snap.InternodeCount} · Organs {snap.OrganCount} · Fauna {snap.FaunaCount} · Litter {snap.ActiveLitterTokens}\n" +
            $"Moss {snap.MeanMossCoverage * 100f:0.0}% · Mean N {snap.MeanNitrogen:0.00} · Propagules {snap.PendingPropagules} · Water {snap.TotalWaterVolumeCm3:0} cm³\n" +
            $"FPS {Engine.GetFramesPerSecond()} · Seed {sim.WorldSeed}";
    }

    // ------------------------------------------------------------------ help

    private void BuildHelp()
    {
        var body = AddModal("Help", "Controls & Field Guide", new Vector2(600, 480));
        var t = UiKit.Rich("HelpText");
        t.Text =
            "[b][color=#5CC896]Camera Navigation[/color][/b]\n" +
            "  [b]WASD[/b] move · [b]Q / E[/b] or [b]right-click + drag[/b] orbit · [b]Space / Ctrl[/b] raise / lower ([b]Shift[/b] faster)\n" +
            "  [b]Mouse wheel[/b] zoom · [b]F5–F8[/b] viewpoints · [b]Home[/b] overview · [b]F9[/b] Showroom\n" +
            "  [b]F[/b] focus on selection · [b]Esc[/b] unwind / close panels\n\n" +
            "[b][color=#5CC896]Time & Atmosphere[/color][/b]\n" +
            "  [b]P[/b] pause · [b], / .[/b] slower / faster (1×, 10×, 50×, 100×)\n" +
            "  [b]M[/b] mist the vivarium · Day/Night toggle in the top capsule\n\n" +
            "[b][color=#5CC896]Caretaker Tools[/color][/b] — use the bottom Tool Dock or [b]right-click tap[/b] for the radial wheel:\n" +
            "  [b]1[/b] Inspect · [b]2[/b] Prune · [b]3[/b] Nutrients · [b]4[/b] Poke · [b]5[/b] Rock ([b][ ][/b] resize, [b]R[/b] rotate)\n" +
            "  [b]6[/b] Plant Flora · [b]7[/b] Add Fauna · [b]G[/b] Terrain sculpt · [b]H[/b] Water tools\n\n" +
            "[b][color=#5CC896]Panels & Shortcuts[/color][/b]\n" +
            "  [b]C[/b] species drawer · [b]T[/b] ecosystem analytics · [b]Ctrl+S[/b] quick save · [b]F3[/b] diagnostics · [b]Tab[/b] zen hide HUD";
        body.AddChild(t);
    }
}
