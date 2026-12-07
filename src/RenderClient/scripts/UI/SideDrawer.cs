using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace VivariumMk2.RenderClient.UI;

/// <summary>
/// Unified collapsible right-hand drawer hosting Inspector, non-blocking Species Picker,
/// and Ecosystem Analytics.
/// </summary>
public partial class SideDrawer : Control
{
    public VivariumController Controller { get; set; } = null!;
    public UiRoot Ui { get; set; } = null!;

    public const float DrawerWidth = 364f;

    public Inspector Inspector { get; private set; } = null!;
    public List<string> RecentFloraIds { get; } = new();
    public List<string> RecentFaunaIds { get; } = new();

    private GlassPanel _panel = null!;
    private HBoxContainer _topPills = null!;
    private readonly Dictionary<string, Button> _pillBtns = new();
    private Label _headerTitle = null!, _headerSub = null!;
    private Button _focusBtn = null!;
    private ScrollContainer _scroll = null!;

    private VBoxContainer _speciesView = null!;
    private LineEdit _speciesSearch = null!;
    private VBoxContainer _speciesList = null!;
    private string _speciesFilter = "all";
    private readonly Dictionary<string, Button> _filterBtns = new();
    private readonly Dictionary<string, Label> _speciesCountLabels = new();
    private readonly Dictionary<string, PanelContainer> _speciesCards = new();

    private VBoxContainer _analyticsView = null!;
    private readonly Dictionary<string, (Label Value, AreaSparkline Line)> _statMetrics = new();
    private RichTextLabel _statsSummary = null!;

    private string? _activeView;
    private Tween? _tween;

    public bool IsOpen => _activeView != null;
    public string? ActiveView => _activeView;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        // Top-right drawer toggle pills
        _topPills = UiKit.Row();
        _topPills.AddThemeConstantOverride("separation", 6);
        void AddPill(string view, string label, string tip)
        {
            var b = UiKit.Button("DrawerPill_" + view, label, () => Toggle(view), tip);
            _pillBtns[view] = b;
            _topPills.AddChild(b);
        }
        AddPill("Inspector", "Inspector", "Inspect selection");
        AddPill("Species", "Species  C", "Browse & plant species (C)");
        AddPill("Analytics", "Analytics  T", "Ecosystem trends (T)");

        var pillWrap = new GlassPanel(6, 4, SurfaceTier.Perimeter) { Name = "DrawerToggleBar", Corner = 999 };
        pillWrap.AddChild(_topPills);
        pillWrap.SetAnchorsPreset(LayoutPreset.TopRight);
        pillWrap.OffsetRight = -14;
        pillWrap.OffsetTop = 12;
        pillWrap.GrowHorizontal = GrowDirection.Begin;
        AddChild(pillWrap);

        // Collapsible Drawer Panel
        _panel = new GlassPanel(14, 12, SurfaceTier.Drawer) { Name = "SideDrawerPanel", Corner = 16, Visible = false };
        _panel.SetAnchorsPreset(LayoutPreset.RightWide);
        _panel.OffsetTop = 56;
        _panel.OffsetBottom = -14;
        _panel.OffsetRight = -14;
        _panel.OffsetLeft = -(14 + DrawerWidth);
        AddChild(_panel);

        // Sticky Header
        _headerTitle = UiKit.Label("Inspector", 16, UiKit.Text);
        _headerTitle.ClipText = true;
        _headerTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _headerSub = UiKit.Label("", 12, UiKit.Muted);
        _headerSub.ClipText = true;
        var titleCol = UiKit.Column(_headerTitle, _headerSub);
        titleCol.AddThemeConstantOverride("separation", 1);
        titleCol.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        _focusBtn = UiKit.Button("DrawerFocusBtn", "Focus", () => Controller.FocusSelected(), "Focus camera on selection (F)");
        UiKit.StylePillButton(_focusBtn, false, UiKit.Accent, 8, 9, 4);
        var closeBtn = UiKit.Button("DrawerCloseBtn", "✕", Close, "Close drawer (Esc)");
        UiKit.StylePillButton(closeBtn, false, UiKit.Accent, 8, 8, 4);

        var headerRow = UiKit.Row(titleCol, _focusBtn, closeBtn);
        headerRow.AddThemeConstantOverride("separation", 6);

