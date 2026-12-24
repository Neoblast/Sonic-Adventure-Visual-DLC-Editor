// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.App.Editing;
/// <summary>
/// The "choose an object, then click on the map" mode. The Add button arms it; every left click on the map stamps one object and the mode
/// stays on so several can be placed; Esc or a right click ends it. Holds no UI types so it can be tested directly.
/// </summary>
public sealed class PlacementState
{
    public bool Armed { get; private set; }
    /// <summary>Arms placement. Arming twice is the same as arming once.</summary>
    public void Arm() => Armed = true;
    /// <summary>Disarms without placing. Returns true when it was armed.</summary>
    public bool Cancel()
    {
        bool was = Armed;
        Armed = false;
        return was;
    }
    /// <summary>Called for a left click on the map: returns true when the click must place an object. The mode stays armed.</summary>
    public bool Stamp() => Armed;
}
