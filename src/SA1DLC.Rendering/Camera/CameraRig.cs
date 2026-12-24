// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
namespace SA1DLC.Rendering.Camera;

public enum CameraMode { Fly, Character }

/// <summary>Size of the character stand-in in game units. The values are estimates of the in-game scale, not read from game data.</summary>
public sealed record CharacterSpec(string Name, float Height, float Radius)
{
    public static IReadOnlyList<CharacterSpec> All { get; } = new[]
    {
        new CharacterSpec("Sonic", 10f, 3.5f), new CharacterSpec("Tails", 9f, 3.5f), new CharacterSpec("Knuckles", 11f, 4f),
        new CharacterSpec("Amy", 10f, 3.5f), new CharacterSpec("Big", 20f, 7f), new CharacterSpec("Gamma", 14f, 5f),
    };
}

/// <summary>
/// Drives one <see cref="FlyCamera"/> in two ways: free fly (WASD/QE, mouse look, and a pivot rotation while the right button is held)
/// and a third-person chase camera behind a character stand-in. Pure math so it can be unit tested.
/// </summary>
public sealed class CameraRig
{
    public CameraRig(FlyCamera camera) { Camera = camera; }

    public FlyCamera Camera { get; }
    public CameraMode Mode { get; private set; } = CameraMode.Fly;

    /// <summary>Point the free camera pivots around while the right mouse button is held, or null for plain mouse look.</summary>
    public Vector3? Pivot { get; private set; }
    private float _pivotDistance;

    // Character
    public CharacterSpec Character { get; set; } = CharacterSpec.All[0];
    public Vector3 CharacterPosition { get; set; }
    /// <summary>Direction the character faces, radians, 0 = +Z.</summary>
    public float CharacterHeading { get; set; }
    /// <summary>Direction the chase camera looks, radians.</summary>
    public float ChaseYaw { get; set; }
    public bool CharacterPlaced { get; private set; }
    /// <summary>Chase distance in character heights (the game camera sits a few character heights behind and above).</summary>
    public float ChaseBack { get; set; } = 4.5f;
    public float ChaseUp { get; set; } = 1.8f;
    /// <summary>Returns the ground height below a point, or null when there is no ground. Used to keep the character on the map.</summary>
    public Func<Vector3, float?>? GroundHeight { get; set; }

    // Orbit (model viewers): the camera circles a target; drag rotates, wheel zooms, a second button pans.
    /// <summary>True when the camera orbits <see cref="OrbitTarget"/> instead of flying (used by the model viewers).</summary>
    public bool OrbitEnabled { get; set; }
    public Vector3 OrbitTarget { get; private set; }
    public float OrbitDistance { get; private set; } = 100f;
    private float _orbitRadius = 50f;

    /// <summary>Default orbit view: the whole bounding sphere fits the frame, seen from above and in front.</summary>
    public void FrameOrbit(Vector3 center, float radius)
    {
        _orbitRadius = MathF.Max(radius, 1f);
        OrbitTarget = center;
        OrbitDistance = _orbitRadius / MathF.Sin(Camera.FovY * 0.5f) * 1.1f;
        Camera.Yaw = MathF.PI + 0.5f;
        Camera.Pitch = -0.35f;
        Camera.Near = MathF.Max(0.05f, _orbitRadius / 1000f);
        Camera.Far = OrbitDistance + _orbitRadius * 20f;
        ApplyOrbit();
    }

    public void Orbit(float dx, float dy) { Camera.Look(dx, dy); ApplyOrbit(); }

    /// <summary>Wheel: each notch changes the distance by 15%.</summary>
    public void Dolly(float notches)
    {
        OrbitDistance = Math.Clamp(OrbitDistance * MathF.Pow(0.85f, notches), _orbitRadius * 0.15f, _orbitRadius * 20f);
        ApplyOrbit();
    }

    /// <summary>Moves the target in the screen plane by a mouse delta in pixels.</summary>
    public void PanOrbit(float dx, float dy)
    {
        float k = OrbitDistance * 0.0015f;
        var up = Vector3.Normalize(Vector3.Cross(Camera.Right, Camera.Forward));
        OrbitTarget += (-Camera.Right * dx + up * dy) * k;
        ApplyOrbit();
    }

    private void ApplyOrbit() => Camera.Position = OrbitTarget - Camera.Forward * OrbitDistance;

    public void SetMode(CameraMode mode)
    {
        if (mode == Mode) return;
        Mode = mode;
        EndPivot();
        if (mode == CameraMode.Character)
        {
            if (!CharacterPlaced) PlaceCharacter(Camera.Position + Camera.Forward * 150f);
            ChaseYaw = Camera.Yaw;
            CharacterHeading = Camera.Yaw;
        }
        Apply();
    }

