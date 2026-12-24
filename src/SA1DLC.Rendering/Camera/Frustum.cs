// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
namespace SA1DLC.Rendering.Camera;

/// <summary>Six view-frustum planes extracted from a view-projection matrix (normals point inward).</summary>
public sealed class Frustum
{
    private readonly Vector4[] _planes = new Vector4[6];

    public Frustum(Matrix4x4 m)
    {
        // Row-vector convention: clip = v * M, so the matrix columns are the clip-space rows.
        var c1 = new Vector4(m.M11, m.M21, m.M31, m.M41);
        var c2 = new Vector4(m.M12, m.M22, m.M32, m.M42);
        var c3 = new Vector4(m.M13, m.M23, m.M33, m.M43);
        var c4 = new Vector4(m.M14, m.M24, m.M34, m.M44);
        _planes[0] = Norm(c4 + c1);
        _planes[1] = Norm(c4 - c1);
        _planes[2] = Norm(c4 + c2);
        _planes[3] = Norm(c4 - c2);
        _planes[4] = Norm(c4 + c3);
        _planes[5] = Norm(c4 - c3);
    }

    private static Vector4 Norm(Vector4 p)
    {
        float l = new Vector3(p.X, p.Y, p.Z).Length();
        return l > 0 ? p / l : p;
    }

    public bool IntersectsSphere(Vector3 center, float radius)
    {
        foreach (var p in _planes)
            if (p.X * center.X + p.Y * center.Y + p.Z * center.Z + p.W < -radius) return false;
        return true;
    }
}
