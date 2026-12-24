// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
namespace SA1DLC.Formats.Audio;

public enum AicaFormat { Pcm16, Pcm8, Adpcm }

/// <summary>
/// One AICA sample found in an SMPB bank. <see cref="DataOffset"/> is an absolute position inside the MLT data.
/// <see cref="Length"/> is in samples. The bank does not store the playback rate; <see cref="MltSamples.DefaultRate"/> is used.
/// </summary>
public sealed record MltSample(int BankIndex, int Program, int Layer, AicaFormat Format, bool Loop, int DataOffset, int Length, int LoopStart)
{
    public int ByteLength => Format switch { AicaFormat.Pcm16 => Length * 2, AicaFormat.Pcm8 => Length, _ => (Length + 1) / 2 };
    public string Label => $"bank {BankIndex}  program {Program}" + (Layer > 0 ? $"/{Layer}" : "") + $"  {Format}  {Length} samples" + (Loop ? "  loop" : "");
}

/// <summary>
/// Reads the sample table of the SMPB banks of an MLT and decodes the samples.
/// Layout (little endian, positions relative to the start of the bank, which is also its AICA RAM base):
/// 0x00 "SMPB", 0x08 u32 bank size, 0x10 u32 program-pointer table offset, 0x14 u32 program count.
/// A program is six u32 layer pointers (0 ends the list); a layer is { u32 1, u32 tone offset, u32, u8, u8 }.
/// A tone is 0x30 bytes: u8 flags1 (bits 0-6 = address bits 16-22, bit 7 = 8-bit PCM), u8 flags2 (bit 0 ADPCM, bit 1 loop),
/// u16 address bits 0-15 (relative to the bank start), u16 loop start, u16 loop end = sample count; the rest is envelope and mixer data.
/// Verified by the address gaps between consecutive tones (ADPCM = length/2 bytes, PCM16 = length*2) in the game's MLT files.
/// </summary>
public static class MltSamples
{
    /// <summary>Assumed sample rate: the bank holds no rate, and 44.1 kHz is the AICA's native rate.</summary>
    public const int DefaultRate = 44100;
    private const int ToneSize = 0x30;

    public static IReadOnlyList<MltSample> Enumerate(ReadOnlySpan<byte> mlt, MltFile table)
    {
        var result = new List<MltSample>();
        foreach (var e in table.Entries)
        {
            if (e.Tag != "SMPB" || !e.HasData || e.FileLength < 0x30 || (long)e.FileOffset + e.FileLength > mlt.Length) continue;
            var bank = mlt.Slice(e.FileOffset, e.FileLength);
            if (!bank[..4].SequenceEqual("SMPB"u8)) continue;
            ReadBank(bank, e.BankIndex, e.FileOffset, result);
        }
        return result;
    }

    private static void ReadBank(ReadOnlySpan<byte> bank, int bankIndex, int bankFileOffset, List<MltSample> into)
    {
        uint tableOff = BinaryPrimitives.ReadUInt32LittleEndian(bank[0x10..]);
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(bank[0x14..]);
        if (count > 1024 || tableOff + count * 4 > bank.Length) return;
        var seen = new HashSet<(int, int, int)>();
        for (int p = 0; p < count; p++)
        {
            uint prog = BinaryPrimitives.ReadUInt32LittleEndian(bank[(int)(tableOff + 4 * p)..]);
            if (prog + 0x18 > bank.Length) continue;
            for (int slot = 0; slot < 6; slot++)
            {
                uint layerOff = BinaryPrimitives.ReadUInt32LittleEndian(bank[(int)(prog + 4 * slot)..]);
                if (layerOff == 0) break;
                if (layerOff + 8 > bank.Length) break;
                uint toneOff = BinaryPrimitives.ReadUInt32LittleEndian(bank[(int)(layerOff + 4)..]);
                if (toneOff + ToneSize > bank.Length) continue;
                var tone = bank.Slice((int)toneOff, ToneSize);
                byte f1 = tone[0], f2 = tone[1];
                int address = ((f1 & 0x7F) << 16) | BinaryPrimitives.ReadUInt16LittleEndian(tone[2..]);
                int loopStart = BinaryPrimitives.ReadUInt16LittleEndian(tone[4..]);
                int length = BinaryPrimitives.ReadUInt16LittleEndian(tone[6..]);
                var format = (f2 & 1) != 0 ? AicaFormat.Adpcm : (f1 & 0x80) != 0 ? AicaFormat.Pcm8 : AicaFormat.Pcm16;
                var s = new MltSample(bankIndex, p, slot, format, (f2 & 2) != 0, bankFileOffset + address, length, loopStart);
                if (length == 0 || address + s.ByteLength > bank.Length || !seen.Add((address, (int)format, length))) continue;
                into.Add(s);
            }
        }
    }

    public static AudioClip Decode(ReadOnlySpan<byte> mlt, MltSample s, int sampleRate = DefaultRate)
    {
        var data = mlt.Slice(s.DataOffset, s.ByteLength);
        short[] pcm;
        switch (s.Format)
        {
            case AicaFormat.Adpcm: pcm = AicaAdpcm.Decode(data, s.Length); break;
            case AicaFormat.Pcm8:
                pcm = new short[s.Length];
                for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)((sbyte)data[i] << 8);
                break;
            default:
                pcm = new short[s.Length];
                for (int i = 0; i < pcm.Length; i++) pcm[i] = BinaryPrimitives.ReadInt16LittleEndian(data[(i * 2)..]);
                break;
        }
        return new AudioClip(pcm, 1, sampleRate);
    }
}

/// <summary>Yamaha AICA 4-bit ADPCM (low nibble first), the same algorithm as ffmpeg's <c>adpcm_yamaha</c>.</summary>
public static class AicaAdpcm
{
    private static readonly int[] Scale = { 230, 230, 230, 230, 307, 409, 512, 614 };

    public static short[] Decode(ReadOnlySpan<byte> data, int samples)
    {
        var pcm = new short[samples];
        int predictor = 0, step = 127;
        for (int i = 0; i < samples; i++)
        {
            int nib = (data[i >> 1] >> ((i & 1) * 4)) & 0xF;
            int mag = nib & 7;
            int diff = (2 * mag + 1) * step / 8;
            predictor += (nib & 8) != 0 ? -diff : diff;
            predictor = Math.Clamp(predictor, short.MinValue, short.MaxValue);
            step = Math.Clamp((step * Scale[mag]) >> 8, 127, 24576);
            pcm[i] = (short)predictor;
        }
        return pcm;
    }
}
