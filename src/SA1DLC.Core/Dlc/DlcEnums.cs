// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.Core.Dlc;

/// <summary>Region lock stored as a signed 32-bit value in the item section header.</summary>
public enum DlcRegion
{
    Disabled = -1,
    Japan = 1,
    US = 3,
    Europe = 4,
    All = 7,
}
