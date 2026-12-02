using System;
using Godot;
using VivariumMk2.SimCore.Snapshot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Compact ecological field inspector & time-lapse control HUD.
/// </summary>
public partial class HudInspector : CanvasLayer
{
    public event Action<float>? SpeedChanged;
    public event Action? MistRequested;
    public event Action? DayNightToggled;
    public event Action<int>? OverlayModeChanged;
    public event Action<int>? CameraPresetRequested;

    private Label _statsLabel = null!;
    private Label _ecoLabel = null!;
    private Button _dayNightBtn = null!;
    private int _overlayMode;
    private bool _isDay = true;

    public override void _Ready()
    {
        var panel = new PanelContainer
        {
            OffsetLeft = 14,
            OffsetTop = 14,
            OffsetRight = 395,
            OffsetBottom = 268
        };

        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.05f, 0.07f, 0.06f, 0.76f),
            BorderColor = new Color(0.28f, 0.42f, 0.30f, 0.65f),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 10,
            ContentMarginBottom = 10
        };
        panel.AddThemeStyleboxOverride("panel", style);
        AddChild(panel);

        var vbox = new VBoxContainer { CustomMinimumSize = new Vector2(355, 0) };
        panel.AddChild(vbox);

        var title = new Label
        {
            Text = "VIVARIUM MK 2  •  ECOLOGICAL FIELD INSPECTOR",
            Modulate = new Color(0.75f, 0.92f, 0.70f)
        };
        vbox.AddChild(title);

        _statsLabel = new Label { Text = "Day 0.0  |  30.0 FPS (33.3 ms)" };
        vbox.AddChild(_statsLabel);

        _ecoLabel = new Label { Text = "Initializing SimCore..." };
        vbox.AddChild(_ecoLabel);

        // Time-lapse row
        var speedRow = new HBoxContainer();
        vbox.AddChild(speedRow);
        AddSpeedBtn(speedRow, "Pause", 0f);
        AddSpeedBtn(speedRow, "1x", 1f);
        AddSpeedBtn(speedRow, "10x", 10f);
        AddSpeedBtn(speedRow, "50x", 50f);
        AddSpeedBtn(speedRow, "100x", 100f);

        // Action row
        var actRow = new HBoxContainer();
        vbox.AddChild(actRow);

        var mistBtn = new Button { Text = "Mist" };
        mistBtn.Pressed += () => MistRequested?.Invoke();
        actRow.AddChild(mistBtn);

        _dayNightBtn = new Button { Text = "Light: Day" };
        _dayNightBtn.Pressed += () =>
        {
            _isDay = !_isDay;
            _dayNightBtn.Text = _isDay ? "Light: Day" : "Light: Night";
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
                2 => "Field: Moisture",
                3 => "Field: Nitrogen",
                _ => "Field: Off"
            };
            OverlayModeChanged?.Invoke(_overlayMode);
        };
        actRow.AddChild(ovBtn);

        // Camera presets row
        var camRow = new HBoxContainer();
        vbox.AddChild(camRow);
        AddCamBtn(camRow, "[1] Overview", 1);
        AddCamBtn(camRow, "[2] Creek", 2);
        AddCamBtn(camRow, "[3] Canopy", 3);
        AddCamBtn(camRow, "[4] Soil", 4);
    }

    private void AddSpeedBtn(HBoxContainer row, string label, float speed)
    {
        var btn = new Button { Text = label };
        btn.Pressed += () => SpeedChanged?.Invoke(speed);
        row.AddChild(btn);
    }

    private void AddCamBtn(HBoxContainer row, string label, int preset)
    {
        var btn = new Button { Text = label };
        btn.Pressed += () => CameraPresetRequested?.Invoke(preset);
        row.AddChild(btn);
    }

    public void UpdateTelemetry(SimSnapshot snap, float fps, float frameMs, float speedMultiplier)
    {
        if (_statsLabel == null) return;
        _statsLabel.Text = $"Day {snap.SimulatedDays:F1} ({speedMultiplier:0}x)  |  {fps:F1} FPS ({frameMs:F1} ms)";
        _ecoLabel.Text =
            $"Stems: {snap.InternodeCount}  |  Organs: {snap.OrganCount}  |  Litter: {snap.ActiveLitterTokens}\n" +
            $"Moss: {snap.MeanMossCoverage * 100f:F1}%  |  N: {snap.MeanNitrogen:F2}  |  Water: {snap.TotalWaterVolumeCm3:F0} cm3\n" +
            $"Shredded: {snap.TotalLitterShredded}  |  Pruned: {snap.TotalShootsPruned}  |  Spores: {snap.TotalSporesDelivered}";
    }
}
