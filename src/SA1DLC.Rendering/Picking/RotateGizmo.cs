// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
using SA1DLC.Core.Dlc;
using SA1DLC.Rendering.Camera;
using SA1DLC.Rendering.Scene;
namespace SA1DLC.Rendering.Picking;

/// <summary>
/// Rotation gizmo: one ring per rotation field of the DLC record (<see cref="GizmoHandle.AxisX"/>, AxisY, AxisZ select RotationX, Y, Z).
/// Each ring lies in the plane of the world axis its field turns about (<see cref="DlcRotation.FieldAxes"/>), so dragging a ring
/// changes exactly that field by the angle swept around the ring. Pure math (hit test, drag angle) plus a geometry builder.
/// </summary>
public sealed class RotateGizmo
{
    private const float RingPick = 0.09f;
    private const int Segments = 64;
    private GizmoHandle _active;
    private Vector3 _u, _v, _axis;
    private float _prevAngle;
    public Vector3 Origin { get; set; }
    /// <summary>Radius of the rings in world units.</summary>
    public float Radius { get; set; } = 50f;
    public (Vector3 X, Vector3 Y, Vector3 Z) Axes { get; set; } = (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
    public GizmoHandle Active => _active;
    public GizmoHandle Hover { get; set; }
    public bool IsDragging => _active != GizmoHandle.None;
    /// <summary>Total angle swept since the drag began, in radians (right-handed about the ring's axis, not wrapped).</summary>
    public float Swept { get; private set; }

    public Vector3 AxisOf(GizmoHandle h) => h switch { GizmoHandle.AxisX => Axes.X, GizmoHandle.AxisY => Axes.Y, GizmoHandle.AxisZ => Axes.Z, _ => Vector3.Zero };

    /// <summary>Two unit vectors in the ring plane with u x v = axis, so an angle measured from u towards v is right-handed about the axis.</summary>
    public static (Vector3 U, Vector3 V) PlaneBasis(Vector3 axis)
    {
        var helper = MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        var u = Vector3.Normalize(Vector3.Cross(helper, axis));
        var v = Vector3.Cross(axis, u);
        return (u, v);
    }

    private static float AngleOf(Vector3 local, Vector3 u, Vector3 v) => MathF.Atan2(Vector3.Dot(local, v), Vector3.Dot(local, u));

    private float? RayOnRing(Ray ray, Vector3 axis, out float t)
    {
        t = 0;
        var dir = Vector3.Normalize(ray.Direction);
        if (Gizmo.IntersectPlane(new Ray(ray.Origin, dir), Origin, axis) is not { } hitT) return null;
        t = hitT;
        var local = ray.Origin + dir * hitT - Origin;
        return local.Length();
    }

    /// <summary>The ring under the ray (nearest along the ray), or None.</summary>
    public GizmoHandle HitTest(Ray ray)
    {
        var best = GizmoHandle.None;
        float bestT = float.MaxValue;
        foreach (var h in new[] { GizmoHandle.AxisX, GizmoHandle.AxisY, GizmoHandle.AxisZ })
        {
            if (RayOnRing(ray, AxisOf(h), out float t) is not { } r) continue;
            if (MathF.Abs(r - Radius) <= Radius * RingPick && t < bestT) { best = h; bestT = t; }
        }
        return best;
    }

    /// <summary>Starts dragging a ring. Returns false when the ray does not meet the ring plane.</summary>
    public bool BeginDrag(GizmoHandle handle, Ray ray)
    {
        if (handle is not (GizmoHandle.AxisX or GizmoHandle.AxisY or GizmoHandle.AxisZ)) return false;
        _axis = AxisOf(handle);
        (_u, _v) = PlaneBasis(_axis);
        if (RayOnRing(ray, _axis, out float t) is null) return false;
        var local = ray.Origin + Vector3.Normalize(ray.Direction) * t - Origin;
        _prevAngle = AngleOf(local, _u, _v);
        Swept = 0;
        _active = handle;
        return true;
    }

    /// <summary>Angle swept since the drag began for the current ray (radians), or null when the ray is parallel to the ring plane. Continuous across a full turn.</summary>
    public float? Drag(Ray ray)
    {
        if (_active == GizmoHandle.None) return null;
        if (RayOnRing(ray, _axis, out float t) is null) return null;
        var local = ray.Origin + Vector3.Normalize(ray.Direction) * t - Origin;
        float a = AngleOf(local, _u, _v);
        float d = a - _prevAngle;
        if (d > MathF.PI) d -= MathF.Tau; else if (d < -MathF.PI) d += MathF.Tau;
        Swept += d;
        _prevAngle = a;
        return Swept;
    }

    public void EndDrag() => _active = GizmoHandle.None;

    private static Vector4 RingColor(GizmoHandle h, bool lit) => lit ? new Vector4(1f, 1f, 0.3f, 1f) : h switch
    {
        GizmoHandle.AxisX => new Vector4(1f, 0.2f, 0.2f, 1f),
        GizmoHandle.AxisY => new Vector4(0.2f, 1f, 0.2f, 1f),
        _ => new Vector4(0.3f, 0.5f, 1f, 1f),
    };

    /// <summary>Adds the rings (always drawn on top) to the overlay line list.</summary>
    public void Build(List<float> lines)
    {
        var shown = _active != GizmoHandle.None ? _active : Hover;
        foreach (var h in new[] { GizmoHandle.AxisX, GizmoHandle.AxisY, GizmoHandle.AxisZ })
        {
            var (u, v) = PlaneBasis(AxisOf(h));
            var col = RingColor(h, shown == h);
            var prev = Origin + u * Radius;
            for (int i = 1; i <= Segments; i++)
            {
                float a = i * MathF.Tau / Segments;
                var p = Origin + (u * MathF.Cos(a) + v * MathF.Sin(a)) * Radius;
                Overlay.Line(lines, prev, p, col);
                prev = p;
            }
        }
        if (_active != GizmoHandle.None)
        {
            // A spoke from the centre to the start of the drag and one to the current angle.
            var (u, v) = (_u, _v);
            var col = new Vector4(1f, 1f, 0.3f, 1f);
            float start = _prevAngle - Swept;
            Overlay.Line(lines, Origin, Origin + (u * MathF.Cos(start) + v * MathF.Sin(start)) * Radius, col * new Vector4(1, 1, 1, 0.5f));
            Overlay.Line(lines, Origin, Origin + (u * MathF.Cos(_prevAngle) + v * MathF.Sin(_prevAngle)) * Radius, col);
        }
    }
}
