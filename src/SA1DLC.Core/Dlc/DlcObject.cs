// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;

namespace SA1DLC.Core.Dlc;

public enum DlcObjectType : byte
{
    Model = 0x00,
    Sprite = 0x80,
    Invisible = 0xFF,
}

[Flags]
public enum DlcObjectFlags : ushort
{
    None = 0,
    Unknown0 = 1 << 0,
    Unused1 = 1 << 1,
    Unused2 = 1 << 2,
    Unused3 = 1 << 3,
    Unknown4 = 1 << 4,
    Unused5 = 1 << 5,
    Unused6 = 1 << 6,
    Unused7 = 1 << 7,
    Solid = 1 << 8,
    Sound = 1 << 9,
    Message = 1 << 10,
    CollisionOnly = 1 << 11,
    Warp = 1 << 12,
    Collectible = 1 << 13,
    Timer = 1 << 14,
    Challenge = 1 << 15,
}

/// <summary>One 30-byte item record of a DLC: an object placed in a level/act.</summary>
public sealed class DlcObject
{
    public const int RecordSize = 30;

    public byte Level { get; set; }
    public byte Act { get; set; }
    public byte ScaleX { get; set; }
    public byte ScaleY { get; set; }
    public byte ScaleZ { get; set; }
    public sbyte RotSpeedX { get; set; }
    public sbyte RotSpeedY { get; set; }
    public sbyte RotSpeedZ { get; set; }
    /// <summary>Raw type byte. Known values are in <see cref="DlcObjectType"/>.</summary>
    public byte ObjectType { get; set; }
    public byte Texture { get; set; }
    public DlcObjectFlags Flags { get; set; }
    /// <summary>Collectible: internal ID. Timer: number of objects to collect. Challenge: seconds / 10.</summary>
    public byte InternalId { get; set; }
    public byte Unknown3 { get; set; }
    public byte Message { get; set; }
    public byte TriggerDistance { get; set; }
    /// <summary>Warp: destination level. Sound: soundbank.</summary>
    public byte WarpLevelOrSoundbank { get; set; }
    /// <summary>Warp: destination act. Sound: sound ID.</summary>
    public byte WarpActOrSoundId { get; set; }
    /// <summary>Rotation in BAMS (0x10000 = 360 degrees).</summary>
    public ushort RotationX { get; set; }
    public ushort RotationY { get; set; }
    public ushort RotationZ { get; set; }
    public short X { get; set; }
    public short Y { get; set; }
    public short Z { get; set; }

    public DlcObject Clone() => (DlcObject)MemberwiseClone();

    /// <summary>Copies every field of <paramref name="other"/> into this record.</summary>
    public void CopyFrom(DlcObject other)
    {
        Span<byte> buffer = stackalloc byte[RecordSize];
        other.Write(buffer);
        var copy = Read(buffer);
        Level = copy.Level; Act = copy.Act;
        ScaleX = copy.ScaleX; ScaleY = copy.ScaleY; ScaleZ = copy.ScaleZ;
        RotSpeedX = copy.RotSpeedX; RotSpeedY = copy.RotSpeedY; RotSpeedZ = copy.RotSpeedZ;
        ObjectType = copy.ObjectType; Texture = copy.Texture; Flags = copy.Flags;
        InternalId = copy.InternalId; Unknown3 = copy.Unknown3; Message = copy.Message; TriggerDistance = copy.TriggerDistance;
        WarpLevelOrSoundbank = copy.WarpLevelOrSoundbank; WarpActOrSoundId = copy.WarpActOrSoundId;
        RotationX = copy.RotationX; RotationY = copy.RotationY; RotationZ = copy.RotationZ;
        X = copy.X; Y = copy.Y; Z = copy.Z;
    }

    public static DlcObject Read(ReadOnlySpan<byte> r) => new()
    {
        Level = r[0],
        Act = r[1],
        ScaleX = r[2],
        ScaleY = r[3],
        ScaleZ = r[4],
        RotSpeedX = (sbyte)r[5],
        RotSpeedY = (sbyte)r[6],
        RotSpeedZ = (sbyte)r[7],
        ObjectType = r[8],
        Texture = r[9],
        Flags = (DlcObjectFlags)BinaryPrimitives.ReadUInt16LittleEndian(r[10..]),
        InternalId = r[12],
        Unknown3 = r[13],
        Message = r[14],
        TriggerDistance = r[15],
        WarpLevelOrSoundbank = r[16],
        WarpActOrSoundId = r[17],
        RotationX = BinaryPrimitives.ReadUInt16LittleEndian(r[18..]),
        RotationY = BinaryPrimitives.ReadUInt16LittleEndian(r[20..]),
        RotationZ = BinaryPrimitives.ReadUInt16LittleEndian(r[22..]),
        X = BinaryPrimitives.ReadInt16LittleEndian(r[24..]),
        Y = BinaryPrimitives.ReadInt16LittleEndian(r[26..]),
        Z = BinaryPrimitives.ReadInt16LittleEndian(r[28..]),
    };

    public void Write(Span<byte> w)
    {
        w[0] = Level;
        w[1] = Act;
        w[2] = ScaleX;
        w[3] = ScaleY;
        w[4] = ScaleZ;
        w[5] = (byte)RotSpeedX;
        w[6] = (byte)RotSpeedY;
        w[7] = (byte)RotSpeedZ;
        w[8] = ObjectType;
        w[9] = Texture;
        BinaryPrimitives.WriteUInt16LittleEndian(w[10..], (ushort)Flags);
        w[12] = InternalId;
        w[13] = Unknown3;
        w[14] = Message;
        w[15] = TriggerDistance;
        w[16] = WarpLevelOrSoundbank;
        w[17] = WarpActOrSoundId;
        BinaryPrimitives.WriteUInt16LittleEndian(w[18..], RotationX);
        BinaryPrimitives.WriteUInt16LittleEndian(w[20..], RotationY);
        BinaryPrimitives.WriteUInt16LittleEndian(w[22..], RotationZ);
        BinaryPrimitives.WriteInt16LittleEndian(w[24..], X);
        BinaryPrimitives.WriteInt16LittleEndian(w[26..], Y);
        BinaryPrimitives.WriteInt16LittleEndian(w[28..], Z);
    }
}