        // Scrollable Body
        _scroll = new ScrollContainer
        {
            Name = "DrawerScroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        var bodyStack = UiKit.Column();
        bodyStack.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _scroll.AddChild(bodyStack);

        Inspector = new Inspector { Name = "InspectorView", Controller = Controller };
        Inspector.HeaderChanged += SyncHeaderFromInspector;
        bodyStack.AddChild(Inspector);

        BuildSpeciesView();
        bodyStack.AddChild(_speciesView);

        BuildAnalyticsView();
        bodyStack.AddChild(_analyticsView);

        var rootCol = UiKit.Column(headerRow, new HSeparator(), _scroll);
        rootCol.AddThemeConstantOverride("separation", 10);
        _panel.AddChild(rootCol);

        RefreshPills();
    }

    private void BuildSpeciesView()
    {
        _speciesView = UiKit.Column();
        _speciesView.AddThemeConstantOverride("separation", 8);
        _speciesView.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _speciesView.Visible = false;

        _speciesSearch = new LineEdit
        {
            Name = "DrawerSpeciesSearch",
            PlaceholderText = "Search species, guild, or role…",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClearButtonEnabled = true
        };
        _speciesSearch.FocusEntered += () => { if (Controller?.CameraRig != null) Controller.CameraRig.KeyboardBlocked = true; };
        _speciesSearch.FocusExited += () => { if (Controller?.CameraRig != null) Controller.CameraRig.KeyboardBlocked = false; };
        _speciesSearch.TextChanged += _ => RebuildSpeciesList();
        _speciesView.AddChild(_speciesSearch);

        var filterGrid = new HFlowContainer();
        filterGrid.AddThemeConstantOverride("h_separation", 4);
        filterGrid.AddThemeConstantOverride("v_separation", 4);
        var filters = new (string Id, string Label)[]
        {
            ("all", "All"),
            ("moss_lichen", "Moss"),
            ("terrestrial", "Terrestrial"),
            ("waterside_aquatic", "Aquatic"),
            ("decomposer", "Decomposer"),
            ("woody", "Woody"),
            ("fauna", "Fauna")
        };
        foreach (var (fid, flabel) in filters)
        {
            string id = fid;
            var b = UiKit.Button("SpecFilter_" + fid, flabel, () => { _speciesFilter = id; RebuildSpeciesList(); });
            _filterBtns[fid] = b;
            filterGrid.AddChild(b);
        }
        _speciesView.AddChild(filterGrid);

        _speciesList = UiKit.Column();
        _speciesList.AddThemeConstantOverride("separation", 6);
        _speciesList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _speciesView.AddChild(_speciesList);
    }

    private void BuildAnalyticsView()
    {
        _analyticsView = UiKit.Column();
        _analyticsView.AddThemeConstantOverride("separation", 10);
        _analyticsView.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _analyticsView.Visible = false;

        _analyticsView.AddChild(UiKit.Label("Live ecological trends (last 120 samples)", 12, UiKit.Muted));

        void Metric(string key, string label, Color color)
        {
            var val = UiKit.Label("—", 14, color);
            var line = new AreaSparkline { LineColor = color };
            var card = UiKit.Card("StatCard_" + key, UiKit.Column(UiKit.Row(UiKit.Label(label, 12, UiKit.Text), UiKit.Spacer(), val), line));
            _analyticsView.AddChild(card);
            _statMetrics[key] = (val, line);
        }

        Metric("plants", "Vascular Plants", UiKit.Accent);
        Metric("organs", "Botanical Organs", UiKit.AccentSoft);
        Metric("fauna", "Active Fauna", UiKit.Gold);
        Metric("moss", "Moss Coverage %", new Color(0.45f, 0.85f, 0.68f));
        Metric("nitrogen", "Mean Soil Nitrogen", UiKit.Water);
        Metric("water", "Water Volume (cm³)", new Color(0.42f, 0.74f, 1.0f));

        _statsSummary = UiKit.Rich("AnalyticsSummary");
        _analyticsView.AddChild(UiKit.Card("TrophicSummaryCard", _statsSummary));
    }

    public void Open(string view, string? speciesFilter = null)
    {
        if (speciesFilter != null) _speciesFilter = speciesFilter;
        bool wasClosed = _activeView == null;
        _activeView = view;

        Inspector.Visible = view == "Inspector";
        _speciesView.Visible = view == "Species";
        _analyticsView.Visible = view == "Analytics";

        if (view == "Inspector")
        {
            SyncHeaderFromInspector();
        }
        else if (view == "Species")
        {
            _headerTitle.Text = "Species Catalog";
            _headerSub.Text = "Pick a species, then click the island to place";
            _focusBtn.Visible = false;
            RebuildSpeciesList();
        }
        else if (view == "Analytics")
        {
            _headerTitle.Text = "Ecosystem Analytics";
            _headerSub.Text = Controller?.Sim != null ? $"{Controller.Sim.ActivePreset.Name} · Day {Controller.Sim.SimulatedDays:0.0}" : "Live trends";
            _focusBtn.Visible = false;
            UpdateAnalytics();
        }

        _scroll.ScrollVertical = 0;
        RefreshPills();

        if (wasClosed || !_panel.Visible)
        {
            _panel.Visible = true;
            _tween?.Kill();
            _panel.Modulate = new Color(1, 1, 1, 0f);
            _panel.OffsetLeft = -(14 + DrawerWidth) + 28f;
            _panel.OffsetRight = -14 + 28f;
            _tween = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            _tween.TweenProperty(_panel, "modulate:a", 1.0f, 0.18);
            _tween.TweenProperty(_panel, "offset_left", -(14 + DrawerWidth), 0.22);
            _tween.TweenProperty(_panel, "offset_right", -14f, 0.22);
        }
    }

