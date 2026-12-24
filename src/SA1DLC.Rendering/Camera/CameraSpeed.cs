// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.Rendering.Camera;

/// <summary>Pure speed rules of the free camera, so they can be unit tested without a window.</summary>
public static class CameraSpeed
{
    public const float MinBase = 10f, MaxBase = 400f;
    public const float MinScale = 0.1f, MaxScale = 5f;
    public const float BoostFactor = 4f, SlowFactor = 0.25f;
    /// <summary>Time constant (seconds) of the velocity easing while a key is held and after it is released.</summary>
    public const float AccelTau = 0.12f, ReleaseTau = 0.06f;

    /// <summary>Base speed in units per second for a level of the given bounding radius: 5% of the radius per second, between 10 and 400.</summary>
    public static float BaseSpeed(float radius) => Math.Clamp(radius * 0.05f, MinBase, MaxBase);

    /// <summary>Slower near the floor, faster high up: the camera height above ground over a quarter of the radius, clamped to 0.3..1.5. 1 when there is no ground.</summary>
    public static float HeightFactor(float? heightAboveGround, float radius)
    {
        if (heightAboveGround is not { } h || float.IsNaN(h)) return 1f;
        return Math.Clamp(h / (0.25f * MathF.Max(radius, 1f)), 0.3f, 1.5f);
    }

    public static float ClampScale(float scale) => Math.Clamp(scale, MinScale, MaxScale);

    /// <summary>Target speed: base x user scale x height factor x Shift (4) or Ctrl (0.25). Shift wins when both are held.</summary>
    public static float Effective(float baseSpeed, float scale, float? heightAboveGround, float radius, bool boost, bool slow) =>
        baseSpeed * ClampScale(scale) * HeightFactor(heightAboveGround, radius) * (boost ? BoostFactor : slow ? SlowFactor : 1f);

    /// <summary>Exponential easing of a velocity toward a target; independent of how the time is split into frames.</summary>
    public static float Smooth(float v, float target, float dt, bool accelerating)
    {
        float tau = accelerating ? AccelTau : ReleaseTau;
        return v + (target - v) * (1f - MathF.Exp(-MathF.Max(dt, 0f) / tau));
    }

    public static System.Numerics.Vector3 Smooth(System.Numerics.Vector3 v, System.Numerics.Vector3 target, float dt, bool accelerating)
    {
        float tau = accelerating ? AccelTau : ReleaseTau;
        return v + (target - v) * (1f - MathF.Exp(-MathF.Max(dt, 0f) / tau));
    }
}
