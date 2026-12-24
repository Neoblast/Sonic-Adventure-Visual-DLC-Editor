// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using SA1DLC.Formats.Detection;
using SA1DLC.Formats.GameConfig;
namespace SA1DLC.Formats.Settings;

/// <summary>Decisions made at application start, kept free of UI code so they can be tested.</summary>
public static class StartupFlow
{
    /// <summary>True when the setup screen must be shown: no folder stored, or the stored folder no longer holds game data.</summary>
    public static bool NeedsSetup(AppSettings settings, Func<string?, GameDetectionResult> detect)
    {
        if (string.IsNullOrWhiteSpace(settings.GameDataFolder)) return true;
        return detect(settings.GameDataFolder).Status == GameDetectionStatus.Invalid;
    }

    /// <summary>The default folder suggested on the setup screen, or null when it does not exist on this machine.</summary>
    public static string? SuggestFolder(params string[] candidates) =>
        candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && Directory.Exists(c));
}

