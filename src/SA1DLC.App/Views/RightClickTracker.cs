// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.App.Views;

/// <summary>Tells a right click from a right drag: the button counts as a click when the pointer never moved further than <see cref="Threshold"/> pixels from where it was pressed.</summary>
public sealed class RightClickTracker
{
    public const double Threshold = 4;
    private double _x, _y;
    private bool _down, _moved;

    public bool IsDown => _down;
    /// <summary>True once the pointer moved past the threshold during the current press.</summary>
    public bool Dragged => _moved;

    public void Press(double x, double y) { _x = x; _y = y; _down = true; _moved = false; }

    public void Move(double x, double y)
    {
        if (!_down || _moved) return;
        double dx = x - _x, dy = y - _y;
        if (dx * dx + dy * dy > Threshold * Threshold) _moved = true;
    }

    /// <summary>Ends the press. Returns true when it was a click (no drag).</summary>
    public bool Release(double x, double y)
    {
        if (!_down) return false;
        Move(x, y);
        _down = false;
        return !_moved;
    }

    public void Cancel() { _down = false; _moved = false; }
}
