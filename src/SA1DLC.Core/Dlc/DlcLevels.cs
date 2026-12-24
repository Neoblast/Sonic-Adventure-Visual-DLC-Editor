// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.Core.Dlc;

/// <summary>Level IDs used by the DLC item records (0..41).</summary>
public static class DlcLevels
{
    public static IReadOnlyList<string> Names { get; } = new[]
    {
        "Hedgehog Hammer", "Emerald Coast", "Windy Valley", "Twinkle Park", "Speed Highway",
        "Red Mountain", "Sky Deck", "Lost World", "Ice Cap", "Casinopolis",
        "Final Egg", "11 (unused)", "Hot Shelter", "13 (unused)", "14 (unused)",
        "Chaos 0", "Chaos 2", "Chaos 4", "Chaos 6", "Perfect Chaos",
        "Egg Hornet", "Egg Walker", "Egg Viper", "Zero", "E-101",
        "E-101 mkII", "Station Square", "27 (unused)", "28 (unused)", "Egg Carrier Outside",
        "30 (unused)", "31 (unused)", "Egg Carrier Inside", "Mystic Ruins", "The Past",
        "Twinkle Circuit", "Sky Chase 1", "Sky Chase 2", "Sand Hill", "Station Square Chao Garden",
        "Egg Carrier Chao Garden", "Mystic Ruins Chao Garden",
    };

    public static string NameOf(int id) => id >= 0 && id < Names.Count ? Names[id] : $"{id} (invalid)";
}
