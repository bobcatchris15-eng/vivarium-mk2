using System;
using Godot;

namespace VivariumMk2.RenderClient;

/// <summary>
/// Free-look camera rig for the 8.0 m Floating Hexagonal Island &amp; Showroom.
/// Q/E and RMB/MMB drag turn the camera purely relative to itself; WASD moves, Space/Ctrl raises/lowers,
/// mouse wheel moves forward/backward along the look direction, and quick RMB tap opens the radial tool wheel.
/// </summary>
public partial class CameraRig : Node3D
{
    public Camera3D Camera { get; private set; } = null!;

    public event Action<Vector2>? RightClicked;
    public bool KeyboardBlocked { get; set; }
    public Func<Vector3, Vector3>? CollisionResolver { get; set; }

    private Vector3 _pos = new(10f, 6f, 10f);
    private Vector3 _desiredPos = new(10f, 6f, 10f);
    private float _yaw;
    private float _desiredYaw;
    private float _pitch;
    private float _desiredPitch;
    private float _focusDist = 2.6f;

    private bool _dragging;
    private bool _rmbDown;
    private Vector2 _rmbPressPos;
    private float _rmbDrag;
    private ulong _rmbPressMs;

    private Func<Vector3>? _focusProvider;
    private Vector3 _pilotAnchorM = new(4f, 1.2f, 0f);
    private float _islandScale = 1.0f;

    public bool IsFocused => _focusProvider != null;

    public void SetPilotTreeCorner(Vector3 anchorM) => _pilotAnchorM = anchorM;

    public void SetIslandDiameter(float diameterM)
    {
        _islandScale = Mathf.Clamp(diameterM / 8.0f, 0.5f, 2.0f);
    }

    public override void _Ready()
    {
        Camera = GetNode<Camera3D>("Camera3D");
        ApplyPresetImmediate(1);
    }

    public void FocusOn(Func<Vector3> targetProvider, float distance = 2.6f)
    {
        _focusProvider = targetProvider;
        _focusDist = Mathf.Clamp(distance, 1.0f, 18.0f);
    }

    public void ClearFocus()
    {
        _focusProvider = null;
    }

