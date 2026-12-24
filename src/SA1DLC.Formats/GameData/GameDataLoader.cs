// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Text.RegularExpressions;
using SA1DLC.Core.Compression;
using SA1DLC.Core.Dlc;
using SA1DLC.Formats.GameConfig;
using SA1DLC.Formats.IO;
using SA1DLC.Formats.Levels;
using SA1DLC.Formats.Textures;
namespace SA1DLC.Formats.GameData;

/// <summary>One landtable inside a stage file: a single map (act or area) the editor can show.</summary>
public sealed record MapArea(string Name, int Act, string SourceFile, long Address, uint Key = 0xC900000, string? TextureArchive = null);

/// <summary>A DLC level ID with the maps that belong to it.</summary>
/// <summary>Action stages (STGxx files) and adventure fields (ADVxx files) are listed and loaded separately.</summary>
public enum LevelKind { ActionStage, AdventureField }

public sealed record LevelDefinition(int DlcLevelId, string Name, IReadOnlyList<MapArea> Areas, LevelKind Kind = LevelKind.ActionStage)
{
    public LevelDefinition(int dlcLevelId, string name, LevelKind kind, IReadOnlyList<MapArea> areas) : this(dlcLevelId, name, areas, kind) { }
}

/// <summary>A parsed map: landtable plus the decoded texture archive.</summary>
public sealed class LoadedMap
{
    public MapArea Area { get; init; } = null!;
    public LandTable LandTable { get; init; } = null!;
    public PvmFile? Textures { get; init; }
    public string TextureFile { get; init; } = "";
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Reads maps straight from the extracted game files (PRS stage files plus PRS texture archives).
/// No split step is required: addresses come from <see cref="BuiltInLevels"/> or from SA Tools style INI files.
/// </summary>
public sealed class GameDataLoader
{
    private readonly Dictionary<string, byte[]> _prsCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Folder holding the stage and texture PRS files (the SONICADV folder).</summary>
    public string DataFolder { get; }

    /// <param name="gameDataFolder">The extracted game root or the SONICADV folder itself.</param>
    public GameDataLoader(string gameDataFolder)
    {
        var sub = Path.Combine(gameDataFolder, "SONICADV");
        DataFolder = Directory.Exists(sub) ? sub : gameDataFolder;
    }

    public static IEnumerable<LevelDefinition> ActionStages(IEnumerable<LevelDefinition> all) => all.Where(l => l.Kind == LevelKind.ActionStage);
    public static IEnumerable<LevelDefinition> AdventureFields(IEnumerable<LevelDefinition> all) => all.Where(l => l.Kind == LevelKind.AdventureField);

    /// <summary>Maps whose addresses are known from the Dreamcast SA1 layout (Emerald Coast and Station Square).</summary>
    public static IReadOnlyList<LevelDefinition> BuiltInLevels { get; } = new[]
    {
        new LevelDefinition(1, "Emerald Coast", LevelKind.ActionStage, new[]
        {
            new MapArea("Emerald Coast Act 1", 0, "STG01.PRS", 0x81554, TextureArchive: "BEACH01"),
            new MapArea("Emerald Coast Act 2", 1, "STG01.PRS", 0xDEB60, TextureArchive: "BEACH02"),
            new MapArea("Emerald Coast Act 3", 2, "STG01.PRS", 0x11DD58, TextureArchive: "BEACH03"),
        }),
        new LevelDefinition(26, "Station Square", LevelKind.AdventureField, new[]
        {
            new MapArea("Station Square 1", 0, "ADV00.PRS", 0x157F4, TextureArchive: "ADVSS00"),
            new MapArea("Station Square 2", 1, "ADV00.PRS", 0x738F4, TextureArchive: "ADVSS01"),
            new MapArea("Station Square 3", 2, "ADV00.PRS", 0xC21F0, TextureArchive: "ADVSS02"),
            new MapArea("Station Square 4", 3, "ADV00.PRS", 0xDCEBC, TextureArchive: "ADVSS03"),
            new MapArea("Station Square 5", 4, "ADV00.PRS", 0x135A90, TextureArchive: "ADVSS04"),
            new MapArea("Station Square 6", 5, "ADV00.PRS", 0x1573CC, TextureArchive: "ADVSS05"),
        }),
    };

