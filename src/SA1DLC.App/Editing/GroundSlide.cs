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
/// Left drag on an object body: the object follows the map surface under the cursor and keeps the height it had above the ground
/// when the drag started. With the height lock (Shift) it moves on the horizontal plane through its start height instead.
/// </summary>
public sealed class GroundSlide
{
    /// <summary>Height above a point from which the ground ray is cast, in world units. Small, so a ceiling or overhang above the object is not taken for the ground; an object sunk up to this much into the floor still finds it.</summary>
    public const float ProbeHeight = 8f;
    public Vector3 Start { get; private set; }
    /// <summary>Height of the object above the ground below it at the start of the drag (0 when there is no ground).</summary>
    public float HeightOffset { get; private set; }
    public bool Active { get; private set; }
    /// <summary>Rotation of the dragged object when the drag began.</summary>
    public (ushort X, ushort Y, ushort Z) StartRotation => _startObject is { } s ? (s.RotationX, s.RotationY, s.RotationZ) : default;
    private Vector3? _last;
    private DlcObject? _startObject;

    /// <summary>The ground height below a point (a ray from <see cref="ProbeHeight"/> above it going down), or null.</summary>
    public static float? GroundBelow(Vector3 p, MapMesh? map) =>
        map is not null && MeshRaycaster.RaycastPoint(map, new Ray(p + new Vector3(0, ProbeHeight, 0), -Vector3.UnitY)) is { } hit ? hit.Y : null;

    /// <param name="snapToGround">When true the object sits on the ground (offset 0) instead of keeping its start height above it.</param>
    public void Begin(DlcObject start, MapMesh? map, bool snapToGround = false)
    {
        _startObject = start.Clone();
        Start = DlcPlacement.Position(start);
        HeightOffset = !snapToGround && GroundBelow(Start, map) is { } g ? Start.Y - g : 0f;
        Active = true;
        _last = null;
    }

    public void End() { Active = false; _last = null; }

    /// <summary>The object position for the cursor ray, or null when the ray gives no position (it misses the map, or with the height lock never meets the plane).</summary>
    public Vector3? Resolve(Ray ray, bool lockHeight, MapMesh? map)
    {
        Vector3? r;
        if (lockHeight)
            r = Gizmo.IntersectPlane(ray, Start, Vector3.UnitY) is { } t ? new Vector3(ray.Origin.X + ray.Direction.X * t, Start.Y, ray.Origin.Z + ray.Direction.Z * t) : null;
        else
            r = map is not null && MeshRaycaster.RaycastPoint(map, ray) is { } hit ? hit + new Vector3(0, HeightOffset, 0) : null;
        if (r is not null) _last = r;
        return r;
    }

    /// <summary>
    /// Align-to-surface drag: the object sits on the surface under the cursor (offset 0 along the normal; 1 unit for sprites, see DlcRotation.SurfaceLift) and its up axis (a sprite's facing axis)
    /// follows the hit normal, turning from the rotation it had when the drag began, so it keeps its own heading around the normal.
    /// Null when the ray misses the map.
    /// </summary>
    public (Vector3 Position, (ushort X, ushort Y, ushort Z) Rotation, Vector3 Normal)? ResolveAligned(Ray ray, MapMesh? map)
    {
        if (map is null || _startObject is null || MeshRaycaster.RaycastSurface(map, ray) is not { } hit) return null;
        var p = hit.Point + hit.Normal * DlcRotation.SurfaceLift(_startObject);
        _last = p;
        return (p, DlcRotation.AlignTo(_startObject, hit.Normal), hit.Normal);
    }
    /// <summary>The last position <see cref="Resolve"/> produced (kept while the cursor is off the map).</summary>
    public Vector3? Last => _last;

    /// <summary>The Y an object gets when dropped on the ground below it, or null when there is no ground.</summary>
    public static float? DropToGround(DlcObject o, MapMesh? map) => GroundBelow(DlcPlacement.Position(o), map);
}
