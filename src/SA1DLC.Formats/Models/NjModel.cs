// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
using SA1DLC.Formats.IO;
namespace SA1DLC.Formats.Models;

/// <summary>A material of a Basic model.</summary>
public sealed class NjMaterial
{
    /// <summary>Diffuse colour as 0xAARRGGBB.</summary>
    public uint Diffuse { get; init; } = 0xFFFFFFFF;
    public uint Specular { get; init; }
    public float Exponent { get; init; }
    public int TextureId { get; init; }
    /// <summary>Upper 16 bits of the texture word (filter/clamp/flip bits).</summary>
    public int TextureAttributes { get; init; }
    public uint Flags { get; init; }
    public bool UseAlpha => (Flags & 0x00100000) != 0;
    /// <summary>Ninja material attribute bits (NJD_FLAG_*): USE_ALPHA bit 20, USE_TEXTURE bit 21, DOUBLE_SIDE bit 23, IGNORE_LIGHT bit 25.</summary>
    public bool DoubleSided => (Flags & 0x00800000) != 0;
    public bool UseTexture => (Flags & 0x00200000) != 0;
    public bool IgnoreLighting => (Flags & 0x02000000) != 0;
}

/// <summary>A group of triangles sharing one material. Triangle corners are stored flat (3 per triangle).</summary>
public sealed class NjMeshSet
{
    public int MaterialId { get; init; }
    public int[] Indices { get; init; } = Array.Empty<int>();
    /// <summary>One UV per entry of <see cref="Indices"/>, or null.</summary>
    public Vector2[]? Uvs { get; init; }
    /// <summary>One colour (0xAARRGGBB) per entry of <see cref="Indices"/>, or null.</summary>
    public uint[]? Colors { get; init; }
    public int TriangleCount => Indices.Length / 3;
}

/// <summary>A Basic-format NJS_MODEL: vertex arrays, mesh sets, materials, bounding sphere.</summary>
public sealed class NjModel
{
    public Vector3[] Vertices { get; init; } = Array.Empty<Vector3>();
    public Vector3[] Normals { get; init; } = Array.Empty<Vector3>();
    public List<NjMeshSet> MeshSets { get; } = new();
    public List<NjMaterial> Materials { get; } = new();
    public Vector3 Center { get; init; }
    public float Radius { get; init; }
    public int TriangleCount => MeshSets.Sum(m => m.TriangleCount);

    public const int Size = 0x28;

    /// <summary>Reads the model at <paramref name="offset"/> (a file offset).</summary>
    public static NjModel Read(DataReader r, long offset)
    {
        long pointsPtr = r.TryPtr(offset), normalsPtr = r.TryPtr(offset + 4);
        int nbPoint = r.S32(offset + 8);
        long meshPtr = r.TryPtr(offset + 12), matPtr = r.TryPtr(offset + 16);
        int nbMesh = r.U16(offset + 20), nbMat = r.U16(offset + 22);
        if (nbPoint < 0 || nbPoint > 200000) throw new InvalidDataException($"Implausible vertex count {nbPoint}.");

        var verts = new Vector3[pointsPtr >= 0 ? nbPoint : 0];
        for (int i = 0; i < verts.Length; i++) verts[i] = r.Vec3(pointsPtr + i * 12);
        var norms = new Vector3[normalsPtr >= 0 ? nbPoint : 0];
        for (int i = 0; i < norms.Length; i++) norms[i] = r.Vec3(normalsPtr + i * 12);

        var model = new NjModel
        {
            Vertices = verts, Normals = norms, Center = r.Vec3(offset + 24), Radius = r.F32(offset + 36),
        };
        if (matPtr >= 0)
            for (int i = 0; i < nbMat; i++)
            {
                long m = matPtr + i * 20;
                uint tex = r.U32(m + 12);
                model.Materials.Add(new NjMaterial
                {
                    Diffuse = BgraToArgb(r.U32(m)), Specular = BgraToArgb(r.U32(m + 4)), Exponent = r.F32(m + 8),
                    TextureId = (int)(tex & 0xFFFF), TextureAttributes = (int)(tex >> 16), Flags = r.U32(m + 16),
                });
            }
        if (meshPtr >= 0)
            for (int i = 0; i < nbMesh; i++)
                model.MeshSets.Add(ReadMeshSet(r, meshPtr + i * 24));
        return model;
    }

