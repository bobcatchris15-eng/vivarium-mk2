using System;
using System.Linq;
using Godot;
using VivariumMk2.SimCore.Ecology;
using VivariumMk2.SimCore.Genetics;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Snapshot;

namespace VivariumMk2.RenderClient.UI;

/// <summary>
/// Rebuilt selection inspector hosted inside SideDrawer.
/// Uses MeterBar and NicheRangeBar instead of ASCII block bars.
/// </summary>
public partial class Inspector : VBoxContainer
{
    public VivariumController Controller { get; set; } = null!;

    private WorldHit _sel = WorldHit.None;
    private string _tab = "Overview";

    private HBoxContainer _tabsRow = null!;
    private Button _tabOverview = null!, _tabGenome = null!;
    private VBoxContainer _overviewBox = null!, _genomeBox = null!;
    private Label _roleLabel = null!;
    private HBoxContainer _metricsRow = null!;
    private Label _m1Label = null!, _m1Val = null!, _m2Label = null!, _m2Val = null!, _m3Label = null!, _m3Val = null!;
    private PanelContainer _m3Card = null!;

    private VBoxContainer _barsBox = null!;
    private Label _primaryBarTitle = null!, _primaryBarVal = null!;
    private MeterBar _primaryBar = null!;
    private Label _secondaryBarTitle = null!, _secondaryBarVal = null!;
    private MeterBar _secondaryBar = null!;
    private VBoxContainer _secondaryBarWrap = null!;

    private VBoxContainer _nicheBox = null!;
    private Label _substrateLabel = null!;
    private Label _parLabel = null!, _moistLabel = null!;
    private NicheRangeBar _parNiche = null!, _moistNiche = null!;

    private RichTextLabel _extraText = null!;
    private Button _removeBtn = null!;

    private readonly (string Key, string Label, Color Col, MeterBar Bar, Label Val)[] _genomeRows = new (string, string, Color, MeterBar, Label)[6];

    public WorldHit Current => _sel;
    public string HeaderTitle { get; private set; } = "Inspector";
    public string HeaderSubtitle { get; private set; } = "Click anything on the island";
    public bool CanFocus => _sel.IsHit;

