// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Text.Json;
using System.Text.Json.Serialization;
using SA1DLC.Formats.Levels;

namespace SA1DLC.Formats.Settings;

/// <summary>User settings persisted as JSON in the per-user application data folder.</summary>
public sealed class AppSettings
{
    /// <summary>Folder holding the user's extracted Dreamcast game files (1ST_READ.BIN, SONICADV\...).</summary>
    public string? GameDataFolder { get; set; }
    /// <summary>Folder where DLC files are opened from and saved to.</summary>
    public string? DlcFolder { get; set; }
    /// <summary>UI language code, e.g. "en" or "es".</summary>
    public string Language { get; set; } = "en";
    /// <summary>Path of the Flycast executable (Tools > Run in Flycast).</summary>
    public string? FlycastPath { get; set; }
    /// <summary>Game image (.gdi) Flycast should boot.</summary>
    public string? FlycastImagePath { get; set; }
    /// <summary>Last VMU image picked in the Tools menu (its folder is the next picker's start folder).</summary>
    public string? LastVmuPath { get; set; }

    /// <summary>Play the sound of a Sound-flag object when it is selected on the map (View menu).</summary>
    public bool PlaySoundOnSelect { get; set; } = true;
    /// <summary>Draw the game's own objects (street lamps and so on, read from the SET files) as read-only context (View menu).</summary>
    /// <remarks>Off by default. Stored under its own key so a "true" written by older versions (where it was the default) is not read as a user choice.</remarks>
    [JsonPropertyName("SetObjectsEnabled")]
    public bool ShowSetObjects { get; set; }
    /// <summary>Multiplier of the camera base speed, changed with [ and ] in the viewport (0.1 to 5).</summary>
    public float CameraSpeedScale { get; set; } = 1f;
    /// <summary>Character whose SET file is shown (View menu). The game has one file per character for the levels they play.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public SetCharacter SetCharacter { get; set; } = SetCharacter.Sonic;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SA1DLCEditor", "settings.json");

    /// <summary>Loads settings; a missing or unreadable file yields defaults instead of an error.</summary>
    public static AppSettings Load(string? path = null)
    {
        try
        {
            path ??= DefaultPath;
            if (!File.Exists(path)) return new AppSettings();
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }
}

