using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace VivariumMk2.RenderClient.UI;

/// <summary>
/// Streamlined frosted-glass radial tool wheel on right-click tap.
/// Inner ring: top-level tools + Terrain, Water, Views groups.
/// Outer arc: Terrain/Water sub-tools, Camera presets, or up to 6 Recent species + "Browse all…" (opens SideDrawer).
/// </summary>
public partial class RadialMenu : Control
{
    public VivariumController Controller { get; set; } = null!;
    public UiRoot Ui { get; set; } = null!;

    private readonly List<(CaretakerToolKind Kind, Button Button)> _tools = new();
    private readonly List<(string Id, Button Button)> _groups = new();
    private readonly List<(CaretakerToolKind Kind, Button Button)> _subTools = new();
    private readonly List<Button> _outer = new();

    private GlassPanel _hub = null!;
    private Label _hubLabel = null!;
    private Control _ring = null!;
    private Vector2 _center;
    private Vector2 _openedAt;
    private Tween? _tween;

    public bool IsOpen { get; private set; }
    public const float InnerRadius = 132f, OuterRadius = 224f, ButtonSize = 68f;

    private static readonly (CaretakerToolKind Kind, string Glyph, string Name)[] Items =
    {
        (CaretakerToolKind.Inspect, "◎", "Inspect"),
        (CaretakerToolKind.PickPlant, "✂", "Prune"),
        (CaretakerToolKind.Nutrients, "✦", "Nutrients"),
        (CaretakerToolKind.Poke, "↯", "Poke"),
        (CaretakerToolKind.PlaceRock, "⬢", "Rock"),
        (CaretakerToolKind.IntroduceFlora, "❀", "Add flora"),
        (CaretakerToolKind.IntroduceFauna, "✺", "Add fauna")
    };

    private static readonly (string Id, string Glyph, string Name, CaretakerToolKind[] Members)[] Groups =
    {
        ("Terrain", "▲", "Terrain", new[] { CaretakerToolKind.TerrainRaise, CaretakerToolKind.TerrainLower, CaretakerToolKind.TerrainSmooth, CaretakerToolKind.DigCreek }),
        ("Water", "≋", "Water", new[] { CaretakerToolKind.PourWater, CaretakerToolKind.DrainWater, CaretakerToolKind.PlaceSpring }),
        ("Views", "◉", "Views", Array.Empty<CaretakerToolKind>())
    };

    private static readonly (CaretakerToolKind Kind, string Glyph, string Name)[] SubItems =
    {
        (CaretakerToolKind.TerrainRaise, "▲", "Raise"),
        (CaretakerToolKind.TerrainLower, "▼", "Lower"),
        (CaretakerToolKind.TerrainSmooth, "∿", "Smooth"),
        (CaretakerToolKind.DigCreek, "▽", "Dig creek"),
        (CaretakerToolKind.PourWater, "⇣", "Pour"),
        (CaretakerToolKind.DrainWater, "⇡", "Drain"),
        (CaretakerToolKind.PlaceSpring, "⊙", "Spring")
    };

    private static int InnerCount => Items.Length + Groups.Length;

    public static string NameOf(CaretakerToolKind k)
    {
        foreach (var i in Items) if (i.Kind == k) return i.Name;
        foreach (var i in SubItems) if (i.Kind == k) return i.Name;
        return k.ToString();
    }

    public static string GlyphOf(CaretakerToolKind k)
    {
        foreach (var i in Items) if (i.Kind == k) return i.Glyph;
        foreach (var i in SubItems) if (i.Kind == k) return i.Glyph;
        return "•";
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        Visible = false;

        _ring = new Control { Name = "Ring", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_ring);

        _hub = new GlassPanel(8, 8, SurfaceTier.Drawer) { Name = "Hub", Circle = true, CustomMinimumSize = new Vector2(92, 92) };
        _hubLabel = UiKit.Label("", 12, UiKit.Text, wrap: true);
        _hubLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _hubLabel.VerticalAlignment = VerticalAlignment.Center;
        _hub.AddChild(_hubLabel);
        _ring.AddChild(_hub);

        foreach (var (kind, glyph, name) in Items)
        {
            var b = MakeButton("Tool_" + kind, $"{glyph}\n{name}", () => Choose(kind));
            b.MouseEntered += () => _hubLabel.Text = name;
            _tools.Add((kind, b));
        }
        foreach (var (id, glyph, name, _) in Groups)
        {
            var b = MakeButton("Group_" + id, $"{glyph}\n{name}", () => OpenGroup(id));
            b.MouseEntered += () => _hubLabel.Text = name;
            _groups.Add((id, b));
        }
        foreach (var (kind, glyph, name) in SubItems)
        {
            var b = MakeButton("Tool_" + kind, $"{glyph}\n{name}", () => { Controller.SetTool(kind); Close(); });
            b.MouseEntered += () => _hubLabel.Text = name;
            _subTools.Add((kind, b));
        }
    }

