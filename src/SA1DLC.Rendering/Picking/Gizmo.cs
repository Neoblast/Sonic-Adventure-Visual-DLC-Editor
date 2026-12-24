// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
using SA1DLC.Rendering.Camera;
using SA1DLC.Rendering.Scene;
namespace SA1DLC.Rendering.Picking;

public enum GizmoHandle { None, AxisX, AxisY, AxisZ, PlaneXY, PlaneXZ, PlaneYZ }

/// <summary>
/// Translate gizmo: three axis arrows and three plane squares in world space. Pure math (hit test, drag) plus a geometry builder.
/// </summary>
public sealed class Gizmo
{
    private const float PlaneStart = 0.25f, PlaneEnd = 0.55f, AxisPick = 0.08f;

    private GizmoHandle _active;
    private Vector3 _startOrigin;
    private Vector3 _startPoint;
    private float _startParam;

    public Vector3 Origin { get; set; }
    /// <summary>Length of the axis arrows in world units.</summary>
    public float Size { get; set; } = 50f;
    public GizmoHandle Active => _active;
    public GizmoHandle Hover { get; set; }
    public bool IsDragging => _active != GizmoHandle.None;

    /// <summary>A size that keeps the gizmo about the same on screen at any distance.</summary>
    public static float SizeForDistance(Vector3 camera, Vector3 origin, float fovY) =>
        MathF.Max(1f, Vector3.Distance(camera, origin) * MathF.Tan(fovY * 0.5f) * 0.4f);

    public static Vector3 AxisDirection(GizmoHandle h) => h switch
    {
        GizmoHandle.AxisX => Vector3.UnitX,
        GizmoHandle.AxisY => Vector3.UnitY,
        GizmoHandle.AxisZ => Vector3.UnitZ,
        _ => Vector3.Zero,
    };

    /// <summary>For a plane handle: the two in-plane axes and the plane normal.</summary>
    private static (Vector3 U, Vector3 V, Vector3 N) PlaneAxes(GizmoHandle h) => h switch
    {
        GizmoHandle.PlaneXY => (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ),
        GizmoHandle.PlaneXZ => (Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY),
        GizmoHandle.PlaneYZ => (Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX),
        _ => (Vector3.Zero, Vector3.Zero, Vector3.Zero),
    };

    /// <summary>Intersects a ray with a plane. Returns the ray parameter or null when parallel or behind.</summary>
    public static float? IntersectPlane(Ray ray, Vector3 point, Vector3 normal)
    {
        float denom = Vector3.Dot(normal, ray.Direction);
        if (MathF.Abs(denom) < 1e-7f) return null;
        float t = Vector3.Dot(point - ray.Origin, normal) / denom;
        return t >= 0 ? t : null;
    }

    /// <summary>Closest approach between a ray and an infinite line. Returns the ray parameter, the line parameter and the distance, or null when parallel.</summary>
    public static (float RayT, float LineS, float Distance)? ClosestRayLine(Ray ray, Vector3 linePoint, Vector3 lineDir)
    {
        var d1 = Vector3.Normalize(ray.Direction);
        var d2 = lineDir;
        var w0 = ray.Origin - linePoint;
        float b = Vector3.Dot(d1, d2), d = Vector3.Dot(d1, w0), e = Vector3.Dot(d2, w0);
        float denom = 1f - b * b;
        if (denom < 1e-6f) return null;
        float s = (e - b * d) / denom;
        float t = s * b - d;
        var p1 = ray.Origin + d1 * t;
        var p2 = linePoint + d2 * s;
        return (t, s, Vector3.Distance(p1, p2));
    }

    /// <summary>The handle under the ray (nearest along the ray), or None.</summary>
    public GizmoHandle HitTest(Ray ray)
    {
        var best = GizmoHandle.None;
        float bestT = float.MaxValue;
        foreach (var h in new[] { GizmoHandle.AxisX, GizmoHandle.AxisY, GizmoHandle.AxisZ })
        {
            var dir = AxisDirection(h);
            if (ClosestRayLine(ray, Origin, dir) is not { } c) continue;
            float s = Math.Clamp(c.LineS, 0f, Size * 1.12f);
            // Distance to the clamped segment point.
            var onRay = ray.Origin + Vector3.Normalize(ray.Direction) * MathF.Max(0, c.RayT);
            float dist = Vector3.Distance(onRay, Origin + dir * s);
            if (dist <= Size * AxisPick && c.RayT >= 0 && c.RayT < bestT) { best = h; bestT = c.RayT; }
        }
        foreach (var h in new[] { GizmoHandle.PlaneXY, GizmoHandle.PlaneXZ, GizmoHandle.PlaneYZ })
        {
            var (u, v, n) = PlaneAxes(h);
            if (IntersectPlane(ray, Origin, n) is not { } t) continue;
            var local = ray.Origin + Vector3.Normalize(ray.Direction) * t - Origin;
            float lu = Vector3.Dot(local, u) / Size, lv = Vector3.Dot(local, v) / Size;
            if (lu >= PlaneStart && lu <= PlaneEnd && lv >= PlaneStart && lv <= PlaneEnd && t < bestT) { best = h; bestT = t; }
        }
        return best;
    }

