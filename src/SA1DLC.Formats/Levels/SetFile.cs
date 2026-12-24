// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
using System.Numerics;
namespace SA1DLC.Formats.Levels;

/// <summary>One placed object of a SET file. Rotation is in BAMS (65536 = a full turn).</summary>
public sealed record SetEntry(int Index, ushort RawId, short RotX, short RotY, short RotZ, Vector3 Position, Vector3 Scale)
{
    /// <summary>Index into the stage's object list (low 12 bits of the id field).</summary>
    public int ObjectId => RawId & 0xFFF;
    /// <summary>The 4 high bits of the id field (load flags; meaning not needed for drawing).</summary>
    public int IdFlags => RawId >> 12;
}

/// <summary>
/// A Dreamcast SA1 <c>SET*.BIN</c> file (raw, not PRS): a 0x20-byte header whose first u32 is the object count followed by
/// 32-byte entries <c>{u16 id, s16 rotX, rotY, rotZ, f32 x y z, f32 scaleX scaleY scaleZ}</c>.
/// </summary>
public sealed class SetFile
{
    public const int HeaderSize = 0x20;
    public const int EntrySize = 32;
    public IReadOnlyList<SetEntry> Entries { get; init; } = Array.Empty<SetEntry>();
    /// <summary>Count stored in the header (can exceed <see cref="Entries"/> when the file is truncated).</summary>
    public int DeclaredCount { get; init; }
    public List<string> Warnings { get; } = new();

    /// <summary>Parses a file. A truncated file keeps its complete entries and gets a warning; a file shorter than the header has no entries.</summary>
    public static SetFile Parse(byte[] data)
    {
        var warnings = new List<string>();
        if (data.Length < HeaderSize)
        {
            var empty = new SetFile();
            empty.Warnings.Add($"SET file is {data.Length} bytes, shorter than the {HeaderSize}-byte header.");
            return empty;
        }
        uint declared = BinaryPrimitives.ReadUInt32LittleEndian(data);
        long available = (data.Length - HeaderSize) / EntrySize;
        if (declared > available) warnings.Add($"SET file declares {declared} objects but holds {available}; keeping the complete entries.");
        int count = (int)Math.Min(declared, available);
        var list = new List<SetEntry>(count);
        for (int i = 0; i < count; i++)
        {
            var s = data.AsSpan(HeaderSize + i * EntrySize, EntrySize);
            list.Add(new SetEntry(i, BinaryPrimitives.ReadUInt16LittleEndian(s), BinaryPrimitives.ReadInt16LittleEndian(s[2..]),
                BinaryPrimitives.ReadInt16LittleEndian(s[4..]), BinaryPrimitives.ReadInt16LittleEndian(s[6..]),
                new Vector3(Single(s, 8), Single(s, 12), Single(s, 16)), new Vector3(Single(s, 20), Single(s, 24), Single(s, 28))));
        }
        var file = new SetFile { Entries = list, DeclaredCount = (int)Math.Min(declared, int.MaxValue) };
        file.Warnings.AddRange(warnings);
        return file;
    }

    private static float Single(ReadOnlySpan<byte> s, int o)
    {
        float v = BinaryPrimitives.ReadSingleLittleEndian(s[o..]);
        return float.IsFinite(v) ? v : 0f;
    }
}
