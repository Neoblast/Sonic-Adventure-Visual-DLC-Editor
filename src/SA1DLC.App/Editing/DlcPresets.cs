// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using SA1DLC.Core.Dlc;
namespace SA1DLC.App.Editing;

/// <summary>Behaviour presets offered when adding an object.</summary>
public enum DlcObjectPreset { None, Solid, Sound, Message, Warp, Collectible, Timer, Challenge }

/// <summary>The catalog of things that can be added: the DLC model, a sprite or an invisible trigger, each with a behaviour preset.</summary>
public static class DlcPresets
{
    public const byte DefaultScale = 10; // 1.0
    public const byte DefaultTriggerDistance = 20;

    public static DlcObject Create(DlcObjectType type, DlcObjectPreset preset, int level, int act, double x, double y, double z)
    {
        var o = new DlcObject
        {
            Level = (byte)Math.Clamp(level, 0, 255),
            Act = (byte)Math.Clamp(act, 0, 255),
            ScaleX = DefaultScale, ScaleY = DefaultScale, ScaleZ = DefaultScale,
            ObjectType = (byte)type,
            TriggerDistance = DefaultTriggerDistance,
            X = DocumentViewModel.ClampS16(x),
            Y = DocumentViewModel.ClampS16(y),
            Z = DocumentViewModel.ClampS16(z),
        };
        switch (preset)
        {
            case DlcObjectPreset.Solid: o.Flags = DlcObjectFlags.Solid; break;
            case DlcObjectPreset.Sound: o.Flags = DlcObjectFlags.Sound; break;
            case DlcObjectPreset.Message: o.Flags = DlcObjectFlags.Message; break;
            case DlcObjectPreset.Warp:
                o.Flags = DlcObjectFlags.Warp;
                o.WarpLevelOrSoundbank = o.Level;
                o.WarpActOrSoundId = o.Act;
                break;
            case DlcObjectPreset.Collectible: o.Flags = DlcObjectFlags.Collectible; o.InternalId = 1; break;
            case DlcObjectPreset.Timer: o.Flags = DlcObjectFlags.Timer; o.InternalId = 1; break;
            case DlcObjectPreset.Challenge: o.Flags = DlcObjectFlags.Challenge; o.InternalId = 6; break; // 6 = 60 seconds
        }
        return o;
    }
}
