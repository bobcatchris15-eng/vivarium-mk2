using System;
using Godot;

namespace VivariumMk2.RenderClient.UI;

/// <summary>
/// Design tokens, Theme factory, and consistent frosted-glass control builders
/// for the Glasshouse Observatory UI.
/// </summary>
public static class UiKit
{
    // Semantic ecosystem palette
    public static readonly Color PanelBg = new(0.043f, 0.063f, 0.078f, 0.82f);
    public static readonly Color CardBg = new(1f, 1f, 1f, 0.055f);
    public static readonly Color CardHoverBg = new(1f, 1f, 1f, 0.10f);
    public static readonly Color CardBorder = new(1f, 1f, 1f, 0.09f);

    public static readonly Color Accent = new(0.36f, 0.78f, 0.59f);       // Botanical Sage #5CC896
    public static readonly Color AccentSoft = new(0.54f, 0.85f, 0.66f);   // Soft Sage #8AD8A8
    public static readonly Color Gold = new(0.90f, 0.71f, 0.35f);         // Canopy Gold #E6B45A
    public static readonly Color Water = new(0.36f, 0.70f, 0.91f);        // Hydrology Cerulean #5CB3E8
    public static readonly Color Warn = new(0.91f, 0.47f, 0.41f);         // Terracotta Alert #E87868
    public static readonly Color Good = new(0.45f, 0.92f, 0.60f);

    public static readonly Color Text = new(0.93f, 0.95f, 0.96f);         // #EDF3F5
    public static readonly Color Muted = new(0.59f, 0.66f, 0.70f);        // #96A8B2
    public static readonly Color Subtle = new(0.37f, 0.44f, 0.48f);       // #5E707A

    public static Theme BuildTheme(float scale = 1.0f)
    {
        var t = new Theme { DefaultFontSize = (int)MathF.Round(13 * scale) };

        StyleBoxFlat MakeBox(Color bg, Color? border = null, int corner = 8, float padH = 10, float padV = 5)
        {
            var s = new StyleBoxFlat { BgColor = bg };
            s.SetCornerRadiusAll((int)MathF.Round(corner * scale));
            if (border.HasValue)
            {
                s.BorderColor = border.Value;
                s.SetBorderWidthAll(1);
            }
            s.ContentMarginLeft = s.ContentMarginRight = padH * scale;
            s.ContentMarginTop = s.ContentMarginBottom = padV * scale;
            return s;
        }

        // PanelContainer (cards inside drawers/modals)
        t.SetStylebox("panel", "PanelContainer", MakeBox(CardBg, CardBorder, 10, 10, 8));

        // Buttons
        t.SetStylebox("normal", "Button", MakeBox(new Color(1f, 1f, 1f, 0.08f), new Color(1f, 1f, 1f, 0.10f)));
        t.SetStylebox("hover", "Button", MakeBox(new Color(1f, 1f, 1f, 0.16f), new Color(1f, 1f, 1f, 0.18f)));
        t.SetStylebox("pressed", "Button", MakeBox(new Color(0.36f, 0.78f, 0.59f, 0.28f), new Color(0.36f, 0.78f, 0.59f, 0.60f)));
        t.SetStylebox("hover_pressed", "Button", MakeBox(new Color(0.36f, 0.78f, 0.59f, 0.36f), new Color(0.36f, 0.78f, 0.59f, 0.75f)));
        t.SetStylebox("disabled", "Button", MakeBox(new Color(1f, 1f, 1f, 0.03f), new Color(1f, 1f, 1f, 0.05f)));
        t.SetStylebox("focus", "Button", new StyleBoxEmpty());
        t.SetColor("font_color", "Button", Text);
        t.SetColor("font_hover_color", "Button", Colors.White);
        t.SetColor("font_pressed_color", "Button", AccentSoft);
        t.SetColor("font_disabled_color", "Button", Subtle);

        // OptionButton
        t.SetStylebox("normal", "OptionButton", MakeBox(new Color(0.10f, 0.15f, 0.19f, 0.90f), new Color(1f, 1f, 1f, 0.14f)));
        t.SetStylebox("hover", "OptionButton", MakeBox(new Color(0.14f, 0.21f, 0.26f, 0.95f), new Color(1f, 1f, 1f, 0.22f)));
        t.SetStylebox("pressed", "OptionButton", MakeBox(new Color(0.16f, 0.30f, 0.28f, 0.95f), Accent));
        t.SetStylebox("focus", "OptionButton", new StyleBoxEmpty());
        t.SetColor("font_color", "OptionButton", Text);

        // PopupMenu (dropdowns)
        var popBg = MakeBox(new Color(0.06f, 0.09f, 0.11f, 0.96f), new Color(1f, 1f, 1f, 0.16f), 10, 6, 6);
        t.SetStylebox("panel", "PopupMenu", popBg);
        t.SetStylebox("hover", "PopupMenu", MakeBox(new Color(0.36f, 0.78f, 0.59f, 0.25f), null, 6, 8, 4));
        t.SetColor("font_color", "PopupMenu", Text);
        t.SetColor("font_hover_color", "PopupMenu", Colors.White);

        // LineEdit
        t.SetStylebox("normal", "LineEdit", MakeBox(new Color(0.04f, 0.06f, 0.08f, 0.85f), new Color(1f, 1f, 1f, 0.14f), 10, 10, 6));
        t.SetStylebox("focus", "LineEdit", MakeBox(new Color(0.05f, 0.08f, 0.10f, 0.95f), Accent, 10, 10, 6));
        t.SetColor("font_color", "LineEdit", Text);
        t.SetColor("font_placeholder_color", "LineEdit", Subtle);

        // HSlider
        var sliderTrack = new StyleBoxFlat { BgColor = new Color(1f, 1f, 1f, 0.16f) };
        sliderTrack.SetCornerRadiusAll(3);
        sliderTrack.ContentMarginTop = sliderTrack.ContentMarginBottom = 2;
        var sliderFill = new StyleBoxFlat { BgColor = Accent };
        sliderFill.SetCornerRadiusAll(3);
        sliderFill.ContentMarginTop = sliderFill.ContentMarginBottom = 2;
        t.SetStylebox("slider", "HSlider", sliderTrack);
        t.SetStylebox("grabber_area", "HSlider", sliderFill);
        t.SetStylebox("grabber_area_highlight", "HSlider", sliderFill);

        // HSeparator
        var sep = new StyleBoxLine { Color = new Color(1f, 1f, 1f, 0.10f), Thickness = 1 };
        t.SetStylebox("separator", "HSeparator", sep);
        var vsep = new StyleBoxLine { Color = new Color(1f, 1f, 1f, 0.12f), Thickness = 1, Vertical = true };
        t.SetStylebox("separator", "VSeparator", vsep);

        // Scrollbar
        var scrollGrab = new StyleBoxFlat { BgColor = new Color(1f, 1f, 1f, 0.18f) };
        scrollGrab.SetCornerRadiusAll(4);
        var scrollGrabHover = new StyleBoxFlat { BgColor = new Color(1f, 1f, 1f, 0.30f) };
        scrollGrabHover.SetCornerRadiusAll(4);
        t.SetStylebox("scroll", "VScrollBar", new StyleBoxEmpty());
        t.SetStylebox("grabber", "VScrollBar", scrollGrab);
        t.SetStylebox("grabber_highlight", "VScrollBar", scrollGrabHover);
        t.SetStylebox("grabber_pressed", "VScrollBar", scrollGrabHover);

        t.SetColor("font_color", "CheckBox", Text);
        t.SetColor("font_color", "Label", Text);
        t.SetColor("default_color", "RichTextLabel", Text);
        return t;
    }