    /// <summary>A new map was loaded: frame it and forget the old character position.</summary>
    public void FrameMap(Vector3 center, float radius)
    {
        Camera.Frame(center, radius);
        FocusPoint = null; _zoomPending = 0f; _flyT = 1f;
        CharacterPlaced = false;
        EndPivot();
        if (Mode == CameraMode.Character) { PlaceCharacter(center); ChaseYaw = Camera.Yaw; }
        Apply();
    }

    /// <summary>Puts the character at a point (snapped to the ground below when the map has any) and shows it.</summary>
    public void PlaceCharacter(Vector3 point)
    {
        if (GroundHeight?.Invoke(point + new Vector3(0, 4f, 0)) is { } y) point.Y = y;
        CharacterPosition = point;
        CharacterPlaced = true;
        if (Mode == CameraMode.Character) Apply();
    }

    /// <summary>Right button pressed in the free camera: the following <see cref="Look"/> calls rotate the camera around this point.</summary>
    public void BeginPivot(Vector3 pivot)
    {
        if (Mode != CameraMode.Fly) return;
        _pivotDistance = MathF.Max(1f, Vector3.Distance(Camera.Position, pivot));
        Pivot = pivot;
    }

    public void EndPivot() => Pivot = null;

    // Smooth zoom: notches queued by the wheel are applied over about 0.12 s.
    private Vector3 _zoomPoint;
    private float _zoomPending;
    private const float ZoomTau = 0.05f;
    // Fly-to animation (double click on the map).
    private Vector3 _flyFrom, _flyTo;
    private float _flyT = 1f;
    public const float FlySeconds = 0.4f;
    public bool Flying => _flyT < 1f;
    // Height above the ground, refreshed at most four times a second while moving (the ray cast walks every triangle).
    private float? _height;
    private float _heightAge = 1f;
    /// <summary>Camera height above the ground from the last ground probe (null without ground or before the first probe).</summary>
    public float? HeightAboveGround => _height;
    /// <summary>Probes the ground below the camera now (used after jumps such as framing or focus, and by the speed indicator).</summary>
    public void RefreshHeight()
    {
        _heightAge = 0f;
        _height = GroundHeight?.Invoke(Camera.Position) is { } g ? Camera.Position.Y - g : null;
    }
    /// <summary>The free camera speed in units per second at the current height without Shift or Ctrl.</summary>
    public float CurrentSpeed => CameraSpeed.Effective(Camera.Speed, Camera.SpeedScale, _height, Camera.LevelRadius, false, false);
    /// <summary>The last point chosen by Focus or a double-click fly, used as the next orbit pivot when the pointer misses the map.</summary>
    public Vector3? FocusPoint { get; private set; }

    /// <summary>Per-frame input: axes are -1, 0 or 1. Shift is fast, Ctrl is slow.</summary>
    public void Update(float forward, float right, float up, float dt, bool boost, bool slow = false)
    {
        if (OrbitEnabled) return;
        bool input = forward != 0 || right != 0 || up != 0;
        if (Mode == CameraMode.Fly)
        {
            if (input) _flyT = 1f;
            if (Flying)
            {
                _flyT = MathF.Min(1f, _flyT + dt / FlySeconds);
                float s = _flyT * _flyT * (3f - 2f * _flyT);
                Camera.Position = Vector3.Lerp(_flyFrom, _flyTo, s);
            }
            else
            {
                if (_zoomPending != 0f)
                {
                    float step = _zoomPending * (1f - MathF.Exp(-MathF.Max(dt, 0f) / ZoomTau));
                    if (MathF.Abs(_zoomPending - step) < 0.01f) step = _zoomPending;
                    _zoomPending -= step;
                    Camera.Position = ZoomToward(_zoomPoint, step, 1f);
                }
                if (input || Camera.Velocity != Vector3.Zero)
                {
                    _heightAge += dt;
                    if (_heightAge >= 0.25f)
                    {
                        _heightAge = 0f;
                        _height = GroundHeight?.Invoke(Camera.Position) is { } g ? Camera.Position.Y - g : null;
                    }
                    Camera.Move(forward, right, up, dt, boost, slow, _height);
                }
            }
        }
        else
        {
            var inp = new Vector3(right, 0, forward);
            if (inp.LengthSquared() > 1e-6f && CharacterPlaced)
            {
                var fwd = new Vector3(MathF.Sin(ChaseYaw), 0, MathF.Cos(ChaseYaw));
                var rgt = Vector3.Cross(fwd, Vector3.UnitY);
                var dir = Vector3.Normalize(fwd * forward + rgt * right);
                CharacterHeading = MathF.Atan2(dir.X, dir.Z);
                float speed = Character.Height * (boost ? 24f : slow ? 1.5f : 6f);
                var next = CharacterPosition + dir * speed * dt;
                if (GroundHeight?.Invoke(next + new Vector3(0, Character.Height, 0)) is { } y) next.Y = y;
                CharacterPosition = next;
            }
        }
        Apply();
    }

