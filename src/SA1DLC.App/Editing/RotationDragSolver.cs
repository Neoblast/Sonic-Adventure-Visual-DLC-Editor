// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using SA1DLC.Core.Dlc;
using SA1DLC.Rendering.Camera;
using SA1DLC.Rendering.Picking;
using SA1DLC.Rendering.Scene;
namespace SA1DLC.App.Editing;

/// <summary>
/// Turns a ring drag ray into the three rotation fields of the dragged object. Only the field of the active ring changes;
/// the other two keep the values of the object at the start of the drag.
/// </summary>
public static class RotationDragSolver
{
    /// <summary>Degrees of the 15-degree rotation snap.</summary>
    public const float DefaultSnapDegrees = 15f;

    public static (ushort X, ushort Y, ushort Z)? Resolve(RotateGizmo gizmo, Ray ray, DlcObject start, float snapDegrees)
    {
        if (gizmo.Drag(ray) is not { } swept) return null;
        double sweptDegrees = swept * 180.0 / Math.PI;
        var (x, y, z) = (start.RotationX, start.RotationY, start.RotationZ);
        switch (gizmo.Active)
        {
            case GizmoHandle.AxisX: x = Angle(start.RotationX, sweptDegrees, snapDegrees); break;
            case GizmoHandle.AxisY: y = Angle(start.RotationY, sweptDegrees, snapDegrees); break;
            case GizmoHandle.AxisZ: z = Angle(start.RotationZ, sweptDegrees, snapDegrees); break;
        }
        return (x, y, z);
    }

    /// <summary>The field value after turning <paramref name="startBams"/> by <paramref name="deltaDegrees"/>; with a step above 0 the result is a multiple of the step (measured from 0 degrees).</summary>
    public static ushort Angle(ushort startBams, double deltaDegrees, float snapDegrees)
    {
        double degrees = DlcRotation.BamsToDegrees(startBams) + deltaDegrees;
        if (snapDegrees > 0) degrees = Math.Round(degrees / snapDegrees) * snapDegrees;
        return DlcRotation.DegreesToBams(degrees);
    }
}