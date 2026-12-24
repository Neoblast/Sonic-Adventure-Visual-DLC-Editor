// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
using System.Text;
namespace SA1DLC.Core.Vms;

/// <summary>The image is not a valid raw Dreamcast VMU image.</summary>
public class VmuException : Exception
{
    public VmuException(string message) : base(message) { }
}

/// <summary>The file does not fit: not enough free blocks, or no free directory slot.</summary>
public sealed class VmuFullException : VmuException
{
    public int BlocksNeeded { get; }
    public int BlocksFree { get; }
    public VmuFullException(string message, int needed, int free) : base(message) { BlocksNeeded = needed; BlocksFree = free; }
}

/// <summary>One directory entry of a VMU image.</summary>
public sealed record VmuFileEntry(string Name, byte FileType, byte CopyFlag, int StartBlock, int SizeBlocks, int HeaderOffset, DateTime? Timestamp, int Slot)
{
    public const byte TypeData = 0x33;
    public const byte TypeGame = 0xCC;
    public const byte Copyable = 0x00;
    public const byte CopyProtected = 0xFF;
    public int SizeBytes => SizeBlocks * VmuImage.BlockSize;
}

/// <summary>
/// A raw 128 KiB Dreamcast VMU image (Flycast .bin / .vmu): root block 255, FAT block 254, directory blocks 253..241,
/// 200 user blocks. Every mutating call works on a private copy and only commits on success, so a failure leaves the image unchanged.
/// </summary>
public sealed class VmuImage
{
    public const int BlockSize = 512;
    public const int BlockCount = 256;
    public const int ImageSize = BlockSize * BlockCount;
    public const int UserBlocks = 200;
    public const int RootBlock = 255;
    public const int FatBlock = 254;
    public const int DirectoryFirstBlock = 253;
    public const int DirectoryBlocks = 13;
    public const int EntrySize = 32;
    public const int EntriesPerBlock = BlockSize / EntrySize;
    public const int MaxNameLength = 12;
    public const ushort FatFree = 0xFFFC;
    public const ushort FatEnd = 0xFFFA;

    private byte[] _d;
    private VmuImage(byte[] data) { _d = data; }

