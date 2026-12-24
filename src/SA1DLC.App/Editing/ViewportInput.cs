// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using SA1DLC.Rendering.Camera;
namespace SA1DLC.App.Editing;

public enum InputButton { Left, Right, Middle }

/// <summary>What a pointer gesture in the map viewport does.</summary>
public enum InputAction
{
    None,
    /// <summary>Select the object under the pointer (null on empty map: clears the selection).</summary>
    Select,
    /// <summary>Slide the pressed object along the ground (Shift locks its height).</summary>
    SlideObject,
    GizmoDrag,
    /// <summary>Grab the map point under the pointer and keep it under the pointer.</summary>
    PanGrab,
    /// <summary>Orbit the free camera around the point chosen at press time.</summary>
    Orbit,
    /// <summary>Turn the chase camera of the character view.</summary>
    ChaseTurn,
    OpenMenu,
    /// <summary>Placement mode: add one object at the ghost position and stay in placement mode.</summary>
    Stamp,
    ExitPlacement,
    /// <summary>Zoom toward the point under the pointer (free camera) or change the chase distance (character view).</summary>
    Zoom,
    PlaceCharacter,
    /// <summary>Double click on the map: fly smoothly toward the point.</summary>
    FlyTo,
}

/// <summary>What is under the pointer and which modes are on when a gesture starts.</summary>
public readonly record struct InputContext(bool HitObject, bool HitGizmo, bool PlacementArmed, CameraMode Mode, bool Ctrl = false, bool DoubleClick = false);

/// <summary>
/// Map-style control scheme of the viewport as pure functions (no UI types) so it can be unit tested:
/// left = select / slide object / grab-pan the map, right drag = orbit, right click = menu, middle drag = pan, wheel = zoom to cursor.
/// A press decides the gesture; moving past the drag threshold turns it into its drag action; a release without drag gives the click action.
/// </summary>
public static class ViewportInput
{
    /// <summary>Pixels the pointer must move from the press point before a press becomes a drag (same rule as <see cref="Views.RightClickTracker"/>).</summary>
    public const double DragThreshold = Views.RightClickTracker.Threshold;

    public static InputAction Press(InputButton button, InputContext c)
    {
        bool fly = c.Mode == CameraMode.Fly;
        switch (button)
        {
            case InputButton.Left:
                if (c.PlacementArmed) return InputAction.Stamp;
                if (c.Ctrl) return InputAction.PlaceCharacter;
                if (c.HitGizmo) return InputAction.GizmoDrag;
                if (c.HitObject) return InputAction.Select;
                if (c.DoubleClick && fly) return InputAction.FlyTo;
                return fly ? InputAction.PanGrab : InputAction.Select;
            case InputButton.Right:
                return fly ? InputAction.Orbit : InputAction.ChaseTurn;
            default:
                return fly ? InputAction.PanGrab : InputAction.None;
        }
    }

    /// <summary>The action while the pointer moves with the button held, after the drag threshold was passed.</summary>
    public static InputAction Drag(InputAction pressed) => pressed switch
    {
        InputAction.Select => InputAction.SlideObject,   // a body press on an object becomes a slide; on empty character-view map it does nothing
        InputAction.GizmoDrag or InputAction.PanGrab or InputAction.Orbit or InputAction.ChaseTurn => pressed,
        _ => InputAction.None,
    };

    /// <summary>The action on release. Drags end with no extra action.</summary>
    public static InputAction Release(InputButton button, InputAction pressed, bool dragged, bool placementArmed)
    {
        if (dragged) return InputAction.None;
        if (button == InputButton.Right) return placementArmed ? InputAction.ExitPlacement : InputAction.OpenMenu;
        if (button == InputButton.Left && pressed == InputAction.PanGrab) return InputAction.Select;   // click on empty map clears the selection
        return InputAction.None;
    }

    public static InputAction Wheel() => InputAction.Zoom;
}
