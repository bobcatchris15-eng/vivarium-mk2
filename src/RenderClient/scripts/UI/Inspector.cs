using System;
using System.Linq;
using System.Text;
using Godot;
using VivariumMk2.SimCore.Ecology;
using VivariumMk2.SimCore.Fauna;
using VivariumMk2.SimCore.Flora;
using VivariumMk2.SimCore.Genetics;
using VivariumMk2.SimCore.Microclimate;
using VivariumMk2.SimCore.Snapshot;

namespace VivariumMk2.RenderClient.UI;

/// <summary>
/// Frosted-glass selection inspector. Stores only the WorldHit (kind + id) and re-reads
/// SimCore state on every refresh so it never holds stale references.
/// </summary>
public partial class Inspector : GlassPanel
{
    public VivariumController Controller { get; set; } = null!;

    private WorldHit _sel = WorldHit.None;
    private Label _title = null!;
    private RichTextLabel _body = null!;
    private HBoxContainer _tabs = null!, _actions = null!;
    private Button _focus = null!, _remove = null!;
    private string _tab = "Details";

    public WorldHit Current => _sel;

    public override void _Ready()
    {
        base._Ready();
        MouseFilter = MouseFilterEnum.Stop;
        CustomMinimumSize = new Vector2(340, 0);

        _title = UiKit.Label("Nothing selected", 17, UiKit.Accent);
        _title.Name = "InspectorTitle";
        _tabs = UiKit.Row(
            UiKit.Button("Tab_Details", "Details", () => SetTab("Details")),
            UiKit.Button("Tab_Genome", "Genome", () => SetTab("Genome")));
        _body = UiKit.Rich("InspectorBody");
        _focus = UiKit.Button("InspectorFocus", "Focus (F)", () => Controller.FocusSelected());
        _remove = UiKit.Button("InspectorRemove", "Remove (Del)", () => Controller.RemoveSelected());
        _actions = UiKit.Row(_focus, _remove);

        AddChild(UiKit.Column(_title, _tabs, _body, _actions));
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
            _tab = "Details";
        Refresh();
    }

    public void Refresh()
    {
        if (_body == null || Controller?.Sim == null) return;
        Visible = _sel.IsHit;
        if (!_sel.IsHit) return;

        var sim = Controller.Sim;
        _tabs.Visible = _sel.Kind is HitKind.Flora or HitKind.Fauna;
        _remove.Visible = _sel.Kind is HitKind.Flora or HitKind.Rock or HitKind.Spring;
        _focus.Visible = true;

        string? text = _sel.Kind switch
        {
            HitKind.Flora => FloraText(sim),
            HitKind.Fauna => FaunaText(sim),
            HitKind.Rock => RockText(),
            HitKind.Spring => SpringText(sim),
            HitKind.Terrain or HitKind.Water => TerrainText(sim),
            _ => null
        };

        if (text == null)
        {
            _title.Text = "Selection gone";
            _body.Text = "[color=#9ab]It is no longer part of the vivarium.[/color]";
            _sel = WorldHit.None;
            _actions.Visible = false;
            return;
        }

        _actions.Visible = true;
        _body.Text = text;
    }

    private string? FloraText(VivariumSimulation sim)
    {
        var plant = sim.VascularPlants.FirstOrDefault(p => p.PlantId == _sel.EntityId);
        if (plant == null) return null;
        var sp = plant.Species;
        _title.Text = $"{sp.DisplayName}  #{plant.PlantId}";

        var sb = new StringBuilder();
        if (_tab == "Genome")
        {
            AppendGenome(sb, plant.Genome);
            return sb.ToString();
        }

        int aliveNodes = plant.Internodes.Count(n => n.Alive);
        int attachedOrgans = plant.Organs.Count(o => o.Attached);
        float suit = PropaguleBank.EvaluateSuitability(sp, plant.RootPosCm, plant.Genome, sim.Microclimate, sim.Hydrology);
        string sub = sim.Microclimate.GetSubstrateNameAt(plant.RootPosCm.X, plant.RootPosCm.Z);
        float par = sim.Microclimate.SamplePar(plant.RootPosCm);
        float moist = sim.Microclimate.SampleMoisture(plant.RootPosCm);

        sb.AppendLine($"[color=#9ab]{sp.Archetype} · {sp.PlacementGroup.Replace('_', ' ')}[/color]");
        if (!string.IsNullOrEmpty(sp.Role))
            sb.AppendLine(sp.Role);
        sb.AppendLine($"Internodes [b]{aliveNodes}[/b] · Organs [b]{attachedOrgans}[/b]");
        sb.AppendLine($"Carbon pool {plant.CarbonPool:0.00}  {UiKit.Bar(plant.CarbonPool / 12.0)}");
        sb.AppendLine($"Habitat suitability {suit * 100f:0}%  {UiKit.Bar(suit)}");
        sb.AppendLine($"  substrate [b]{sub}[/b] · PAR {par:0.00} · moist {moist:0.00}");
        sb.AppendLine($"[color=#9ab]Niche: PAR {sp.NicheEnvelope.ParLightRange[0]:0.0}–{sp.NicheEnvelope.ParLightRange[1]:0.0} · Moist {sp.NicheEnvelope.MoistureRange[0]:0.0}–{sp.NicheEnvelope.MoistureRange[1]:0.0}[/color]");
        return sb.ToString();
    }

