// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
using SA1DLC.Formats.GameData;
using SA1DLC.Formats.Models;
namespace SA1DLC.Rendering.Scene;

/// <summary>Flattens a <see cref="LoadedMap"/> into per-material batches with world-space vertices.</summary>
public static class MapMeshBuilder
{
    private readonly record struct Key(int Tex, bool UseTex, bool Alpha, bool Double);

    public static MapMesh Build(LoadedMap map)
    {
        var mesh = new MapMesh();
        var lists = new Dictionary<Key, List<float>>();
        var entries = map.LandTable.Entries;
        // Landtable entries without the visible flag are collision-only. Fall back to all entries when none is flagged.
        bool anyVisible = entries.Any(e => e.Visible && e.Object is not null);
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var entry in entries)
        {
            if (entry.Object is null) continue;
            if (anyVisible && !entry.Visible) { mesh.SkippedInvisible++; continue; }
            foreach (var (model, world) in entry.Object.Flatten())
                AddModel(model, world, lists, ref min, ref max, mesh);
        }
        return Finish(mesh, lists, min, max);
    }

    /// <summary>Flattens a single object tree (for example the model embedded in a DLC) in its own model space.</summary>
    public static MapMesh BuildFromObject(NjObject root)
    {
        var mesh = new MapMesh();
        var lists = new Dictionary<Key, List<float>>();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var (model, world) in root.Flatten())
            AddModel(model, world, lists, ref min, ref max, mesh);
        return Finish(mesh, lists, min, max);
    }

    /// <summary>Flattens several object trees (for example the parts of a sky) into one mesh.</summary>
    public static MapMesh BuildFromObjects(IEnumerable<NjObject> roots)
    {
        var mesh = new MapMesh();
        var lists = new Dictionary<Key, List<float>>();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var root in roots)
            foreach (var (model, world) in root.Flatten())
                AddModel(model, world, lists, ref min, ref max, mesh);
        return Finish(mesh, lists, min, max);
    }
    private static MapMesh Finish(MapMesh mesh, Dictionary<Key, List<float>> lists, Vector3 min, Vector3 max)
    {
        foreach (var (k, list) in lists)
            mesh.Batches.Add(new MeshBatch { TextureId = k.Tex, UseTexture = k.UseTex, Alpha = k.Alpha, DoubleSided = k.Double, Vertices = list.ToArray() });
        if (mesh.TriangleCount == 0) { min = Vector3.Zero; max = Vector3.Zero; }
        mesh.Min = min;
        mesh.Max = max;
        return mesh;
    }

    private static void AddModel(NjModel model, Matrix4x4 world, Dictionary<Key, List<float>> lists, ref Vector3 min, ref Vector3 max, MapMesh mesh)
    {
        if (model.Vertices.Length == 0) return;
        var pos = new Vector3[model.Vertices.Length];
        for (int i = 0; i < pos.Length; i++) pos[i] = Vector3.Transform(model.Vertices[i], world);
        foreach (var set in model.MeshSets)
        {
            var mat = set.MaterialId >= 0 && set.MaterialId < model.Materials.Count ? model.Materials[set.MaterialId] : null;
            var key = new Key(mat?.TextureId ?? 0, mat is not null, mat?.UseAlpha ?? false, mat?.DoubleSided ?? false);
            if (!lists.TryGetValue(key, out var list)) lists[key] = list = new List<float>(set.Indices.Length * MeshBatch.FloatsPerVertex);
            uint diffuse = mat?.Diffuse ?? 0xFFFFFFFF;
            for (int c = 0; c + 2 < set.Indices.Length; c += 3)
            {
                if (set.Indices[c] >= pos.Length || set.Indices[c + 1] >= pos.Length || set.Indices[c + 2] >= pos.Length) continue;
                for (int k = 0; k < 3; k++)
                {
                    int ci = c + k;
                    var p = pos[set.Indices[ci]];
                    var uv = set.Uvs is not null ? set.Uvs[ci] : default;
                    uint col = set.Colors is not null ? set.Colors[ci] : diffuse;
                    list.Add(p.X); list.Add(p.Y); list.Add(p.Z);
                    list.Add(uv.X); list.Add(uv.Y);
                    list.Add(((col >> 16) & 0xFF) / 255f); list.Add(((col >> 8) & 0xFF) / 255f);
                    list.Add((col & 0xFF) / 255f); list.Add(((col >> 24) & 0xFF) / 255f);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
                mesh.TriangleCount++;
            }
        }
    }
}

