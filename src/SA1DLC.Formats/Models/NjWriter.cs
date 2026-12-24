// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
using System.Numerics;
namespace SA1DLC.Formats.Models;

/// <summary>
/// Serialises an <see cref="NjObject"/> tree as a Basic-format Ninja buffer: the first u32 is the pointer to the root object,
/// every pointer is <c>key + file offset</c>. Meshes are written as plain triangle lists (type 0) with per-corner UVs and colours,
/// which is what <see cref="NjModel.Read"/> returns, so a written buffer reads back to the same triangles.
/// </summary>
public sealed class NjWriter
{
    private readonly List<byte> _buf = new();
    private readonly uint _key;
    private readonly Func<int, int> _textureMap;
    private readonly Dictionary<NjObject, int> _nodes = new(ReferenceEqualityComparer.Instance);

    private NjWriter(uint key, Func<int, int> textureMap) { _key = key; _textureMap = textureMap; }

    /// <param name="textureMap">Maps a source texture index to the index stored in the written materials.</param>
    public static byte[] Write(NjObject root, uint key, Func<int, int>? textureMap = null)
    {
        var w = new NjWriter(key, textureMap ?? (i => i));
        w.U32(0); // root pointer, patched below
        int rootOffset = w.Node(root);
        BinaryPrimitives.WriteUInt32LittleEndian(CollectionsMarshalSpan(w._buf), key + (uint)rootOffset);
        return w._buf.ToArray();
    }

    private static Span<byte> CollectionsMarshalSpan(List<byte> list) => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list);

    private void U16(int v) { _buf.Add((byte)v); _buf.Add((byte)(v >> 8)); }
    private void U32(uint v) { _buf.Add((byte)v); _buf.Add((byte)(v >> 8)); _buf.Add((byte)(v >> 16)); _buf.Add((byte)(v >> 24)); }
    private void F32(float f) => U32(BitConverter.SingleToUInt32Bits(f));
    private void V3(Vector3 v) { F32(v.X); F32(v.Y); F32(v.Z); }
    private uint Ptr(int offset) => offset < 0 ? 0 : _key + (uint)offset;
    private void Align4() { while ((_buf.Count & 3) != 0) _buf.Add(0); }
    private void Patch(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(CollectionsMarshalSpan(_buf).Slice(at), value);

    private int Node(NjObject node)
    {
        if (_nodes.TryGetValue(node, out int existing)) return existing;
        int model = node.Model is null ? -1 : Model(node.Model);
        Align4();
        int at = _buf.Count;
        _nodes[node] = at;
        // reserve, then write children/siblings (they come after this node) and patch the links
        U32(node.EvalFlags); U32(Ptr(model)); V3(node.Position);
        U32((uint)node.RotX); U32((uint)node.RotY); U32((uint)node.RotZ);
        V3(node.Scale);
        U32(0); U32(0);
        if (node.Child is not null) { int c = Node(node.Child); Patch(at + 44, Ptr(c)); }
        if (node.Sibling is not null) { int sib = Node(node.Sibling); Patch(at + 48, Ptr(sib)); }
        return at;
    }

    private int Model(NjModel m)
    {
        int points = -1, normals = -1;
        Align4();
        if (m.Vertices.Length > 0) { points = _buf.Count; foreach (var v in m.Vertices) V3(v); }
        if (m.Normals.Length == m.Vertices.Length && m.Normals.Length > 0) { normals = _buf.Count; foreach (var v in m.Normals) V3(v); }
        int mats = -1;
        if (m.Materials.Count > 0)
        {
            mats = _buf.Count;
            foreach (var mat in m.Materials)
            {
                U32(mat.Diffuse); U32(mat.Specular); F32(mat.Exponent);
                int tex = mat.UseTexture ? _textureMap(mat.TextureId) : mat.TextureId;
                U32((uint)(tex & 0xFFFF) | ((uint)mat.TextureAttributes << 16));
                U32(mat.Flags);
            }
        }
        var setOffsets = new List<int>();
        foreach (var set in m.MeshSets)
        {
            int tris = set.Indices.Length / 3;
            int poly = _buf.Count;
            for (int i = 0; i < tris * 3; i++) U16(set.Indices[i]);
            Align4();
            int uv = -1, col = -1;
            if (set.Uvs is not null)
            {
                uv = _buf.Count;
                for (int i = 0; i < tris * 3; i++)
                {
                    U16((ushort)(short)Math.Clamp(MathF.Round(set.Uvs[i].X * 255f), short.MinValue, short.MaxValue));
                    U16((ushort)(short)Math.Clamp(MathF.Round(set.Uvs[i].Y * 255f), short.MinValue, short.MaxValue));
                }
            }
            if (set.Colors is not null) { col = _buf.Count; for (int i = 0; i < tris * 3; i++) U32(set.Colors[i]); }
            Align4();
            setOffsets.Add(poly); setOffsets.Add(col); setOffsets.Add(uv);
        }
        int meshes = -1;
        if (m.MeshSets.Count > 0)
        {
            meshes = _buf.Count;
            for (int i = 0; i < m.MeshSets.Count; i++)
            {
                var set = m.MeshSets[i];
                U16(set.MaterialId & 0x3FFF); U16(set.Indices.Length / 3);
                U32(Ptr(setOffsets[i * 3])); U32(0); U32(0);
                U32(Ptr(setOffsets[i * 3 + 1])); U32(Ptr(setOffsets[i * 3 + 2]));
            }
        }
        int at = _buf.Count;
        U32(Ptr(points)); U32(Ptr(normals)); U32((uint)m.Vertices.Length);
        U32(Ptr(meshes)); U32(Ptr(mats)); U16(m.MeshSets.Count); U16(m.Materials.Count);
        V3(m.Center); F32(m.Radius);
        return at;
    }
}
