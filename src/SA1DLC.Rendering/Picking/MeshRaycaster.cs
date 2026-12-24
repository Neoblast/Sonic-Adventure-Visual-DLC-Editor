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

/// <summary>A ray hit on the map: the point, the unit face normal (facing the ray origin) and the distance along the ray.</summary>
public readonly record struct SurfaceHit(Vector3 Point, Vector3 Normal, float Distance);

/// <summary>Ray casts against triangles. Triangles are treated as double sided.</summary>
public static class MeshRaycaster
{
    /// <summary>Moller-Trumbore ray/triangle test. Returns the distance along the ray (in units of the ray direction length) or null.</summary>
    public static float? IntersectTriangle(Ray ray, Vector3 a, Vector3 b, Vector3 c)
    {
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(ray.Direction, e2);
        float det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-12f) return null;
        float inv = 1f / det;
        var s = ray.Origin - a;
        float u = Vector3.Dot(s, p) * inv;
        if (u < 0f || u > 1f) return null;
        var q = Vector3.Cross(s, e1);
        float v = Vector3.Dot(ray.Direction, q) * inv;
        if (v < 0f || u + v > 1f) return null;
        float t = Vector3.Dot(e2, q) * inv;
        return t >= 0f ? t : null;
    }

    /// <summary>Nearest hit of a ray against every triangle of a mesh (world-space vertices).</summary>
    public static float? Raycast(MapMesh mesh, Ray ray)
    {
        if (mesh.TriangleCount == 0 || ray.IntersectBox(mesh.Min - new Vector3(1f), mesh.Max + new Vector3(1f)) is null) return null;
        float? best = null;
        foreach (var batch in mesh.Batches)
        {
            var v = batch.Vertices;
            const int stride = MeshBatch.FloatsPerVertex;
            for (int i = 0; i + 3 * stride <= v.Length; i += 3 * stride)
            {
                var a = new Vector3(v[i], v[i + 1], v[i + 2]);
                var b = new Vector3(v[i + stride], v[i + stride + 1], v[i + stride + 2]);
                var c = new Vector3(v[i + 2 * stride], v[i + 2 * stride + 1], v[i + 2 * stride + 2]);
                if (IntersectTriangle(ray, a, b, c) is { } t && (best is null || t < best)) best = t;
            }
        }
        return best;
    }

    /// <summary>Nearest hit with its surface normal: the face normal of the triangle, unit length, turned to face the ray origin.</summary>
    public static SurfaceHit? RaycastSurface(MapMesh mesh, Ray ray)
    {
        if (mesh.TriangleCount == 0 || ray.IntersectBox(mesh.Min - new Vector3(1f), mesh.Max + new Vector3(1f)) is null) return null;
        float? best = null;
        Vector3 na = default, nb = default, nc = default;
        foreach (var batch in mesh.Batches)
        {
            var v = batch.Vertices;
            const int stride = MeshBatch.FloatsPerVertex;
            for (int i = 0; i + 3 * stride <= v.Length; i += 3 * stride)
            {
                var a = new Vector3(v[i], v[i + 1], v[i + 2]);
                var b = new Vector3(v[i + stride], v[i + stride + 1], v[i + stride + 2]);
                var c = new Vector3(v[i + 2 * stride], v[i + 2 * stride + 1], v[i + 2 * stride + 2]);
                if (IntersectTriangle(ray, a, b, c) is { } t && (best is null || t < best)) { best = t; na = a; nb = b; nc = c; }
            }
        }
        if (best is not { } hit) return null;
        var n = Vector3.Cross(nb - na, nc - na);
        n = n.LengthSquared() > 1e-20f ? Vector3.Normalize(n) : Vector3.UnitY;
        if (Vector3.Dot(n, ray.Direction) > 0f) n = -n;
        return new SurfaceHit(ray.Origin + ray.Direction * hit, n, hit);
    }

    /// <summary>Hit point of <see cref="Raycast"/>, or null.</summary>
    public static Vector3? RaycastPoint(MapMesh mesh, Ray ray) =>
        Raycast(mesh, ray) is { } t ? ray.Origin + ray.Direction * t : null;

    /// <summary>All triangle corners of a mesh as a flat array (3 per triangle).</summary>
    public static Vector3[] Triangles(MapMesh mesh)
    {
        var list = new List<Vector3>(mesh.TriangleCount * 3);
        foreach (var batch in mesh.Batches)
            for (int i = 0; i + MeshBatch.FloatsPerVertex <= batch.Vertices.Length; i += MeshBatch.FloatsPerVertex)
                list.Add(new Vector3(batch.Vertices[i], batch.Vertices[i + 1], batch.Vertices[i + 2]));
        return list.ToArray();
    }
}
