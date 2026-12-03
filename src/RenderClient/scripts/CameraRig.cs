using System;
using Godot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Smooth orbit/zoom camera rig framed for the 8.0 m Floating Hexagonal Island & Pilot Tree.
/// Splits RMB into quick tap (opens radial tool wheel) vs drag (orbit), and supports F5-F8 / Home presets
/// plus target focus orbiting.
/// </summary>
public partial class CameraRig : Node3D
{
    public Camera3D Camera { get; private set; } = null!;

    public event Action<Vector2>? RightClicked;
    public bool KeyboardBlocked { get; set; }
    public Func<Vector3, Vector3>? CollisionResolver { get; set; }

    private Vector3 _targetFocus = new(0f, 2.35f, 0f);
    private Vector3 _desiredFocus = new(0f, 2.35f, 0f);
    private float _yaw = 0.78f;
    private float _desiredYaw = 0.78f;
    private float _pitch = 0.24f;
    private float _desiredPitch = 0.24f;
    private float _distance = 15.8f;
    private float _desiredDistance = 15.8f;

    private bool _dragging;
    private bool _rmbDown;
    private Vector2 _rmbPressPos;
    private float _rmbDrag;
    private ulong _rmbPressMs;

    private Func<Vector3>? _focusProvider;
    private Vector3 _pilotAnchorM = new(4f, 1.2f, 0f);

    public bool IsFocused => _focusProvider != null;

    public void SetPilotTreeCorner(Vector3 anchorM) => _pilotAnchorM = anchorM;

    public override void _Ready()
    {
        Camera = GetNode<Camera3D>("Camera3D");
        ApplyTransformImmediate();
    }

    public void FocusOn(Func<Vector3> targetProvider, float distance = 2.6f)
    {
        _focusProvider = targetProvider;
        _desiredDistance = Mathf.Clamp(distance, 1.4f, 18.0f);
    }

    public void ClearFocus()
    {
        _focusProvider = null;
    }

    public void SetPreset(int presetIndex)
    {
        ClearFocus();
        switch (presetIndex)
        {
            case 1: // Full 8.0m Floating Hexagonal Island & Corner Pilot Tree Overview
                _desiredFocus = new Vector3(0f, 2.35f, 0f);
                _desiredYaw = 0.78f;
                _desiredPitch = 0.24f;
                _desiredDistance = 15.8f;
                break;
            case 2: // Creek, Moss & Understory Flora Macro
                _desiredFocus = new Vector3(-0.3f, 1.35f, -0.2f);
                _desiredYaw = -0.65f;
                _desiredPitch = 0.36f;
                _desiredDistance = 4.4f;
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
            if (mb.ButtonIndex == MouseButton.Right)
            {
                if (mb.Pressed)
                {
                    _rmbDown = true;
                    _rmbDrag = 0f;
                    _rmbPressPos = mb.Position;
                    _rmbPressMs = Time.GetTicksMsec();
                }
                else
                {
                    bool tap = _rmbDown && !_dragging && (Time.GetTicksMsec() - _rmbPressMs < 450);
                    _rmbDown = false;
                    _dragging = false;
                    if (tap) RightClicked?.Invoke(_rmbPressPos);
                }
            }
            else if (mb.ButtonIndex == MouseButton.Middle)
            {
                _dragging = mb.Pressed;
            }
            else if ((mb.ButtonIndex == MouseButton.WheelUp || mb.ButtonIndex == MouseButton.WheelDown) && mb.Pressed)
            {
                if (mb.CtrlPressed || mb.ShiftPressed) return; // tool sizing uses modified wheel
                float factor = mb.ButtonIndex == MouseButton.WheelUp ? 0.9f : 1.11f;
                _desiredDistance = Mathf.Clamp(_desiredDistance * factor, 1.4f, 24.0f);
            }
        }
        else if (@event is InputEventMouseMotion mm)
        {
            if (_rmbDown && !_dragging)
            {
                _rmbDrag += mm.Relative.Length();
                if (_rmbDrag > 6f) _dragging = true;
            }
            if (_dragging)
            {
                _desiredYaw -= mm.Relative.X * 0.006f;
                _desiredPitch = Mathf.Clamp(_desiredPitch + mm.Relative.Y * 0.006f, -0.25f, 1.35f);
            }
        }
        else if (@event is InputEventKey key && key.Pressed && !key.Echo && !KeyboardBlocked)
        {
            switch (key.Keycode)
            {
                case Key.F5: SetPreset(1); break;
                case Key.F6: SetPreset(2); break;
                case Key.F7: SetPreset(3); break;
                case Key.F8: SetPreset(4); break;
                case Key.Home: SetPreset(1); break;
                case Key.Escape when IsFocused: ClearFocus(); GetViewport().SetInputAsHandled(); break;
            }
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (!KeyboardBlocked && Camera != null)
        {
            Vector3 fwd = -Camera.GlobalTransform.Basis.Z;
            Vector3 right = Camera.GlobalTransform.Basis.X;
            Vector3 move = Vector3.Zero;
            if (Input.IsKeyPressed(Key.W)) move += fwd;
            if (Input.IsKeyPressed(Key.S)) move -= fwd;
            if (Input.IsKeyPressed(Key.D)) move += right;
            if (Input.IsKeyPressed(Key.A)) move -= right;
            if (Input.IsKeyPressed(Key.E)) move += Vector3.Up;
            if (Input.IsKeyPressed(Key.Q)) move -= Vector3.Up;

            if (move.LengthSquared() > 1e-6f)
            {
                ClearFocus();
                float speed = Mathf.Clamp(_distance * 0.48f, 1.8f, 7.5f);
                if (Input.IsKeyPressed(Key.Shift)) speed *= 2.0f;
                Vector3 deltaMove = move.Normalized() * (speed * dt);
                _desiredFocus += deltaMove;
                _targetFocus += deltaMove * 0.45f;
            }
        }

        if (_focusProvider != null)
            _desiredFocus = _focusProvider();

        float k = Mathf.Clamp(dt * 7.0f, 0f, 1f);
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
        Vector3 camPos = _targetFocus + offset;
        if (CollisionResolver != null)
        {
            Vector3 resolved = CollisionResolver(camPos);
            Vector3 push = resolved - camPos;
            if (push.LengthSquared() > 1e-7f)
            {
                camPos = resolved;
                _targetFocus += push;
                _desiredFocus += push;
            }
        }
        Camera.GlobalPosition = camPos;
        Camera.LookAt(_targetFocus, Vector3.Up);
    }
}
