// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
using System.Text;
using SA1DLC.Core.Compression;
using SA1DLC.Core.Vms;

namespace SA1DLC.Core.Dlc;

/// <summary>
/// A Sonic Adventure (Dreamcast) DLC VMS file.
/// Reading keeps the original bytes of regions the editor does not interpret, so an unchanged file
/// serialises back to the same bytes.
/// </summary>
public sealed class DlcFile
{
    public const int HeaderSize = 0x280;
    public const int SectionTableOffset = 0x280;
    public const int ItemsOffset = 0x2C0;
    public const int ItemSectionHeaderSize = 12;
    public const int TextSlotSize = 64;
    public const int MessagesPerLanguage = 16;
    public const int IconPixelBytes = 512;
    public const int BlockSize = 512;
    /// <summary>Added to the model's file offset to form the pointers stored inside the model buffer.</summary>
    public const uint ModelBaseKey = 0xCCA4000;

    private byte[]? _rawHeader;          // original decrypted bytes 0x00..0x27F
    private byte[]? _rawSectionTail;     // original bytes 0x2B0..0x2BF
    private byte[]?[] _rawSlots = Array.Empty<byte[]?>();
    private uint _rawNumTextures;       // texture count field as read (0x298)
    private byte[]? _rawNumTexturesFor;  // the PVM bytes that field belonged to
    private string?[] _slotText = Array.Empty<string?>();

    // Header
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string AppName { get; set; } = "";
    /// <summary>16 palette entries, ARGB4444 (A in the top nibble).</summary>
    public ushort[] IconPalette { get; set; } = new ushort[16];
    /// <summary>32x32 pixels, 4 bits each, high nibble first: 512 bytes.</summary>
    public byte[] IconPixels { get; set; } = new byte[IconPixelBytes];

    // Item section header
    public uint Identifier { get; set; }
    /// <summary>
    /// The DLC ID is also the VMU file name (SONICADV_nnn). IDs 0-199 are reserved for Japan-only DLCs: with such an ID the game shows
    /// the messages only in Japanese (VMSEditor documentation).
    /// </summary>
    public const uint FirstInternationalId = 200;
    /// <summary>True when the ID is in the Japan-only range but the DLC has text in a language other than Japanese.</summary>
    public bool HasJapaneseIdWithOtherText =>
        Identifier < FirstInternationalId && new[] { English, French, Spanish, German }.Any(l => l.Any(s => !string.IsNullOrWhiteSpace(s)));
    public bool EnableSonic { get; set; }
    public bool EnableTails { get; set; }
    public bool EnableKnuckles { get; set; }
    public bool EnableGamma { get; set; }
    public bool EnableAmy { get; set; }
    public bool EnableBig { get; set; }
    public bool EnableExtra1 { get; set; }
    public bool EnableExtra2 { get; set; }
    public DlcRegion Region { get; set; } = DlcRegion.All;

    public List<DlcObject> Items { get; set; } = new();

    // Messages: 16 slots per language.
    public string[] Japanese { get; set; } = EmptyLanguage();
    public string[] English { get; set; } = EmptyLanguage();
    public string[] French { get; set; } = EmptyLanguage();
    public string[] Spanish { get; set; } = EmptyLanguage();
    public string[] German { get; set; } = EmptyLanguage();
    /// <summary>
    /// Number of 64-byte text slots stored (language order Japanese, English, French, Spanish, German, 16 each).
    /// New files use 80; some real files store fewer (for example 11 or 12 Japanese-only slots).
    /// </summary>
    public int TextSlotCount { get; set; } = 5 * MessagesPerLanguage;

    // Opaque sections
    /// <summary>A PVM texture archive, or empty.</summary>
    public byte[] TextureData { get; set; } = Array.Empty<byte>();
    /// <summary>An MLT sound bank, or empty.</summary>
    public byte[] SoundData { get; set; } = Array.Empty<byte>();
    /// <summary>PRS compressed model buffer, or empty. Trailing zero padding is not included.</summary>
    public byte[] ModelData { get; set; } = Array.Empty<byte>();

    public bool ContainsSound { get; set; }

    /// <summary>True when the source file was encrypted (also the default for new files).</summary>
    public bool Encrypted { get; set; } = true;

    private static string[] EmptyLanguage() => Enumerable.Repeat("", MessagesPerLanguage).ToArray();

    public string[][] Languages => new[] { Japanese, English, French, Spanish, German };

    public static bool LooksEncrypted(ReadOnlySpan<byte> file) =>
        file.Length >= ItemsOffset && BinaryPrimitives.ReadUInt32LittleEndian(file[SectionTableOffset..]) != ItemsOffset;

