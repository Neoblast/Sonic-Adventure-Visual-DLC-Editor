// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
using SA1DLC.Rendering.Camera;
namespace SA1DLC.Rendering.Picking;

/// <summary>
/// Something that can be picked: a local-space box (and optionally local-space triangles) placed in the world by a matrix.
/// </summary>
public sealed class PickTarget
{
    public PickTarget(object id, Matrix4x4 world, Vector3 localMin, Vector3 localMax, Vector3[]? triangles = null)
    {
        Id = id;
        World = world;
        LocalMin = localMin;
        LocalMax = localMax;
        Triangles = triangles;
    }

    public object Id { get; }
    public Matrix4x4 World { get; }
    public Vector3 LocalMin { get; }
    public Vector3 LocalMax { get; }
    /// <summary>Local-space triangle corners (3 per triangle). When present a hit must touch a triangle, not just the box.</summary>
    public Vector3[]? Triangles { get; }
}

public readonly record struct PickResult(object Id, float Distance);

/// <summary>Ray picking: the ray is moved into each target's local space, tested against the box first, then the triangles.</summary>
public static class ObjectPicker
{
    /// <summary>Distance (in world units along a normalised ray) to the target, or null.</summary>
    public static float? Intersect(Ray ray, PickTarget target)
    {
        if (!Matrix4x4.Invert(target.World, out var inv)) return null;
        var origin = Vector3.Transform(ray.Origin, inv);
        // Not normalised on purpose: the parameter t then stays in world units.
        var dir = Vector3.TransformNormal(ray.Direction, inv);
        var local = new Ray(origin, dir);
        if (local.IntersectBox(target.LocalMin, target.LocalMax) is not { } boxT) return null;
        if (target.Triangles is not { Length: >= 3 } tris) return boxT;
        float? best = null;
        for (int i = 0; i + 2 < tris.Length; i += 3)
            if (MeshRaycaster.IntersectTriangle(local, tris[i], tris[i + 1], tris[i + 2]) is { } t && (best is null || t < best)) best = t;
        return best;
    }

    public static PickResult? Pick(Ray ray, IEnumerable<PickTarget> targets)
    {
        PickResult? best = null;
        foreach (var target in targets)
            if (Intersect(ray, target) is { } t && (best is null || t < best.Value.Distance))
                best = new PickResult(target.Id, t);
        return best;
    }
}
