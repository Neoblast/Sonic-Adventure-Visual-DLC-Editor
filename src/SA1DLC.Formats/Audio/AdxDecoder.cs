// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
namespace SA1DLC.Formats.Audio;

/// <summary>Decodes CRI ADX (encoding 3, standard fixed-coefficient ADPCM) as used for the music in SONICADV.</summary>
public static class AdxDecoder
{
    public sealed record Info(int Channels, int SampleRate, int TotalSamples, int DataOffset, int BlockSize, int Cutoff);

    public static Info ReadInfo(ReadOnlySpan<byte> d)
    {
        if (d.Length < 0x20 || d[0] != 0x80 || d[1] != 0) throw new InvalidDataException("Not an ADX file.");
        int copyright = BinaryPrimitives.ReadUInt16BigEndian(d[2..]);
        int encoding = d[4], block = d[5], bits = d[6], channels = d[7];
        if (encoding != 3 || bits != 4 || block < 3 || channels is < 1 or > 2) throw new InvalidDataException($"Unsupported ADX encoding {encoding} ({bits}-bit, {channels} ch).");
        int rate = (int)BinaryPrimitives.ReadUInt32BigEndian(d[8..]);
        int total = (int)BinaryPrimitives.ReadUInt32BigEndian(d[12..]);
        int cutoff = BinaryPrimitives.ReadUInt16BigEndian(d[16..]);
        if (rate <= 0 || total < 0 || copyright + 4 > d.Length) throw new InvalidDataException("Corrupt ADX header.");
        return new Info(channels, rate, total, copyright + 4, block, cutoff);
    }

    /// <summary>Decodes up to <paramref name="maxSeconds"/> of audio (0 = everything).</summary>
    public static AudioClip Decode(ReadOnlySpan<byte> d, double maxSeconds = 0)
    {
        var info = ReadInfo(d);
        int frames = info.TotalSamples;
        if (maxSeconds > 0) frames = Math.Min(frames, (int)(maxSeconds * info.SampleRate));
        int ch = info.Channels, perBlock = (info.BlockSize - 2) * 2;
        // Coefficients from the high-pass cutoff (same derivation as the CRI library).
        double z = Math.Cos(2 * Math.PI * info.Cutoff / info.SampleRate), a = Math.Sqrt(2) - z, b = Math.Sqrt(2) - 1;
        double c = (a - Math.Sqrt((a + b) * (a - b))) / b;
        int coef1 = (int)Math.Floor(c * 8192), coef2 = (int)Math.Floor(-(c * c) * 4096);
        var pcm = new short[frames * ch];
        var h1 = new int[ch]; var h2 = new int[ch];
        int pos = info.DataOffset, frame = 0;
        while (frame < frames && pos + info.BlockSize * ch <= d.Length)
        {
            int n = Math.Min(perBlock, frames - frame);
            for (int c2 = 0; c2 < ch; c2++)
            {
                var blk = d.Slice(pos + c2 * info.BlockSize, info.BlockSize);
                int scale = BinaryPrimitives.ReadUInt16BigEndian(blk) + 1;
                for (int i = 0; i < n; i++)
                {
                    int nib = (blk[2 + (i >> 1)] >> ((i & 1) == 0 ? 4 : 0)) & 0xF;
                    if (nib >= 8) nib -= 16;
                    int s = nib * scale + ((coef1 * h1[c2] + coef2 * h2[c2]) >> 12);
                    s = Math.Clamp(s, short.MinValue, short.MaxValue);
                    h2[c2] = h1[c2]; h1[c2] = s;
                    pcm[(frame + i) * ch + c2] = (short)s;
                }
                // Positions past n (last partial block) keep history untouched, matching the header's sample count.
            }
            pos += info.BlockSize * ch;
            frame += n;
        }
        if (frame < frames) Array.Resize(ref pcm, frame * ch);
        return new AudioClip(pcm, ch, info.SampleRate);
    }
}
