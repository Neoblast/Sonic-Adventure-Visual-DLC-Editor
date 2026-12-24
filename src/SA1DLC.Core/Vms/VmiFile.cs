// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;

namespace SA1DLC.Core.Vms;

[Flags]
public enum VmiFlags : ushort
{
    None = 0,
    Protected = 1,
    Game = 2,
}

/// <summary>The 108-byte VMI companion file that describes a VMS file for Dreamcast memory card tools.</summary>
public sealed class VmiFile
{
    public const int Size = 108;

    private byte[]? _raw;
    private string _origDescription = "", _origCopyright = "", _origResource = "", _origFileName = "";

    public string Description { get; set; } = "";
    public string Copyright { get; set; } = "";
    public ushort Year { get; set; }
    public byte Month { get; set; }
    public byte Day { get; set; }
    public byte Hour { get; set; }
    public byte Minute { get; set; }
    public byte Second { get; set; }
    public byte Weekday { get; set; }
    public ushort Version { get; set; }
    public ushort FileId { get; set; } = 1;
    /// <summary>Up to 8 characters; the first four also feed the "SEGA" checksum word.</summary>
    public string ResourceName { get; set; } = "";
    /// <summary>Up to 12 characters, e.g. SONICADV_501.</summary>
    public string FileName { get; set; } = "";
    public VmiFlags Flags { get; set; }
    /// <summary>Size in bytes of the matching VMS file.</summary>
    public uint FileSize { get; set; }

    public static VmiFile Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < Size) throw new InvalidDataException($"A VMI file is {Size} bytes; got {data.Length}.");
        var v = new VmiFile
        {
            _raw = data[..Size].ToArray(),
            Description = TextEncodings.DecodeFixed(data, 0x04, 32, TextEncodings.ShiftJis),
            Copyright = TextEncodings.DecodeFixed(data, 0x24, 32, TextEncodings.ShiftJis),
            Year = BinaryPrimitives.ReadUInt16LittleEndian(data[0x44..]),
            Month = data[0x46],
            Day = data[0x47],
            Hour = data[0x48],
            Minute = data[0x49],
            Second = data[0x4A],
            Weekday = data[0x4B],
            Version = BinaryPrimitives.ReadUInt16LittleEndian(data[0x4C..]),
            FileId = BinaryPrimitives.ReadUInt16LittleEndian(data[0x4E..]),
            ResourceName = TextEncodings.DecodeFixed(data, 0x50, 8, TextEncodings.ShiftJis),
            FileName = TextEncodings.DecodeFixed(data, 0x58, 12, TextEncodings.ShiftJis),
            Flags = (VmiFlags)BinaryPrimitives.ReadUInt16LittleEndian(data[0x64..]),
            FileSize = BinaryPrimitives.ReadUInt32LittleEndian(data[0x68..]),
        };
        v._origDescription = v.Description;
        v._origCopyright = v.Copyright;
        v._origResource = v.ResourceName;
        v._origFileName = v.FileName;
        return v;
    }

    /// <summary>Builds a VMI for a DLC file. Timestamp is supplied by the caller so output stays deterministic.</summary>
    public static VmiFile ForDlc(DlcFileInfo info, string resourceName, DateTime timestamp) => new()
    {
        Description = info.Description,
        Copyright = info.AppName,
        Year = (ushort)timestamp.Year,
        Month = (byte)timestamp.Month,
        Day = (byte)timestamp.Day,
        Hour = (byte)timestamp.Hour,
        Minute = (byte)timestamp.Minute,
        Second = (byte)timestamp.Second,
        Weekday = (byte)(int)timestamp.DayOfWeek,
        FileId = 1,
        ResourceName = resourceName,
        FileName = "SONICADV_" + info.Identifier.ToString("D3"),
        FileSize = info.FileSize,
    };

    public byte[] ToBytes()
    {
        var b = _raw is null ? new byte[Size] : (byte[])_raw.Clone();
        if (_raw is null || Description != _origDescription) Put(b, 0x04, 32, Description);
        if (_raw is null || Copyright != _origCopyright) Put(b, 0x24, 32, Copyright);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x44), Year);
        b[0x46] = Month; b[0x47] = Day; b[0x48] = Hour; b[0x49] = Minute; b[0x4A] = Second; b[0x4B] = Weekday;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x4C), Version);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x4E), FileId);
        bool resChanged = _raw is null || ResourceName != _origResource;
        if (resChanged) Put(b, 0x50, 8, ResourceName);
        if (_raw is null || FileName != _origFileName) Put(b, 0x58, 12, FileName);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x64), (ushort)Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0x68), FileSize);
        if (resChanged)
        {
            // Checksum word: first four resource name bytes AND the ASCII letters "SEGA".
            ReadOnlySpan<byte> sega = "SEGA"u8;
            for (int i = 0; i < 4; i++) b[i] = (byte)(b[0x50 + i] & sega[i]);
        }
        return b;
    }

    private static void Put(byte[] dst, int offset, int length, string text)
    {
        Array.Clear(dst, offset, length);
        Array.Copy(TextEncodings.EncodeFixed(text, length, TextEncodings.ShiftJis), 0, dst, offset, length);
    }
}

/// <summary>The few DLC facts a VMI needs.</summary>
public readonly record struct DlcFileInfo(string Description, string AppName, uint Identifier, uint FileSize);
