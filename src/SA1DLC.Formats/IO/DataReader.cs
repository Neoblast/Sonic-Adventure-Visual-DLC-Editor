// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
using System.Numerics;
namespace SA1DLC.Formats.IO;

/// <summary>Bounds-checked little-endian reader over a byte buffer. Pointers are file offsets after subtracting <see cref="Key"/>.</summary>
public sealed class DataReader
{
    public byte[] Data { get; }
    /// <summary>Base address subtracted from pointers stored in the data (for example 0xC900000 for STGxx files).</summary>
    public uint Key { get; }

    public DataReader(byte[] data, uint key = 0)
    {
        Data = data;
        Key = key;
    }

    public int Length => Data.Length;

    private void Check(long offset, int size)
    {
        if (offset < 0 || offset + size > Data.Length)
            throw new InvalidDataException($"Read of {size} bytes at 0x{offset:X} is outside the {Data.Length}-byte buffer.");
    }

    public byte U8(long o) { Check(o, 1); return Data[o]; }
    public ushort U16(long o) { Check(o, 2); return BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan((int)o)); }
    public short S16(long o) { Check(o, 2); return BinaryPrimitives.ReadInt16LittleEndian(Data.AsSpan((int)o)); }
    public uint U32(long o) { Check(o, 4); return BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan((int)o)); }
    public int S32(long o) { Check(o, 4); return BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan((int)o)); }
    public float F32(long o) { Check(o, 4); return BinaryPrimitives.ReadSingleLittleEndian(Data.AsSpan((int)o)); }
    public Vector3 Vec3(long o) => new(F32(o), F32(o + 4), F32(o + 8));

    /// <summary>Reads a pointer field. Returns the file offset it refers to, or -1 for a null pointer.</summary>
    public long Ptr(long o)
    {
        uint v = U32(o);
        if (v == 0) return -1;
        long off = (long)v - Key;
        if (off < 0 || off >= Data.Length)
            throw new InvalidDataException($"Pointer 0x{v:X} at 0x{o:X} falls outside the buffer (key 0x{Key:X}).");
        return off;
    }

    /// <summary>Like <see cref="Ptr"/> but returns -1 instead of throwing when the pointer is invalid.</summary>
    public long TryPtr(long o)
    {
        if (o < 0 || o + 4 > Data.Length) return -1;
        uint v = U32(o);
        if (v == 0) return -1;
        long off = (long)v - Key;
        return off < 0 || off >= Data.Length ? -1 : off;
    }

    public string CString(long o, int max = 64)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < max && o + i < Data.Length; i++)
        {
            byte b = Data[o + i];
            if (b == 0) break;
            sb.Append((char)b);
        }
        return sb.ToString();
    }
}
