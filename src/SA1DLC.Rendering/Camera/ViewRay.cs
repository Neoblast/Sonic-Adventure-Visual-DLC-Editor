// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
namespace SA1DLC.Rendering.Camera;

/// <summary>Screen-to-world rays for a <see cref="FlyCamera"/>.</summary>
public static class ViewRay
{
    /// <summary>The ray through pixel (<paramref name="x"/>, <paramref name="y"/>) of a <paramref name="width"/> x <paramref name="height"/> viewport; (0,0) is the top-left corner.</summary>
    public static Ray FromScreen(FlyCamera camera, float width, float height, float x, float y)
    {
        float w = MathF.Max(1f, width), h = MathF.Max(1f, height);
        return Ray.FromScreen(x, y, w, h, camera.ViewProjection(w / h));
    }
}