    // Memory order is B,G,R,A in a little-endian word, which already reads as 0xAARRGGBB.
    private static uint BgraToArgb(uint v) => v;

    private static NjMeshSet ReadMeshSet(DataReader r, long o)
    {
        ushort typeMat = r.U16(o);
        int type = typeMat >> 14, matId = typeMat & 0x3FFF;
        int nbPoly = r.U16(o + 2);
        long polyPtr = r.TryPtr(o + 4), uvPtr = r.TryPtr(o + 20), colPtr = r.TryPtr(o + 16);

        var idx = new List<int>();
        var uvs = new List<Vector2>();
        var cols = new List<uint>();
        long p = polyPtr;
        int running = 0; // UV and colour arrays advance once per polygon corner, in file order
        if (polyPtr >= 0)
        {
            for (int i = 0; i < nbPoly; i++)
            {
                if (type == 0 || type == 1)
                {
                    int n = type == 0 ? 3 : 4;
                    var tmp = new int[n];
                    for (int k = 0; k < n; k++) tmp[k] = r.U16(p + k * 2);
                    p += n * 2;
                    int baseRun = running;
                    // emit corners in file order so that uv/colour arrays stay aligned, then triangulate
                    var cornerData = new (int Index, Vector2 Uv, uint Col)[n];
                    for (int k = 0; k < n; k++)
                    {
                        Vector2 uv = uvPtr >= 0 ? new Vector2(r.S16(uvPtr + (baseRun + k) * 4) / 255f, r.S16(uvPtr + (baseRun + k) * 4 + 2) / 255f) : default;
                        uint c = colPtr >= 0 ? r.U32(colPtr + (baseRun + k) * 4) : 0;
                        cornerData[k] = (tmp[k], uv, c);
                    }
                    running += n;
                    int[] tri = n == 3 ? new[] { 0, 1, 2 } : new[] { 0, 1, 2, 2, 1, 3 };
                    foreach (int t in tri)
                    {
                        idx.Add(cornerData[t].Index);
                        if (uvPtr >= 0) uvs.Add(cornerData[t].Uv);
                        if (colPtr >= 0) cols.Add(cornerData[t].Col);
                    }
                }
                else
                {
                    ushort head = r.U16(p);
                    p += 2;
                    int n = head & 0x3FFF;
                    bool reverse = (head & 0x8000) != 0;
                    var tmp = new (int Index, Vector2 Uv, uint Col)[n];
                    for (int k = 0; k < n; k++)
                    {
                        Vector2 uv = uvPtr >= 0 ? new Vector2(r.S16(uvPtr + (running + k) * 4) / 255f, r.S16(uvPtr + (running + k) * 4 + 2) / 255f) : default;
                        uint c = colPtr >= 0 ? r.U32(colPtr + (running + k) * 4) : 0;
                        tmp[k] = (r.U16(p + k * 2), uv, c);
                    }
                    p += n * 2;
                    running += n;
                    if (type == 2)
                    {
                        // N-sided polygon in strip order, treat it as a strip (same layout as the strip type)
                    }
                    for (int k = 0; k + 2 < n; k++)
                    {
                        bool flip = ((k & 1) == 1) ^ reverse;
                        int a = k, b = flip ? k + 2 : k + 1, c2 = flip ? k + 1 : k + 2;
                        foreach (int t in new[] { a, b, c2 })
                        {
                            idx.Add(tmp[t].Index);
                            if (uvPtr >= 0) uvs.Add(tmp[t].Uv);
                            if (colPtr >= 0) cols.Add(tmp[t].Col);
                        }
                    }
                }
            }
        }
        return new NjMeshSet
        {
            MaterialId = matId, Indices = idx.ToArray(),
            Uvs = uvPtr >= 0 ? uvs.ToArray() : null, Colors = colPtr >= 0 ? cols.ToArray() : null,
        };
    }
}

