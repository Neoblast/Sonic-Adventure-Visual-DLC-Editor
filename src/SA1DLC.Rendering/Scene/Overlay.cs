// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
namespace SA1DLC.Rendering.Scene;

/// <summary>Helpers that append coloured line and triangle vertices (same 9-float layout as <see cref="MeshBatch"/>) to a list.</summary>
public static class Overlay
{
    private static void Vertex(List<float> list, Vector3 p, Vector4 c)
    {
        list.Add(p.X); list.Add(p.Y); list.Add(p.Z);
        list.Add(0f); list.Add(0f);
        list.Add(c.X); list.Add(c.Y); list.Add(c.Z); list.Add(c.W);
    }

    public static void Line(List<float> lines, Vector3 a, Vector3 b, Vector4 color)
    {
        Vertex(lines, a, color);
        Vertex(lines, b, color);
    }

    public static void Triangle(List<float> triangles, Vector3 a, Vector3 b, Vector3 c, Vector4 color)
    {
        Vertex(triangles, a, color);
        Vertex(triangles, b, color);
        Vertex(triangles, c, color);
    }

    /// <summary>Twelve edges of a local-space box transformed by <paramref name="world"/>.</summary>
    public static void WireBox(List<float> lines, Matrix4x4 world, Vector3 min, Vector3 max, Vector4 color)
    {
        var c = new Vector3[8];
        for (int i = 0; i < 8; i++)
            c[i] = Vector3.Transform(new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z), world);
        int[] edges = { 0, 1, 2, 3, 4, 5, 6, 7, 0, 2, 1, 3, 4, 6, 5, 7, 0, 4, 1, 5, 2, 6, 3, 7 };
        for (int i = 0; i < edges.Length; i += 2) Line(lines, c[edges[i]], c[edges[i + 1]], color);
    }
    /// <summary>
    /// Height aid: a vertical line from <paramref name="point"/> down (or up) to the ground at <paramref name="groundY"/>, and a ring with a cross
    /// of radius <paramref name="size"/> lying on the ground there.
    /// </summary>
    public static void GroundMarker(List<float> lines, Vector3 point, float groundY, float size, Vector4 color)
    {
        var ground = new Vector3(point.X, groundY, point.Z);
        Line(lines, point, ground, color);
        const int seg = 16;
        var lift = new Vector3(0, 0.2f, 0);
        for (int i = 0; i < seg; i++)
        {
            float a0 = i * MathF.Tau / seg, a1 = (i + 1) * MathF.Tau / seg;
            Line(lines, ground + lift + new Vector3(MathF.Cos(a0) * size, 0, MathF.Sin(a0) * size), ground + lift + new Vector3(MathF.Cos(a1) * size, 0, MathF.Sin(a1) * size), color);
        }
        Line(lines, ground + lift - new Vector3(size, 0, 0), ground + lift + new Vector3(size, 0, 0), color);
        Line(lines, ground + lift - new Vector3(0, 0, size), ground + lift + new Vector3(0, 0, size), color);
    }
}

/// <summary>Everything drawn on top of the map for one frame.</summary>
public sealed class SceneFrame
{
    public List<SceneObject> Objects { get; } = new();
    /// <summary>Lines drawn with the depth test (wire boxes, selection).</summary>
    public List<float> DepthLines { get; } = new();
    /// <summary>Lines drawn on top of everything (gizmo).</summary>
    public List<float> TopLines { get; } = new();
    public List<float> TopTriangles { get; } = new();
}

public enum SceneObjectKind { Model, Sprite }

/// <summary>One textured instance to draw: the DLC model with a transform, or a unit quad (billboard) with a texture.</summary>
public sealed class SceneObject
{
    public SceneObjectKind Kind { get; init; }
    public Matrix4x4 World { get; init; }
    /// <summary>Texture index in the DLC archive. For models a value outside the archive keeps the model's own texture ids.</summary>
    public int TextureIndex { get; init; }
}
