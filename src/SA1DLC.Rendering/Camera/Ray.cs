// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
namespace SA1DLC.Rendering.Camera;

/// <summary>A world-space ray with picking helpers.</summary>
public readonly record struct Ray(Vector3 Origin, Vector3 Direction)
{
    /// <summary>Ray through a pixel. (0,0) is the top-left corner of a <paramref name="width"/> x <paramref name="height"/> viewport.</summary>
    public static Ray FromScreen(float x, float y, float width, float height, Matrix4x4 viewProjection)
    {
        if (!Matrix4x4.Invert(viewProjection, out var inv)) return new Ray(Vector3.Zero, Vector3.UnitZ);
        float nx = x / width * 2f - 1f, ny = 1f - y / height * 2f;
        var near = Unproject(new Vector4(nx, ny, -1f, 1f), inv);
        var far = Unproject(new Vector4(nx, ny, 1f, 1f), inv);
        return new Ray(near, Vector3.Normalize(far - near));
    }

    private static Vector3 Unproject(Vector4 v, Matrix4x4 inv)
    {
        var r = Vector4.Transform(v, inv);
        return new Vector3(r.X, r.Y, r.Z) / r.W;
    }

    /// <summary>Distance along the ray to a sphere, or null when it is missed or behind the origin.</summary>
    public float? IntersectSphere(Vector3 center, float radius)
    {
        var oc = Origin - center;
        float b = Vector3.Dot(oc, Direction), c = oc.LengthSquared() - radius * radius;
        float disc = b * b - c;
        if (disc < 0) return null;
        float t = -b - MathF.Sqrt(disc);
        if (t < 0) t = -b + MathF.Sqrt(disc);
        return t < 0 ? null : t;
    }

    /// <summary>Distance to an axis-aligned box (slab method), or null.</summary>
    public float? IntersectBox(Vector3 min, Vector3 max)
    {
        float tmin = 0, tmax = float.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            float o = i == 0 ? Origin.X : i == 1 ? Origin.Y : Origin.Z;
            float d = i == 0 ? Direction.X : i == 1 ? Direction.Y : Direction.Z;
            float lo = i == 0 ? min.X : i == 1 ? min.Y : min.Z;
            float hi = i == 0 ? max.X : i == 1 ? max.Y : max.Z;
            if (MathF.Abs(d) < 1e-9f) { if (o < lo || o > hi) return null; continue; }
            float t1 = (lo - o) / d, t2 = (hi - o) / d;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tmin = MathF.Max(tmin, t1);
            tmax = MathF.Min(tmax, t2);
            if (tmin > tmax) return null;
        }
        return tmin;
    }
}
