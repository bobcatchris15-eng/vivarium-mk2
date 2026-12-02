using Godot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Smooth orbit/zoom camera rig framed for the 8.0 m Floating Hexagonal Island & Pilot Tree (1-4 presets).
/// </summary>
public partial class CameraRig : Node3D
{
    public Camera3D Camera { get; private set; } = null!;

    private Vector3 _targetFocus = new(0f, 2.35f, 0f);
    private Vector3 _desiredFocus = new(0f, 2.35f, 0f);
    private float _yaw = 0.78f;
    private float _desiredYaw = 0.78f;
    private float _pitch = 0.24f;
    private float _desiredPitch = 0.24f;
    private float _distance = 15.8f;
    private float _desiredDistance = 15.8f;
    private bool _dragging;
    private Vector3 _pilotAnchorM = new(4f, 1.2f, 0f);

    public void SetPilotTreeCorner(Vector3 anchorM) => _pilotAnchorM = anchorM;

    public override void _Ready()
    {
        Camera = GetNode<Camera3D>("Camera3D");
        ApplyTransformImmediate();
    }

    public void SetPreset(int presetIndex)
    {
        switch (presetIndex)
        {
            case 1: // Full 8.0m Floating Hexagonal Island & Corner Pilot Tree Overview
                _desiredFocus = new Vector3(0f, 2.35f, 0f);
                _desiredYaw = 0.78f;
                _desiredPitch = 0.24f;
                _desiredDistance = 15.8f;
                break;
            case 2: // Creek, Moss & Understory Flora Macro
                _desiredFocus = new Vector3(0.2f, 1.35f, 0.2f);
                _desiredYaw = 0.45f;
                _desiredPitch = 0.42f;
                _desiredDistance = 4.6f;
                break;
            case 3: // Corner Pilot Tree Trunk, Buttress Roots & Canopy Hero Close-Up
            {
                Vector3 inward = new Vector3(-_pilotAnchorM.X, 0f, -_pilotAnchorM.Z).Normalized();
                _desiredFocus = new Vector3(_pilotAnchorM.X * 0.68f, _pilotAnchorM.Y + 1.85f, _pilotAnchorM.Z * 0.68f);
                _desiredYaw = Mathf.Atan2(inward.X, inward.Z) + 0.35f;
                _desiredPitch = 0.16f;
                _desiredDistance = 6.5f;
                break;
            }
            case 4: // Floating Island Rim, Strata & Craggy Underside
                _desiredFocus = new Vector3(0f, -0.6f, 0f);
                _desiredYaw = 0.25f;
                _desiredPitch = 0.12f;
                _desiredDistance = 9.5f;
                break;
        }
    }

    public void ApplyPresetImmediate(int presetIndex)
    {
        SetPreset(presetIndex);
        ApplyTransformImmediate();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Right || mb.ButtonIndex == MouseButton.Middle)
                _dragging = mb.Pressed;
            else if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed)
                _desiredDistance = Mathf.Clamp(_desiredDistance * 0.9f, 2.2f, 24.0f);
            else if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed)
                _desiredDistance = Mathf.Clamp(_desiredDistance * 1.11f, 2.2f, 24.0f);
        }
        else if (@event is InputEventMouseMotion mm && _dragging)
        {
            _desiredYaw -= mm.Relative.X * 0.006f;
            _desiredPitch = Mathf.Clamp(_desiredPitch + mm.Relative.Y * 0.006f, -0.25f, 1.35f);
        }
        else if (@event is InputEventKey key && key.Pressed && !key.Echo)
        {
            if (key.Keycode == Key.Key1) SetPreset(1);
            else if (key.Keycode == Key.Key2) SetPreset(2);
            else if (key.Keycode == Key.Key3) SetPreset(3);
            else if (key.Keycode == Key.Key4) SetPreset(4);
        }
    }

    public override void _Process(double delta)
    {
        float k = Mathf.Clamp((float)delta * 7.0f, 0f, 1f);
        _targetFocus = _targetFocus.Lerp(_desiredFocus, k);
        _yaw = Mathf.Lerp(_yaw, _desiredYaw, k);
        _pitch = Mathf.Lerp(_pitch, _desiredPitch, k);
        _distance = Mathf.Lerp(_distance, _desiredDistance, k);
        UpdateCameraTransform();
    }

    private void ApplyTransformImmediate()
    {
        _targetFocus = _desiredFocus;
        _yaw = _desiredYaw;
        _pitch = _desiredPitch;
        _distance = _desiredDistance;
        UpdateCameraTransform();
    }

    private void UpdateCameraTransform()
    {
        if (Camera == null) return;
        float cosP = Mathf.Cos(_pitch);
        Vector3 offset = new(
            Mathf.Sin(_yaw) * cosP * _distance,
            Mathf.Sin(_pitch) * _distance,
            Mathf.Cos(_yaw) * cosP * _distance);
        Camera.GlobalPosition = _targetFocus + offset;
        Camera.LookAt(_targetFocus, Vector3.Up);
    }
}
