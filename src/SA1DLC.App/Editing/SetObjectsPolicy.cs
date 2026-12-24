// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using SA1DLC.Formats.Levels;
namespace SA1DLC.App.Editing;

/// <summary>Decides whether and from which file the game's own (SET) objects are shown for a map.</summary>
public static class SetObjectsPolicy
{
    /// <summary>
    /// The SET file name to show for the current map, or null when nothing should be drawn: the View option is off, no map is selected, or the level
    /// has no SET naming. The file can still be missing in the user's game folder, in which case the scene is empty.
    /// </summary>
    public static string? FileFor(bool enabled, int level, int act, SetCharacter character) =>
        enabled && level >= 0 && act >= 0 ? SetFileLocator.FileName(level, act, character) : null;

    /// <summary>True when the scene has to be rebuilt after a setting or map change.</summary>
    public static bool NeedsRebuild(string? oldFile, string? newFile) => !string.Equals(oldFile, newFile, StringComparison.OrdinalIgnoreCase);
}
