// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
namespace SA1DLC.Rendering.Camera;
/// <summary>
/// Right-handed view and projection matrices (row-vector convention, like System.Numerics) with an OpenGL clip range
/// of -1..1. Sonic Adventure data is right-handed (Y up; a viewer looking along -Z sees +X on the right), as in SA Tools.
/// The left-handed matrices used before mirrored every map (checked with the text on Station Square backdrops and signs).
/// </summary>
public static class Projection
{
    public static Matrix4x4 LookAt(Vector3 eye, Vector3 target, Vector3 up)
    {
        // View space: camera at the origin looking down -Z, +X to the right, +Y up.
        var z = Vector3.Normalize(eye - target);
        var x = Vector3.Normalize(Vector3.Cross(up, z));
        var y = Vector3.Cross(z, x);
        return new Matrix4x4(
            x.X, y.X, z.X, 0,
            x.Y, y.Y, z.Y, 0,
            x.Z, y.Z, z.Z, 0,
            -Vector3.Dot(x, eye), -Vector3.Dot(y, eye), -Vector3.Dot(z, eye), 1);
    }
    public static Matrix4x4 Perspective(float fovY, float aspect, float near, float far)
    {
        float ys = 1f / MathF.Tan(fovY * 0.5f), xs = ys / aspect;
        return new Matrix4x4(
            xs, 0, 0, 0,
            0, ys, 0, 0,
            0, 0, -(far + near) / (far - near), -1,
            0, 0, -2f * far * near / (far - near), 0);
    }
}
