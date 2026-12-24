// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
namespace SA1DLC.Rendering.Camera;

/// <summary>Free-flying camera: WASD/QE movement, mouse look, adjustable speed.</summary>
public sealed class FlyCamera
{
    public Vector3 Position { get; set; } = new(0, 100, -300);
    /// <summary>Heading in radians. 0 looks along +Z; positive turns toward +X, which is to the left in the right-handed world.</summary>
    public float Yaw { get; set; }
    /// <summary>Elevation in radians, clamped to just under +-90 degrees.</summary>
    public float Pitch { get; set; }
    public float FovY { get; set; } = 60f * MathF.PI / 180f;
    public float Near { get; set; } = 1f;
    public float Far { get; set; } = 40000f;
    /// <summary>Base speed in units per second (see <see cref="CameraSpeed.BaseSpeed"/>); the effective speed also depends on <see cref="SpeedScale"/>, the height and Shift/Ctrl.</summary>
    public float Speed { get; set; } = 50f;
    /// <summary>User multiplier of <see cref="Speed"/> (0.1 to 5), kept when a new level is framed.</summary>
    public float SpeedScale { get; set; } = 1f;
    /// <summary>Bounding radius of the framed level; scales the height factor.</summary>
    public float LevelRadius { get; set; } = 1000f;
    /// <summary>Current velocity in units per second; eased toward the input direction.</summary>
    public Vector3 Velocity { get; set; }
    public const float MaxPitch = 1.553f;

    public Vector3 Forward => new(MathF.Sin(Yaw) * MathF.Cos(Pitch), MathF.Sin(Pitch), MathF.Cos(Yaw) * MathF.Cos(Pitch));
    /// <summary>Screen-right direction (right-handed: Forward x Up).</summary>
    public Vector3 Right => Vector3.Normalize(Vector3.Cross(Forward, Vector3.UnitY));

    public Matrix4x4 View => Projection.LookAt(Position, Position + Forward, Vector3.UnitY);
    public Matrix4x4 Proj(float aspect) => Projection.Perspective(FovY, aspect, Near, Far);
    public Matrix4x4 ViewProjection(float aspect) => View * Proj(aspect);

    /// <summary>Mouse look. Positive <paramref name="dx"/> turns right, positive <paramref name="dy"/> (mouse down) looks down.</summary>
    public void Look(float dx, float dy, float sensitivity = 0.0035f)
    {
        Yaw = (Yaw - dx * sensitivity) % (MathF.PI * 2f);
        Pitch = Math.Clamp(Pitch - dy * sensitivity, -MaxPitch, MaxPitch);
    }

    /// <summary>Moves along the camera axes. Each axis is -1, 0 or 1; <paramref name="up"/> moves along world Y. The velocity eases toward the target and keeps coasting to a stop after the input ends. <paramref name="heightAboveGround"/> is null without ground.</summary>
    public void Move(float forward, float right, float up, float dt, bool boost, bool slow = false, float? heightAboveGround = null)
    {
        var dir = Forward * forward + Right * right + Vector3.UnitY * up;
        bool input = dir.LengthSquared() > 1e-8f;
        var target = Vector3.Zero;
        if (input)
        {
            float s = CameraSpeed.Effective(Speed, SpeedScale, heightAboveGround, LevelRadius, boost, slow);
            target = Vector3.Normalize(dir) * s;
        }
        Velocity = CameraSpeed.Smooth(Velocity, target, dt, input);
        if (!input && Velocity.LengthSquared() < 1e-4f) Velocity = Vector3.Zero;
        Position += Velocity * dt;
    }
    /// <summary>Multiplies the speed scale (the [ and ] keys: 1.25 per step up, 0.8 down).</summary>
    public void AdjustSpeed(float steps) => SpeedScale = CameraSpeed.ClampScale(SpeedScale * MathF.Pow(1.25f, steps));
    /// <summary>Places the camera so a sphere is in view from above and behind, and scales speed and far plane to it.</summary>
    public void Frame(Vector3 center, float radius)
    {
        radius = MathF.Max(radius, 10f);
        Yaw = 0.5f;
        Pitch = -0.5f;
        Position = center - Forward * (radius * 1.1f);
        Speed = CameraSpeed.BaseSpeed(radius);
        LevelRadius = radius;
        Velocity = Vector3.Zero;
        Near = Math.Max(0.5f, radius / 5000f);
        Far = radius * 8f;
    }
}