    public event Action? HeaderChanged;

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 12);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;

        // Segmented tabs
        _tabOverview = UiKit.Button("InspTabOverview", "Overview & Niche", () => SetTab("Overview"));
        _tabGenome = UiKit.Button("InspTabGenome", "Heritable Genome", () => SetTab("Genome"));
        _tabOverview.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _tabGenome.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var tabPill = UiKit.PillContainer();
        tabPill.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _tabsRow = UiKit.Row(_tabOverview, _tabGenome);
        _tabsRow.AddThemeConstantOverride("separation", 4);
        tabPill.AddChild(_tabsRow);
        AddChild(tabPill);

        // Overview container
        _overviewBox = UiKit.Column();
        _overviewBox.AddThemeConstantOverride("separation", 12);
        AddChild(_overviewBox);

        _roleLabel = UiKit.Label("", 12, UiKit.Muted, wrap: true);
        _overviewBox.AddChild(_roleLabel);

        // 3 metric cards
        PanelContainer MakeMetricCard(out Label lbl, out Label val)
        {
            lbl = UiKit.Label("—", 11, UiKit.Subtle);
            val = UiKit.Label("—", 15, UiKit.Text);
            var c = UiKit.Card("MetricCard", UiKit.Column(lbl, val));
            c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            return c;
        }
        var c1 = MakeMetricCard(out _m1Label, out _m1Val);
        var c2 = MakeMetricCard(out _m2Label, out _m2Val);
        _m3Card = MakeMetricCard(out _m3Label, out _m3Val);
        _metricsRow = UiKit.Row(c1, c2, _m3Card);
        _metricsRow.AddThemeConstantOverride("separation", 8);
        _overviewBox.AddChild(_metricsRow);

        // Meter bars
        _primaryBarTitle = UiKit.Label("Carbon Pool", 12, UiKit.Muted);
        _primaryBarVal = UiKit.Label("0.00", 12, UiKit.Text);
        _primaryBar = new MeterBar(7f, UiKit.Accent);
        var primaryWrap = UiKit.Column(UiKit.Row(_primaryBarTitle, UiKit.Spacer(), _primaryBarVal), _primaryBar);
        primaryWrap.AddThemeConstantOverride("separation", 5);

        _secondaryBarTitle = UiKit.Label("Hunger", 12, UiKit.Muted);
        _secondaryBarVal = UiKit.Label("0%", 12, UiKit.Text);
        _secondaryBar = new MeterBar(7f, UiKit.Gold);
        _secondaryBarWrap = UiKit.Column(UiKit.Row(_secondaryBarTitle, UiKit.Spacer(), _secondaryBarVal), _secondaryBar);
        _secondaryBarWrap.AddThemeConstantOverride("separation", 5);

        _barsBox = UiKit.Column(primaryWrap, _secondaryBarWrap);
        _barsBox.AddThemeConstantOverride("separation", 10);
        _overviewBox.AddChild(_barsBox);

        // Niche range bars
        _substrateLabel = UiKit.Label("Substrate", 12, UiKit.Muted);
        _parLabel = UiKit.Label("Light PAR", 12, UiKit.Text);
        _parNiche = new NicheRangeBar(UiKit.Gold);
        _moistLabel = UiKit.Label("Moisture", 12, UiKit.Text);
        _moistNiche = new NicheRangeBar(UiKit.Water);

        _nicheBox = UiKit.Column(
            new HSeparator(),
            UiKit.Row(UiKit.Label("Habitat Fit", 13, UiKit.Text), UiKit.Spacer(), _substrateLabel),
            _parLabel, _parNiche,
            _moistLabel, _moistNiche);
        _nicheBox.AddThemeConstantOverride("separation", 6);
        _overviewBox.AddChild(_nicheBox);

        _extraText = UiKit.Rich("InspectorExtra");
        _overviewBox.AddChild(_extraText);

        _removeBtn = UiKit.Button("InspectorRemove", "Remove Selected (Del)", () => Controller.RemoveSelected());
        UiKit.StylePillButton(_removeBtn, true, UiKit.Warn, 10, 12, 6);
        _removeBtn.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _overviewBox.AddChild(_removeBtn);

        // Genome container
        _genomeBox = UiKit.Column(UiKit.Label("Continuous heritable traits across generations:", 12, UiKit.Muted, wrap: true));
        _genomeBox.AddThemeConstantOverride("separation", 10);
        _genomeBox.Visible = false;
        AddChild(_genomeBox);

        var gDefs = new (string Key, string Label, Color Col)[]
        {
            ("moist", "Moisture Optimum Shift", UiKit.Water),
            ("light", "Light Optimum Shift", UiKit.Gold),
            ("pigment", "Pigment Shift", UiKit.AccentSoft),
            ("scale", "Scale Factor", UiKit.Accent),
            ("growth", "Growth Rate", UiKit.Accent),
            ("longevity", "Longevity", UiKit.AccentSoft)
        };
        for (int i = 0; i < gDefs.Length; i++)
        {
            var (k, lbl, col) = gDefs[i];
            var valLbl = UiKit.Label("0.00", 12, col);
            var bar = new MeterBar(6f, col);
            _genomeRows[i] = (k, lbl, col, bar, valLbl);
            var row = UiKit.Column(UiKit.Row(UiKit.Label(lbl, 12, UiKit.Text), UiKit.Spacer(), valLbl), bar);
            row.AddThemeConstantOverride("separation", 4);
            _genomeBox.AddChild(row);
        }

        ShowHit(WorldHit.None);
    }

    private void SetTab(string t)
    {
        _tab = t;
        Refresh();
    }

    public void ShowHit(WorldHit hit)
    {
        _sel = hit;
        if (hit.Kind is not (HitKind.Flora or HitKind.Fauna))
            _tab = "Overview";
        Refresh();
    }

    public void Refresh()
    {
        if (_overviewBox == null || Controller?.Sim == null) return;

        if (!_sel.IsHit)
        {
            HeaderTitle = "Inspector";
            HeaderSubtitle = "Click any plant, fauna, rock, or terrain";
            _tabsRow.GetParent<Control>().Visible = false;
            _overviewBox.Visible = true;
            _genomeBox.Visible = false;
            _roleLabel.Text = "No organism or terrain feature is currently selected.";
            _roleLabel.Visible = true;
            _metricsRow.Visible = false;
            _barsBox.Visible = false;
            _nicheBox.Visible = false;
            _extraText.Visible = false;
            _removeBtn.Visible = false;
            HeaderChanged?.Invoke();
            return;
        }

        var sim = Controller.Sim;
        bool hasGenome = _sel.Kind is HitKind.Flora or HitKind.Fauna;
        _tabsRow.GetParent<Control>().Visible = hasGenome;
        UiKit.StyleSegmentedButton(_tabOverview, _tab == "Overview", UiKit.Accent);
        UiKit.StyleSegmentedButton(_tabGenome, _tab == "Genome", UiKit.Accent);

        bool showGenome = hasGenome && _tab == "Genome";
        _overviewBox.Visible = !showGenome;
        _genomeBox.Visible = showGenome;

        bool ok = _sel.Kind switch
        {
            HitKind.Flora => BindFlora(sim, showGenome),
            HitKind.Fauna => BindFauna(sim, showGenome),
            HitKind.Rock => BindRock(),
            HitKind.Spring => BindSpring(sim),
            HitKind.Terrain or HitKind.Water => BindTerrain(sim),
            _ => false
        };

        if (!ok)
        {
            _sel = WorldHit.None;
            Refresh();
            return;
        }

        HeaderChanged?.Invoke();
    }

    private bool BindFlora(VivariumSimulation sim, bool genomeOnly)
    {
        var plant = sim.VascularPlants.FirstOrDefault(p => p.PlantId == _sel.EntityId);
        if (plant == null) return false;
        var sp = plant.Species;
        HeaderTitle = $"{sp.DisplayName} #{plant.PlantId}";
        HeaderSubtitle = $"{sp.Archetype} · {sp.PlacementGroup.Replace('_', ' ')}";

        if (genomeOnly)
        {
            BindGenome(plant.Genome);
            return true;
        }

        int aliveNodes = plant.Internodes.Count(n => n.Alive);
        int attachedOrgans = plant.Organs.Count(o => o.Attached);
        float suit = PropaguleBank.EvaluateSuitability(sp, plant.RootPosCm, plant.Genome, sim.Microclimate, sim.Hydrology);
        string sub = sim.Microclimate.GetSubstrateNameAt(plant.RootPosCm.X, plant.RootPosCm.Z);
        float par = sim.Microclimate.SamplePar(plant.RootPosCm);
        float moist = sim.Microclimate.SampleMoisture(plant.RootPosCm);

        _roleLabel.Visible = !string.IsNullOrEmpty(sp.Role);
        _roleLabel.Text = sp.Role;

        _metricsRow.Visible = true;
        _m3Card.Visible = true;
        _m1Label.Text = "Internodes"; _m1Val.Text = aliveNodes.ToString();
        _m2Label.Text = "Organs"; _m2Val.Text = attachedOrgans.ToString();
        _m3Label.Text = "Suitability"; _m3Val.Text = $"{suit * 100f:0}%";
        _m3Val.AddThemeColorOverride("font_color", suit >= 0.6f ? UiKit.AccentSoft : (suit >= 0.35f ? UiKit.Gold : UiKit.Warn));

        _barsBox.Visible = true;
        _primaryBarTitle.Text = "Carbon Pool";
        _primaryBarVal.Text = $"{plant.CarbonPool:0.00} / 12.0";
        _primaryBar.FillColor = UiKit.Accent;
        _primaryBar.Value = plant.CarbonPool / 12.0f;
        _secondaryBarWrap.Visible = false;

        _nicheBox.Visible = true;
        _substrateLabel.Text = $"Substrate: {sub}";
        _parLabel.Text = $"Light PAR {par:0.00} (niche {sp.NicheEnvelope.ParLightRange[0]:0.0}–{sp.NicheEnvelope.ParLightRange[1]:0.0})";
        _parNiche.SetRange(sp.NicheEnvelope.ParLightRange[0], sp.NicheEnvelope.ParLightRange[1], par, UiKit.Gold);
        _moistLabel.Text = $"Moisture {moist:0.00} (niche {sp.NicheEnvelope.MoistureRange[0]:0.0}–{sp.NicheEnvelope.MoistureRange[1]:0.0})";
        _moistNiche.SetRange(sp.NicheEnvelope.MoistureRange[0], sp.NicheEnvelope.MoistureRange[1], moist, UiKit.Water);

        _extraText.Visible = false;
        _removeBtn.Visible = true;
        _removeBtn.Text = "Remove Plant (Del)";
        return true;
    }

    private bool BindFauna(VivariumSimulation sim, bool genomeOnly)
    {
        var ag = sim.Fauna.Agents.FirstOrDefault(a => a.Alive && a.Id == _sel.EntityId);
        if (ag == null) return false;
        var sp = ag.Species;
        HeaderTitle = $"{sp.DisplayName} #{ag.Id}";
        HeaderSubtitle = $"{sp.Order} · {sp.Medium} · {sp.UtilityClass.Replace('_', ' ')}";

        if (genomeOnly)
        {
            BindGenome(ag.Genome);
            return true;
        }

        _roleLabel.Visible = !string.IsNullOrWhiteSpace(sp.NicheRole);
        _roleLabel.Text = sp.NicheRole;
        _metricsRow.Visible = true;
        _m3Card.Visible = true;
        _m1Label.Text = "State"; _m1Val.Text = ag.State.ToString();
        _m2Label.Text = "Body Size"; _m2Val.Text = $"{sp.BodyScaleCm * ag.Genome.ScaleFactor:0.0} cm";
        _m3Label.Text = "Speed"; _m3Val.Text = $"{sp.SpeedCmPerSec:0.0} cm/s";
        _m3Val.AddThemeColorOverride("font_color", UiKit.Text);

        _barsBox.Visible = true;
        _primaryBarTitle.Text = "Energy";
        _primaryBarVal.Text = $"{ag.Energy * 100f:0}%";
        _primaryBar.FillColor = UiKit.Accent;
        _primaryBar.Value = ag.Energy;

        _secondaryBarWrap.Visible = true;
        _secondaryBarTitle.Text = "Hunger";
        _secondaryBarVal.Text = $"{ag.Hunger * 100f:0}%";
        _secondaryBar.FillColor = ag.Hunger > 0.7f ? UiKit.Warn : UiKit.Gold;
        _secondaryBar.Value = ag.Hunger;

        _nicheBox.Visible = false;
        _extraText.Visible = true;
        _extraText.Text = ag.CarriedSpores > 0
            ? $"Carrying [b]{ag.CarriedSpores}[/b] spores ({ag.CarriedSpeciesId ?? "mixed"}) · N release {sp.NReleaseEfficiency * 100f:0}%"
            : $"Nitrogen release efficiency [b]{sp.NReleaseEfficiency * 100f:0}%[/b]";
        _removeBtn.Visible = false;
        return true;
    }

    private bool BindRock()
    {
        var rec = Controller.FindPlacedRock(_sel.EntityId);
        if (rec == null) return false;
        HeaderTitle = $"Mossy Boulder #{rec.Id}";
        HeaderSubtitle = "Sheltered hardscape & shade";

        _roleLabel.Visible = true;
        _roleLabel.Text = "Provides sheltered microhabitats, shade pockets, and surface moisture retention.";
        _metricsRow.Visible = true;
        _m3Card.Visible = false;
        _m1Label.Text = "Scale"; _m1Val.Text = $"×{rec.Scale:0.00}";
        _m2Label.Text = "Radius"; _m2Val.Text = $"{rec.RadiusM:0.00} m";

        _barsBox.Visible = false;
        _nicheBox.Visible = false;
        _extraText.Visible = true;
        _extraText.Text = $"[color=#96A8B2]World ({rec.WorldPosM.X:0.00} m, {rec.WorldPosM.Z:0.00} m)[/color]";
        _removeBtn.Visible = true;
        _removeBtn.Text = "Remove Boulder (Del)";
        return true;
    }

    private bool BindSpring(VivariumSimulation sim)
    {
        var sp = sim.Hydrology.Springs.FirstOrDefault(s => s.Id == _sel.EntityId);
        if (sp == null) return false;
        HeaderTitle = $"Water Spring #{sp.Id}";
        HeaderSubtitle = "Continuous uphill water source";

        _roleLabel.Visible = true;
        _roleLabel.Text = "Feeds surface creeks and raises local capillary soil moisture.";
        _metricsRow.Visible = true;
        _m3Card.Visible = false;
        _m1Label.Text = "Flow Rate"; _m1Val.Text = $"{sp.FlowRateCmPerSec:0.0} cm/s";
        _m2Label.Text = "Radius"; _m2Val.Text = $"{sp.RadiusCm:0.0} cm";

        _barsBox.Visible = false;
        _nicheBox.Visible = false;
        _extraText.Visible = false;
        _removeBtn.Visible = true;
        _removeBtn.Text = "Remove Spring (Del)";
        return true;
    }

    private bool BindTerrain(VivariumSimulation sim)
    {
        var p = _sel.SimPosCm;
        int x = Math.Clamp((int)(p.X / sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
        int z = Math.Clamp((int)(p.Z / sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
        int idx = z * MicroclimateGrid.Nx + x;

        float depthCm = sim.Hydrology.WaterDepthCm[idx];
        string sub = sim.Microclimate.GetSubstrateNameAt(p.X, p.Z);
        float par = sim.Microclimate.SamplePar(p);
        float moist = sim.Hydrology.CapillaryMoisture[idx];
        float nitro = sim.Substrate.DissolvedNitrogen[idx];
        float moss = sim.Colonies.MossCoverage[idx];
        float lichen = sim.Colonies.LichenCoverage[idx];

        HeaderTitle = depthCm > 0.2f ? "Shallow Water" : "Island Ground";
        HeaderSubtitle = $"{sub} · Elev {p.Y:0.0} cm";

        _roleLabel.Visible = false;
        _metricsRow.Visible = true;
        _m3Card.Visible = true;
        _m1Label.Text = "Water Depth"; _m1Val.Text = $"{depthCm:0.0} cm";
        _m2Label.Text = "Moss Cover"; _m2Val.Text = $"{moss * 100f:0}%";
        _m3Label.Text = "Lichen Cover"; _m3Val.Text = $"{lichen * 100f:0}%";
        _m3Val.AddThemeColorOverride("font_color", UiKit.Text);

        _barsBox.Visible = true;
        _primaryBarTitle.Text = "Light PAR";
        _primaryBarVal.Text = $"{par:0.00}";
        _primaryBar.FillColor = UiKit.Gold;
        _primaryBar.Value = par;

        _secondaryBarWrap.Visible = true;
        _secondaryBarTitle.Text = "Capillary Moisture";
        _secondaryBarVal.Text = $"{moist:0.00}";
        _secondaryBar.FillColor = UiKit.Water;
        _secondaryBar.Value = moist;

        _nicheBox.Visible = false;
        _extraText.Visible = true;
        _extraText.Text = $"Dissolved Nitrogen [b]{nitro:0.00}[/b] · Water table {sim.Hydrology.WaterTableCm:0.0} cm\n[color=#96A8B2]World ({_sel.WorldPosM.X:0.00} m, {_sel.WorldPosM.Z:0.00} m)[/color]";
        _removeBtn.Visible = false;
        return true;
    }

    private void BindGenome(Genome g)
    {
        void Set(int i, string val, float norm)
        {
            _genomeRows[i].Val.Text = val;
            _genomeRows[i].Bar.Value = norm;
        }
        Set(0, $"{g.MoistureOptShift:+0.00;-0.00;0.00}", (g.MoistureOptShift + 0.15f) / 0.30f);
        Set(1, $"{g.LightOptShift:+0.00;-0.00;0.00}", (g.LightOptShift + 0.15f) / 0.30f);
        Set(2, $"{g.PigmentShift:0.00}", g.PigmentShift);
        Set(3, $"×{g.ScaleFactor:0.00}", (g.ScaleFactor - 0.75f) / 0.55f);
        Set(4, $"×{g.GrowthRateFactor:0.00}", (g.GrowthRateFactor - 0.75f) / 0.55f);
        Set(5, $"×{g.LongevityFactor:0.00}", (g.LongevityFactor - 0.80f) / 0.45f);
    }
}