    private static IReadOnlyList<LevelDefinition>? _allLevels;

    /// <summary>
    /// Every action stage, boss, mini game and adventure field with a landtable, as a table of addresses built into the program
    /// (only locations; the data is read from the user's own files). Emerald Coast and Station Square keep their checked definitions.
    /// </summary>
    public static IReadOnlyList<LevelDefinition> AllLevels => _allLevels ??= BuildAllLevels();

    private static List<LevelDefinition> BuildAllLevels()
    {
        var result = new List<LevelDefinition>(BuiltInLevels);
        using var stream = typeof(GameDataLoader).Assembly.GetManifestResourceStream("LandTables.tsv");
        if (stream is null) return result;
        using var reader = new StreamReader(stream);
        var groups = new List<(string File, int Id, LevelKind Kind, List<MapArea> Areas)>();
        for (string? line = reader.ReadLine(); line is not null; line = reader.ReadLine())
        {
            var c = line.Split('\t');
            if (c.Length < 6 || !uint.TryParse(c[1], System.Globalization.NumberStyles.HexNumber, null, out uint key)
                || !long.TryParse(c[2], System.Globalization.NumberStyles.HexNumber, null, out long address) || !int.TryParse(c[4], out int id)) continue;
            if (BuiltInLevels.Any(b => b.DlcLevelId == id)) continue;
            var group = groups.FirstOrDefault(g => g.File == c[0] && g.Id == id);
            if (group.Areas is null) { group = (c[0], id, c[5] == "F" ? LevelKind.AdventureField : LevelKind.ActionStage, new List<MapArea>()); groups.Add(group); }
            string levelName = id >= 0 ? DlcLevels.NameOf(id) : "Chao Race";
            group.Areas.Add(new MapArea($"{levelName} {c[3]}", group.Areas.Count, c[0], address, key, GuessTextures(c[0], c[3], group.Areas.Count)));
        }
        foreach (var g in groups) result.Add(new LevelDefinition(g.Id, g.Id >= 0 ? DlcLevels.NameOf(g.Id) : "Chao Race", g.Kind, g.Areas));
        return result;
    }

    /// <summary>
    /// Texture archive candidates (separated by |) for landtables that do not name their archive. The names follow the files of the game
    /// (WINDY01, ADV_EC00, ...); <see cref="LoadMap"/> takes the first candidate that exists and has enough textures.
    /// </summary>
    private static string? GuessTextures(string file, string leaf, int index)
    {
        string stem = Path.GetFileNameWithoutExtension(file).ToUpperInvariant();
        int digit = leaf.Length > 0 && char.IsDigit(leaf[^1]) ? leaf[^1] - '0' : index;
        string Num(string prefix, int n, string fmt = "00") => prefix + n.ToString(fmt);
        return stem switch
        {
            "STG02" => Num("WINDY", index + 1), "STG03" => Num("TWINKLE", index + 1), "STG04" => Num("HIGHWAY", index + 1),
            "STG05" => Num("MOUNTAIN", index + 1), "STG06" => Num("SKYDECK", index + 1), "STG07" => Num("RUIN", index + 1),
            "STG08" => Num("ICECAP", Math.Min(index + 1, 3)), "STG09" => Num("CASINO", index + 1),
            "STG10" => $"FINALEGG{digit}|FINALEGG{digit + 1}", "STG12" => $"HOTSHELTER{digit}|HOTSHELTER{digit + 1}",
            "ADV0100" or "ADV0130" => "ADV_" + leaf.ToUpperInvariant(), "ADV02" => "ADV_" + leaf.ToUpperInvariant(), "ADV03" => leaf.ToUpperInvariant(),
            "B_CHAOS0" => "CHAOS0", "B_CHAOS2" => "CHAOS2",
            _ => null,
        };
    }

