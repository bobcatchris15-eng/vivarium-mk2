using System;
using System.Collections.Generic;
using Godot;

namespace VivariumMk2.RenderClient.UI;

/// <summary>Smooth rounded progress/telemetry bar replacing ASCII block bars.</summary>
public partial class MeterBar : Control
{
    private float _value;
    private Color _fillColor = UiKit.Accent;
    private Color _trackColor = new(1f, 1f, 1f, 0.11f);

    public float Value
    {
        get => _value;
        set
        {
            float clamped = Mathf.Clamp(value, 0f, 1f);
            if (Mathf.IsEqualApprox(_value, clamped)) return;
            _value = clamped;
            QueueRedraw();
        }
    }

    public Color FillColor
    {
        get => _fillColor;
        set { _fillColor = value; QueueRedraw(); }
    }

    public MeterBar(float height = 6f, Color? fillColor = null)
    {
        CustomMinimumSize = new Vector2(40f, height);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        MouseFilter = MouseFilterEnum.Ignore;
        if (fillColor.HasValue) _fillColor = fillColor.Value;
    }

    public override void _Draw()
    {
        float h = Size.Y;
        float r = h * 0.5f;
        DrawRoundedBar(Vector2.Zero, Size, r, _trackColor);
        float fillW = Size.X * _value;
        if (fillW >= 2f)
            DrawRoundedBar(Vector2.Zero, new Vector2(Mathf.Max(h, fillW), h), r, _fillColor);
    }

    private void DrawRoundedBar(Vector2 pos, Vector2 size, float radius, Color col)
    {
        var sb = new StyleBoxFlat { BgColor = col };
        sb.SetCornerRadiusAll((int)MathF.Ceiling(radius));
        DrawStyleBox(sb, new Rect2(pos, size));
    }
}

/// <summary>
/// Shows a species' preferred ecological niche range [MinOpt, MaxOpt] as a bracketed zone
/// with a live marker dot for the current terrain value.
/// </summary>
public partial class NicheRangeBar : Control
{
    private float _minOpt = 0.2f;
    private float _maxOpt = 0.8f;
    private float _current = 0.5f;
    private Color _color = UiKit.Accent;

    public NicheRangeBar(Color? color = null)
    {
        CustomMinimumSize = new Vector2(120f, 14f);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Ignore;
        if (color.HasValue) _color = color.Value;
    }

    public void SetRange(float minOpt, float maxOpt, float current, Color? color = null)
    {
        _minOpt = Mathf.Clamp(minOpt, 0f, 1f);
        _maxOpt = Mathf.Clamp(Mathf.Max(_minOpt + 0.02f, maxOpt), 0f, 1f);
        _current = Mathf.Clamp(current, 0f, 1f);
        if (color.HasValue) _color = color.Value;
        QueueRedraw();
    }

    public override void _Draw()
    {
        float w = Size.X;
        float h = Size.Y;
        float trackH = 6f;
        float trackY = (h - trackH) * 0.5f;

        // Track
        var trackSb = new StyleBoxFlat { BgColor = new Color(1f, 1f, 1f, 0.11f) };
        trackSb.SetCornerRadiusAll(3);
        DrawStyleBox(trackSb, new Rect2(0, trackY, w, trackH));

        // Preferred niche bracket
        float x0 = _minOpt * w;
        float x1 = _maxOpt * w;
        var zoneSb = new StyleBoxFlat
        {
            BgColor = new Color(_color.R, _color.G, _color.B, 0.28f),
            BorderColor = new Color(_color.R, _color.G, _color.B, 0.72f)
        };
        zoneSb.SetCornerRadiusAll(3);
        zoneSb.SetBorderWidthAll(1);
        DrawStyleBox(zoneSb, new Rect2(x0, trackY - 1f, Mathf.Max(4f, x1 - x0), trackH + 2f));

        // Live marker dot
        bool inside = _current >= _minOpt - 0.03f && _current <= _maxOpt + 0.03f;
        Color dotCol = inside ? _color : UiKit.Warn;
        float cx = Mathf.Clamp(_current * w, 5f, w - 5f);
        float cy = h * 0.5f;
        DrawCircle(new Vector2(cx, cy), 5.2f, new Color(0.04f, 0.06f, 0.08f, 0.95f));
        DrawCircle(new Vector2(cx, cy), 3.6f, dotCol);
    }
}

/// <summary>Antialiased filled area sparkline for ecosystem analytics.</summary>
public partial class AreaSparkline : Control
{
    public List<float> Values { get; } = new();
    public Color LineColor { get; set; } = UiKit.Accent;

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(180f, 38f);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public void SetValues(IEnumerable<float> v)
    {
        Values.Clear();
        Values.AddRange(v);
        QueueRedraw();
    }

    public override void _Draw()
    {
        // Subtle horizontal guide lines
        DrawLine(new Vector2(0, Size.Y * 0.5f), new Vector2(Size.X, Size.Y * 0.5f), new Color(1f, 1f, 1f, 0.05f), 1f);
        DrawLine(new Vector2(0, Size.Y - 1f), new Vector2(Size.X, Size.Y - 1f), new Color(1f, 1f, 1f, 0.07f), 1f);

        if (Values.Count < 2) return;
        float min = float.MaxValue, max = float.MinValue;
        foreach (var v in Values)
        {
            if (v < min) min = v;
            if (v > max) max = v;
        }
        float span = MathF.Max(1e-4f, max - min);
        if (max < 1f && min >= 0f) { min = 0f; span = MathF.Max(0.1f, max); }

        int count = Values.Count;
        var pts = new Vector2[count];
        var poly = new Vector2[count + 2];
        for (int i = 0; i < count; i++)
        {
            float x = i * Size.X / (count - 1);
            float norm = (Values[i] - min) / span;
            float y = Size.Y - 4f - norm * (Size.Y - 8f);
            pts[i] = new Vector2(x, y);
            poly[i] = pts[i];
        }
        poly[count] = new Vector2(Size.X, Size.Y);
        poly[count + 1] = new Vector2(0f, Size.Y);

        DrawPolygon(poly, new[] { new Color(LineColor.R, LineColor.G, LineColor.B, 0.16f) });
        DrawPolyline(pts, LineColor, 1.8f, true);
    }
}
