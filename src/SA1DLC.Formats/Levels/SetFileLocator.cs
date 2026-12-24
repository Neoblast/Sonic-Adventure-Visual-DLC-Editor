// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using SA1DLC.Formats.GameData;
namespace SA1DLC.Formats.Levels;

/// <summary>The player character a SET file belongs to (the letter at the end of its name).</summary>
public enum SetCharacter { Sonic, Tails, Knuckles, Amy, Big, Gamma }

/// <summary>Maps a DLC level id and map index (the same pair the map list uses) to the game's SET file name.</summary>
public static class SetFileLocator
{
    public static char Letter(SetCharacter c) => c switch
    {
        SetCharacter.Tails => 'M', SetCharacter.Knuckles => 'K', SetCharacter.Amy => 'A', SetCharacter.Big => 'B', SetCharacter.Gamma => 'E', _ => 'S',
    };

    /// <summary>
    /// File name (without folder) the game uses for this level, map index and character, or null when the level has no SET naming
    /// (Chao Race entries with level id -1 and unknown levels). The file may not exist: see <see cref="Find"/>.
    /// Action stages use <c>SET&lt;level&gt;&lt;act&gt;&lt;char&gt;.BIN</c> (Final Egg and Hot Shelter start at act 1, as their landtable names do);
    /// adventure fields use their field name (<c>SETSS00S.BIN</c>, <c>SETEC30S.BIN</c>, <c>SETMR01S.BIN</c>, ...).
    /// </summary>
    public static string? FileName(int dlcLevelId, int act, SetCharacter character)
    {
        char c = Letter(character);
        string? stem = dlcLevelId switch
        {
            >= 0 and <= 12 => $"SET{dlcLevelId:00}{act + (dlcLevelId is 10 or 12 ? 1 : 0):00}",
            15 => "SET1500", 16 => "SET1600", 17 => "SET1700", 19 => "SET1900",
            18 => $"SET18{act:00}",
            20 or 21 or 22 => $"SETEGM{dlcLevelId - 19}",
            23 => "SETZERO",
            24 => "SETE101", 25 => "SETE101R",
            26 => $"SETSS{act:00}",
            29 => $"SETEC{act:00}",
            32 => $"SETEC{30 + act:00}",
            33 => $"SETMR{act:00}",
            34 => $"SETPAST{act:00}",
            35 => $"SETMCART{act:00}",
            38 => $"SETSBOARD{act:00}",
            39 or 40 or 41 => $"SETGARDEN{dlcLevelId - 39:00}",
            _ => null,
        };
        return stem is null || act < 0 ? null : stem + c + ".BIN";
    }

    /// <summary>Path of the SET file in the game data folder, or null when the level has none for this character.</summary>
    public static string? Find(GameDataLoader loader, int dlcLevelId, int act, SetCharacter character)
    {
        string? name = FileName(dlcLevelId, act, character);
        return name is null ? null : loader.FindFile(name);
    }

    /// <summary>Reads and parses the SET file of a level, or null when there is none.</summary>
    public static SetFile? Load(GameDataLoader loader, int dlcLevelId, int act, SetCharacter character)
    {
        string? path = Find(loader, dlcLevelId, act, character);
        return path is null ? null : SetFile.Parse(File.ReadAllBytes(path));
    }
}
