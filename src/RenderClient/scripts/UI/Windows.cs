using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using VivariumMk2.SimCore.Schema;
using VivariumMk2.SimCore.World;

namespace VivariumMk2.RenderClient.UI;

/// <summary>
/// Centered, scrollable frosted-glass modal dialogs: Species Catalog, Ecosystem Stats,
/// Save & Load, New Vivarium, Settings, Developer Overlays, and Help.
/// </summary>
public partial class Windows : Control
{
    public VivariumController Controller { get; set; } = null!;
    public UiRoot Ui { get; set; } = null!;

    private readonly Dictionary<string, PanelContainer> _w = new();

    // Catalog
    private LineEdit _catalogSearch = null!;
    private VBoxContainer _catalogList = null!;
    private string _catalogGroup = "all";
    private readonly Dictionary<string, Label> _catalogCounts = new();

    // Stats
    private VBoxContainer _statsList = null!;
    private RichTextLabel _statsEnv = null!;
    private readonly Dictionary<string, (Label Value, Sparkline Line)> _statMetrics = new();

    // Save/Load
    private LineEdit _saveName = null!;
    private VBoxContainer _saveList = null!;

    // New World
    private OptionButton _presetPicker = null!;
    private OptionButton _pilotTreePicker = null!;
    private LineEdit _seedEdit = null!;
    private readonly List<string> _presetIds = new();
    private readonly List<string> _pilotTreeIds = new();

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

