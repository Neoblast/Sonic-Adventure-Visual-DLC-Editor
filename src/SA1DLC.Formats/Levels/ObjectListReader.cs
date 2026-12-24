// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Globalization;
using System.Text;
using SA1DLC.Formats.GameConfig;
using SA1DLC.Formats.GameData;
using SA1DLC.Formats.IO;
namespace SA1DLC.Formats.Levels;

/// <summary>One entry of a stage's object list: the SET object id is the index of the entry.</summary>
public sealed record ObjectListEntry(int Index, byte LoadFlags, byte Group, float Distance, uint Flags, uint Function, string Name);

/// <summary>Where the object list of a stage file is: data file, pointer base and address of the {count, entries pointer} header.</summary>
public sealed record ObjectListLocation(string File, uint Key, long Address);

/// <summary>Reads the object list (the table that maps a SET object id to its load function) of a stage or adventure field file.</summary>
public static class ObjectListReader
{
    public const int EntrySize = 0x14;
    private static IReadOnlyList<ObjectListLocation>? _builtIn;

    /// <summary>Addresses built into the program (taken from the SA Tools address files of the Dreamcast game).</summary>
    public static IReadOnlyList<ObjectListLocation> BuiltIn => _builtIn ??= LoadBuiltIn();

    private static List<ObjectListLocation> LoadBuiltIn()
    {
        var list = new List<ObjectListLocation>();
        using var stream = typeof(ObjectListReader).Assembly.GetManifestResourceStream("ObjectLists.tsv");
        if (stream is null) return list;
        using var reader = new StreamReader(stream);
        for (string? line = reader.ReadLine(); line is not null; line = reader.ReadLine())
        {
            var c = line.Split('\t');
            if (c.Length < 3 || !uint.TryParse(c[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint key)
                || !long.TryParse(c[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long address)) continue;
            list.Add(new ObjectListLocation(c[0], key, address));
        }
        return list;
    }

    /// <summary>The object list location of a stage file (for example <c>STG01.PRS</c>), or null when none is known.</summary>
    public static ObjectListLocation? Find(string stageFile, string? gameConfigFolder = null)
    {
        string stem = Path.GetFileNameWithoutExtension(stageFile);
        if (!string.IsNullOrEmpty(gameConfigFolder))
        {
            var fromIni = FromIni(stem, gameConfigFolder);
            if (fromIni is not null) return fromIni;
        }
        return BuiltIn.FirstOrDefault(l => string.Equals(Path.GetFileNameWithoutExtension(l.File), stem, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Reads the <c>type=objlist</c> section of the SA Tools INI whose datafile is the given stage file.</summary>
    public static ObjectListLocation? FromIni(string stageStem, string gameConfigFolder)
    {
        if (!Directory.Exists(gameConfigFolder)) return null;
        foreach (var path in Directory.EnumerateFiles(gameConfigFolder, "*.ini"))
        {
            GameIni ini;
            try { ini = GameIni.Load(path); } catch (IOException) { continue; }
            if (!string.Equals(Path.GetFileNameWithoutExtension(ini.DataFile), stageStem, StringComparison.OrdinalIgnoreCase)) continue;
            var section = ini.Sections.FirstOrDefault(s => s.Type.Equals("objlist", StringComparison.OrdinalIgnoreCase) && s.Address.HasValue);
            if (section is not null) return new ObjectListLocation(stageStem + ".PRS", (uint)ini.Key, section.Address!.Value);
        }
        return null;
    }

    /// <summary>
    /// Reads the list from the decompressed stage file. A count or pointer outside the file gives an empty list; an entry whose bytes are
    /// outside the file ends the list. Names that cannot be read are empty.
    /// </summary>
    public static List<ObjectListEntry> Read(byte[] stage, ObjectListLocation location)
    {
        var result = new List<ObjectListEntry>();
        var r = new DataReader(stage, location.Key);
        if (location.Address < 0 || location.Address + 8 > stage.Length) return result;
        uint count = r.U32(location.Address);
        long table = (long)r.U32(location.Address + 4) - location.Key;
        if (count > 0x1000 || table < 0 || table >= stage.Length) return result;
        for (int i = 0; i < count; i++)
        {
            long o = table + (long)i * EntrySize;
            if (o + EntrySize > stage.Length) break;
            result.Add(new ObjectListEntry(i, r.U8(o), r.U8(o + 1), r.F32(o + 4), r.U32(o + 8), r.U32(o + 12), ReadName(stage, (long)r.U32(o + 16) - location.Key)));
        }
        return result;
    }

    private static string ReadName(byte[] data, long offset)
    {
        if (offset < 0 || offset >= data.Length) return "";
        int end = offset > int.MaxValue ? data.Length : (int)offset;
        int n = 0;
        while (end + n < data.Length && n < 64 && data[end + n] >= 0x20 && data[end + n] < 0x7F) n++;
        return Encoding.ASCII.GetString(data, end, n);
    }

    /// <summary>Convenience: locates and reads the list of a stage file through the game data loader.</summary>
    public static List<ObjectListEntry> Read(GameDataLoader loader, string stageFile, string? gameConfigFolder = null)
    {
        var loc = Find(stageFile, gameConfigFolder);
        return loc is null ? new List<ObjectListEntry>() : Read(loader.ReadDecompressed(stageFile), loc);
    }
}
