// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
using System.Text;

namespace SA1DLC.Formats.Audio;

/// <summary>One entry of the MLT table: a program/sample bank (SMPB) or a sound table (SMSB).</summary>
public sealed record MltEntry(int Index, string Tag, int BankIndex, int Offset, int Size, int FileOffset = -1, int FileLength = -1)
{
    /// <summary>True when the entry has its data stored in this file (the table marks absent entries with 0xFFFFFFFF).</summary>
    public bool HasData => FileOffset >= 0 && FileLength >= 0;
}

/// <summary>
/// Sound bank container used by SA1 Dreamcast (<c>*.MLT</c> and the MLT section of a DLC). Layout (observed, little endian):
/// 0x00 "SMLT", u16 version(0x0101), u32 entry count at 0x08, entries of 32 bytes from 0x20:
/// tag(4), u32 bank index, u32 AICA RAM address, u32 AICA RAM size, u32 file offset, u32 file length (0xFFFFFFFF when the
/// bank is not stored in the file), 8 reserved bytes. <c>Offset</c>/<c>Size</c> are the RAM address and size, not file positions.
/// Banks "SMPB" hold the programs and AICA samples (see <see cref="MltSamples"/>).
/// </summary>
public sealed class MltFile
{
    public const int HeaderSize = 0x20;
    public const int EntrySize = 0x20;

    public ushort Version { get; private set; }
    public IReadOnlyList<MltEntry> Entries { get; private set; } = Array.Empty<MltEntry>();
    public int TotalSize { get; private set; }
    /// <summary>Entries whose stored file range exceeds the data.</summary>
    public IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    public static MltFile Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize || !data[..4].SequenceEqual("SMLT"u8)) throw new InvalidDataException("Not an MLT sound bank (missing SMLT tag).");
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
        if (count > 4096 || HeaderSize + (long)count * EntrySize > data.Length) throw new InvalidDataException("MLT entry table is out of range.");
        var entries = new List<MltEntry>();
        var warnings = new List<string>();
        for (int i = 0; i < count; i++)
        {
            var e = data.Slice(HeaderSize + i * EntrySize, EntrySize);
            string tag = Encoding.ASCII.GetString(e[..4]);
            int bank = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[4..]);
            int off = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[8..]);
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[12..]);
            uint fo = BinaryPrimitives.ReadUInt32LittleEndian(e[16..]), fl = BinaryPrimitives.ReadUInt32LittleEndian(e[20..]);
            bool stored = fo != uint.MaxValue && fl != uint.MaxValue;
            entries.Add(new MltEntry(i, tag, bank, off, size, stored ? (int)Math.Min(fo, int.MaxValue) : -1, stored ? (int)Math.Min(fl, int.MaxValue) : -1));
            if (stored && (long)fo + fl > data.Length) warnings.Add($"Entry {i} ({tag}) extends past the data.");
        }
        return new MltFile { Version = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]), Entries = entries, TotalSize = data.Length, Warnings = warnings };
    }

    /// <summary>Stage background track files shipped in SONICADV, by DLC level ID (the game picks them per stage).</summary>
    public static IReadOnlyDictionary<int, string> StageTracks { get; } = new Dictionary<int, string>
    {
        [1] = "EMERALDCOAST.MLT", [2] = "WINDYVALLEY.MLT", [3] = "TWINKLEPARK.MLT", [4] = "HIGHWAY.MLT", [5] = "DRYMOUNTAIN.MLT",
        [6] = "SKYDECK.MLT", [7] = "LOSTWORLD.MLT", [8] = "ICECAP.MLT", [9] = "CASINOPOLIS.MLT", [10] = "FINALEGG.MLT",
        [12] = "HOTSHELTER.MLT", [15] = "CHAOS0.MLT", [16] = "CHAOS2.MLT", [17] = "CHAOS4.MLT", [18] = "CHAOS6.MLT",
        [19] = "CHAOS7A.MLT", [24] = "E101.MLT", [25] = "E101R.MLT", [26] = "STATIONSQUARE.MLT", [29] = "EGGCARRIER.MLT",
        [32] = "EGGCARRIER.MLT", [33] = "MYSTICRUIN.MLT", [36] = "SHOOTING.MLT", [37] = "SHOOTING.MLT", [38] = "SANDHILL.MLT",
    };
}
