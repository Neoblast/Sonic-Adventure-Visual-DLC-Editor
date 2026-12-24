// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using SA1DLC.Formats.Detection;
using SA1DLC.Formats.GameConfig;
namespace SA1DLC.App.Services;

/// <summary>Locates optional SA Tools GameConfig data and runs the game version detector with it.</summary>
public static class AppEnvironment
{
    /// <summary>Optional SA Tools GameConfig folder (env SA1DLC_GAMECONFIG, a GameConfig folder next to the app, or next to the game data).</summary>
    public static string? FindGameConfig(string? gameDataFolder)
    {
        var candidates = new List<string?> { Environment.GetEnvironmentVariable("SA1DLC_GAMECONFIG"), Path.Combine(AppContext.BaseDirectory, "GameConfig") };
        if (!string.IsNullOrWhiteSpace(gameDataFolder))
        {
            var parent = Directory.GetParent(gameDataFolder.TrimEnd('\\', '/'))?.FullName;
            if (parent is not null) candidates.Add(Path.Combine(parent, "GameConfig"));
        }
        return candidates.FirstOrDefault(c => !string.IsNullOrEmpty(c) && Directory.Exists(c));
    }

    public static GameDetectionResult Detect(string? folder) =>
        GameVersionDetector.Detect(folder, new GameVersionDetectorOptions { GameConfigFolder = FindGameConfig(folder) });

    /// <summary>The address-file folder (e.g. GameConfig\DC_SA1) used to discover more maps, or null when no GameConfig is present.</summary>
    public static string? FindAddressFolder(string? gameDataFolder, string? addressSet)
    {
        var cfg = FindGameConfig(gameDataFolder);
        if (cfg is null) return null;
        var dir = Path.Combine(cfg, (addressSet ?? "DC_SA1").Replace('/', Path.DirectorySeparatorChar));
        return Directory.Exists(dir) ? dir : null;
    }

    public static string? SuggestedFolder() => SA1DLC.Formats.Settings.StartupFlow.SuggestFolder(
        Environment.GetEnvironmentVariable("SA1DLC_GAMEDATA") ?? "");
}