    private Button MakeButton(string name, string text, Action pressed, float size = ButtonSize, int fontSize = 11)
    {
        var b = new Button
        {
            Name = name,
            Text = text,
            FocusMode = FocusModeEnum.None,
            CustomMinimumSize = new Vector2(size, size),
            Visible = false,
            ToggleMode = true,
            ClipText = true
        };
        b.AddThemeFontSizeOverride("font_size", fontSize);

        StyleBoxFlat Disc(Color c, Color border)
        {
            var s = new StyleBoxFlat { BgColor = c, BorderColor = border };
            s.SetCornerRadiusAll((int)(size / 2f) - 1);
            s.SetBorderWidthAll(1);
            s.AntiAliasingSize = 1.2f;
            s.ShadowColor = new Color(0, 0, 0, 0.38f);
            s.ShadowSize = 8;
            return s;
        }

        b.AddThemeStyleboxOverride("normal", Disc(new Color(0.05f, 0.08f, 0.10f, 0.86f), new Color(1, 1, 1, 0.13f)));
        b.AddThemeStyleboxOverride("hover", Disc(new Color(0.11f, 0.21f, 0.22f, 0.94f), UiKit.Accent));
        b.AddThemeStyleboxOverride("pressed", Disc(new Color(0.16f, 0.44f, 0.36f, 0.96f), UiKit.AccentSoft));
        b.AddThemeStyleboxOverride("hover_pressed", Disc(new Color(0.20f, 0.50f, 0.42f, 0.98f), UiKit.AccentSoft));
        b.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        b.Pressed += pressed;
        _ring.AddChild(b);
        return b;
    }

    private static float InnerAngle(int index) => -Mathf.Pi / 2f + index * Mathf.Tau / InnerCount;

    public void Open(Vector2 at)
    {
        _openedAt = at;
        PlaceCenter(OuterRadius);
        ClearOuter();
        var current = Controller.ActiveTool;
        for (int i = 0; i < InnerCount; i++)
        {
            var b = i < _tools.Count ? _tools[i].Button : _groups[i - _tools.Count].Button;
            b.Visible = true;
            bool on = i < _tools.Count
                ? _tools[i].Kind == current
                : Array.IndexOf(Groups[i - _tools.Count].Members, current) >= 0;
            b.SetPressedNoSignal(on);
        }
        _hub.Size = _hub.CustomMinimumSize;
        LayoutInner();
        _hubLabel.Text = NameOf(current);
        Visible = true;
        IsOpen = true;
        _ring.PivotOffset = _center;
        _ring.Scale = new Vector2(0.75f, 0.75f);
        _ring.Modulate = new Color(1, 1, 1, 0);
        _tween?.Kill();
        _tween = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        _tween.TweenProperty(_ring, "scale", Vector2.One, 0.16);
        _tween.TweenProperty(_ring, "modulate:a", 1.0f, 0.12);
    }

    private void PlaceCenter(float radius, float btnSize = ButtonSize)
    {
        var vp = GetViewportRect().Size;
        float margin = radius + btnSize / 2f + 14f;
        _center = new Vector2(
            Mathf.Clamp(_openedAt.X, margin, Math.Max(margin, vp.X - margin)),
            Mathf.Clamp(_openedAt.Y, margin, Math.Max(margin, vp.Y - margin)));
        _ring.PivotOffset = _center;
    }

    private void LayoutInner()
    {
        for (int i = 0; i < InnerCount; i++)
        {
            var b = i < _tools.Count ? _tools[i].Button : _groups[i - _tools.Count].Button;
            b.Position = _center + Vector2.FromAngle(InnerAngle(i)) * InnerRadius - b.CustomMinimumSize / 2f;
        }
        _hub.Position = _center - _hub.CustomMinimumSize / 2f;
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _tween?.Kill();
        Visible = false;
        foreach (var (_, b) in _tools) b.Visible = false;
        foreach (var (_, b) in _groups) b.Visible = false;
        ClearOuter();
    }

    private void Choose(CaretakerToolKind kind)
    {
        Controller.SetTool(kind);
        if (kind is CaretakerToolKind.IntroduceFlora or CaretakerToolKind.IntroduceFauna && IsOpen)
        {
            ShowRecentSpecies(kind == CaretakerToolKind.IntroduceFauna);
            return;
        }
        Close();
    }