    // ------------------------------------------------------------------ reading

    public static DlcFile Read(ReadOnlySpan<byte> input)
    {
        if (input.Length < ItemsOffset) throw new InvalidDataException("File is too small to be an SA1 DLC.");
        var file = input.ToArray();
        int iconFrames = file[0x40] | (file[0x41] << 8);
        if (iconFrames != 1) throw new NotSupportedException($"DLC files with {iconFrames} icon frames are not supported.");

        var dlc = new DlcFile { Encrypted = LooksEncrypted(file) };
        if (dlc.Encrypted) VmsCrypto.Decrypt(file.AsSpan(HeaderSize));
        if (BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(SectionTableOffset)) != ItemsOffset)
            throw new InvalidDataException("Unable to find SA1 DLC data (section table pointer is not 0x2C0 after decryption).");

        dlc._rawHeader = file.AsSpan(0, HeaderSize).ToArray();
        dlc._rawSectionTail = file.AsSpan(0x2B0, 16).ToArray();

        dlc.Title = TextEncodings.DecodeFixed(file, 0x00, 16, TextEncodings.ShiftJis);
        dlc.Description = TextEncodings.DecodeFixed(file, 0x10, 32, TextEncodings.ShiftJis);
        dlc.AppName = TextEncodings.DecodeFixed(file, 0x30, 16, TextEncodings.ShiftJis);
        for (int i = 0; i < 16; i++) dlc.IconPalette[i] = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(0x60 + i * 2));
        Array.Copy(file, 0x80, dlc.IconPixels, 0, IconPixelBytes);

        uint U32(int off) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(off));
        int itemPtr = (int)U32(0x280), itemCount = (int)U32(0x284);
        int textPtr = (int)U32(0x288), textCount = (int)U32(0x28C);
        int pvmPtr = (int)U32(0x290), mltPtr = (int)U32(0x29C), mltCount = (int)U32(0x2A0);
        int prsPtr = (int)U32(0x2A4);

        if (itemCount < 0 || itemPtr + ItemSectionHeaderSize + (long)itemCount * DlcObject.RecordSize > file.Length)
            throw new InvalidDataException("Item table extends past the end of the file.");
        if (textCount < 0 || textPtr < 0 || textPtr + (long)textCount * TextSlotSize > file.Length)
            throw new InvalidDataException("Text table extends past the end of the file.");
        if (!(pvmPtr <= mltPtr && mltPtr <= prsPtr && prsPtr <= file.Length))
            throw new InvalidDataException("Texture/sound/model section pointers are inconsistent.");

        // Item section header
        dlc.Identifier = U32(itemPtr);
        dlc.EnableSonic = (file[itemPtr + 4] & 0xF) != 0;
        dlc.EnableTails = (file[itemPtr + 4] >> 4) != 0;
        dlc.EnableKnuckles = (file[itemPtr + 5] & 0xF) != 0;
        dlc.EnableGamma = (file[itemPtr + 5] >> 4) != 0;
        dlc.EnableAmy = (file[itemPtr + 6] & 0xF) != 0;
        dlc.EnableBig = (file[itemPtr + 6] >> 4) != 0;
        dlc.EnableExtra1 = (file[itemPtr + 7] & 0xF) != 0;
        dlc.EnableExtra2 = (file[itemPtr + 7] >> 4) != 0;
        dlc.Region = (DlcRegion)(int)U32(itemPtr + 8);
        for (int i = 0; i < itemCount; i++)
            dlc.Items.Add(DlcObject.Read(file.AsSpan(itemPtr + ItemSectionHeaderSize + i * DlcObject.RecordSize, DlcObject.RecordSize)));

        // Messages
        dlc._rawSlots = new byte[]?[textCount];
        dlc._slotText = new string?[textCount];
        var decoded = new string[textCount];
        for (int u = 0; u < textCount; u++)
        {
            var raw = file.AsSpan(textPtr + u * TextSlotSize, TextSlotSize).ToArray();
            dlc._rawSlots[u] = raw;
            var enc = u < 32 ? TextEncodings.ShiftJis : TextEncodings.Windows1252;
            decoded[u] = DecodeMessage(TextEncodings.DecodeFixed(raw, 0, TextSlotSize, enc));
            dlc._slotText[u] = decoded[u];
        }
        dlc.TextSlotCount = textCount;
        dlc._rawNumTextures = U32(0x298);
        dlc._rawNumTexturesFor = file.AsSpan(pvmPtr, mltPtr - pvmPtr).ToArray();
        var langs = dlc.Languages;
        for (int l = 0; l < 5; l++)
            for (int i = 0; i < MessagesPerLanguage; i++)
            {
                int slot = l * MessagesPerLanguage + i;
                if (slot < textCount) langs[l][i] = decoded[slot];
            }

        // Opaque sections
        dlc.TextureData = file.AsSpan(pvmPtr, mltPtr - pvmPtr).ToArray();
        dlc.SoundData = file.AsSpan(mltPtr, prsPtr - mltPtr).ToArray();
        dlc.ContainsSound = mltCount != 0;

        // The model buffer runs to the end of the file; trailing all-zero 16-byte blocks are padding.
        int end = file.Length;
        while (end - 16 >= prsPtr && file.AsSpan(end - 16, 16).IndexOfAnyExcept((byte)0) < 0) end -= 16;
        dlc.ModelData = file.AsSpan(prsPtr, end - prsPtr).ToArray();
        return dlc;
    }

    // ------------------------------------------------------------------ message escapes

    /// <summary>
    /// Converts a stored slot into editor text. A slot that starts with 't' stores tabs as 't' and
    /// newlines as 'n'; a slot that starts with '~' stores tabs as '~' and newlines as '@'.
    /// Any other slot is literal. This mirrors the behaviour of the original VMS editor.
    /// </summary>
    public static string DecodeMessage(string stored)
    {
        if (stored.Length == 0) return stored;
        char lead = stored[0];
        if (lead != 't' && lead != '~') return stored;
        char tab = lead, nl = lead == 't' ? 'n' : '@';
        var sb = new StringBuilder(stored.Length);
        foreach (char c in stored)
            sb.Append(c == tab ? '\t' : c == nl ? '\n' : c);
        return sb.ToString();
    }

    /// <summary>Inverse of <see cref="DecodeMessage"/>. A text starting with a tab is stored in escape mode (tabs become 't' or '~', newlines 'n' or '@'); any other text is stored literally.</summary>
    public static string EncodeMessage(string text, bool japaneseSlot)
    {
        // Only a text that starts with a tab can carry the escape marker; anything else is stored literally.
        if (text.Length == 0 || text[0] != '\t') return text;
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
            sb.Append(c == '\t' ? (japaneseSlot ? 't' : '~') : c == '\n' ? (japaneseSlot ? 'n' : '@') : c);
        return sb.ToString();
    }

    // ------------------------------------------------------------------ writing

    public byte[] Write() => Write(Encrypted);

    public byte[] Write(bool encrypt)
    {
        // Item section: 12-byte header + records, padded to a multiple of 32.
        int itemBytes = Align(ItemSectionHeaderSize + Items.Count * DlcObject.RecordSize, 32);
        var items = new byte[itemBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(items, Identifier);
        items[4] = (byte)((EnableSonic ? 1 : 0) | (EnableTails ? 0x10 : 0));
        items[5] = (byte)((EnableKnuckles ? 1 : 0) | (EnableGamma ? 0x10 : 0));
        items[6] = (byte)((EnableAmy ? 1 : 0) | (EnableBig ? 0x10 : 0));
        items[7] = (byte)((EnableExtra1 ? 1 : 0) | (EnableExtra2 ? 0x10 : 0));
        BinaryPrimitives.WriteInt32LittleEndian(items.AsSpan(8), (int)Region);
        for (int i = 0; i < Items.Count; i++)
            Items[i].Write(items.AsSpan(ItemSectionHeaderSize + i * DlcObject.RecordSize, DlcObject.RecordSize));

        // Text table
        int textCount = Math.Clamp(TextSlotCount, 0, 5 * MessagesPerLanguage);
        var text = new byte[textCount * TextSlotSize];
        var langs = Languages;
        for (int l = 0; l < 5; l++)
            for (int i = 0; i < MessagesPerLanguage; i++)
            {
                int slot = l * MessagesPerLanguage + i;
                if (slot >= textCount) break;
                string value = langs[l][i] ?? "";
                byte[] bytes;
                if (slot < _rawSlots.Length && _rawSlots[slot] is { } raw && _slotText[slot] == value)
                    bytes = raw; // unchanged: keep the original bytes verbatim
                else
                {
                    bool jp = l == 0;
                    var enc = slot < 32 ? TextEncodings.ShiftJis : TextEncodings.Windows1252;
                    string stored = EncodeMessage(value, jp);
                    if (jp && stored.Length > 32) stored = stored[..32];
                    bytes = TextEncodings.EncodeFixed(stored, TextSlotSize, enc);
                }
                Array.Copy(bytes, 0, text, slot * TextSlotSize, TextSlotSize);
            }

        int textPtr = ItemsOffset + items.Length;
        int pvmPtr = textPtr + text.Length;
        int mltPtr = pvmPtr + TextureData.Length;
        int prsPtr = mltPtr + SoundData.Length;
        int dataEnd = prsPtr + ModelData.Length;
        int total = Align(dataEnd, BlockSize);

        var file = new byte[total];
        if (_rawHeader is not null) Array.Copy(_rawHeader, file, HeaderSize);
        Put(file, 0x00, 16, Title);
        Put(file, 0x10, 32, Description);
        Put(file, 0x30, 16, AppName);
        if (_rawHeader is null)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(0x40), 1); // icon frames
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(0x42), 1); // animation speed
        }
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(0x48), (uint)(total - HeaderSize));
        for (int i = 0; i < 16; i++) BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(0x60 + i * 2), IconPalette[i]);
        Array.Copy(IconPixels, 0, file, 0x80, IconPixelBytes);

        void W32(int off, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(off), v);
        W32(0x280, ItemsOffset);
        W32(0x284, (uint)Items.Count);
        W32(0x288, (uint)textPtr);
        W32(0x28C, (uint)textCount);
        W32(0x290, (uint)pvmPtr);
        bool hasPvm = TextureData.Length != 0;
        W32(0x294, hasPvm ? 1u : 0u);
        uint numTextures = hasPvm && TextureData.Length >= 12 ? BinaryPrimitives.ReadUInt16LittleEndian(TextureData.AsSpan(0xA)) : 0u;
        if (_rawNumTexturesFor is not null && TextureData.AsSpan().SequenceEqual(_rawNumTexturesFor)) numTextures = _rawNumTextures;
        W32(0x298, numTextures);
        W32(0x29C, (uint)mltPtr);
        W32(0x2A0, ContainsSound ? 1u : 0u);
        W32(0x2A4, (uint)prsPtr);
        W32(0x2A8, ModelData.Length > 0 ? 1u : 0u);
        if (_rawSectionTail is not null) Array.Copy(_rawSectionTail, 0, file, 0x2B0, 16);

        Array.Copy(items, 0, file, ItemsOffset, items.Length);
        Array.Copy(text, 0, file, textPtr, text.Length);
        Array.Copy(TextureData, 0, file, pvmPtr, TextureData.Length);
        Array.Copy(SoundData, 0, file, mltPtr, SoundData.Length);
        Array.Copy(ModelData, 0, file, prsPtr, ModelData.Length);

        W32(0x2AC, VmsChecksum.ComputeSignedSum(file.AsSpan(ItemsOffset, dataEnd - ItemsOffset)));
        if (encrypt) VmsCrypto.Encrypt(file.AsSpan(HeaderSize));
        return file;
    }

    private static int Align(int value, int alignment) => (value + alignment - 1) / alignment * alignment;

    private static void Put(byte[] dst, int offset, int length, string text)
    {
        Array.Clear(dst, offset, length);
        Array.Copy(TextEncodings.EncodeFixed(text, length, TextEncodings.ShiftJis), 0, dst, offset, length);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Decompresses <see cref="ModelData"/> and returns the buffer plus the offset of the root NJS_OBJECT inside it.</summary>
    public (byte[] Buffer, int ObjectOffset) DecompressModel()
    {
        if (ModelData.Length == 0) throw new InvalidOperationException("This DLC has no model.");
        var buffer = Prs.Decompress(ModelData);
        if (buffer.Length < 4) throw new InvalidDataException("Decompressed model buffer is too small.");
        long offset = BinaryPrimitives.ReadUInt32LittleEndian(buffer) - (long)ModelBaseKey;
        if (offset < 0 || offset >= buffer.Length) throw new InvalidDataException("Model pointer is outside the decompressed buffer.");
        return (buffer, (int)offset);
    }

    /// <summary>Converts the 32x32 icon to RGBA8888 (row-major, 4096 bytes).</summary>
    public byte[] GetIconRgba()
    {
        var rgba = new byte[32 * 32 * 4];
        for (int p = 0; p < 1024; p++)
        {
            int idx = (IconPixels[p / 2] >> (p % 2 == 0 ? 4 : 0)) & 0xF;
            ushort c = IconPalette[idx];
            rgba[p * 4 + 0] = (byte)(((c >> 8) & 0xF) * 17);
            rgba[p * 4 + 1] = (byte)(((c >> 4) & 0xF) * 17);
            rgba[p * 4 + 2] = (byte)((c & 0xF) * 17);
            rgba[p * 4 + 3] = (byte)(((c >> 12) & 0xF) * 17);
        }
        return rgba;
    }
}

