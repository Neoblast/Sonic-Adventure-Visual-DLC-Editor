// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Globalization;
using SA1DLC.Formats.Models;
namespace SA1DLC.Formats.GameData;

/// <summary>One model of the game: the data file it lives in, its address in that file and the texture archive it normally uses.</summary>
public sealed record CatalogModel(string File, uint Key, long Address, string Name, string? Texture)
{
    /// <summary>File name without extension, used to group the list.</summary>
    public string Group => Path.GetFileNameWithoutExtension(File).ToUpperInvariant();
    public override string ToString() => $"{Name}  ({Group} 0x{Address:X})";
}

/// <summary>A sky: the models drawn behind the map (centred on the camera) and the texture archive they use.</summary>
public sealed record SkyDefinition(string File, uint Key, long[] Addresses, string TextureFile);

/// <summary>
/// Catalog of the game's models (name, file, address, texture archive) built into the program as a table of addresses, plus the
/// skies of the maps that have one. Only locations are stored; the models are read from the user's own game files.
/// </summary>
public static class ModelCatalog
{
    private static IReadOnlyList<CatalogModel>? _all;

    public static IReadOnlyList<CatalogModel> All => _all ??= Load();

    private static List<CatalogModel> Load()
    {
        var list = new List<CatalogModel>();
        using var stream = typeof(ModelCatalog).Assembly.GetManifestResourceStream("ModelCatalog.tsv");
        if (stream is null) return list;
        using var reader = new StreamReader(stream);
        var seen = new HashSet<(string, long)>();
        for (string? line = reader.ReadLine(); line is not null; line = reader.ReadLine())
        {
            var f = line.Split('\t');
            if (f.Length < 4) continue;
            if (!uint.TryParse(f[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint key)) continue;
            if (!long.TryParse(f[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long addr)) continue;
            if (!seen.Add((f[0].ToUpperInvariant(), addr))) continue;
            list.Add(new CatalogModel(f[0], key, addr, f[3], f.Length > 4 && f[4].Length > 0 ? f[4] : null));
        }
        return list;
    }

    /// <summary>Skies by DLC level ID. Only the maps whose sky was located and checked on screen are listed.</summary>
    public static IReadOnlyDictionary<int, SkyDefinition> Skies { get; } = new Dictionary<int, SkyDefinition>
    {
        [1] = new("STG01.PRS", 0xC900000, new long[] { 0x11EB08, 0x11EC0C }, "BG_BEACH"),
        [26] = new("ADV00.PRS", 0xC900000, new long[] { 0x15FD14 }, "SS_BG"),
    };

    /// <summary>Models whose file exists in the user's game folder.</summary>
    public static IEnumerable<CatalogModel> Available(GameDataLoader loader) => All.Where(m => loader.HasSource(m.File));
}
