// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.Core.Compression;

/// <summary>PRS (the LZ77 variant used by Sega's Dreamcast and PSO tooling) compressor and decompressor.</summary>
public static class Prs
{
    private const int MaxLongDistance = 0x1FFF;
    private const int MaxShortDistance = 0x100;
    private const int MaxLongLength = 256;
    private const int MaxChain = 64;

    public static byte[] Decompress(ReadOnlySpan<byte> input) => DecompressCore(input.ToArray());

    private static byte[] DecompressCore(byte[] src)
    {
        var dst = new List<byte>(src.Length * 3);
        int pos = 0;
        int ctrl = 0, bitsLeft = 0;

        int GetBit()
        {
            if (bitsLeft == 0)
            {
                if (pos >= src.Length) return -1;
                ctrl = src[pos++];
                bitsLeft = 8;
            }
            int bit = ctrl & 1;
            ctrl >>= 1;
            bitsLeft--;
            return bit;
        }

        while (true)
        {
            int bit = GetBit();
            if (bit < 0) break;
            if (bit == 1)
            {
                if (pos >= src.Length) break;
                dst.Add(src[pos++]);
                continue;
            }
            int kind = GetBit();
            if (kind < 0) break;
            int size, offset;
            if (kind == 1)
            {
                if (pos + 1 >= src.Length) break;
                int a = src[pos++], b = src[pos++];
                int raw = (b << 8) | a;
                offset = raw >> 3;
                size = a & 7;
                if (offset == 0) break; // end marker
                offset -= 0x2000;
                if (size == 0)
                {
                    if (pos >= src.Length) break;
                    size = src[pos++] + 1;
                }
                else size += 2;
            }
            else
            {
                int hi = GetBit();
                int lo = GetBit();
                if (hi < 0 || lo < 0 || pos >= src.Length) break;
                size = ((hi << 1) | lo) + 2;
                offset = src[pos++] - 0x100;
            }
            int from = dst.Count + offset;
            if (from < 0) throw new InvalidDataException("PRS stream references data before the start of the output.");
            for (int i = 0; i < size; i++) dst.Add(dst[from + i]);
        }
        return dst.ToArray();
    }

    public static byte[] Compress(ReadOnlySpan<byte> input) => CompressCore(input.ToArray());

    private static byte[] CompressCore(byte[] src)
    {
        var w = new BitWriter();
        int n = src.Length;
        var head = new int[1 << 16];
        Array.Fill(head, -1);
        var prev = new int[n];

        int Hash(int p) => ((src[p] << 8) ^ (src[p + 1] << 4) ^ src[p + 2]) & 0xFFFF;
        void Insert(int p)
        {
            if (p + 2 >= n) return;
            int h = Hash(p);
            prev[p] = head[h];
            head[h] = p;
        }

        int i = 0;
        while (i < n)
        {
            int bestLen = 0, bestDist = 0;
            int maxLen = Math.Min(MaxLongLength, n - i);
            if (i + 2 < n)
            {
                int cand = head[Hash(i)];
                for (int chain = 0; cand >= 0 && chain < MaxChain; chain++, cand = prev[cand])
                {
                    int dist = i - cand;
                    if (dist > MaxLongDistance) break;
                    int len = 0;
                    while (len < maxLen && src[cand + len] == src[i + len]) len++;
                    if (len > bestLen) { bestLen = len; bestDist = dist; if (len == maxLen) break; }
                }
            }
            if (bestLen < 3 && i + 1 < n)
            {
                int limit = Math.Min(MaxShortDistance, i);
                for (int d = 1; d <= limit; d++)
                    if (src[i - d] == src[i] && src[i - d + 1] == src[i + 1]) { bestLen = 2; bestDist = d; break; }
            }

            if (bestLen >= 2 && bestDist <= MaxShortDistance && bestLen <= 5)
            {
                w.Bit(0); w.Bit(0);
                w.Bit(((bestLen - 2) >> 1) & 1); w.Bit((bestLen - 2) & 1);
                w.Byte((byte)(0x100 - bestDist));
            }
            else if (bestLen >= 3)
            {
                int off = (0x2000 - bestDist) & 0x1FFF;
                w.Bit(0); w.Bit(1);
                if (bestLen <= 9)
                {
                    w.Byte((byte)(((off & 0x1F) << 3) | (bestLen - 2)));
                    w.Byte((byte)(off >> 5));
                }
                else
                {
                    w.Byte((byte)((off & 0x1F) << 3));
                    w.Byte((byte)(off >> 5));
                    w.Byte((byte)(bestLen - 1));
                }
            }
            else
            {
                w.Bit(1); w.Byte(src[i]);
                bestLen = 1;
            }
            for (int k = 0; k < bestLen; k++) Insert(i + k);
            i += bestLen;
        }
        // End marker: a long copy whose 13-bit offset is zero.
        w.Bit(0); w.Bit(1); w.Byte(0); w.Byte(0);
        return w.Finish();
    }

    private sealed class BitWriter
    {
        private readonly List<byte> _out = new();
        private int _ctrlPos = -1, _bits;

        public void Bit(int value)
        {
            if (_ctrlPos < 0 || _bits == 8) { _ctrlPos = _out.Count; _out.Add(0); _bits = 0; }
            if (value != 0) _out[_ctrlPos] |= (byte)(1 << _bits);
            _bits++;
        }

        public void Byte(byte b) => _out.Add(b);

        public byte[] Finish() => _out.ToArray();
    }
}