    public static void StylePillButton(Button b, bool active = false, Color? accent = null, int corner = 999, float padH = 10f, float padV = 4f)
    {
        var ac = accent ?? Accent;
        StyleBoxFlat Box(Color bg, Color? border = null)
        {
            var s = new StyleBoxFlat { BgColor = bg };
            s.SetCornerRadiusAll(corner);
            if (border.HasValue)
            {
                s.BorderColor = border.Value;
                s.SetBorderWidthAll(1);
            }
            s.ContentMarginLeft = s.ContentMarginRight = padH;
            s.ContentMarginTop = s.ContentMarginBottom = padV;
            return s;
        }

        if (active)
        {
            var bg = new Color(ac.R, ac.G, ac.B, 0.24f);
            var bgHover = new Color(ac.R, ac.G, ac.B, 0.34f);
            var rim = new Color(ac.R, ac.G, ac.B, 0.58f);
            b.AddThemeStyleboxOverride("normal", Box(bg, rim));
            b.AddThemeStyleboxOverride("hover", Box(bgHover, rim));
            b.AddThemeStyleboxOverride("pressed", Box(bgHover, rim));
            b.AddThemeColorOverride("font_color", new Color(
                Mathf.Min(1f, ac.R + 0.20f),
                Mathf.Min(1f, ac.G + 0.14f),
                Mathf.Min(1f, ac.B + 0.14f)));
            b.AddThemeColorOverride("font_hover_color", Colors.White);
        }
        else
        {
            b.AddThemeStyleboxOverride("normal", Box(new Color(1f, 1f, 1f, 0.04f), new Color(1f, 1f, 1f, 0.06f)));
            b.AddThemeStyleboxOverride("hover", Box(new Color(1f, 1f, 1f, 0.13f), new Color(1f, 1f, 1f, 0.14f)));
            b.AddThemeStyleboxOverride("pressed", Box(new Color(ac.R, ac.G, ac.B, 0.26f), new Color(ac.R, ac.G, ac.B, 0.55f)));
            b.AddThemeColorOverride("font_color", new Color(0.84f, 0.88f, 0.91f));
            b.AddThemeColorOverride("font_hover_color", Colors.White);
        }
    }

