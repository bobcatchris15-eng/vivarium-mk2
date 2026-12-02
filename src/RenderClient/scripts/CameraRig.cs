using Godot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Smooth orbit/zoom camera rig with 4 macro presets (1-4 keys).
/// </summary>
public partial class CameraRig : Node3D
{
    public Camera3D Camera { get; private set; } = null!;

    private Vector3 _targetFocus = new(0.30f, 0.14f, 0.30f);
    private Vector3 _desiredFocus = new(0.30f, 0.14f, 0.30f);
    private float _yaw = 0.58f;
    private float _desiredYaw = 0.58f;
    private float _pitch = 0.42f;
    private float _desiredPitch = 0.42f;
    private float _distance = 0.88f;
    private float _desiredDistance = 0.88f;
    private bool _dragging;

    public override void _Ready()
    {
        Camera = GetNode<Camera3D>("Camera3D");
        ApplyTransformImmediate();
    }

    public void SetPreset(int presetIndex)
    {
        switch (presetIndex)
        {
            case 1: // Overview 60x60x45 cm diorama
                _desiredFocus = new Vector3(0.30f, 0.14f, 0.30f);
                _desiredYaw = 0.58f;
                _desiredPitch = 0.42f;
                _desiredDistance = 0.88f;
                break;
            case 2: // Creek & Calcifying Drip-Moss Macro
                _desiredFocus = new Vector3(0.31f, 0.055f, 0.30f);
                _desiredYaw = 0.35f;
                _desiredPitch = 0.30f;
                _desiredDistance = 0.36f;
                break;
            case 3: // Backlit Resin-Strangler & Driftwood Canopy
                _desiredFocus = new Vector3(0.28f, 0.22f, 0.28f);
                _desiredYaw = -0.65f;
                _desiredPitch = 0.14f;
                _desiredDistance = 0.44f;
                break;
            case 4: // Front Glass Soil Cross-Section (Glass-Edge Aerators)
                _desiredFocus = new Vector3(0.30f, 0.06f, 0.56f);
                _desiredYaw = 0.0f;
                _desiredPitch = 0.08f;
                _desiredDistance = 0.34f;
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
                _desiredDistance = Mathf.Clamp(_desiredDistance * 0.9f, 0.18f, 1.6f);
            else if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed)
                _desiredDistance = Mathf.Clamp(_desiredDistance * 1.11f, 0.18f, 1.6f);
        }
        else if (@event is InputEventMouseMotion mm && _dragging)
        {
            _desiredYaw -= mm.Relative.X * 0.006f;
            _desiredPitch = Mathf.Clamp(_desiredPitch + mm.Relative.Y * 0.006f, 0.03f, 1.35f);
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
