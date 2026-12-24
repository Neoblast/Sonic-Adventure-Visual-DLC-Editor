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
using SA1DLC.Rendering.Picking;
using SA1DLC.Rendering.Scene;
namespace SA1DLC.App.Editing;

/// <summary>
/// Turns a gizmo drag ray into the position of the dragged object. Only the components the active handle controls change;
/// the others keep the values of the object at the start of the drag.
/// </summary>
public static class GizmoDragSolver
{
    /// <summary>Height above the dragged point from which the ground ray is cast, in world units.</summary>
    private const float GroundProbeHeight = 64f;

    /// <summary>The position for the current ray, or null when the ray gives no solution. <paramref name="start"/> is the object as it was when the drag began.</summary>
    public static Vector3? Resolve(Gizmo gizmo, Ray ray, DlcObject start, MapMesh? map, bool snap)
    {
        if (gizmo.Drag(ray) is not { } t) return null;
        var active = gizmo.Active;
        bool x = active is GizmoHandle.AxisX or GizmoHandle.PlaneXY or GizmoHandle.PlaneXZ;
        bool y = active is GizmoHandle.AxisY or GizmoHandle.PlaneXY or GizmoHandle.PlaneYZ;
        bool z = active is GizmoHandle.AxisZ or GizmoHandle.PlaneXZ or GizmoHandle.PlaneYZ;
        var r = new Vector3(x ? t.X : start.X, y ? t.Y : start.Y, z ? t.Z : start.Z);
        // Ground snap applies to the handles that move horizontally only (X, Z, XZ plane); handles that move Y keep it.
        if (snap && active is GizmoHandle.PlaneXZ or GizmoHandle.AxisX or GizmoHandle.AxisZ && map is not null
            && MeshRaycaster.RaycastPoint(map, new Ray(new Vector3(r.X, r.Y + GroundProbeHeight, r.Z), -Vector3.UnitY)) is { } ground)
            r = new Vector3(r.X, ground.Y, r.Z);
        return r;
    }
}