    public static void StyleSegmentedButton(Button b, bool active, Color? accent = null)
    {
        var ac = accent ?? Accent;
        StyleBoxFlat Box(Color bg, Color? border = null)
        {
            var s = new StyleBoxFlat { BgColor = bg };
            s.SetCornerRadiusAll(999);
            if (border.HasValue)
            {
                s.BorderColor = border.Value;
                s.SetBorderWidthAll(1);
            }
            s.ContentMarginLeft = s.ContentMarginRight = 8;
            s.ContentMarginTop = s.ContentMarginBottom = 3;
            return s;
        }

        if (active)
        {
            b.AddThemeStyleboxOverride("normal", Box(new Color(ac.R, ac.G, ac.B, 0.26f), new Color(ac.R, ac.G, ac.B, 0.45f)));
            b.AddThemeStyleboxOverride("hover", Box(new Color(ac.R, ac.G, ac.B, 0.34f), new Color(ac.R, ac.G, ac.B, 0.55f)));
            b.AddThemeColorOverride("font_color", Colors.White);
        }
        else
        {
            b.AddThemeStyleboxOverride("normal", Box(new Color(0f, 0f, 0f, 0f)));
            b.AddThemeStyleboxOverride("hover", Box(new Color(1f, 1f, 1f, 0.10f)));
            b.AddThemeColorOverride("font_color", Muted);
            b.AddThemeColorOverride("font_hover_color", Colors.White);
        }
    }

    public static PanelContainer Card(string name, Control content, Color? bg = null, Color? border = null)
    {
        var p = new PanelContainer { Name = name, MouseFilter = Control.MouseFilterEnum.Stop };
        var s = new StyleBoxFlat
        {
            BgColor = bg ?? CardBg,
            BorderColor = border ?? CardBorder
        };
        s.SetCornerRadiusAll(10);
        s.SetBorderWidthAll(1);
        s.ContentMarginLeft = s.ContentMarginRight = 10;
        s.ContentMarginTop = s.ContentMarginBottom = 8;
        p.AddThemeStyleboxOverride("panel", s);
        p.AddChild(content);
        return p;
    }

    public static PanelContainer PillContainer(Color? bg = null)
    {
        var p = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        var s = new StyleBoxFlat { BgColor = bg ?? new Color(0f, 0f, 0f, 0.28f) };
        s.SetCornerRadiusAll(999);
        s.ContentMarginLeft = s.ContentMarginRight = 3;
        s.ContentMarginTop = s.ContentMarginBottom = 2;
        p.AddThemeStyleboxOverride("panel", s);
        return p;
    }

    public static Label Label(string text, int size = 0, Color? color = null, bool wrap = false)
    {
        var l = new Label { Text = text };
        if (size > 0) l.AddThemeFontSizeOverride("font_size", size);
        if (color.HasValue) l.AddThemeColorOverride("font_color", color.Value);
        if (wrap) l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return l;
    }

    public static Button Button(string name, string text, Action onPressed, string? tooltip = null, bool toggle = false)
    {
        var b = new Button
        {
            Name = name,
            Text = text,
            TooltipText = tooltip ?? "",
            ToggleMode = toggle,
            FocusMode = Control.FocusModeEnum.None
        };
        b.Pressed += onPressed;
        return b;
    }

    public static RichTextLabel Rich(string name, float minHeight = 0) => new()
    {
        Name = name,
        BbcodeEnabled = true,
        FitContent = true,
        ScrollActive = false,
        CustomMinimumSize = new Vector2(0, minHeight),
        SelectionEnabled = false
    };

    public static HSlider Slider(string name, double min, double max, double step, double value, Action<double> changed, float minWidth = 140f)
    {
        var s = new HSlider
        {
            Name = name,
            MinValue = min,
            MaxValue = max,
            Step = step,
            Value = value,
            CustomMinimumSize = new Vector2(minWidth, 16),
            FocusMode = Control.FocusModeEnum.None
        };
        s.ValueChanged += v => changed(v);
        return s;
    }

    public static HBoxContainer Row(params Control[] children)
    {
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", 6);
        foreach (var c in children) h.AddChild(c);
        return h;
    }

    public static VBoxContainer Column(params Control[] children)
    {
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", 6);
        foreach (var c in children) v.AddChild(c);
        return v;
    }

    public static Control Spacer(bool expand = true) => new()
    {
        SizeFlagsHorizontal = expand ? Control.SizeFlags.ExpandFill : Control.SizeFlags.Fill,
        MouseFilter = Control.MouseFilterEnum.Ignore
    };

    public static VSeparator VDivider(float height = 18f) => new()
    {
        CustomMinimumSize = new Vector2(1, height),
        SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        MouseFilter = Control.MouseFilterEnum.Ignore
    };
}
