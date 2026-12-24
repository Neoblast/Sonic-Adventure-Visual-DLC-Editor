// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
using SA1DLC.Formats.GameData;
namespace SA1DLC.Rendering.Scene;

/// <summary>Triangles that share one texture and render state. Vertex layout: x y z u v r g b a (9 floats).</summary>
public sealed class MeshBatch
{
    public const int FloatsPerVertex = 9;
    public int TextureId { get; init; }
    public bool UseTexture { get; init; }
    /// <summary>Material asks for alpha (drawn after the opaque batches with alpha test and blending).</summary>
    public bool Alpha { get; init; }
    public bool DoubleSided { get; init; }
    public float[] Vertices { get; init; } = Array.Empty<float>();
    public int VertexCount => Vertices.Length / FloatsPerVertex;
}

/// <summary>CPU-side result of flattening a map: batches plus bounds. Built off the GL thread.</summary>
public sealed class MapMesh
{
    public List<MeshBatch> Batches { get; } = new();
    public Vector3 Min { get; set; }
    public Vector3 Max { get; set; }
    public int TriangleCount { get; set; }
    public int SkippedInvisible { get; set; }
    public Vector3 Center => (Min + Max) * 0.5f;
    public float Radius => (Max - Min).Length() * 0.5f;
}