    /// <summary>
    /// Builds level definitions from the landtable sections of the <c>STGxx.ini</c>/<c>ADVxx.ini</c> files in a
    /// SA Tools GameConfig folder. STGnn maps to DLC level nn and ADV00 to level 26; other files get level -1.
    /// </summary>
    public static IReadOnlyList<LevelDefinition> DiscoverFromConfig(string gameConfigGameFolder)
    {
        var result = new List<LevelDefinition>();
        foreach (var file in Directory.EnumerateFiles(gameConfigGameFolder, "*.ini").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            string stem = Path.GetFileNameWithoutExtension(file);
            if (!Regex.IsMatch(stem, "^(STG|ADV)[0-9A-Za-z]*$", RegexOptions.IgnoreCase)) continue;
            GameIni ini;
            try { ini = GameIni.Load(file); } catch (IOException) { continue; }
            string source = Path.GetFileNameWithoutExtension(ini.DataFile);
            if (string.IsNullOrEmpty(source)) source = stem;
            source += ".PRS";
            var areas = new List<MapArea>();
            foreach (var s in ini.Sections.Where(s => s.Type.Equals("landtable", StringComparison.OrdinalIgnoreCase) && s.Address.HasValue))
                areas.Add(new MapArea($"{stem.ToUpperInvariant()} {s.Name}", areas.Count, source, s.Address!.Value, (uint)ini.Key));
            if (areas.Count == 0) continue;
            int id = -1;
            var m = Regex.Match(stem, @"^STG(\d\d)$", RegexOptions.IgnoreCase);
            if (m.Success) id = int.Parse(m.Groups[1].Value);
            else if (stem.Equals("ADV00", StringComparison.OrdinalIgnoreCase)) id = 26;
            result.Add(new LevelDefinition(id, id >= 0 ? DlcLevels.NameOf(id) : stem.ToUpperInvariant(), areas,
                stem.StartsWith("ADV", StringComparison.OrdinalIgnoreCase) ? LevelKind.AdventureField : LevelKind.ActionStage));
        }
        return result;
    }