    public void Toggle(string view)
    {
        if (_activeView == view) Close();
        else Open(view);
    }

    public void Close()
    {
        if (_activeView == null) return;
        _activeView = null;
        if (_speciesSearch != null && _speciesSearch.HasFocus())
            _speciesSearch.ReleaseFocus();
        if (Controller?.CameraRig != null)
            Controller.CameraRig.KeyboardBlocked = false;
        RefreshPills();

        _tween?.Kill();
        _tween = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.In);
        _tween.TweenProperty(_panel, "modulate:a", 0f, 0.15);
        _tween.TweenProperty(_panel, "offset_left", -(14 + DrawerWidth) + 24f, 0.15);
        _tween.TweenProperty(_panel, "offset_right", -14 + 24f, 0.15);
        _tween.Finished += () => { if (_activeView == null) _panel.Visible = false; };
    }

    public void RecordRecentSpecies(string id, bool fauna)
    {
        var list = fauna ? RecentFaunaIds : RecentFloraIds;
        list.Remove(id);
        list.Insert(0, id);
        if (list.Count > 6) list.RemoveAt(list.Count - 1);
    }

    private void SyncHeaderFromInspector()
    {
        if (_activeView != "Inspector") return;
        _headerTitle.Text = Inspector.HeaderTitle;
        _headerSub.Text = Inspector.HeaderSubtitle;
        _focusBtn.Visible = Inspector.CanFocus;
    }

    private void RefreshPills()
    {
        foreach (var (view, btn) in _pillBtns)
            UiKit.StylePillButton(btn, _activeView == view, UiKit.Accent, 999, 11, 4);
    }

    public void Refresh()
    {
        if (!IsOpen) return;
        if (_activeView == "Inspector") Inspector.Refresh();
        else if (_activeView == "Species") UpdateSpeciesCounts();
        else if (_activeView == "Analytics") UpdateAnalytics();
    }

    public void OnWorldChanged()
    {
        Inspector.ShowHit(WorldHit.None);
        if (_activeView == "Species") RebuildSpeciesList();
        if (_activeView == "Analytics") UpdateAnalytics();
    }

    private void RebuildSpeciesList()
    {
        if (_speciesList == null || Controller?.Sim == null) return;
        foreach (var (fid, btn) in _filterBtns)
            UiKit.StylePillButton(btn, _speciesFilter == fid, fid == "fauna" ? UiKit.Gold : UiKit.Accent, 999, 9, 3);

        foreach (var c in _speciesList.GetChildren()) c.QueueFree();
        _speciesCountLabels.Clear();
        _speciesCards.Clear();

        string q = (_speciesSearch.Text ?? "").Trim();
        bool hasQ = q.Length > 0;
        var sim = Controller.Sim;

        void AddCard(string id, string name, string sub, string niche, bool fauna)
        {
            bool selected = fauna
                ? (Controller.ActiveTool == CaretakerToolKind.IntroduceFauna && Controller.SelectedFaunaId == id)
                : (Controller.ActiveTool == CaretakerToolKind.IntroduceFlora && Controller.SelectedFloraId == id);

            var nameLbl = UiKit.Label(name, 13, selected ? (fauna ? UiKit.Gold : UiKit.AccentSoft) : UiKit.Text);
            nameLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            nameLbl.ClipText = true;

            var countLbl = UiKit.Label("", 11, UiKit.Muted);
            _speciesCountLabels[id] = countLbl;

            var subLbl = UiKit.Label(sub, 11, UiKit.Muted, wrap: true);
            var nicheLbl = UiKit.Label(niche, 11, UiKit.Subtle, wrap: true);

            var pickBtn = UiKit.Button("PickSpec_" + id, selected ? "Active" : "Select", () =>
            {
                Controller.ChooseSpecies(id, fauna);
                RecordRecentSpecies(id, fauna);
                RebuildSpeciesList();
                Ui.Toast($"Selected {name} — click island to place", false);
            });
            UiKit.StylePillButton(pickBtn, selected, fauna ? UiKit.Gold : UiKit.Accent, 8, 9, 3);

            var col = UiKit.Column(
                UiKit.Row(nameLbl, countLbl, pickBtn),
                subLbl,
                nicheLbl);
            col.AddThemeConstantOverride("separation", 3);

            var accent = fauna ? UiKit.Gold : UiKit.Accent;
            var card = UiKit.Card("SpecCard_" + id, col,
                selected ? new Color(accent.R, accent.G, accent.B, 0.14f) : UiKit.CardBg,
                selected ? new Color(accent.R, accent.G, accent.B, 0.55f) : UiKit.CardBorder);
            _speciesCards[id] = card;
            _speciesList.AddChild(card);
        }

        if (_speciesFilter != "fauna")
        {
            var flora = sim.Species.FloraList
                .Where(s => _speciesFilter == "all" || s.PlacementGroup == _speciesFilter)
                .Where(s => !hasQ || s.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) || s.Role.Contains(q, StringComparison.OrdinalIgnoreCase) || s.Guild.Contains(q, StringComparison.OrdinalIgnoreCase))
                .OrderBy(s => s.DisplayName);

            foreach (var sp in flora)
            {
                string subs = sp.NicheEnvelope.SubstrateAffinity.Length > 0 ? string.Join(", ", sp.NicheEnvelope.SubstrateAffinity) : "soil";
                string guild = string.IsNullOrEmpty(sp.Guild) ? sp.Archetype : $"{sp.Archetype} · {sp.Guild.Replace('_', ' ')}";
                string niche = $"{subs} · PAR {sp.NicheEnvelope.ParLightRange[0]:0.0}–{sp.NicheEnvelope.ParLightRange[1]:0.0} · Moist {sp.NicheEnvelope.MoistureRange[0]:0.0}–{sp.NicheEnvelope.MoistureRange[1]:0.0}";
                AddCard(sp.SpeciesId, sp.DisplayName, guild, niche, fauna: false);
            }
        }

        if (_speciesFilter is "all" or "fauna")
        {
            var fauna = sim.Species.FaunaList
                .Where(s => !hasQ
                    || s.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.UtilityClass.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.Order.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.NicheRole.Contains(q, StringComparison.OrdinalIgnoreCase))
                .OrderBy(s => s.DisplayName);

            foreach (var sp in fauna)
            {
                string sub = $"{sp.Order} · {sp.Medium}";
                string niche = string.IsNullOrWhiteSpace(sp.NicheRole)
                    ? $"{sp.UtilityClass.Replace('_', ' ')} · body {sp.BodyScaleCm:0.0} cm"
                    : $"{sp.NicheRole} ({sp.BodyScaleCm:0.0} cm)";
                AddCard(sp.SpeciesId, sp.DisplayName, sub, niche, fauna: true);
            }
        }

        UpdateSpeciesCounts();
    }

    private void UpdateSpeciesCounts()
    {
        var sim = Controller?.Sim;
        if (sim == null) return;
        foreach (var (id, lbl) in _speciesCountLabels)
        {
            if (sim.Species.Fauna.ContainsKey(id))
            {
                int n = sim.Fauna.Agents.Count(a => a.Alive && a.Species.SpeciesId == id);
                lbl.Text = n == 0 ? "0" : $"{n} live";
                lbl.AddThemeColorOverride("font_color", n == 0 ? UiKit.Subtle : UiKit.Gold);
            }
            else
            {
                int n = sim.VascularPlants.Count(p => p.Species.SpeciesId == id);
                lbl.Text = n == 0 ? "0" : $"{n} live";
                lbl.AddThemeColorOverride("font_color", n == 0 ? UiKit.Subtle : UiKit.AccentSoft);
            }
        }
    }

    private void UpdateAnalytics()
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
            .Take(6)
            .Select(kv => $"{(sim.Species.Flora.TryGetValue(kv.Key, out var d) ? d.DisplayName : kv.Key)} ({kv.Value})");

        _statsSummary.Text =
            $"[b]Trophic & Ecological Activity[/b]\n" +
            $"Litter tokens [b]{snap.ActiveLitterTokens}[/b] · Pending propagules [b]{snap.PendingPropagules}[/b]\n" +
            $"Shredded {snap.TotalLitterShredded} · Spores {snap.TotalSporesDelivered} · Pruned {snap.TotalShootsPruned} · Predation {snap.TotalPredationEvents}\n\n" +
            $"[color=#96A8B2]Top flora: {string.Join(", ", topSpecies)}[/color]";
    }
}
