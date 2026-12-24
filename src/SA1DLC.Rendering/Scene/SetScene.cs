// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Diagnostics;
using System.Numerics;
using System.Text;
using SA1DLC.Formats.GameData;
using SA1DLC.Formats.Levels;
using SA1DLC.Formats.Textures;
using SA1DLC.Rendering.Camera;
namespace SA1DLC.Rendering.Scene;

/// <summary>One model of the game used by SET objects: its flattened mesh, textures and bounds, shared by every instance.</summary>
public sealed class SetModel
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public MapMesh Mesh { get; init; } = null!;
    public PvmFile? Textures { get; init; }
    public string? TextureArchive { get; init; }
    /// <summary>Radius of the mesh bounding sphere around <see cref="Center"/> (model space), before any scale.</summary>
    public float Radius { get; init; }
    public Vector3 Center { get; init; }
}

/// <summary>One placed object: which model and where.</summary>
public sealed record SetInstance(string ModelKey, Matrix4x4 World, int ObjectId, Vector3 Position);

/// <summary>What happened while building a <see cref="SetScene"/>: counts and the unresolved object ids (name and number of placements).</summary>
public sealed class SetReport
{
    public string Label { get; init; } = "";
    public string? File { get; init; }
    public int Total { get; set; }
    /// <summary>Placements drawn with their model.</summary>
    public int Resolved { get; set; }
    /// <summary>Placements drawn as gray wire boxes (no model known, or the model failed to load).</summary>
    public int Placeholders { get; set; }
    /// <summary>Placements whose model was resolved but could not be loaded (counted in <see cref="Placeholders"/> too).</summary>
    public int LoadFailures { get; set; }
    public double LoadMilliseconds { get; set; }
    public int DistinctModels { get; set; }
    public SortedDictionary<int, (string Name, int Count)> Unresolved { get; } = new();
    public List<string> Warnings { get; } = new();

    public string Summary => File is null ? $"{Label}: no SET file" : $"{Label}: {File}, {Total} objects, {Resolved} with model ({DistinctModels} models), {Placeholders} placeholders, {LoadMilliseconds:0} ms";

    public string ToText()
    {
        var sb = new StringBuilder(Summary).AppendLine();
        if (LoadFailures > 0) sb.AppendLine($"  {LoadFailures} placements had a resolved model that failed to load");
        foreach (var (id, (name, count)) in Unresolved) sb.AppendLine($"  unresolved id {id} \"{name}\" x{count}");
        foreach (var w in Warnings) sb.AppendLine("  warning: " + w);
        return sb.ToString();
    }
}

/// <summary>
/// The game's own objects of one level, read from its SET file: model instances plus gray placeholder boxes for objects whose model is
/// unknown. Read-only context for the editor; never picked or edited.
/// </summary>
public sealed class SetScene
{
    /// <summary>Half extents of the placeholder box (SA1 units; Sonic is about 10 high).</summary>
    public const float PlaceholderSize = 4f;
    /// <summary>Instances farther than this from the camera (plus their radius) are not drawn.</summary>
    public const float DefaultMaxDistance = 4000f;
    private static readonly Vector4 PlaceholderColor = new(0.6f, 0.65f, 0.72f, 0.9f);

    public IReadOnlyList<SetInstance> Instances { get; internal init; } = Array.Empty<SetInstance>();
    public IReadOnlyDictionary<string, SetModel> Models { get; internal init; } = new Dictionary<string, SetModel>();
    /// <summary>World-space line vertices (same layout as <see cref="Overlay"/>) of all placeholder boxes.</summary>
    public IReadOnlyList<float> PlaceholderLines { get; internal init; } = Array.Empty<float>();
    public SetReport Report { get; internal init; } = new();
    public static SetScene Empty { get; } = new();

    /// <summary>
    /// World matrix of a SET entry (row-vector convention). Rotation uses the same order as DLC objects (X, then Y, then Z, which is how the game
    /// stacks njRotateZ/Y/X). The three floats of the entry are object parameters in the game (the street lamps store zeros), so they never scale the model.
    /// </summary>
    public static Matrix4x4 WorldMatrix(SetEntry e) =>
        Matrix4x4.CreateRotationX(DlcPlacement.Bams(e.RotX)) * Matrix4x4.CreateRotationY(DlcPlacement.Bams(e.RotY)) * Matrix4x4.CreateRotationZ(DlcPlacement.Bams(e.RotZ))
        * Matrix4x4.CreateTranslation(e.Position);

