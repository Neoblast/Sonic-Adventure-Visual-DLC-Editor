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

/// <summary>A PVM archive: a "PVMH" table of names followed by GBIX/PVRT texture chunks.</summary>
public sealed class PvmFile
{
    public List<PvrTexture> Textures { get; } = new();

    public PvrTexture? FindByName(string name) =>
        Textures.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));

    public static bool LooksLikePvm(ReadOnlySpan<byte> data) =>
        data.Length >= 16 && data[0] == 'P' && data[1] == 'V' && data[2] == 'M' && data[3] == 'H';

    public static PvmFile Parse(ReadOnlySpan<byte> data)
    {
        if (!LooksLikePvm(data)) throw new InvalidDataException("Not a PVM file (missing PVMH magic).");
        uint headerLen = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(data[8..]);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data[10..]);
        var pvm = new PvmFile();

        // Entry names. The entry size is derived from the header length so that every flag combination works.
        var names = new string[count];
        var globals = new uint[count];
        if (count > 0)
        {
            // Entry size from the flags (the header is padded to 16 bytes, so deriving it from the length is wrong).
            int entrySize = 2 + ((flags & 8) != 0 ? 28 : 0) + ((flags & 4) != 0 ? 2 : 0) + ((flags & 2) != 0 ? 2 : 0) + ((flags & 1) != 0 ? 4 : 0);
            if ((long)entrySize * count > headerLen - 4) entrySize = (int)((headerLen - 4) / (uint)count);
            for (int i = 0; i < count; i++)
            {
                int e = 12 + i * entrySize;
                if (e + entrySize > data.Length) break;
                int p = e + 2;
                if ((flags & 8) != 0 && p + 28 <= data.Length)
                {
                    names[i] = Encoding.ASCII.GetString(data.Slice(p, 28)).TrimEnd('\0');
                    p += 28;
                }
                if ((flags & 4) != 0) p += 2;
                if ((flags & 2) != 0) p += 2;
                if ((flags & 1) != 0 && p + 4 <= e + entrySize) globals[i] = BinaryPrimitives.ReadUInt32LittleEndian(data[p..]);
            }
        }

        // Texture chunks follow the header, each optionally preceded by a GBIX chunk.
        int pos = (int)Math.Min((long)headerLen + 8, data.Length);
        uint gbix = 0;
        int n = 0;
        while (pos + 8 <= data.Length && n < count)
        {
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(data[(pos + 4)..]);
            string magic = Encoding.ASCII.GetString(data.Slice(pos, 4));
            if (magic == "GBIX")
            {
                if (len >= 4 && pos + 12 <= data.Length) gbix = BinaryPrimitives.ReadUInt32LittleEndian(data[(pos + 8)..]);
                pos += 8 + (int)len;
                continue;
            }
            if (magic != "PVRT") break;
            int end = (int)Math.Min((long)pos + 8 + len, data.Length);
            string name = names[n] ?? "";
            uint g = globals[n] != 0 ? globals[n] : gbix;
            var tex = PvrDecoder.Decode(data[pos..end], name, g);
            tex.RawChunk = data[pos..end].ToArray();
            pvm.Textures.Add(tex);
            n++;
            gbix = 0;
            pos = end;
        }
        return pvm;
    }
}
