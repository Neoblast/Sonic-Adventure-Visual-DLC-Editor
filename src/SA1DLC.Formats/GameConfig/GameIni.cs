// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Globalization;
using System.Text;

namespace SA1DLC.Formats.GameConfig;

/// <summary>One <c>[section]</c> of a SA Tools address file.</summary>
public sealed class GameIniSection
{
    public string Name { get; init; } = "";
    public Dictionary<string, string> Properties { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? Get(string key) => Properties.TryGetValue(key, out var v) ? v : null;
    /// <summary>Section type such as basicmodel, landtable, objlist.</summary>
    public string Type => Get("type") ?? "";
    public string FileName => Get("filename") ?? "";
    /// <summary>Hexadecimal address (file offset), or null when absent or malformed.</summary>
    public long? Address => ParseHex(Get("address"));

    public static long? ParseHex(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text[2..];
        return long.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}

/// <summary>
/// Reader for the <c>GameConfig\&lt;Game&gt;\*.ini</c> address files used by SA Tools:
/// top-level <c>key=</c>, <c>datafile=</c>, <c>compressed=</c>, <c>game=</c> followed by sections that
/// give an address, a type and an output file name. Independent implementation of the documented layout.
/// </summary>
public sealed class GameIni
{
    public Dictionary<string, string> Globals { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<GameIniSection> Sections { get; } = new();

    public string DataFile => Globals.GetValueOrDefault("datafile") ?? "";
    /// <summary>Base address that pointers in the data file are relative to (hexadecimal in the file).</summary>
    public long Key => GameIniSection.ParseHex(Globals.GetValueOrDefault("key")) ?? 0;
    public bool Compressed => bool.TryParse(Globals.GetValueOrDefault("compressed"), out var b) && b;
    public string Game => Globals.GetValueOrDefault("game") ?? "";

    public static GameIni Parse(string text)
    {
        var ini = new GameIni();
        GameIniSection? current = null;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
            if (line[0] == '[')
            {
                int close = line.IndexOf(']');
                if (close < 0) continue;
                current = new GameIniSection { Name = line[1..close] };
                ini.Sections.Add(current);
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim(), value = line[(eq + 1)..].Trim();
            if (current is null) ini.Globals[key] = value;
            else current.Properties[key] = value;
        }
        return ini;
    }

    public static GameIni Load(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));
}