    private string? FaunaText(VivariumSimulation sim)
    {
        var ag = sim.Fauna.Agents.FirstOrDefault(a => a.Alive && a.Id == _sel.EntityId);
        if (ag == null) return null;
        var sp = ag.Species;
        _title.Text = $"{sp.DisplayName}  #{ag.Id}";

        var sb = new StringBuilder();
        if (_tab == "Genome")
        {
            AppendGenome(sb, ag.Genome);
            return sb.ToString();
        }

        sb.AppendLine($"[color=#9ab]{sp.Medium} · {sp.UtilityClass.Replace('_', ' ')}[/color]");
        sb.AppendLine($"State [b]{ag.State}[/b] · Body {sp.BodyScaleCm * ag.Genome.ScaleFactor:0.00} cm");
        sb.AppendLine($"Energy {ag.Energy * 100f:0}%  {UiKit.Bar(ag.Energy)}");
        sb.AppendLine($"Hunger {ag.Hunger * 100f:0}%  {UiKit.Bar(ag.Hunger)}");
        if (ag.CarriedSpores > 0)
            sb.AppendLine($"Carrying [b]{ag.CarriedSpores}[/b] spores ({ag.CarriedSpeciesId ?? "mixed"})");
        sb.AppendLine($"Speed {sp.SpeedCmPerSec:0.0} cm/s · N release {sp.NReleaseEfficiency * 100f:0}%");
        return sb.ToString();
    }

    private string? RockText()
    {
        var rec = Controller.FindPlacedRock(_sel.EntityId);
        if (rec == null) return null;
        _title.Text = $"Mossy Boulder #{rec.Id}";
        return $"Position ({rec.WorldPosM.X:0.00} m, {rec.WorldPosM.Z:0.00} m)\nScale {rec.Scale:0.00} · Radius {rec.RadiusM:0.00} m\nProvides sheltered hardscape & shade.";
    }

    private string? SpringText(VivariumSimulation sim)
    {
        var sp = sim.Hydrology.Springs.FirstOrDefault(s => s.Id == _sel.EntityId);
        if (sp == null) return null;
        _title.Text = $"Water Spring #{sp.Id}";
        var wXZ = SimCore.World.HexDomain.SimToWorldXZ(sp.XCm, sp.ZCm);
        return $"World ({wXZ.X:0.00} m, {wXZ.Y:0.00} m)\nFlow rate [b]{sp.FlowRateCmPerSec:0.0}[/b] cm/s · Radius {sp.RadiusCm:0.0} cm\nContinuous uphill water source. Press Del or Remove to delete.";
    }

    private string TerrainText(VivariumSimulation sim)
    {
        var p = _sel.SimPosCm;
        int x = Math.Clamp((int)(p.X / sim.Microclimate.CellXCm), 0, MicroclimateGrid.Nx - 1);
        int z = Math.Clamp((int)(p.Z / sim.Microclimate.CellZCm), 0, MicroclimateGrid.Nz - 1);
        int idx = z * MicroclimateGrid.Nx + x;

        float depthCm = sim.Hydrology.WaterDepthCm[idx];
        _title.Text = depthCm > 0.2f ? "Shallow Water" : "Island Ground";
        string sub = sim.Microclimate.GetSubstrateNameAt(p.X, p.Z);
        float par = sim.Microclimate.SamplePar(p);
        float moist = sim.Hydrology.CapillaryMoisture[idx];
        float nitro = sim.Substrate.DissolvedNitrogen[idx];
        float moss = sim.Colonies.MossCoverage[idx];
        float lichen = sim.Colonies.LichenCoverage[idx];

        var sb = new StringBuilder();
        sb.AppendLine($"World ({_sel.WorldPosM.X:0.00} m, {_sel.WorldPosM.Z:0.00} m) · Elev {p.Y:0.0} cm");
        sb.AppendLine($"Substrate [b]{sub}[/b] · Water {depthCm:0.0} cm (table {sim.Hydrology.WaterTableCm:0.0} cm)");
        sb.AppendLine($"Light PAR  {par:0.00}  {UiKit.Bar(par)}");
        sb.AppendLine($"Moisture   {moist:0.00}  {UiKit.Bar(moist)}");
        sb.AppendLine($"Nitrogen   {nitro:0.00}  {UiKit.Bar(nitro / 1.5)}");
        sb.AppendLine($"Moss {moss * 100f:0}% · Lichen {lichen * 100f:0}%");
        return sb.ToString();
    }

    private static void AppendGenome(StringBuilder sb, Genome g)
    {
        sb.AppendLine("[b]Heritable Genome[/b] (continuous traits)");
        sb.AppendLine($"Moisture shift {g.MoistureOptShift:+0.00;-0.00;0.00}  {UiKit.Bar((g.MoistureOptShift + 0.15f) / 0.30f, 8)}");
        sb.AppendLine($"Light shift    {g.LightOptShift:+0.00;-0.00;0.00}  {UiKit.Bar((g.LightOptShift + 0.15f) / 0.30f, 8)}");
        sb.AppendLine($"Pigment shift  {g.PigmentShift:0.00}   {UiKit.Bar(g.PigmentShift, 8)}");
        sb.AppendLine($"Scale factor   ×{g.ScaleFactor:0.00}  {UiKit.Bar((g.ScaleFactor - 0.75f) / 0.55f, 8)}");
        sb.AppendLine($"Growth rate    ×{g.GrowthRateFactor:0.00}  {UiKit.Bar((g.GrowthRateFactor - 0.75f) / 0.55f, 8)}");
        sb.AppendLine($"Longevity      ×{g.LongevityFactor:0.00}  {UiKit.Bar((g.LongevityFactor - 0.80f) / 0.45f, 8)}");
    }
}
