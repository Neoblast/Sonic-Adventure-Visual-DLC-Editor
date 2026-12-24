// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
using SA1DLC.Core.Dlc;
namespace SA1DLC.Rendering.Scene;

/// <summary>
/// Rotation of a DLC record. The record stores three BAMS angles (0x10000 = 360 degrees). The renderer builds the matrix in the row-vector
/// convention as Rx * Ry * Rz: a model vertex is turned about X first, then about Y, then about Z (all right-handed, the world is right-handed).
/// Every other rotation helper of the editor goes through <see cref="Matrix(float, float, float)"/> so what is edited is what is drawn.
/// </summary>
public static class DlcRotation
{
    public const double BamsPerTurn = 65536.0;

    public static float BamsToRadians(double bams) => (float)((bams % BamsPerTurn) * (Math.PI * 2.0 / BamsPerTurn));
    public static double BamsToDegrees(double bams) => bams * 360.0 / BamsPerTurn;

    /// <summary>Radians to BAMS, wrapped into 0..65535 (rounded to the nearest step, 0.0055 degrees).</summary>
    public static ushort RadiansToBams(double radians) => DegreesToBams(radians * 180.0 / Math.PI);

    public static ushort DegreesToBams(double degrees)
    {
        double bams = Math.Round(degrees * BamsPerTurn / 360.0);
        bams %= BamsPerTurn;
        if (bams < 0) bams += BamsPerTurn;
        return (ushort)bams;
    }

    /// <summary>Rotation matrix for the three angles in radians (row-vector convention, X then Y then Z).</summary>
    public static Matrix4x4 Matrix(float rx, float ry, float rz) =>
        Matrix4x4.CreateRotationX(rx) * Matrix4x4.CreateRotationY(ry) * Matrix4x4.CreateRotationZ(rz);

    /// <summary>Rotation matrix of the record's stored angles (no RotSpeed animation).</summary>
    public static Matrix4x4 Matrix(DlcObject o) =>
        Matrix(BamsToRadians(o.RotationX), BamsToRadians(o.RotationY), BamsToRadians(o.RotationZ));

    /// <summary>Where the object's local +Y (up) points in the world.</summary>
    public static Vector3 Up(DlcObject o) => Vector3.TransformNormal(Vector3.UnitY, Matrix(o));

    /// <summary>Where the object's local +Z (the side a sprite faces) points in the world.</summary>
    public static Vector3 Forward(DlcObject o) => Vector3.TransformNormal(Vector3.UnitZ, Matrix(o));

    /// <summary>The world axis each rotation field turns about: Z about world Z, Y about world Y turned by Z, X about local X turned by Y then Z.</summary>
    public static (Vector3 X, Vector3 Y, Vector3 Z) FieldAxes(DlcObject o)
    {
        float ry = BamsToRadians(o.RotationY), rz = BamsToRadians(o.RotationZ);
        var rzm = Matrix4x4.CreateRotationZ(rz);
        var ryz = Matrix4x4.CreateRotationY(ry) * rzm;
        return (Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, ryz)),
                Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, rzm)),
                Vector3.UnitZ);
    }

    /// <summary>The three BAMS angles whose <see cref="Matrix(DlcObject)"/> is the given pure rotation matrix.</summary>
    public static (ushort X, ushort Y, ushort Z) FromMatrix(Matrix4x4 m)
    {
        // With M = Rx * Ry * Rz: M13 = -sin(y), M23 = sin(x)cos(y), M33 = cos(x)cos(y), M12 = cos(y)sin(z), M11 = cos(y)cos(z).
        float sy = Math.Clamp(-m.M13, -1f, 1f);
        double y = Math.Asin(sy), x, z;
        if (Math.Abs(sy) < 0.999999f)
        {
            x = Math.Atan2(m.M23, m.M33);
            z = Math.Atan2(m.M12, m.M11);
        }
        else
        {
            // Gimbal lock (Y = +-90 degrees): only X -/+ Z is defined. Put it all in X.
            z = 0;
            x = Math.Atan2(m.M21 * sy, m.M22);
        }
        return (RadiansToBams(x), RadiansToBams(y), RadiansToBams(z));
    }

    /// <summary>The local axis that follows the surface normal: up for models, the facing axis (+Z) for sprites.</summary>
    public static Vector3 SurfaceAxis(DlcObject o) => (DlcObjectType)o.ObjectType == DlcObjectType.Sprite ? Forward(o) : Up(o);

    /// <summary>
    /// Distance an aligned object keeps from the surface along the normal: 0 for models (their origin sits on the surface), 1 unit for sprites,
    /// whose quad would otherwise lie in the wall plane and flicker with it (positions are whole units, so rounding alone can put it behind).
    /// </summary>
    public static float SurfaceLift(DlcObject o) => (DlcObjectType)o.ObjectType == DlcObjectType.Sprite ? 1f : 0f;

    /// <summary>Only visible things have an orientation to align (models and sprites).</summary>
    public static bool CanAlign(DlcObject o) => (DlcObjectType)o.ObjectType is DlcObjectType.Model or DlcObjectType.Sprite;

    /// <summary>
    /// The angles that make the object's up axis (+Z for a sprite) equal <paramref name="normal"/>, by the shortest turn from the
    /// object's current rotation. The object therefore keeps its own heading around the normal as far as that is possible
    /// (an object that already points along the normal keeps its angles exactly).
    /// </summary>
    public static (ushort X, ushort Y, ushort Z) AlignTo(DlcObject o, Vector3 normal)
    {
        if (normal.LengthSquared() < 1e-12f) return (o.RotationX, o.RotationY, o.RotationZ);
        normal = Vector3.Normalize(normal);
        var m = Matrix(o);
        var axis = SurfaceAxis(o);
        var q = ShortestArc(axis, normal, m);
        return FromMatrix(m * Matrix4x4.CreateFromQuaternion(q));
    }

    private static Quaternion ShortestArc(Vector3 from, Vector3 to, Matrix4x4 m)
    {
        float dot = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
        if (dot > 0.999999f) return Quaternion.Identity;
        Vector3 axis;
        if (dot < -0.999999f)
        {
            // Opposite: turn half a revolution about any axis perpendicular to the current one (the object's own X, else its Z).
            axis = Vector3.TransformNormal(Vector3.UnitX, m);
            if (MathF.Abs(Vector3.Dot(axis, from)) > 0.9f) axis = Vector3.TransformNormal(Vector3.UnitZ, m);
            axis = Vector3.Normalize(axis - from * Vector3.Dot(axis, from));
            return Quaternion.CreateFromAxisAngle(axis, MathF.PI);
        }
        axis = Vector3.Normalize(Vector3.Cross(from, to));
        return Quaternion.CreateFromAxisAngle(axis, MathF.Acos(dot));
    }
}