    private void AimAt(Vector3 camPos, Vector3 lookTarget)
    {
        _desiredPos = camPos;
        Vector3 delta = lookTarget - camPos;
        if (delta.LengthSquared() < 1e-6f) return;
        Vector3 dir = delta.Normalized();
        _desiredYaw = Mathf.Atan2(-dir.X, -dir.Z);
        _desiredPitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(dir.Y, -0.999f, 0.999f)), -1.45f, 1.45f);
    }

    public void SetView(Vector3 focus, float orbitYaw, float orbitPitch, float distance, bool immediate = false)
    {
        ClearFocus();
        float cosP = Mathf.Cos(orbitPitch);
        Vector3 offset = new(
            Mathf.Sin(orbitYaw) * cosP * distance,
            Mathf.Sin(orbitPitch) * distance,
            Mathf.Cos(orbitYaw) * cosP * distance);
        AimAt(focus + offset, focus);
        if (immediate) ApplyTransformImmediate();
    }

    public void SetMapDesignerTopView()
    {
        ClearFocus();
        SetView(new Vector3(0f, 0.9f, 0f), 0.78f, 1.32f, 12.2f * _islandScale);
    }

    public void SetPreset(int presetIndex)
    {
        ClearFocus();
        switch (presetIndex)
        {
            case 1: // Full Floating Hexagonal Island & Corner Pilot Tree Overview
                SetView(new Vector3(0f, 2.35f, 0f), 0.78f, 0.24f, 15.8f * _islandScale);
                break;
            case 2: // Creek, Moss & Understory Flora Macro
                SetView(
                    new Vector3(-0.3f * _islandScale, 1.35f, -0.2f * _islandScale),
                    -0.65f,
                    0.36f,
                    4.4f * Mathf.Lerp(0.75f, 1.35f, (_islandScale - 0.5f) / 1.5f));
                break;
            case 3: // Corner Pilot Tree Trunk, Buttress Roots & Canopy Hero Close-Up
            {
                Vector3 inward = new Vector3(-_pilotAnchorM.X, 0f, -_pilotAnchorM.Z).Normalized();
                SetView(
                    new Vector3(_pilotAnchorM.X * 0.68f, _pilotAnchorM.Y + 1.85f, _pilotAnchorM.Z * 0.68f),
                    Mathf.Atan2(inward.X, inward.Z) + 0.35f,
                    0.16f,
                    6.5f);
                break;
            }
            case 4: // Floating Island Rim, Strata & Craggy Underside
                SetView(new Vector3(0f, -0.6f, 0f), 0.25f, 0.12f, 9.5f * _islandScale);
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
                ClearFocus();
                if (Camera != null)
                {
                    Vector3 fwd = -Camera.GlobalTransform.Basis.Z;
                    float step = mb.ButtonIndex == MouseButton.WheelUp ? 0.85f : -0.85f;
                    _desiredPos += fwd * step;
                }
            }
        }
        else if (@event is InputEventMouseMotion mm)
        {
            if (_rmbDown && !_dragging)
            {
                _rmbDrag += mm.Relative.Length();
                if (_rmbDrag > 4f) _dragging = true;
            }
            if (_dragging)
            {
                ClearFocus();
                _desiredYaw -= mm.Relative.X * 0.005f;
                _desiredPitch = Mathf.Clamp(_desiredPitch - mm.Relative.Y * 0.005f, -1.45f, 1.45f);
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
            if (Input.IsKeyPressed(Key.Space)) move += Vector3.Up;
            if (Input.IsKeyPressed(Key.Ctrl) && !Input.IsKeyPressed(Key.S)) move -= Vector3.Up;

            float yawSpeed = Input.IsKeyPressed(Key.Shift) ? 2.8f : 1.5f;
            if (Input.IsKeyPressed(Key.Q))
            {
                ClearFocus();
                _desiredYaw += yawSpeed * dt;
            }
            if (Input.IsKeyPressed(Key.E))
            {
                ClearFocus();
                _desiredYaw -= yawSpeed * dt;
            }

            if (move.LengthSquared() > 1e-6f)
            {
                ClearFocus();
                float speed = Input.IsKeyPressed(Key.Shift) ? 7.6f : 3.8f;
                Vector3 deltaMove = move.Normalized() * (speed * dt);
                _desiredPos += deltaMove;
            }
        }

        if (_focusProvider != null)
        {
            Vector3 target = _focusProvider();
            Vector3 away = _pos - target;
            if (away.LengthSquared() < 1e-6f) away = new Vector3(0.7f, 0.3f, 0.7f);
            AimAt(target + away.Normalized() * _focusDist, target);
        }

        float k = Mathf.Clamp(dt * 9.0f, 0f, 1f);
        _pos = _pos.Lerp(_desiredPos, k);
        _yaw = Mathf.LerpAngle(_yaw, _desiredYaw, k);
        _pitch = Mathf.Lerp(_pitch, _desiredPitch, k);
        UpdateCameraTransform();
    }

    private void ApplyTransformImmediate()
    {
        _pos = _desiredPos;
        _yaw = _desiredYaw;
        _pitch = _desiredPitch;
        UpdateCameraTransform();
    }

    private void UpdateCameraTransform()
    {
        if (Camera == null) return;
        Vector3 camPos = _pos;
        if (CollisionResolver != null)
        {
            Vector3 resolved = CollisionResolver(camPos);
            if ((resolved - camPos).LengthSquared() > 1e-7f)
            {
                camPos = resolved;
                _pos = resolved;
                _desiredPos = resolved;
            }
        }
        Basis rot = Basis.FromEuler(new Vector3(_pitch, _yaw, 0f), EulerOrder.Yxz);
        Camera.GlobalTransform = new Transform3D(rot, camPos);
    }
}