        BuildCatalog();
        BuildStats();
        BuildSaveLoad();
        BuildNewWorld();
        BuildSettings();
        BuildDebug();
        BuildHelp();
    }

    private (PanelContainer Root, VBoxContainer Body) Add(string name, string title, Vector2 size)
    {
        var (root, body) = UiKit.Window("Win_" + name, title, size, () => Close(name));
        AddChild(root);
        _w[name] = root;
        return (root, body);
    }

    private void Layout(PanelContainer p)
    {
        var vp = GetViewportRect().Size;
        var req = p.GetMeta("requested_size").AsVector2();
        float top = UiRoot.TopBarHeight + 16f, bottom = 16f;
        float w = Mathf.Min(req.X, vp.X - 32f);
        float maxH = Mathf.Max(160f, vp.Y - top - bottom);
        var scroll = p.FindChild(p.Name + "_Scroll", true, false) as ScrollContainer;
        if (scroll != null)
        {
            float contentH = scroll.GetChild<Control>(0).GetCombinedMinimumSize().Y;
            scroll.CustomMinimumSize = new Vector2(w - 28f, Mathf.Clamp(contentH, 60f, Mathf.Min(req.Y - 60f, maxH - 70f)));
        }
        p.Size = new Vector2(w, 0);
        p.ResetSize();
        var size = p.GetCombinedMinimumSize();
        p.Size = new Vector2(w, Mathf.Min(size.Y, maxH));
        p.Position = new Vector2((vp.X - w) / 2f, top + Mathf.Max(0f, (maxH - p.Size.Y) / 2f));
    }

    public void Toggle(string name)
    {
        if (!_w.TryGetValue(name, out var p)) return;
        bool open = !p.Visible;
        foreach (var other in _w.Values) other.Visible = false;
        p.Visible = open;
        Controller.CameraRig.KeyboardBlocked = open && name is "Catalog" or "SaveLoad" or "NewWorld";
        if (open) OnOpened(name);
    }

    public void Open(string name) { if (!IsOpen(name)) Toggle(name); }

    public void Close(string name)
    {
        if (_w.TryGetValue(name, out var p)) p.Visible = false;
        Controller.CameraRig.KeyboardBlocked = false;
    }

    public void CloseAll()
    {
        foreach (var p in _w.Values) p.Visible = false;
        Controller.CameraRig.KeyboardBlocked = false;
    }

    private void OnOpened(string name)
    {
        if (name == "Catalog") RebuildCatalog();
        if (name == "SaveLoad") RebuildSaves();
        if (name == "Stats") UpdateStats();
        if (name == "Debug") UpdateDebug();
    }

    public void OnWorldChanged()
    {
        if (IsOpen("Catalog")) UpdateCatalogCounts();
        if (IsOpen("Stats")) UpdateStats();
    }

    public override void _Process(double delta)
    {
        foreach (var p in _w.Values)
            if (p.Visible) Layout(p);
    }

    public void Refresh()
    {
        if (IsOpen("Stats")) UpdateStats();
        if (IsOpen("Catalog")) UpdateCatalogCounts();
        if (IsOpen("Debug")) UpdateDebug();
    }

    // ------------------------------------------------------------------ catalog

    private void BuildCatalog()
    {
        int floraCount = Controller?.Sim?.Species?.FloraList?.Count ?? 66;
        int faunaCount = Controller?.Sim?.Species?.FaunaList?.Count ?? 7;
        var (_, body) = Add("Catalog", $"Species catalog ({floraCount} flora · {faunaCount} fauna)", new Vector2(680, 580));
        body.AddChild(UiKit.Label("Choose any species to introduce onto the island. Hover terrain after selecting to check habitat suitability.", 13, UiKit.Muted, wrap: true));

        _catalogSearch = new LineEdit
        {
            Name = "CatalogSearch",
            PlaceholderText = "Search species by name, guild, or role...",
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _catalogSearch.FocusEntered += () => Controller.CameraRig.KeyboardBlocked = true;
        _catalogSearch.TextChanged += _ => RebuildCatalog();

        var filterRow = UiKit.Row(
            FilterBtn("all", "All"),
            FilterBtn("moss_lichen", "Moss"),
            FilterBtn("terrestrial", "Terrestrial"),
            FilterBtn("waterside_aquatic", "Aquatic"),
            FilterBtn("decomposer", "Decomposer"),
            FilterBtn("woody", "Woody"),
            FilterBtn("fauna", "Fauna"));

        body.AddChild(_catalogSearch);
        body.AddChild(filterRow);

        _catalogList = UiKit.Column();
        _catalogList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        body.AddChild(_catalogList);
    }

    private Button FilterBtn(string group, string label) =>
        UiKit.Button("Filter_" + group, label, () => { _catalogGroup = group; RebuildCatalog(); });

    private void RebuildCatalog()
    {
        if (_catalogList == null || Controller?.Sim == null) return;
        foreach (var c in _catalogList.GetChildren()) c.QueueFree();
        _catalogCounts.Clear();

        string q = (_catalogSearch.Text ?? "").Trim();
        bool hasQ = q.Length > 0;
        var sim = Controller.Sim;

        void AddEntry(string id, string name, string sub, string role, string niche, bool fauna)
        {
            var count = UiKit.Label("", 13, UiKit.Muted);
            _catalogCounts[id] = count;
            var intro = UiKit.Button("Catalog_" + id, "Introduce", () =>
            {
                Controller.ChooseSpecies(id, fauna);
                Close("Catalog");
                Ui.Toast($"Click the island to introduce {name}", false);
            });
            var text = UiKit.Column(
                UiKit.Row(UiKit.Label(name, 15, UiKit.Accent), UiKit.Label(sub, 12, UiKit.Muted), UiKit.Spacer(), count, intro),
                string.IsNullOrEmpty(role) ? new Control() : UiKit.Label(role, 12, null, wrap: true),
                UiKit.Label(niche, 12, UiKit.Muted, wrap: true));
            _catalogList.AddChild(UiKit.Panel("CatalogEntry_" + id, text));
        }

        if (_catalogGroup != "fauna")
        {
            var groups = new (string Id, string Title)[]
            {
                ("moss_lichen", "Moss & Lichen"),
                ("terrestrial", "Terrestrial Flora"),
                ("waterside_aquatic", "Waterside & Aquatic"),
                ("decomposer", "Decomposers & Fungi"),
                ("woody", "Woody & Climbers")
            };

            foreach (var (gid, gtitle) in groups)
            {
                if (_catalogGroup != "all" && _catalogGroup != gid) continue;
                var items = sim.Species.FloraList
                    .Where(s => s.PlacementGroup == gid)
                    .Where(s => !hasQ || s.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) || s.Role.Contains(q, StringComparison.OrdinalIgnoreCase) || s.Guild.Contains(q, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(s => s.DisplayName)
                    .ToList();
                if (items.Count == 0) continue;

                _catalogList.AddChild(UiKit.Label($"{gtitle} ({items.Count})", 14, UiKit.Accent));
                foreach (var sp in items)
                {
                    string subs = sp.NicheEnvelope.SubstrateAffinity.Length > 0 ? string.Join(", ", sp.NicheEnvelope.SubstrateAffinity) : "soil";
                    string guildLabel = string.IsNullOrEmpty(sp.Guild) ? sp.Archetype : $"{sp.Archetype} · {sp.Guild.Replace('_', ' ')}";
                    string niche = $"Substrates: {subs} · PAR {sp.NicheEnvelope.ParLightRange[0]:0.0}–{sp.NicheEnvelope.ParLightRange[1]:0.0} · Moist {sp.NicheEnvelope.MoistureRange[0]:0.0}–{sp.NicheEnvelope.MoistureRange[1]:0.0}";
                    AddEntry(sp.SpeciesId, sp.DisplayName, guildLabel, sp.Role, niche, fauna: false);
                }
            }
        }

        if (_catalogGroup is "all" or "fauna")
        {
            var items = sim.Species.FaunaList
                .Where(s => !hasQ || s.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) || s.UtilityClass.Contains(q, StringComparison.OrdinalIgnoreCase))
                .OrderBy(s => s.DisplayName)
                .ToList();
            if (items.Count > 0)
            {
                _catalogList.AddChild(UiKit.Label($"Fauna ({items.Count})", 14, UiKit.Accent));
                foreach (var sp in items)
                {
                    string niche = $"{sp.Medium} · {sp.UtilityClass.Replace('_', ' ')} · body {sp.BodyScaleCm:0.0} cm";
                    AddEntry(sp.SpeciesId, sp.DisplayName, sp.Medium, "", niche, fauna: true);
                }
            }
        }

        UpdateCatalogCounts();
    }

    private void UpdateCatalogCounts()
    {
        var sim = Controller?.Sim;
        if (sim == null) return;
        foreach (var (id, label) in _catalogCounts)
        {
            if (sim.Species.Fauna.ContainsKey(id))
            {
                int n = sim.Fauna.Agents.Count(a => a.Alive && a.Species.SpeciesId == id);
                label.Text = n == 0 ? "none active" : $"{n} active";
                label.AddThemeColorOverride("font_color", n == 0 ? new Color(1f, 0.72f, 0.52f) : UiKit.Muted);
            }
            else
            {
                int n = sim.VascularPlants.Count(p => p.Species.SpeciesId == id);
                label.Text = n == 0 ? "not planted" : $"{n} planted";
                label.AddThemeColorOverride("font_color", n == 0 ? new Color(1f, 0.72f, 0.52f) : UiKit.Muted);
            }
        }
    }

    // ------------------------------------------------------------------ stats

    private void BuildStats()
    {
        var (_, body) = Add("Stats", "Ecosystem statistics", new Vector2(620, 560));
        body.AddChild(UiKit.Label("Live ecological trends (last 120 samples)", 14, UiKit.Muted));

        _statsList = UiKit.Column();
        void Metric(string key, string label, Color color)
        {
            var val = UiKit.Label("—", 14);
            val.CustomMinimumSize = new Vector2(140, 0);
            var line = new Sparkline { LineColor = color };
            var nameL = UiKit.Label(label, 14);
            nameL.CustomMinimumSize = new Vector2(180, 0);
            _statsList.AddChild(UiKit.Row(nameL, line, val));
            _statMetrics[key] = (val, line);
        }

        Metric("plants", "Vascular plants", UiKit.Accent);
        Metric("organs", "Botanical organs", new Color(0.55f, 0.90f, 0.45f));
        Metric("fauna", "Active fauna", new Color(0.95f, 0.78f, 0.42f));
        Metric("moss", "Moss coverage %", new Color(0.45f, 0.85f, 0.68f));
        Metric("nitrogen", "Mean nitrogen", new Color(0.55f, 0.78f, 0.96f));
        Metric("water", "Water volume (cm³)", new Color(0.40f, 0.72f, 1.00f));

        body.AddChild(_statsList);
        body.AddChild(new HSeparator());
        _statsEnv = UiKit.Rich("StatsEnv");
        body.AddChild(_statsEnv);
    }

    private void UpdateStats()
    {
        var sim = Controller?.Sim;
        var hist = Controller?.History;
        if (sim == null || hist == null || hist.Count == 0) return;

        var last = hist[^1];
        void Set(string key, string text, Func<EcoHistoryPoint, float> sel)
        {
            if (!_statMetrics.TryGetValue(key, out var m)) return;
            m.Value.Text = text;
            m.Line.SetValues(hist.Select(sel));
        }

        Set("plants", $"{last.PlantCount}", h => h.PlantCount);
        Set("organs", $"{last.OrganCount}", h => h.OrganCount);
        Set("fauna", $"{last.FaunaCount}", h => h.FaunaCount);
        Set("moss", $"{last.MossPct:0.0}%", h => h.MossPct);
        Set("nitrogen", $"{last.MeanNitrogen:0.00}", h => h.MeanNitrogen);
        Set("water", $"{last.WaterVolumeCm3:0}", h => h.WaterVolumeCm3);

        var snap = Controller!.Bridge.Curr;
        var topSpecies = last.SpeciesCounts
            .OrderByDescending(kv => kv.Value)
            .Take(8)
            .Select(kv => $"{(sim.Species.Flora.TryGetValue(kv.Key, out var d) ? d.DisplayName : kv.Key)} ({kv.Value})");

        _statsEnv.Text =
            $"Day [b]{sim.SimulatedDays:0.0}[/b] · Preset [b]{sim.ActivePreset.Name}[/b] · Litter tokens [b]{snap.ActiveLitterTokens}[/b] · Pending propagules [b]{snap.PendingPropagules}[/b]\n" +
            $"Trophic events: {snap.TotalLitterShredded} shredded · {snap.TotalSporesDelivered} spores · {snap.TotalShootsPruned} pruned · {snap.TotalPredationEvents} predation\n" +
            $"[color=#9ab]Top planted species: {string.Join(", ", topSpecies)}[/color]";
    }

    // ------------------------------------------------------------------ save / load

    private void BuildSaveLoad()
    {
        var (_, body) = Add("SaveLoad", "Save & load", new Vector2(560, 500));
        _saveName = new LineEdit { Name = "SaveNameEdit", PlaceholderText = "save name", CustomMinimumSize = new Vector2(300, 0) };
        _saveName.FocusEntered += () => Controller.CameraRig.KeyboardBlocked = true;
        body.AddChild(UiKit.Row(_saveName, UiKit.Button("SaveNowButton", "Save", () => DoSave(_saveName.Text))));
        body.AddChild(UiKit.Label("Saves (newest first):", 14, UiKit.Muted));
        _saveList = UiKit.Column();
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
            string text = $"{System.IO.Path.GetFileNameWithoutExtension(fn)} — {summary ?? "save"} ({modifiedUtc.ToLocalTime():g})";
            var load = UiKit.Button($"LoadButton_{i++}", "Load", () =>
            {
                var (ok, msg) = Controller.LoadWorldFromPath(p);
                Ui.Toast(msg, !ok);
                if (ok) Close("SaveLoad");
            });
            _saveList.AddChild(UiKit.Row(load, UiKit.Label(text, 13, null, wrap: true)));
        }
        if (i == 0)
            _saveList.AddChild(UiKit.Label("No saves yet.", 13, UiKit.Muted));
    }

    // ------------------------------------------------------------------ new world

    private void BuildNewWorld()
    {
        var (_, body) = Add("NewWorld", "Create a new vivarium", new Vector2(560, 420));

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

        _seedEdit = new LineEdit { Name = "SeedEdit", Text = Controller.Sim.WorldSeed.ToString(CultureInfo.InvariantCulture), CustomMinimumSize = new Vector2(200, 0) };
        _seedEdit.FocusEntered += () => Controller.CameraRig.KeyboardBlocked = true;

        _pilotTreePicker = new OptionButton { Name = "PilotTreePicker", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _pilotTreePicker.AddItem("Random ancient tree");
        _pilotTreeIds.Add("");
        foreach (var t in PilotTreeCatalog.All)
        {
            _pilotTreePicker.AddItem(t.Name);
            _pilotTreeIds.Add(t.Id);
        }

        var grid = new GridContainer { Columns = 3 };
        void Row(string l, Control c, Control? extra)
        {
            grid.AddChild(UiKit.Label(l));
            grid.AddChild(c);
            grid.AddChild(extra ?? new Control());
        }
        Row("Biome preset", _presetPicker, null);
        Row("Seed", _seedEdit, UiKit.Button("RandomSeedButton", "🎲", () =>
            _seedEdit.Text = ((ulong)GD.Randi() * 7919UL % 1_000_000_000UL).ToString(CultureInfo.InvariantCulture), "Random seed"));
        Row("Pilot tree", _pilotTreePicker, null);

        body.AddChild(grid);
        body.AddChild(UiKit.Label("Generates a fresh 8.0 m floating hexagonal island with the selected biome, seed, and corner pilot tree.", 13, UiKit.Muted, wrap: true));
        body.AddChild(UiKit.Row(UiKit.Spacer(), UiKit.Button("CreateWorldButton", "Create vivarium", () =>
        {
            string presetId = _presetIds[Math.Clamp(_presetPicker.Selected, 0, _presetIds.Count - 1)];
            ulong seed = ulong.TryParse(_seedEdit.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : (ulong)Math.Abs(_seedEdit.Text.Trim().GetHashCode()) + 101UL;
            string? pilotId = _pilotTreeIds[Math.Clamp(_pilotTreePicker.Selected, 0, _pilotTreeIds.Count - 1)];
            Controller.CreateNewWorld(presetId, seed, string.IsNullOrEmpty(pilotId) ? null : pilotId);
            Close("NewWorld");
            Ui.Toast($"Created '{Controller.Sim.ActivePreset.Name}' (seed {seed})", false);
        })));
    }

    // ------------------------------------------------------------------ settings

    private void BuildSettings()
    {
        var (_, body) = Add("Settings", "Settings", new Vector2(540, 420));
        var grid = new GridContainer { Columns = 2 };

        float scaleVal = 1.0f;
        var scaleLabel = UiKit.Label("×1.00");
        var scaleSlider = UiKit.Slider("UiScaleSlider", 0.75, 1.5, 0.05, scaleVal, v =>
        {
            scaleLabel.Text = $"×{v:0.00}";
            Ui.ApplyScale((float)v);
        });
        grid.AddChild(UiKit.Label("Interface size"));
        grid.AddChild(UiKit.Row(scaleSlider, scaleLabel));

        _fpsPicker = new OptionButton { Name = "FpsPicker" };
        _fpsPicker.AddItem("30 FPS");
        _fpsPicker.AddItem("60 FPS");
        _fpsPicker.AddItem("Uncapped");
        _fpsPicker.Selected = 1;
        _fpsPicker.ItemSelected += _ => ApplyGraphics();
        grid.AddChild(UiKit.Label("Frame rate cap"));
        grid.AddChild(_fpsPicker);

        _ssaoCheck = new CheckBox { Name = "SsaoCheck", Text = "Contact shading (SSAO)", ButtonPressed = Controller.SsaoEnabled };
        _ssaoCheck.Toggled += _ => ApplyGraphics();
        grid.AddChild(UiKit.Label("Ambient occlusion"));
        grid.AddChild(_ssaoCheck);

        _glowCheck = new CheckBox { Name = "GlowCheck", Text = "Soft bloom / glow", ButtonPressed = Controller.GlowEnabled };
        _glowCheck.Toggled += _ => ApplyGraphics();
        grid.AddChild(UiKit.Label("Post-processing"));
        grid.AddChild(_glowCheck);

        body.AddChild(grid);
        body.AddChild(new HSeparator());
        body.AddChild(UiKit.Label("Camera presets (F5–F8)", 14, UiKit.Muted));
        body.AddChild(UiKit.Row(
            UiKit.Button("Cam1", "F5 Island", () => Controller.CameraRig.SetPreset(1)),
            UiKit.Button("Cam2", "F6 Creek", () => Controller.CameraRig.SetPreset(2)),
            UiKit.Button("Cam3", "F7 Tree", () => Controller.CameraRig.SetPreset(3)),
            UiKit.Button("Cam4", "F8 Rim", () => Controller.CameraRig.SetPreset(4))));
    }

    private void ApplyGraphics()
    {
        int fps = _fpsPicker.Selected switch { 0 => 30, 1 => 60, _ => 0 };
        Controller.SetGraphicsOptions(_ssaoCheck.ButtonPressed, _glowCheck.ButtonPressed, fps);
    }

    // ------------------------------------------------------------------ debug

    private void BuildDebug()
    {
        var (_, body) = Add("Debug", "Developer overlays", new Vector2(520, 400));
        body.AddChild(UiKit.Label("Visual diagnostics only — toggling them never changes the simulation.", 13, UiKit.Muted, wrap: true));

        _overlayPicker = new OptionButton { Name = "OverlayModePicker" };
        foreach (var m in new[] { "None", "PAR Light", "Moisture", "Nitrogen" }) _overlayPicker.AddItem(m);
        _overlayPicker.Selected = Controller.OverlayMode;
        _overlayPicker.ItemSelected += i => Controller.SetOverlayMode((int)i);
        body.AddChild(UiKit.Row(UiKit.Label("Ground overlay"), _overlayPicker));

        _debugInfo = UiKit.Rich("DebugInfo");
        body.AddChild(_debugInfo);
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
        var (_, body) = Add("Help", "Welcome to Vivarium Mk 2", new Vector2(640, 560));
        var t = UiKit.Rich("HelpText");
        t.Text =
            "[b]Camera[/b]\n" +
            "  Hold [b]right mouse[/b] or [b]middle mouse[/b] and drag to orbit\n" +
            "  [b]Mouse wheel[/b] zooms toward the island · [b]F5–F8[/b] camera presets · [b]Home[/b] overview\n" +
            "  [b]F[/b] focus on selected organism/rock · [b]Esc[/b] leave focus\n\n" +
            "[b]Time & Environment[/b]\n" +
            "  [b]P[/b] pause · [b], / .[/b] slower / faster (1×, 10×, 50×, 100×)\n" +
            "  [b]M[/b] mist the vivarium · Day/Night toggle in the top bar\n\n" +
            "[b]Caretaker Tools[/b] — [b]right-click tap[/b] opens the radial tool wheel; number keys also switch tools:\n" +
            "  [b]1[/b] Inspect — click plants, fauna, rocks, or ground\n" +
            "  [b]2[/b] Pick plant — remove unwanted flora or moss/lichen\n" +
            "  [b]3[/b] Nutrients — hold & drag to enrich soil nitrogen\n" +
            "  [b]4[/b] Poke — gently startle nearby fauna\n" +
            "  [b]5[/b] Place rock — [b][ ][/b] or [b]Ctrl+Wheel[/b] resize · [b]R[/b] rotate\n" +
            "  [b]6[/b] Add flora — pick from radial placement drawers or the [b]Species[/b] catalog\n" +
            "  [b]7[/b] Add fauna — pick from 20 non-guardian species\n" +
            "  [b]G[/b] Terrain — cycles Raise / Lower / Smooth (hold & drag to sculpt)\n" +
            "  [b]H[/b] Water — cycles Pour / Soak up (hold & drag)\n" +
            "  The 3D cursor ring turns [color=#4f7]green[/color] where an action is valid and [color=#f66]red[/color] where it isn't.\n\n" +
            "[b]Panels[/b]\n" +
            "  [b]C[/b] species catalog · [b]T[/b] ecosystem statistics · [b]Ctrl+S[/b] save/load · [b]F3[/b] debug overlays · [b]F1[/b] help · [b]Tab[/b] hide HUD";
        body.AddChild(t);
    }
}
