// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Text;

namespace SA1DLC.Core;

/// <summary>Legacy code pages used by the Dreamcast DLC format.</summary>
public static class TextEncodings
{
    static TextEncodings()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        ShiftJis = Encoding.GetEncoding(932);
        Windows1252 = Encoding.GetEncoding(1252);
    }

    /// <summary>Code page 932 (Shift-JIS), used for titles and the first 32 text slots.</summary>
    public static Encoding ShiftJis { get; }

    /// <summary>Code page 1252, used for French, Spanish and German text slots.</summary>
    public static Encoding Windows1252 { get; }

    /// <summary>Decodes a NUL-terminated field of at most <paramref name="length"/> bytes.</summary>
    public static string DecodeFixed(ReadOnlySpan<byte> data, int start, int length, Encoding encoding)
    {
        var field = data.Slice(start, length);
        int n = field.IndexOf((byte)0);
        if (n >= 0) field = field[..n];
        return encoding.GetString(field);
    }

    /// <summary>Encodes <paramref name="text"/> into a zero padded field, truncating to <paramref name="length"/> bytes.</summary>
    public static byte[] EncodeFixed(string? text, int length, Encoding encoding)
    {
        var result = new byte[length];
        if (string.IsNullOrEmpty(text)) return result;
        var bytes = encoding.GetBytes(text);
        Array.Copy(bytes, result, Math.Min(bytes.Length, length));
        return result;
    }
}
