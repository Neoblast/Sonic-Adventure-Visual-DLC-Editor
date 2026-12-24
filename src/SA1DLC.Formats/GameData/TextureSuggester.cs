// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.Formats.GameData;
/// <summary>
/// Guesses which texture archives (PRS files with a PVM inside) a game model uses, best first: the catalog's own entry, an archive
/// with the same name as the model, archives named after a part of the model name (pen_pen -> PEN, sonic_fl1 -> SONIC), then the
/// object and level archives of the file the model lives in. The caller still checks that an archive has enough textures.
/// </summary>
public static class TextureSuggester
{
    /// <summary>Object/level texture archives of each data file, best first.</summary>
    private static readonly Dictionary<string, string[]> ByFile = new(StringComparer.OrdinalIgnoreCase)
    {
        ["1ST_READ"] = new[] { "OBJ_REGULAR", "OBJ_SHAREOBJ" },
        ["STG00"] = new[] { "HAMMER" },
        ["STG01"] = new[] { "OBJ_BEACH", "BEACH01", "BEACH02", "BEACH03", "BG_BEACH" },
        ["STG02"] = new[] { "OBJ_WINDY", "WINDY01", "WINDY02", "WINDY03" },
        ["STG03"] = new[] { "OBJ_TWINKLE", "TWINKLE01", "TWINKLE02", "TWINKLE03" },
        ["STG04"] = new[] { "OBJ_HIGHWAY", "OBJ_HIGHWAY2", "HIGHWAY01", "HIGHWAY02", "HIGHWAY03" },
        ["STG05"] = new[] { "OBJ_MOUNTAIN", "MOUNTAIN01", "MOUNTAIN02", "MOUNTAIN03" },
        ["STG06"] = new[] { "OBJ_SKYDECK", "SKYDECK01", "SKYDECK02", "SKYDECK03" },
        ["STG07"] = new[] { "OBJ_RUIN", "OBJ_RUIN2", "RUIN01", "RUIN02", "RUIN03" },
        ["STG08"] = new[] { "OBJ_ICECAP", "OBJ_ICECAP2", "ICECAP01", "ICECAP02", "ICECAP03" },
        ["STG09"] = new[] { "OBJ_CASINO2", "OBJ_CASINO8", "OBJ_CASINO9", "CASINO01", "CASINO02", "CASINO03", "CASINO04" },
        ["STG10"] = new[] { "OBJ_FINALEGG", "FINALEGG1", "FINALEGG2", "FINALEGG3", "FINALEGG4" },
        ["STG12"] = new[] { "HOTSHELTER0", "HOTSHELTER1", "HOTSHELTER2", "HOTSHELTER3", "HOTSHELTER4" },
        ["ADV00"] = new[] { "OBJ_SS", "SS_BG" },
        ["ADV01"] = new[] { "OBJ_EC00", "OBJ_EC30", "EC_STATION" },
        ["ADV0100"] = new[] { "OBJ_EC00", "OBJ_EC30" },
        ["ADV0130"] = new[] { "OBJ_EC30", "OBJ_EC00" },
        ["ADV02"] = new[] { "MROBJ", "OBJ_RUIN" },
        ["ADV03"] = new[] { "OBJ_PAST", "PAST00", "PAST01", "PAST02" },
        ["AL_MAIN"] = new[] { "AL_MAIN", "CHAO_OBJECT", "AL_GARDEN00" },
    };

    public static List<string> Suggest(CatalogModel model, IEnumerable<string> archives)
    {
        var available = new HashSet<string>(archives, StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        void Add(string? name)
        {
            if (string.IsNullOrEmpty(name)) return;
            var match = available.FirstOrDefault(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
            if (match is not null && !result.Contains(match, StringComparer.OrdinalIgnoreCase)) result.Add(match);
        }
        Add(model.Texture);
        // Sky models use their map's sky archive.
        foreach (var sky in ModelCatalog.Skies.Values)
            if (string.Equals(sky.File, model.File, StringComparison.OrdinalIgnoreCase) && sky.Addresses.Contains(model.Address)) Add(sky.TextureFile);
        string name = model.Name.Trim();
        Add(name);
        var parts = name.Split('_', ' ', '-').Where(p => p.Length > 0).ToArray();
        for (int n = parts.Length - 1; n >= 1; n--) Add(string.Join('_', parts.Take(n)));   // longest prefix first
        foreach (var p in parts)
        {
            if (p.Length < 3) continue;
            Add(p);
            Add(p.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9'));
        }
        if (ByFile.TryGetValue(model.Group, out var forFile)) foreach (var a in forFile) Add(a);
        Add(model.Group);
        return result;
    }
}
