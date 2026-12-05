using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace VivariumMk2.RenderClient.UI;

/// <summary>
/// Frosted-glass radial tool wheel that pops up at the cursor on a right-click tap.
/// Inner ring: direct tools + Terrain, Water, Views groups.
/// Add flora opens 5 placement drawers (+ Catalog shortcut) before fanning species onto concentric outer rings.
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
    public const float InnerRadius = 140f, OuterRadius = 240f, ButtonSize = 70f;

    private static readonly (CaretakerToolKind Kind, string Glyph, string Name)[] Items =
    {
        (CaretakerToolKind.Inspect, "◎", "Inspect"),
        (CaretakerToolKind.PickPlant, "✂", "Pick plant"),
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
        (CaretakerToolKind.DrainWater, "⇡", "Soak up"),
        (CaretakerToolKind.PlaceSpring, "⊙", "Spring")
    };

    private static readonly (string Id, string Glyph, string ButtonName, string FullName)[] FloraGroups =
    {
        ("moss_lichen", "▧", "Moss &\nlichen", "Moss & lichen"),
        ("terrestrial", "♧", "Terrestrial", "Terrestrial flora"),
        ("waterside_aquatic", "≈", "Waterside &\naquatic", "Waterside & aquatic"),
        ("decomposer", "◌", "Decomposers", "Decomposers & fungi"),
        ("woody", "♣", "Shrubs", "Woody & climbers")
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

        _hub = new GlassPanel(6, 6) { Name = "Hub", Circle = true, CustomMinimumSize = new Vector2(96, 96) };
        _hubLabel = UiKit.Label("", 13, UiKit.Text, wrap: true);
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

    private Button MakeButton(string name, string text, Action pressed, float size = ButtonSize, int fontSize = 12)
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
            s.ShadowColor = new Color(0, 0, 0, 0.35f);
            s.ShadowSize = 6;
            return s;
        }

        b.AddThemeStyleboxOverride("normal", Disc(new Color(0.07f, 0.10f, 0.13f, 0.84f), new Color(1, 1, 1, 0.12f)));
        b.AddThemeStyleboxOverride("hover", Disc(new Color(0.14f, 0.24f, 0.26f, 0.94f), UiKit.Accent));
        b.AddThemeStyleboxOverride("pressed", Disc(new Color(0.16f, 0.46f, 0.38f, 0.96f), new Color(0.6f, 1f, 0.85f, 0.9f)));
        b.AddThemeStyleboxOverride("hover_pressed", Disc(new Color(0.20f, 0.52f, 0.44f, 0.98f), new Color(0.7f, 1f, 0.9f, 1f)));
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
        _ring.Scale = new Vector2(0.7f, 0.7f);
        _ring.Modulate = new Color(1, 1, 1, 0);
        _tween?.Kill();
        _tween = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        _tween.TweenProperty(_ring, "scale", Vector2.One, 0.16);
        _tween.TweenProperty(_ring, "modulate:a", 1.0f, 0.12);
    }

    private void PlaceCenter(float radius, float btnSize = ButtonSize)
    {
        var vp = GetViewportRect().Size;
        float margin = radius + btnSize / 2f + 12f;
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
            ShowSpecies(kind == CaretakerToolKind.IntroduceFauna);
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
                var b = MakeButton("View_" + p, $"{glyph}\n{name}", () => { Controller.CameraRig.SetPreset(p); Close(); });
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

    private void ShowSpecies(bool fauna)
    {
        if (!fauna) { ShowFloraGroups(); return; }
        ClearOuter();
        int toolIndex = _tools.FindIndex(t => t.Kind == CaretakerToolKind.IntroduceFauna);
        var made = new List<Button>();
        foreach (var sp in Controller.Sim.Species.FaunaList)
        {
            var id = sp.SpeciesId;
            var name = sp.DisplayName;
            var b = MakeButton("Species_" + id, ShortWrap(name), () =>
            {
                Controller.ChooseSpecies(id, fauna: true);
                Close();
            }, 64f, 11);
            b.SetPressedNoSignal(id == Controller.SelectedFaunaId);
            b.MouseEntered += () => _hubLabel.Text = $"{name}\n({sp.Medium})";
            _outer.Add(b);
            made.Add(b);
        }
        FanOut(InnerAngle(toolIndex), made, 64f);
        _hubLabel.Text = "Choose an animal";
    }

    private void ShowFloraGroups()
    {
        ClearOuter();
        int toolIndex = _tools.FindIndex(t => t.Kind == CaretakerToolKind.IntroduceFlora);
        var made = new List<Button>();
        var currentGroup = Controller.Sim.Species.Flora.TryGetValue(Controller.SelectedFloraId, out var cur) ? cur.PlacementGroup : "";
        foreach (var (gid, glyph, buttonName, fullName) in FloraGroups)
        {
            var g = gid;
            var fn = fullName;
            var b = MakeButton("FloraGroup_" + g, $"{glyph}\n{buttonName}", () => ShowFloraSpecies(g, fn));
            b.SetPressedNoSignal(currentGroup == g);
            b.MouseEntered += () => _hubLabel.Text = fn;
            _outer.Add(b);
            made.Add(b);
        }
        var catBtn = MakeButton("FloraGroup_Catalog", "⌕\nCatalog", () =>
        {
            Close();
            Ui.Windows.Open("Catalog");
        });
        catBtn.MouseEntered += () => _hubLabel.Text = "Search all 130 species";
        _outer.Add(catBtn);
        made.Add(catBtn);

        FanOut(InnerAngle(toolIndex), made);
        _hubLabel.Text = "Choose flora group";
    }

    private void ShowFloraSpecies(string groupId, string groupLabel)
    {
        ClearOuter();
        int toolIndex = _tools.FindIndex(t => t.Kind == CaretakerToolKind.IntroduceFlora);
        var list = Controller.Sim.Species.FloraList.Where(s => s.PlacementGroup == groupId).OrderBy(s => s.DisplayName).ToList();
        bool compact = list.Count > 18;
        float btnSize = compact ? 58f : 66f;
        int fontSize = compact ? 10 : 11;

        var made = new List<Button>();
        var back = MakeButton("FloraGroup_Back", "↩\nFlora", ShowFloraGroups, btnSize, fontSize);
        back.MouseEntered += () => _hubLabel.Text = "Back to flora groups";
        _outer.Add(back);
        made.Add(back);

        foreach (var sp in list)
        {
            var id = sp.SpeciesId;
            var name = sp.DisplayName;
            var b = MakeButton("Species_" + id, ShortWrap(name), () =>
            {
                Controller.ChooseSpecies(id, fauna: false);
                Close();
            }, btnSize, fontSize);
            b.SetPressedNoSignal(id == Controller.SelectedFloraId);
            b.MouseEntered += () => _hubLabel.Text = name;
            _outer.Add(b);
            made.Add(b);
        }
        FanOut(InnerAngle(toolIndex), made, btnSize);
        _hubLabel.Text = groupLabel;
    }

    private static string ShortWrap(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length <= 1) return name;
        if (words.Length == 2) return words[0] + "\n" + words[1];
        return words[0] + "\n" + words[1] + "\n" + string.Join(" ", words.Skip(2));
    }

    private void FanOut(float baseAng, List<Button> buttons, float btnSize = ButtonSize)
    {
        if (buttons.Count == 0) return;
        const float Gap = 8f;
        var rings = new List<(float Radius, int Count)>();
        int left = buttons.Count;
        for (float r = OuterRadius; left > 0; r += btnSize + Gap)
        {
            int cap = Math.Max(1, (int)(Mathf.Tau * r / (btnSize + Gap)));
            int n = Math.Min(cap, left);
            rings.Add((r, n));
            left -= n;
        }
        float outer = rings[^1].Radius;
        if (outer > OuterRadius || btnSize != ButtonSize)
        {
            PlaceCenter(outer, btnSize);
            LayoutInner();
        }
        int k = 0;
        foreach (var (r, n) in rings)
        {
            float step = Math.Min((btnSize + Gap) / r, Mathf.Tau / n);
            for (int i = 0; i < n; i++, k++)
            {
                float ang = baseAng + (i - (n - 1) / 2f) * step;
                buttons[k].Position = _center + Vector2.FromAngle(ang) * r - buttons[k].CustomMinimumSize / 2f;
                buttons[k].Visible = true;
            }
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

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (IsOpen && e is InputEventKey k && k.Pressed && k.Keycode == Key.Escape)
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }
}
