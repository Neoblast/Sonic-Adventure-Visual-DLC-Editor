// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
using System.Text;
namespace SA1DLC.Formats.Textures;

/// <summary>One texture of a PVM archive about to be written: name, global index and its PVRT chunk.</summary>
public sealed record PvmEntry(string Name, uint GlobalIndex, byte[] Pvrt);

/// <summary>Writes PVM archives in the layout the DLC samples use (flags 0x109: names and global indexes, header padded to 16 bytes).</summary>
public static class PvmWriter
{
    public const int EntrySize = 34;

    public static byte[] Build(IReadOnlyList<PvmEntry> entries)
    {
        if (entries.Count > 0xFFFF) throw new ArgumentException("Too many textures.");
        int headerLen = ((8 + 4 + entries.Count * EntrySize + 15) & ~15) - 8;
        int total = 8 + headerLen + entries.Sum(e => (e.Pvrt.Length + 3) & ~3);
        var data = new byte[total];
        Encoding.ASCII.GetBytes("PVMH").CopyTo(data, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), (uint)headerLen);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8), 0x109);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(10), (ushort)entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            int o = 12 + i * EntrySize;
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(o), (ushort)i);
            var name = Encoding.ASCII.GetBytes(entries[i].Name ?? "");
            Array.Copy(name, 0, data, o + 2, Math.Min(27, name.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(o + 30), entries[i].GlobalIndex);
        }
        int pos = 8 + headerLen;
        foreach (var e in entries)
        {
            e.Pvrt.CopyTo(data, pos);
            pos += (e.Pvrt.Length + 3) & ~3;
        }
        return data;
    }

    /// <summary>Entries for every texture of an existing archive (unchanged chunks).</summary>
    public static List<PvmEntry> EntriesOf(PvmFile pvm)
    {
        var list = new List<PvmEntry>();
        foreach (var t in pvm.Textures)
            list.Add(new PvmEntry(t.Name, t.GlobalIndex, t.RawChunk ?? throw new InvalidOperationException("Texture has no source chunk.")));
        return list;
    }
}
