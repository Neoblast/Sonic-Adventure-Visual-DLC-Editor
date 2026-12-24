// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
using SA1DLC.Formats.IO;
namespace SA1DLC.Formats.Models;

/// <summary>A Ninja NJS_OBJECT node (Basic format): transform, optional model, child and sibling links.</summary>
public sealed class NjObject
{
    public const int Size = 0x34;
    public const uint EvalUnitPos = 0x01, EvalUnitAng = 0x02, EvalUnitScl = 0x04, EvalHide = 0x08, EvalBreak = 0x10, EvalZxyAng = 0x20;

    public uint EvalFlags { get; init; }
    public NjModel? Model { get; init; }
    public Vector3 Position { get; init; }
    /// <summary>Rotation in BAMS (0x10000 = 360 degrees).</summary>
    public int RotX { get; init; }
    public int RotY { get; init; }
    public int RotZ { get; init; }
    public Vector3 Scale { get; init; } = Vector3.One;
    public NjObject? Child { get; set; }
    public NjObject? Sibling { get; set; }

    public const int MaxNodes = 20000;

    public static NjObject Read(DataReader r, long offset)
    {
        var seen = new Dictionary<long, NjObject>();
        return ReadNode(r, offset, seen);
    }

    private static NjObject ReadNode(DataReader r, long offset, Dictionary<long, NjObject> seen)
    {
        if (seen.TryGetValue(offset, out var existing)) return existing;
        if (seen.Count > MaxNodes) throw new InvalidDataException("Object tree is too large (possible cycle).");
        long modelPtr = r.TryPtr(offset + 4);
        var node = new NjObject
        {
            EvalFlags = r.U32(offset),
            Model = modelPtr >= 0 ? NjModel.Read(r, modelPtr) : null,
            Position = r.Vec3(offset + 8),
            RotX = r.S32(offset + 20), RotY = r.S32(offset + 24), RotZ = r.S32(offset + 28),
            Scale = r.Vec3(offset + 32),
        };
        seen[offset] = node;
        long child = r.TryPtr(offset + 44), sibling = r.TryPtr(offset + 48);
        if (child >= 0) node.Child = ReadNode(r, child, seen);
        if (sibling >= 0) node.Sibling = ReadNode(r, sibling, seen);
        return node;
    }

    private static float Bams(int v) => (v & 0xFFFF) * (MathF.PI * 2f / 65536f);

    /// <summary>Local transform (row-vector convention: scale, rotate X then Y then Z, translate).</summary>
    public Matrix4x4 LocalMatrix()
    {
        var m = Matrix4x4.Identity;
        if ((EvalFlags & EvalUnitScl) == 0) m = Matrix4x4.CreateScale(Scale);
        if ((EvalFlags & EvalUnitAng) == 0)
        {
            if ((EvalFlags & EvalZxyAng) != 0)
                m = m * Matrix4x4.CreateRotationY(Bams(RotY)) * Matrix4x4.CreateRotationX(Bams(RotX)) * Matrix4x4.CreateRotationZ(Bams(RotZ));
            else
                m = m * Matrix4x4.CreateRotationX(Bams(RotX)) * Matrix4x4.CreateRotationY(Bams(RotY)) * Matrix4x4.CreateRotationZ(Bams(RotZ));
        }
        if ((EvalFlags & EvalUnitPos) == 0) m *= Matrix4x4.CreateTranslation(Position);
        return m;
    }

    /// <summary>Every visible model in the tree with its accumulated world matrix.</summary>
    public IEnumerable<(NjModel Model, Matrix4x4 World)> Flatten() => Flatten(Matrix4x4.Identity);

    public IEnumerable<(NjModel Model, Matrix4x4 World)> Flatten(Matrix4x4 parent)
    {
        for (var node = this; node is not null; node = node.Sibling)
        {
            var world = node.LocalMatrix() * parent;
            if (node.Model is not null && (node.EvalFlags & EvalHide) == 0) yield return (node.Model, world);
            if (node.Child is not null && (node.EvalFlags & EvalBreak) == 0)
                foreach (var item in node.Child.Flatten(world)) yield return item;
        }
    }

    public int NodeCount() => Walk().Count();

    public IEnumerable<NjObject> Walk()
    {
        var stack = new Stack<NjObject>();
        var seen = new HashSet<NjObject>(ReferenceEqualityComparer.Instance);
        stack.Push(this);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            if (!seen.Add(n)) continue;
            yield return n;
            if (n.Sibling is not null) stack.Push(n.Sibling);
            if (n.Child is not null) stack.Push(n.Child);
        }
    }
}
