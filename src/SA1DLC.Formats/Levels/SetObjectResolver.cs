// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Globalization;
using SA1DLC.Formats.GameData;
namespace SA1DLC.Formats.Levels;

/// <summary>How a SET object id was mapped to a model.</summary>
public enum SetResolutionSource { Override, Heuristic }

/// <summary>The model a SET object draws and the texture archive to use (null: gray).</summary>
public sealed record ResolvedSetObject(CatalogModel Model, string? Texture, SetResolutionSource Source, int Depth = 0);

/// <summary>
/// Maps an object id of a stage's object list to a game model: (a) the embedded <c>SetObjectModels.tsv</c> override table,
/// (b) the constants (model pointers) found in the object's SH-4 load function and the functions it points to (depth 2) in
/// 1ST_READ.BIN or the stage file, matched against <see cref="ModelCatalog.All"/>, (c) unresolved (null).
/// </summary>
public sealed class SetObjectResolver
{
    public const uint MainExecutableBase = 0x8C010000;
    private const int MaxDepth = 2;
    private const int MaxFunctionsPerObject = 48;

    private readonly GameDataLoader _loader;
    private readonly Dictionary<string, Dictionary<uint, CatalogModel>> _pointerIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MemoryImage?> _images = new(StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyList<(string Stage, int Id, string File, long Address, string? Texture)>? _overrides;

    public SetObjectResolver(GameDataLoader loader) { _loader = loader; }

    /// <summary>Override rows: stage file, object id, catalog file, address, texture archive.</summary>
    public static IReadOnlyList<(string Stage, int Id, string File, long Address, string? Texture)> Overrides => _overrides ??= LoadOverrides();

    private static List<(string, int, string, long, string?)> LoadOverrides()
    {
        var list = new List<(string, int, string, long, string?)>();
        using var stream = typeof(SetObjectResolver).Assembly.GetManifestResourceStream("SetObjectModels.tsv");
        if (stream is null) return list;
        using var reader = new StreamReader(stream);
        for (string? line = reader.ReadLine(); line is not null; line = reader.ReadLine())
        {
            if (line.StartsWith('#') || line.Length == 0) continue;
            var c = line.Split('\t');
            if (c.Length < 4 || !int.TryParse(c[1], out int id) || !long.TryParse(c[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long addr)) continue;
            list.Add((c[0], id, c[2], addr, c.Length > 4 && c[4].Length > 0 ? c[4] : null));
        }
        return list;
    }

    /// <summary>Texture archive that holds the shared object textures of a stage file (the stage's <c>OBJ_*</c> archive), or null.</summary>
    public static string? StageObjectTexture(string stageFile) => Path.GetFileNameWithoutExtension(stageFile).ToUpperInvariant() switch
    {
        "STG01" => "OBJ_BEACH", "STG02" => "OBJ_WINDY", "STG03" => "OBJ_TWINKLE", "STG04" => "OBJ_HIGHWAY", "STG05" => "OBJ_MOUNTAIN",
        "STG06" => "OBJ_SKYDECK", "STG07" => "OBJ_RUIN", "STG08" => "OBJ_ICECAP", "STG09" => "OBJ_CASINO9", "STG10" => "OBJ_FINALEGG",
        "ADV00" => "OBJ_SS", "ADV0100" => "OBJ_EC00", "ADV0130" => "OBJ_EC30", "ADV03" => "OBJ_PAST", "B_CHAOS7" => "OBJ_CHAOS7",
        "MINICART" => "OBJ_MINI_CART", "SBOARD" => "OBJ_SANDBOARD", "AL_RACE" => "OBJ_AL_RACE",
        _ => null,
    };

    /// <summary>The Chao Garden and Chao Race files are loaded together with AL_MAIN.PRS, which holds most of their object code and models.</summary>
    private const string CompanionStem = "AL_MAIN";
    private const uint CompanionKey = 0xC900000;
    private static bool IsChaoGarden(string stem) => stem.StartsWith("AL_", StringComparison.OrdinalIgnoreCase) && !stem.Equals(CompanionStem, StringComparison.OrdinalIgnoreCase);

    private MemoryImage? Image(string file, uint baseAddress)
    {
        string key = file + "@" + baseAddress.ToString("X");
        if (_images.TryGetValue(key, out var cached)) return cached;
        MemoryImage? image = null;
        try { if (_loader.HasSource(file)) image = new MemoryImage(_loader.ReadDecompressed(file), baseAddress); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { }
        return _images[key] = image;
    }

    private Dictionary<uint, CatalogModel> PointerIndex(string stageFile, uint stageKey)
    {
        string name = Path.GetFileNameWithoutExtension(stageFile);
        if (_pointerIndex.TryGetValue(name, out var index)) return index;
        index = new Dictionary<uint, CatalogModel>();
        foreach (var m in ModelCatalog.All)
        {
            bool inStage = string.Equals(Path.GetFileNameWithoutExtension(m.File), name, StringComparison.OrdinalIgnoreCase) && m.Key == stageKey;
            bool inExe = string.Equals(Path.GetFileName(m.File), "1ST_READ.BIN", StringComparison.OrdinalIgnoreCase);
            bool inCompanion = IsChaoGarden(name) && string.Equals(Path.GetFileNameWithoutExtension(m.File), CompanionStem, StringComparison.OrdinalIgnoreCase) && m.Key == CompanionKey;
            if (inStage || inExe || inCompanion) index.TryAdd(m.Key + (uint)m.Address, m);
        }
        return _pointerIndex[name] = index;
    }

    /// <summary>Maps one object id; null when neither the override table nor the load function gives a catalog model.</summary>
    public ResolvedSetObject? Resolve(ObjectListLocation list, ObjectListEntry entry)
    {
        string stageName = Path.GetFileNameWithoutExtension(list.File);
        foreach (var o in Overrides)
        {
            if (o.Id != entry.Index || !string.Equals(Path.GetFileNameWithoutExtension(o.Stage), stageName, StringComparison.OrdinalIgnoreCase)) continue;
            var model = ModelCatalog.All.FirstOrDefault(m => m.Address == o.Address && string.Equals(m.File, o.File, StringComparison.OrdinalIgnoreCase));
            if (model is not null) return new ResolvedSetObject(model, o.Texture ?? model.Texture ?? StageObjectTexture(list.File), SetResolutionSource.Override);
        }
        var found = FindModelFromCode(list, entry, out int depth);
        return found is null ? null : new ResolvedSetObject(found, found.Texture ?? StageObjectTexture(list.File), SetResolutionSource.Heuristic, depth);
    }

    /// <summary>A model found only in a called function (depth 1 or 2) that this many object ids share is taken to be a shared helper (shadow, footprints), not the object itself.</summary>
    public const int SharedModelThreshold = 3;

    /// <summary>
    /// Resolves every entry of a list. Heuristic matches found in a called function that three or more ids share are dropped (the
    /// object stays unresolved); matches in the load function itself (depth 0) and overrides are always kept.
    /// </summary>
    public Dictionary<int, ResolvedSetObject?> ResolveAll(ObjectListLocation list, IReadOnlyList<ObjectListEntry> entries)
    {
        var result = entries.ToDictionary(e => e.Index, e => Resolve(list, e));
        var shared = result.Values.Where(r => r is { Source: SetResolutionSource.Heuristic, Depth: > 0 })
            .GroupBy(r => r!.Model).Where(g => g.Count() >= SharedModelThreshold).Select(g => g.Key).ToHashSet();
        foreach (var key in result.Keys.ToList())
            if (result[key] is { Source: SetResolutionSource.Heuristic, Depth: > 0 } r && shared.Contains(r.Model)) result[key] = null;
        return result;
    }

    /// <summary>Breadth-first walk of the load function: own constants first, then the functions it points to.</summary>
    public CatalogModel? FindModelFromCode(ObjectListLocation list, ObjectListEntry entry) => FindModelFromCode(list, entry, out _);

    public CatalogModel? FindModelFromCode(ObjectListLocation list, ObjectListEntry entry, out int depthFound)
    {
        depthFound = -1;
        var exe = Image("1ST_READ.BIN", MainExecutableBase);
        var stage = Image(list.File, list.Key);
        var companion = IsChaoGarden(Path.GetFileNameWithoutExtension(list.File)) ? Image(CompanionStem + ".PRS", CompanionKey) : null;
        var index = PointerIndex(list.File, list.Key);
        MemoryImage? ImageFor(uint address) => exe is not null && exe.Contains(address, 2) ? exe : stage is not null && stage.Contains(address, 2) ? stage
            : companion is not null && companion.Contains(address, 2) ? companion : null;
        var queue = new List<(uint Address, int Depth)> { (entry.Function, 0) };
        var visited = new HashSet<uint> { entry.Function };
        for (int i = 0; i < queue.Count && i < MaxFunctionsPerObject; i++)
        {
            var (address, depth) = queue[i];
            var image = ImageFor(address);
            if (image is null || (address & 1) != 0) continue;
            var constants = Sh4Scanner.Constants(image, address);
            foreach (uint v in constants)
                if (index.TryGetValue(v, out var model)) { depthFound = depth; return model; }
            if (depth >= MaxDepth) continue;
            foreach (uint v in constants)
                if ((v & 1) == 0 && ImageFor(v) is not null && visited.Add(v)) queue.Add((v, depth + 1));
        }
        return null;
    }
}