    /// <summary>Starts dragging <paramref name="handle"/>. Returns false when the ray does not give a drag start.</summary>
    public bool BeginDrag(GizmoHandle handle, Ray ray)
    {
        if (handle == GizmoHandle.None) return false;
        _startOrigin = Origin;
        if (handle <= GizmoHandle.AxisZ)
        {
            if (ClosestRayLine(ray, Origin, AxisDirection(handle)) is not { } c) return false;
            _startParam = c.LineS;
        }
        else
        {
            var (_, _, n) = PlaneAxes(handle);
            if (IntersectPlane(ray, Origin, n) is not { } t) return false;
            _startPoint = ray.Origin + Vector3.Normalize(ray.Direction) * t;
        }
        _active = handle;
        return true;
    }

    /// <summary>The origin the dragged object should have for the current ray, or null when the ray gives no solution.</summary>
    public Vector3? Drag(Ray ray)
    {
        if (_active == GizmoHandle.None) return null;
        if (_active <= GizmoHandle.AxisZ)
        {
            var dir = AxisDirection(_active);
            if (ClosestRayLine(ray, _startOrigin, dir) is not { } c) return null;
            return _startOrigin + dir * (c.LineS - _startParam);
        }
        var (_, _, n) = PlaneAxes(_active);
        if (IntersectPlane(ray, _startOrigin, n) is not { } t) return null;
        var hit = ray.Origin + Vector3.Normalize(ray.Direction) * t;
        // The move lies in the plane: the normal component is the start value exactly (no float drift from the ray hit).
        var delta = hit - _startPoint;
        delta -= n * Vector3.Dot(delta, n);
        return _startOrigin + delta;
    }

    public void EndDrag() => _active = GizmoHandle.None;

    private static Vector4 AxisColor(GizmoHandle h, bool lit)
    {
        var c = h switch
        {
            GizmoHandle.AxisX or GizmoHandle.PlaneYZ => new Vector4(1f, 0.2f, 0.2f, 1f),
            GizmoHandle.AxisY or GizmoHandle.PlaneXZ => new Vector4(0.2f, 1f, 0.2f, 1f),
            _ => new Vector4(0.3f, 0.5f, 1f, 1f),
        };
        return lit ? new Vector4(1f, 1f, 0.3f, 1f) : c;
    }

    /// <summary>Adds the gizmo geometry (always drawn on top) to the overlay lists.</summary>
    public void Build(List<float> lines, List<float> triangles)
    {
        var shown = _active != GizmoHandle.None ? _active : Hover;
        foreach (var h in new[] { GizmoHandle.AxisX, GizmoHandle.AxisY, GizmoHandle.AxisZ })
        {
            var dir = AxisDirection(h);
            var col = AxisColor(h, shown == h);
            var tip = Origin + dir * Size;
            Overlay.Line(lines, Origin, tip, col);
            // Cone arrow head.
            var side1 = Vector3.Normalize(Vector3.Cross(dir, MathF.Abs(dir.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY));
            var side2 = Vector3.Cross(dir, side1);
            var baseC = tip - dir * (Size * 0.18f);
            float r = Size * 0.06f;
            const int segs = 8;
            for (int i = 0; i < segs; i++)
            {
                float a0 = i * MathF.Tau / segs, a1 = (i + 1) * MathF.Tau / segs;
                var p0 = baseC + (side1 * MathF.Cos(a0) + side2 * MathF.Sin(a0)) * r;
                var p1 = baseC + (side1 * MathF.Cos(a1) + side2 * MathF.Sin(a1)) * r;
                Overlay.Triangle(triangles, tip + dir * (Size * 0.08f), p0, p1, col);
            }
        }
        foreach (var h in new[] { GizmoHandle.PlaneXY, GizmoHandle.PlaneXZ, GizmoHandle.PlaneYZ })
        {
            var (u, v, _) = PlaneAxes(h);
            var col = AxisColor(h, shown == h);
            var a = Origin + (u * PlaneStart + v * PlaneStart) * Size;
            var b = Origin + (u * PlaneEnd + v * PlaneStart) * Size;
            var c = Origin + (u * PlaneEnd + v * PlaneEnd) * Size;
            var d = Origin + (u * PlaneStart + v * PlaneEnd) * Size;
            var fill = new Vector4(col.X, col.Y, col.Z, 0.35f);
            Overlay.Triangle(triangles, a, b, c, fill);
            Overlay.Triangle(triangles, a, c, d, fill);
            Overlay.Line(lines, a, b, col); Overlay.Line(lines, b, c, col); Overlay.Line(lines, c, d, col); Overlay.Line(lines, d, a, col);
        }
    }
}
