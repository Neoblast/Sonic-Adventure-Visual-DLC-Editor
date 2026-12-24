// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.App.Editing;

/// <summary>What File > Close DLC has to do.</summary>
public enum CloseDlcAction { Nothing, Close, ConfirmThenClose }

public static class CloseDlcDecision
{
    /// <summary>No document: nothing to do. Unsaved changes: ask first. Otherwise close at once.</summary>
    public static CloseDlcAction Decide(DocumentViewModel? doc) =>
        doc is null ? CloseDlcAction.Nothing : doc.Dirty ? CloseDlcAction.ConfirmThenClose : CloseDlcAction.Close;
}