    /// <summary>A freshly formatted, empty image with 200 free blocks.</summary>
    public static VmuImage Create(DateTime? timestamp = null)
    {
        var d = new byte[ImageSize];
        var root = d.AsSpan(RootBlock * BlockSize, BlockSize);
        root[..16].Fill(0x55);
        WriteBcd(root.Slice(0x30, 8), timestamp ?? DateTime.Now);
        BinaryPrimitives.WriteUInt16LittleEndian(root[0x46..], FatBlock);
        BinaryPrimitives.WriteUInt16LittleEndian(root[0x48..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(root[0x4A..], DirectoryFirstBlock);
        BinaryPrimitives.WriteUInt16LittleEndian(root[0x4C..], DirectoryBlocks);
        BinaryPrimitives.WriteUInt16LittleEndian(root[0x50..], UserBlocks);
        var fat = d.AsSpan(FatBlock * BlockSize, BlockSize);
        for (int i = 0; i < BlockCount; i++) BinaryPrimitives.WriteUInt16LittleEndian(fat[(i * 2)..], FatFree);
        int last = DirectoryFirstBlock - DirectoryBlocks + 1;
        for (int b = DirectoryFirstBlock; b > last; b--) BinaryPrimitives.WriteUInt16LittleEndian(fat[(b * 2)..], (ushort)(b - 1));
        BinaryPrimitives.WriteUInt16LittleEndian(fat[(last * 2)..], FatEnd);
        BinaryPrimitives.WriteUInt16LittleEndian(fat[(FatBlock * 2)..], FatEnd);
        BinaryPrimitives.WriteUInt16LittleEndian(fat[(RootBlock * 2)..], FatEnd);
        return new VmuImage(d);
    }

    /// <summary>Loads and validates an image. Throws <see cref="VmuException"/> naming the first problem.</summary>
    public static VmuImage Load(byte[] data)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        if (data.Length != ImageSize) throw new VmuException($"A VMU image is {ImageSize} bytes; this one is {data.Length}.");
        var img = new VmuImage((byte[])data.Clone());
        img.Validate();
        return img;
    }

    public static VmuImage Load(string path) => Load(File.ReadAllBytes(path));

    public byte[] ToBytes() => (byte[])_d.Clone();

    private ushort Fat(int block) => BinaryPrimitives.ReadUInt16LittleEndian(_d.AsSpan(FatBlock * BlockSize + block * 2));
    private void SetFat(int block, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(_d.AsSpan(FatBlock * BlockSize + block * 2), v);

    private void Validate()
    {
        var root = _d.AsSpan(RootBlock * BlockSize, BlockSize);
        foreach (var b in root[..16]) if (b != 0x55) throw new VmuException("The root block has no 0x55 format marker; this is not a formatted VMU image.");
        if (BinaryPrimitives.ReadUInt16LittleEndian(root[0x46..]) != FatBlock || BinaryPrimitives.ReadUInt16LittleEndian(root[0x48..]) != 1)
            throw new VmuException("Unsupported FAT location (expected block 254, 1 block).");
        if (BinaryPrimitives.ReadUInt16LittleEndian(root[0x4A..]) != DirectoryFirstBlock || BinaryPrimitives.ReadUInt16LittleEndian(root[0x4C..]) != DirectoryBlocks)
            throw new VmuException("Unsupported directory location (expected blocks 253..241).");
        if (BinaryPrimitives.ReadUInt16LittleEndian(root[0x50..]) != UserBlocks)
            throw new VmuException("Unsupported user block count (expected 200).");
        var seen = new bool[UserBlocks];
        foreach (var e in Files)
        {
            if (e.SizeBlocks < 1) throw new VmuException($"'{e.Name}' has size 0.");
            int b = e.StartBlock, n = 0;
            while (true)
            {
                if (b < 0 || b >= UserBlocks) throw new VmuException($"'{e.Name}' has a chain block outside the user area ({b}).");
                if (seen[b]) throw new VmuException($"Block {b} is used twice or '{e.Name}' has a looping chain.");
                seen[b] = true; n++;
                ushort next = Fat(b);
                if (next == FatEnd) break;
                if (next == FatFree) throw new VmuException($"'{e.Name}' has a chain that runs into a free block.");
                if (n > UserBlocks) throw new VmuException($"'{e.Name}' has a looping chain.");
                b = next;
            }
            if (n != e.SizeBlocks) throw new VmuException($"'{e.Name}' says {e.SizeBlocks} blocks but its chain has {n}.");
        }
    }

    private static int DirBlockAt(int i) => DirectoryFirstBlock - i;

    private int EntryOffset(int slot) => DirBlockAt(slot / EntriesPerBlock) * BlockSize + (slot % EntriesPerBlock) * EntrySize;

    public const int MaxEntries = DirectoryBlocks * EntriesPerBlock;

    public IReadOnlyList<VmuFileEntry> Files
    {
        get
        {
            var list = new List<VmuFileEntry>();
            for (int s = 0; s < MaxEntries; s++)
            {
                var e = _d.AsSpan(EntryOffset(s), EntrySize);
                if (e[0] == 0) continue;
                list.Add(new VmuFileEntry(
                    Encoding.Latin1.GetString(e.Slice(4, 12)).TrimEnd(' ', '\0'),
                    e[0], e[1],
                    BinaryPrimitives.ReadUInt16LittleEndian(e[2..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(e[0x18..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(e[0x1A..]),
                    ReadBcd(e.Slice(0x10, 8)), s));
            }
            return list;
        }
    }

    public int FreeBlocks
    {
        get
        {
            int n = 0;
            for (int b = 0; b < UserBlocks; b++) if (Fat(b) == FatFree) n++;
            return n;
        }
    }

    public int UsedBlocks => UserBlocks - FreeBlocks;

    public VmuFileEntry? Find(string name) => Files.FirstOrDefault(f => f.Name == name);

    /// <summary>Block numbers of a file in file order.</summary>
    public IReadOnlyList<int> Chain(VmuFileEntry e)
    {
        var l = new List<int>();
        int b = e.StartBlock;
        while (l.Count <= UserBlocks)
        {
            l.Add(b);
            ushort n = Fat(b);
            if (n == FatEnd) break;
            b = n;
        }
        return l;
    }

    public byte[] ReadFile(string name)
    {
        var e = Find(name) ?? throw new FileNotFoundException($"'{name}' is not on this VMU.");
        var res = new byte[e.SizeBytes];
        int i = 0;
        foreach (var b in Chain(e)) { Array.Copy(_d, b * BlockSize, res, i * BlockSize, BlockSize); i++; }
        return res;
    }

    public void AddFile(string name, byte[] data, byte fileType = VmuFileEntry.TypeData, byte copyFlag = VmuFileEntry.Copyable, int headerOffset = 0, DateTime? timestamp = null)
    {
        var tmp = new VmuImage((byte[])_d.Clone());
        tmp.AddCore(name, data, fileType, copyFlag, headerOffset, timestamp ?? DateTime.Now);
        _d = tmp._d;
    }

    public void RemoveFile(string name)
    {
        var tmp = new VmuImage((byte[])_d.Clone());
        tmp.RemoveCore(name);
        _d = tmp._d;
    }

    /// <summary>Removes <paramref name="name"/> if present (its blocks count as free) and adds the new content. Unchanged on failure.</summary>
    public void ReplaceFile(string name, byte[] data, byte fileType = VmuFileEntry.TypeData, byte copyFlag = VmuFileEntry.Copyable, int headerOffset = 0, DateTime? timestamp = null)
    {
        var tmp = new VmuImage((byte[])_d.Clone());
        if (tmp.Find(name) is not null) tmp.RemoveCore(name);
        tmp.AddCore(name, data, fileType, copyFlag, headerOffset, timestamp ?? DateTime.Now);
        _d = tmp._d;
    }

    private void RemoveCore(string name)
    {
        var e = Find(name) ?? throw new FileNotFoundException($"'{name}' is not on this VMU.");
        foreach (var b in Chain(e)) SetFat(b, FatFree);
        _d.AsSpan(EntryOffset(e.Slot), EntrySize).Clear();
    }

    private void AddCore(string name, byte[] data, byte fileType, byte copyFlag, int headerOffset, DateTime timestamp)
    {
        ValidateName(name);
        if (fileType != VmuFileEntry.TypeData && fileType != VmuFileEntry.TypeGame) throw new ArgumentException("File type must be 0x33 (data) or 0xCC (game).", nameof(fileType));
        if (data.Length == 0 || data.Length % BlockSize != 0) throw new ArgumentException($"File data must be a non-empty multiple of {BlockSize} bytes.", nameof(data));
        if (headerOffset < 0 || headerOffset > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(headerOffset));
        if (Find(name) is not null) throw new ArgumentException($"'{name}' already exists on this VMU.", nameof(name));
        int blocks = data.Length / BlockSize;
        int free = FreeBlocks;
        if (blocks > free) throw new VmuFullException($"Not enough free blocks: {blocks} needed, {free} free.", blocks, free);
        int slot = -1;
        for (int s = 0; s < MaxEntries; s++) if (_d[EntryOffset(s)] == 0) { slot = s; break; }
        if (slot < 0) throw new VmuFullException("The VMU directory is full.", blocks, free);
        var chain = new List<int>(blocks);
        for (int b = UserBlocks - 1; b >= 0 && chain.Count < blocks; b--) if (Fat(b) == FatFree) chain.Add(b);
        for (int i = 0; i < chain.Count; i++)
        {
            SetFat(chain[i], i + 1 < chain.Count ? (ushort)chain[i + 1] : FatEnd);
            Array.Copy(data, i * BlockSize, _d, chain[i] * BlockSize, BlockSize);
        }
        var e = _d.AsSpan(EntryOffset(slot), EntrySize);
        e.Clear();
        e[0] = fileType; e[1] = copyFlag;
        BinaryPrimitives.WriteUInt16LittleEndian(e[2..], (ushort)chain[0]);
        e.Slice(4, 12).Fill((byte)' ');
        Encoding.Latin1.GetBytes(name).CopyTo(e.Slice(4, 12));
        WriteBcd(e.Slice(0x10, 8), timestamp);
        BinaryPrimitives.WriteUInt16LittleEndian(e[0x18..], (ushort)blocks);
        BinaryPrimitives.WriteUInt16LittleEndian(e[0x1A..], (ushort)headerOffset);
    }

    public static void ValidateName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength) throw new ArgumentException($"A VMU file name has 1 to {MaxNameLength} characters.", nameof(name));
        foreach (char c in name) if (c < 0x20 || c > 0x7E) throw new ArgumentException("A VMU file name must be printable ASCII.", nameof(name));
        if (name.EndsWith(' ')) throw new ArgumentException("A VMU file name cannot end with a space.", nameof(name));
    }

    // Timestamp: century, year, month, day, hour, minute, second, weekday (0 = Monday), all BCD.
    private static byte Bcd(int v) => (byte)(v / 10 << 4 | v % 10);
    private static int FromBcd(byte b) => (b >> 4) * 10 + (b & 15);

    private static void WriteBcd(Span<byte> d, DateTime t)
    {
        d[0] = Bcd(t.Year / 100); d[1] = Bcd(t.Year % 100); d[2] = Bcd(t.Month); d[3] = Bcd(t.Day);
        d[4] = Bcd(t.Hour); d[5] = Bcd(t.Minute); d[6] = Bcd(t.Second); d[7] = Bcd(((int)t.DayOfWeek + 6) % 7);
    }

    private static DateTime? ReadBcd(ReadOnlySpan<byte> d)
    {
        foreach (var b in d[..7]) if ((b >> 4) > 9 || (b & 15) > 9) return null;
        try { return new DateTime(FromBcd(d[0]) * 100 + FromBcd(d[1]), FromBcd(d[2]), FromBcd(d[3]), FromBcd(d[4]), FromBcd(d[5]), FromBcd(d[6])); }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}