    private void OpenGroup(string id)
    {
        int gi = Array.FindIndex(Groups, g => g.Id == id);
        var members = Groups[gi].Members;
        if (!IsOpen) { if (members.Length > 0) Controller.SetTool(members[0]); return; }
        ClearOuter();
        foreach (var (gid, b) in _groups) b.SetPressedNoSignal(gid == id);

        if (id == "Views")
        {
            int viewsIdx = _tools.Count + gi;
            var viewDefs = new (int Preset, string Glyph, string Name)[]
            {
                (1, "⬡", "Island"),
                (2, "≈", "Creek"),
                (3, "♣", "Tree"),
                (4, "⛰", "Rim")
            };
            var made = new List<Button>();
            foreach (var (preset, glyph, name) in viewDefs)
            {
                var p = preset;
                var b = MakeButton("View_" + p, $"{glyph}\n{name}", () => { Ui.WorldLensBar.SelectCamera(p); Close(); });
                b.MouseEntered += () => _hubLabel.Text = "Camera: " + name;
                _outer.Add(b);
                made.Add(b);
            }
            FanOut(InnerAngle(viewsIdx), made);
            _hubLabel.Text = "Camera views";
            return;
        }

        var buttons = _subTools.FindAll(t => Array.IndexOf(members, t.Kind) >= 0);
        FanOut(InnerAngle(_tools.Count + gi), buttons.ConvertAll(t => t.Button));
        foreach (var (kind, b) in buttons) b.SetPressedNoSignal(kind == Controller.ActiveTool);
        _hubLabel.Text = Groups[gi].Name;
    }

    private void ShowRecentSpecies(bool fauna)
    {
        ClearOuter();
        int toolIndex = _tools.FindIndex(t => t.Kind == (fauna ? CaretakerToolKind.IntroduceFauna : CaretakerToolKind.IntroduceFlora));
        var made = new List<Button>();

        var recents = fauna ? Ui.SideDrawer.RecentFaunaIds : Ui.SideDrawer.RecentFloraIds;
        IEnumerable<(string Id, string Name)> picks;
        if (fauna)
        {
            var byId = Controller.Sim.Species.Fauna;
            var ordered = recents.Where(byId.ContainsKey)
                .Concat(Controller.Sim.Species.FaunaList.Select(s => s.SpeciesId).Where(id => !recents.Contains(id)))
                .Take(6);
            picks = ordered.Select(id => (id, byId[id].DisplayName));
        }
        else
        {
            var byId = Controller.Sim.Species.Flora;
            var ordered = recents.Where(byId.ContainsKey)
                .Concat(Controller.Sim.Species.FloraList.Select(s => s.SpeciesId).Where(id => !recents.Contains(id)))
                .Take(6);
            picks = ordered.Select(id => (id, byId[id].DisplayName));
        }

        foreach (var (id, name) in picks)
        {
            string sid = id;
            string sname = name;
            var b = MakeButton("Recent_" + sid, ShortWrap(sname), () =>
            {
                Controller.ChooseSpecies(sid, fauna);
                Ui.SideDrawer.RecordRecentSpecies(sid, fauna);
                Close();
            }, 64f, 10);
            b.SetPressedNoSignal(sid == (fauna ? Controller.SelectedFaunaId : Controller.SelectedFloraId));
            b.MouseEntered += () => _hubLabel.Text = sname;
            _outer.Add(b);
            made.Add(b);
        }

        var browseBtn = MakeButton("Species_BrowseAll", "⌕\nBrowse\nall…", () =>
        {
            Close();
            Ui.SideDrawer.Open("Species", fauna ? "fauna" : "all");
        }, 64f, 11);
        browseBtn.MouseEntered += () => _hubLabel.Text = "Open Species Drawer";
        _outer.Add(browseBtn);
        made.Add(browseBtn);

        FanOut(InnerAngle(toolIndex), made, 64f);
        _hubLabel.Text = fauna ? "Recent fauna" : "Recent flora";
    }

    private static string ShortWrap(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length <= 1) return name;
        if (words.Length == 2) return words[0] + "\n" + words[1];
        return words[0] + "\n" + words[1];
    }

    private void FanOut(float baseAng, List<Button> buttons, float btnSize = ButtonSize)
    {
        if (buttons.Count == 0) return;
        const float Gap = 8f;
        int n = buttons.Count;
        float step = Math.Min((btnSize + Gap) / OuterRadius, Mathf.Tau / n);
        for (int i = 0; i < n; i++)
        {
            float ang = baseAng + (i - (n - 1) / 2f) * step;
            buttons[i].Position = _center + Vector2.FromAngle(ang) * OuterRadius - buttons[i].CustomMinimumSize / 2f;
            buttons[i].Visible = true;
        }
    }

    private void ClearOuter()
    {
        foreach (var b in _outer)
        {
            b.Visible = false;
            if (b.GetParent() == _ring) _ring.RemoveChild(b);
            b.QueueFree();
        }
        _outer.Clear();
        foreach (var (_, b) in _subTools) b.Visible = false;
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton mb && mb.Pressed)
        {
            Close();
            AcceptEvent();
        }
    }
}