    /// <summary>
    /// The camera position after zooming <paramref name="notches"/> toward (positive) or away from (negative) <paramref name="point"/>: each notch changes the distance by 15%.
    /// Zooming in never gets closer than 1 unit to the point and never puts the camera lower than <paramref name="minClearance"/> above the ground below it.
    /// </summary>
    public Vector3 ZoomToward(Vector3 point, float notches, float minClearance)
    {
        var pos = Camera.Position;
        float dist = Vector3.Distance(pos, point);
        if (dist < 1e-3f) return pos;
        float newDist = dist * MathF.Pow(0.85f, notches);
        if (notches > 0) newDist = MathF.Max(newDist, MathF.Min(1f, dist));
        var next = point + (pos - point) * (newDist / dist);
        if (notches > 0 && GroundHeight?.Invoke(new Vector3(next.X, MathF.Max(pos.Y, next.Y), next.Z)) is { } g && next.Y < g + minClearance) next.Y = g + minClearance;
        return next;
    }

    /// <summary>Queues a wheel zoom toward a point (the camera eases there over about 0.12 s in <see cref="Update"/>). Character and orbit modes ignore it.</summary>
    public void QueueZoom(Vector3 point, float notches)
    {
        if (Mode != CameraMode.Fly || OrbitEnabled) return;
        _flyT = 1f;
        if (_zoomPending != 0f && Vector3.DistanceSquared(point, _zoomPoint) > 1f) _zoomPending = 0f;
        _zoomPoint = point;
        _zoomPending = Math.Clamp(_zoomPending + notches, -20f, 20f);
    }

    /// <summary>
    /// Grab-pan: translates the camera so that <paramref name="grabPoint"/> appears under the ray of the current cursor position.
    /// With <paramref name="onGround"/> the camera moves horizontally and the point is held on the horizontal plane through it, otherwise on the plane facing the camera.
    /// Returns false when the ray is almost parallel to that plane.
    /// </summary>
    public bool GrabPan(Ray current, Vector3 grabPoint, bool onGround)
    {
        if (Mode != CameraMode.Fly || OrbitEnabled) return false;
        var normal = onGround ? Vector3.UnitY : Camera.Forward;
        float denom = Vector3.Dot(normal, current.Direction);
        if (MathF.Abs(denom) < (onGround ? 0.05f : 0.01f)) return false;
        float t = Vector3.Dot(normal, grabPoint - current.Origin) / denom;
        if (t < 0) return false;
        Camera.Position += grabPoint - (current.Origin + current.Direction * t);
        Camera.Velocity = Vector3.Zero;
        _flyT = 1f;
        return true;
    }

    /// <summary>Places the camera so the point is centred, <c>radius * 3</c> back along the current view direction, and remembers it as the orbit pivot for the next pointer miss.</summary>
    public void Focus(Vector3 center, float radius)
    {
        if (Mode == CameraMode.Character) { PlaceCharacter(center); ChaseYaw = Camera.Yaw; FocusPoint = center; return; }
        Camera.Position = center - Camera.Forward * MathF.Max(radius, 1f) * 3f;
        Camera.Velocity = Vector3.Zero;
        _flyT = 1f;
        _zoomPending = 0f;
        FocusPoint = center;
    }

    /// <summary>The camera position for a double-click fly to <paramref name="hit"/>: it stops 100 units short, or half way when closer than 200.</summary>
    public Vector3 FlyDestination(Vector3 hit)
    {
        var d = hit - Camera.Position;
        float dist = d.Length();
        if (dist < 1e-3f) return Camera.Position;
        return hit - d / dist * MathF.Min(100f, dist * 0.5f);
    }