    /// <summary>The game root (folder with 1ST_READ.BIN): the parent of SONICADV, or the data folder itself.</summary>
    public string GameRoot => string.Equals(Path.GetFileName(DataFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), "SONICADV", StringComparison.OrdinalIgnoreCase)
        ? Path.GetDirectoryName(DataFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? DataFolder : DataFolder;

    private static bool IsMainExecutable(string name) => string.Equals(Path.GetFileName(name), "1ST_READ.BIN", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the file a catalog entry points at exists (1ST_READ.BIN is looked up in the game root).</summary>
    public bool HasSource(string name) => IsMainExecutable(name) ? File.Exists(Path.Combine(GameRoot, "1ST_READ.BIN")) : FindFile(name) is not null || FindFile(Path.ChangeExtension(name, ".BIN")) is not null;

    public string? FindFile(string name)
    {
        string direct = Path.Combine(DataFolder, name);
        if (File.Exists(direct)) return direct;
        if (!Directory.Exists(DataFolder)) return null;
        return Directory.EnumerateFiles(DataFolder).FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Reads a PRS (or raw) file and returns the decompressed bytes. Results are cached.</summary>
    public byte[] ReadDecompressed(string fileName)
    {
        if (_prsCache.TryGetValue(fileName, out var cached)) return cached;
        if (IsMainExecutable(fileName))
        {
            string exe = Path.Combine(GameRoot, "1ST_READ.BIN");
            if (!File.Exists(exe)) throw new FileNotFoundException("Game file not found: 1ST_READ.BIN", exe);
            return _prsCache[fileName] = File.ReadAllBytes(exe);
        }
        var path = FindFile(fileName) ?? FindFile(Path.ChangeExtension(fileName, ".BIN")) ?? throw new FileNotFoundException($"Game file not found: {fileName}", Path.Combine(DataFolder, fileName));
        var bytes = File.ReadAllBytes(path);
        var data = bytes.Length >= 4 && bytes[0] == 'P' && bytes[1] == 'V' && bytes[2] == 'M' && bytes[3] == 'H' ? bytes : Prs.Decompress(bytes);
        _prsCache[fileName] = data;
        return data;
    }

    private string ChooseArchive(string? candidates, LandTable table)
    {
        if (string.IsNullOrEmpty(candidates)) return "";
        var list = candidates.Split('|');
        if (list.Length == 1) return list[0];
        int maxTex = table.Entries.Where(e => e.Object is not null).SelectMany(e => e.Object!.Flatten()).SelectMany(x => x.Model.Materials).Select(m => m.TextureId).DefaultIfEmpty(0).Max();
        foreach (var name in list)
            if (LoadTextures(name) is { } pvm && pvm.Textures.Count > maxTex) return name;
        return list[0];
    }

    public LoadedMap LoadMap(MapArea area)
    {
        var reader = new DataReader(ReadDecompressed(area.SourceFile), area.Key);
        var table = LandTable.Read(reader, area.Address);
        var warnings = new List<string>();
        string texName = ChooseArchive(area.TextureArchive, table);
        if (string.IsNullOrEmpty(texName)) texName = table.TextureName;
        string texFile = string.IsNullOrEmpty(texName) ? "" : texName + ".PRS";
        PvmFile? pvm = null;
        if (texFile.Length > 0 && FindFile(texFile) is not null)
        {
            try { pvm = PvmFile.Parse(ReadDecompressed(texFile)); }
            catch (InvalidDataException ex) { warnings.Add($"Texture archive {texFile}: {ex.Message}"); }
        }
        else warnings.Add($"Texture archive '{texFile}' not found.");
        foreach (var e in table.Errors) warnings.Add($"Entry {e.Index}: {e.Message}");
        var map = new LoadedMap { Area = area, LandTable = table, Textures = pvm, TextureFile = texFile };
        map.Warnings.AddRange(warnings);
        return map;
    }
    /// <summary>Reads the object tree at an address of a game file.</summary>
    public SA1DLC.Formats.Models.NjObject LoadObject(string file, uint key, long address) =>
        SA1DLC.Formats.Models.NjObject.Read(new DataReader(ReadDecompressed(file), key), address);

    public SA1DLC.Formats.Models.NjObject LoadObject(CatalogModel model) => LoadObject(model.File, model.Key, model.Address);

    /// <summary>Reads a texture archive by name (with or without the .PRS extension). Returns null when it is missing or invalid.</summary>
    public PvmFile? LoadTextures(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        string file = Path.HasExtension(name) ? name : name + ".PRS";
        if (FindFile(file) is null) return null;
        try { return PvmFile.Parse(ReadDecompressed(file)); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException) { return null; }
    }

    /// <summary>The PRS files of the data folder (candidate texture archives), by name.</summary>
    public IEnumerable<string> TextureArchiveNames() =>
        Directory.Exists(DataFolder) ? Directory.EnumerateFiles(DataFolder, "*.PRS").Select(Path.GetFileNameWithoutExtension).Where(n => n is not null).Select(n => n!).OrderBy(n => n, StringComparer.OrdinalIgnoreCase) : Enumerable.Empty<string>();

    /// <summary>The sky objects of a DLC level and their textures, or null when the level has no known sky or the files are missing.</summary>
    public (List<SA1DLC.Formats.Models.NjObject> Objects, PvmFile? Textures)? LoadSky(int dlcLevelId)
    {
        if (!ModelCatalog.Skies.TryGetValue(dlcLevelId, out var sky) || FindFile(sky.File) is null) return null;
        try
        {
            var objs = sky.Addresses.Select(a => LoadObject(sky.File, sky.Key, a)).ToList();
            return (objs, LoadTextures(sky.TextureFile));
        }
        catch (InvalidDataException) { return null; }
    }
}
