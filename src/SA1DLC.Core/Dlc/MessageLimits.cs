// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Text;

namespace SA1DLC.Core.Dlc;

/// <summary>Size limits of a message slot and the text the file keeps after those limits are applied.</summary>
public static class MessageLimits
{
    public const int JapaneseMaxChars = 32;
    public const int SlotBytes = DlcFile.TextSlotSize;

    /// <summary>Bytes the stored form of <paramref name="text"/> needs (escapes applied), for the given slot group.</summary>
    public static int StoredBytes(string text, int language, int slot)
    {
        string stored = DlcFile.EncodeMessage(text, language == 0);
        var enc = language * DlcFile.MessagesPerLanguage + slot < 32 ? TextEncodings.ShiftJis : TextEncodings.Windows1252;
        return enc.GetByteCount(stored);
    }

    /// <summary>True when the text fits its slot without being cut (Japanese 32 characters, any slot 63 bytes + terminator is not required: 64 bytes).</summary>
    public static bool Fits(string text, int language, int slot)
    {
        string stored = DlcFile.EncodeMessage(text, language == 0);
        if (language == 0 && stored.Length > JapaneseMaxChars) return false;
        return StoredBytes(text, language, slot) <= SlotBytes;
    }

    /// <summary>What a re-read file holds for <paramref name="text"/>: the same limits the writer applies, then the escape decode.</summary>
    public static string Normalize(string text, bool japanese)
    {
        string stored = DlcFile.EncodeMessage(text ?? "", japanese);
        if (japanese && stored.Length > JapaneseMaxChars) stored = stored[..JapaneseMaxChars];
        // The writer cuts to 64 bytes; text outside that is rare, so re-encode through the same path.
        var enc = japanese ? TextEncodings.ShiftJis : TextEncodings.Windows1252;
        var bytes = TextEncodings.EncodeFixed(stored, SlotBytes, enc);
        return DlcFile.DecodeMessage(TextEncodings.DecodeFixed(bytes, 0, SlotBytes, enc));
    }
}