    /// <summary>Starts a 0.4 s eased flight of the camera (orientation unchanged) to a position. Keys and wheel cancel it.</summary>
    public void FlyTo(Vector3 destination)
    {
        if (Mode != CameraMode.Fly || OrbitEnabled) return;
        _flyFrom = Camera.Position;
        _flyTo = destination;
        _flyT = 0f;
        _zoomPending = 0f;
        Camera.Velocity = Vector3.Zero;
        FocusPoint = null;
    }
    /// <summary>
    /// Right mouse drag. Free camera: turns the view; with a pivot set (see <see cref="BeginPivot"/>) the camera moves on a sphere around the
    /// pivot while keeping it centred. Character view: rotates the chase camera.
    /// </summary>
    public void Look(float dx, float dy)
    {
        const float k = 0.0035f;
        if (Mode == CameraMode.Fly)
        {
            Camera.Look(dx, dy);
            if (Pivot is { } p) Camera.Position = p - Camera.Forward * _pivotDistance;
        }
        else { ChaseYaw -= dx * k; ChasePitchOffset = Math.Clamp(ChasePitchOffset + dy * k * 4f, -1f, 2f); }
        Apply();
    }

    /// <summary>Extra height of the chase camera, in character heights, adjusted with vertical mouse movement.</summary>
    public float ChasePitchOffset { get; private set; }

    /// <summary>Mouse wheel in character view: chase distance. The free camera zooms toward a point with <see cref="QueueZoom"/>.</summary>
    public void Zoom(float notches)
    {
        if (Mode == CameraMode.Fly) return;
        ChaseBack = Math.Clamp(ChaseBack * MathF.Pow(0.85f, notches), 1.5f, 40f);
        Apply();
    }

    /// <summary>Writes the mode's pose into the camera (the free camera keeps its own pose).</summary>
    public void Apply()
    {
        if (Mode != CameraMode.Character) return;
        float h = Character.Height;
        var back = new Vector3(MathF.Sin(ChaseYaw), 0, MathF.Cos(ChaseYaw));
        var eye = CharacterPosition - back * (h * ChaseBack) + new Vector3(0, h * (ChaseUp + ChasePitchOffset), 0);
        var look = CharacterPosition + new Vector3(0, h * 0.7f, 0);
        var d = look - eye;
        Camera.Position = eye;
        Camera.Yaw = MathF.Atan2(d.X, d.Z);
        Camera.Pitch = Math.Clamp(MathF.Atan2(d.Y, MathF.Sqrt(d.X * d.X + d.Z * d.Z)), -FlyCamera.MaxPitch, FlyCamera.MaxPitch);
        Camera.Near = Math.Min(Camera.Near, 0.5f);
    }
    /// <summary>Wire capsule of the character plus a heading arrow, appended to <paramref name="lines"/> (depth tested lines).</summary>
    public void AddCharacterLines(List<float> lines)
    {
        if (!CharacterPlaced) return;
        var c = new System.Numerics.Vector4(1f, 0.85f, 0.2f, 1f);
        float r = Character.Radius, h = Character.Height;
        var p = CharacterPosition;
        const int seg = 12;
        for (int ring = 0; ring < 4; ring++)
        {
            float y = ring == 0 ? 0 : ring == 3 ? h : r + (h - 2 * r) * (ring - 1) / 1f;
            if (ring == 1) y = r; if (ring == 2) y = h - r;
            float rr = ring is 0 or 3 ? r * 0.5f : r;
            for (int i = 0; i < seg; i++)
            {
                float a0 = i * MathF.Tau / seg, a1 = (i + 1) * MathF.Tau / seg;
                Scene.Overlay.Line(lines, p + new Vector3(MathF.Sin(a0) * rr, y, MathF.Cos(a0) * rr), p + new Vector3(MathF.Sin(a1) * rr, y, MathF.Cos(a1) * rr), c);
            }
        }
        for (int i = 0; i < 4; i++)
        {
            float a = i * MathF.Tau / 4;
            var d = new Vector3(MathF.Sin(a) * r, 0, MathF.Cos(a) * r);
            Scene.Overlay.Line(lines, p + d * 0.5f, p + d + new Vector3(0, r, 0), c);
            Scene.Overlay.Line(lines, p + d + new Vector3(0, r, 0), p + d + new Vector3(0, h - r, 0), c);
            Scene.Overlay.Line(lines, p + d + new Vector3(0, h - r, 0), p + d * 0.5f + new Vector3(0, h, 0), c);
        }
        var face = new Vector3(MathF.Sin(CharacterHeading), 0, MathF.Cos(CharacterHeading));
        Scene.Overlay.Line(lines, p + new Vector3(0, h * 0.6f, 0), p + new Vector3(0, h * 0.6f, 0) + face * (r * 2.2f), new Vector4(1f, 0.2f, 0.2f, 1f));
    }
}