    /// <summary>Builds the scene of a level and map index for a character. Never throws for bad game data: problems become warnings and placeholders.</summary>
    public static SetScene Build(GameDataLoader loader, int dlcLevelId, int act, SetCharacter character, string? gameConfigFolder = null)
    {
        var sw = Stopwatch.StartNew();
        var level = GameDataLoader.AllLevels.FirstOrDefault(l => l.DlcLevelId == dlcLevelId);
        string label = $"{level?.Name ?? "Level " + dlcLevelId} map {act} ({character})";
        string? path = null;
        SetFile? set = null;
        try
        {
            path = SetFileLocator.Find(loader, dlcLevelId, act, character);
            if (path is not null) set = SetFile.Parse(File.ReadAllBytes(path));
        }
        catch (IOException ex) { return Failed(label, path, ex.Message, sw); }
        if (set is null || level is null || act < 0 || act >= level.Areas.Count)
            return new SetScene { Report = new SetReport { Label = label, File = null, LoadMilliseconds = sw.Elapsed.TotalMilliseconds } };
        var report = new SetReport { Label = label, File = Path.GetFileName(path), Total = set.Entries.Count };
        report.Warnings.AddRange(set.Warnings);

        string stageFile = level.Areas[act].SourceFile;
        var loc = ObjectListReader.Find(stageFile, gameConfigFolder);
        var resolved = new Dictionary<int, ResolvedSetObject?>();
        var names = new Dictionary<int, string>();
        if (loc is null) report.Warnings.Add($"No object list known for {stageFile}; every object is a placeholder.");
        else
        {
            try
            {
                var list = ObjectListReader.Read(loader.ReadDecompressed(stageFile), loc);
                foreach (var e in list) names[e.Index] = e.Name.Trim();
                resolved = new SetObjectResolver(loader).ResolveAll(loc, list);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or IndexOutOfRangeException or ArgumentException)
            {
                report.Warnings.Add($"Object list of {stageFile}: {ex.Message}");
            }
        }

        var models = new Dictionary<string, SetModel>();
        var failedKeys = new HashSet<string>();
        var textureCache = new Dictionary<string, PvmFile?>(StringComparer.OrdinalIgnoreCase);
        var instances = new List<SetInstance>();
        var lines = new List<float>();
        foreach (var entry in set.Entries)
        {
            var world = WorldMatrix(entry);
            resolved.TryGetValue(entry.ObjectId, out var res);
            SetModel? model = null;
            if (res is not null)
            {
                string key = res.Model.File.ToUpperInvariant() + "@" + res.Model.Address.ToString("X") + "/" + res.Texture;
                if (!models.TryGetValue(key, out model) && !failedKeys.Contains(key))
                {
                    model = LoadModel(loader, res, key, textureCache, report);
                    if (model is null) failedKeys.Add(key); else models[key] = model;
                }
                if (model is null) report.LoadFailures++;
            }
            if (model is not null)
            {
                instances.Add(new SetInstance(model.Key, world, entry.ObjectId, entry.Position));
                report.Resolved++;
                continue;
            }
            report.Placeholders++;
            string name = names.TryGetValue(entry.ObjectId, out var n) ? n : "";
            report.Unresolved[entry.ObjectId] = report.Unresolved.TryGetValue(entry.ObjectId, out var u) ? (u.Name, u.Count + 1) : (name, 1);
            Overlay.WireBox(lines, world, new Vector3(-PlaceholderSize, 0, -PlaceholderSize), new Vector3(PlaceholderSize, 2 * PlaceholderSize, PlaceholderSize), PlaceholderColor);
        }
        report.DistinctModels = models.Count;
        report.LoadMilliseconds = sw.Elapsed.TotalMilliseconds;
        return new SetScene { Instances = instances, Models = models, PlaceholderLines = lines, Report = report };
    }

    private static SetScene Failed(string label, string? path, string message, Stopwatch sw)
    {
        var report = new SetReport { Label = label, File = path is null ? null : Path.GetFileName(path), LoadMilliseconds = sw.Elapsed.TotalMilliseconds };
        report.Warnings.Add(message);
        return new SetScene { Report = report };
    }

    private static SetModel? LoadModel(GameDataLoader loader, ResolvedSetObject res, string key, Dictionary<string, PvmFile?> textureCache, SetReport report)
    {
        try
        {
            var mesh = MapMeshBuilder.BuildFromObject(loader.LoadObject(res.Model));
            if (mesh.TriangleCount == 0) return null;
            PvmFile? pvm = null;
            if (res.Texture is not null && !textureCache.TryGetValue(res.Texture, out pvm)) textureCache[res.Texture] = pvm = loader.LoadTextures(res.Texture);
            return new SetModel { Key = key, Name = res.Model.Name, Mesh = mesh, Textures = pvm, TextureArchive = res.Texture, Center = mesh.Center, Radius = mesh.Radius };
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or IndexOutOfRangeException or ArgumentException)
        {
            report.Warnings.Add($"Model {res.Model.Name} ({res.Model.File} 0x{res.Model.Address:X}): {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Indices into <see cref="Instances"/> that can be seen: inside the view frustum and no farther than <paramref name="maxDistance"/>
    /// (plus the model radius) from the camera.
    /// </summary>
    public List<int> Visible(Frustum frustum, Vector3 cameraPosition, float maxDistance = DefaultMaxDistance)
    {
        var result = new List<int>(Instances.Count);
        for (int i = 0; i < Instances.Count; i++)
        {
            var inst = Instances[i];
            if (!Models.TryGetValue(inst.ModelKey, out var model)) continue;
            var center = Vector3.Transform(model.Center, inst.World);
            if (Vector3.Distance(center, cameraPosition) > maxDistance + model.Radius) continue;
            if (!frustum.IntersectsSphere(center, model.Radius)) continue;
            result.Add(i);
        }
        return result;
    }
}
