// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Text;
namespace SA1DLC.Formats.Audio;

/// <summary>Decoded 16-bit PCM audio, interleaved when there is more than one channel.</summary>
public sealed record AudioClip(short[] Samples, int Channels, int SampleRate)
{
    public int FrameCount => Channels == 0 ? 0 : Samples.Length / Channels;
    public double Seconds => SampleRate == 0 ? 0 : (double)FrameCount / SampleRate;

    /// <summary>Peak absolute amplitude (0 to 32768).</summary>
    public int Peak { get { int p = 0; foreach (var s in Samples) p = Math.Max(p, Math.Abs((int)s)); return p; } }

    /// <summary>Writes a canonical 44-byte-header PCM WAV file.</summary>
    public byte[] ToWav()
    {
        int dataBytes = Samples.Length * 2;
        using var ms = new MemoryStream(44 + dataBytes);
        using var w = new BinaryWriter(ms, Encoding.ASCII, true);
        w.Write("RIFF"u8); w.Write(36 + dataBytes); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)Channels); w.Write(SampleRate);
        w.Write(SampleRate * Channels * 2); w.Write((short)(Channels * 2)); w.Write((short)16);
        w.Write("data"u8); w.Write(dataBytes);
        foreach (var s in Samples) w.Write(s);
        return ms.ToArray();
    }
}
