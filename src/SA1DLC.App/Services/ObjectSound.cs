// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using SA1DLC.App.Localization;
using SA1DLC.Core.Dlc;
using SA1DLC.Formats.Audio;
namespace SA1DLC.App.Services;

/// <summary>Plays the sound of a DLC object: resolution (DLC MLT, then the game's MLT) plus the play-on-select decision.</summary>
public static class ObjectSound
{
    /// <summary>True when selecting <paramref name="o"/> should start its sound: the option is on and the object carries the Sound flag.</summary>
    public static bool ShouldPlayOnSelect(bool enabled, DlcObject? o) => enabled && o is not null && (o.Flags & DlcObjectFlags.Sound) != 0;

    public static SoundResolution Resolve(DlcFile dlc, DlcObject o, string? gameFolder) =>
        SoundResolver.ForGameFolder(dlc.SoundData, gameFolder).Resolve(o.WarpLevelOrSoundbank, o.WarpActOrSoundId, o.Level);

    /// <summary>Localised tooltip text for a resolution: the source when playable, the reason otherwise.</summary>
    public static string Describe(SoundResolution r) => r.IsPlayable
        ? Loc.Format(r.Kind switch { SoundSourceKind.DlcMlt => "Snd.FromDlc", SoundSourceKind.GameAdx => "Snd.FromMusic", _ => "Snd.FromGame" }, r.Origin ?? "", r.Sample?.Program ?? 0)
        : Loc.Format("Snd.Fail." + r.Failure, r.Detail ?? "");

    /// <summary>Decodes on a worker thread and plays. Returns a status line (also when playback is unavailable). Call from the UI thread.</summary>
    public static async Task<string> PlayAsync(SoundResolution r)
    {
        if (r.Decode is null) return Describe(r);
        AudioClip clip;
        try { clip = await Task.Run(r.Decode); }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException) { return Loc.Format("Snd.DecodeFailed", ex.Message); }
        return AudioPlayer.Shared.Play(clip) ? Describe(r) : Loc.Format("Snd.AudioUnavailable", AudioPlayer.Shared.Error ?? "");
    }
}
