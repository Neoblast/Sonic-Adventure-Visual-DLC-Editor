// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.App.Editing;

/// <summary>Grid snapping of dragged positions. A size of 0 or less means no snapping.</summary>
public static class SnapMath
{
    public static float Grid(float value, float size) => size > 0 ? MathF.Round(value / size) * size : value;

    /// <summary>Snaps only the components marked true; the others are returned unchanged (round-4 rule: a handle never changes an axis it does not control).</summary>
    public static System.Numerics.Vector3 Grid(System.Numerics.Vector3 v, float size, bool x, bool y, bool z) =>
        new(x ? Grid(v.X, size) : v.X, y ? Grid(v.Y, size) : v.Y, z ? Grid(v.Z, size) : v.Z);

    /// <summary>The axes a gizmo handle moves (X, Y, Z).</summary>
    public static (bool X, bool Y, bool Z) Axes(SA1DLC.Rendering.Picking.GizmoHandle h) => (
        h is SA1DLC.Rendering.Picking.GizmoHandle.AxisX or SA1DLC.Rendering.Picking.GizmoHandle.PlaneXY or SA1DLC.Rendering.Picking.GizmoHandle.PlaneXZ,
        h is SA1DLC.Rendering.Picking.GizmoHandle.AxisY or SA1DLC.Rendering.Picking.GizmoHandle.PlaneXY or SA1DLC.Rendering.Picking.GizmoHandle.PlaneYZ,
        h is SA1DLC.Rendering.Picking.GizmoHandle.AxisZ or SA1DLC.Rendering.Picking.GizmoHandle.PlaneXZ or SA1DLC.Rendering.Picking.GizmoHandle.PlaneYZ);
}
