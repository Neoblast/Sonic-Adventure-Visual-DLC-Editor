// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
namespace SA1DLC.Formats.Textures;

/// <summary>
/// Decoder for the PowerVR2 texture formats found in Dreamcast PVR/PVM files. Independent implementation
/// based on the publicly documented layouts (twiddled Morton order, 2x2 VQ codebooks, mipmap offsets).
/// </summary>
public static class PvrDecoder
{
    public const byte PixArgb1555 = 0, PixRgb565 = 1, PixArgb4444 = 2, PixYuv422 = 3, PixBump = 4, PixRgb555 = 5, PixArgb8888 = 6;

    public const byte FmtSquareTwiddled = 1, FmtSquareTwiddledMip = 2, FmtVq = 3, FmtVqMip = 4,
        FmtIndex4 = 5, FmtIndex4Mip = 6, FmtIndex8 = 7, FmtIndex8Mip = 8, FmtRectangle = 9, FmtRectangleMip = 10,
        FmtRectangleStride = 11, FmtRectangleTwiddled = 13, FmtSmallVq = 16, FmtSmallVqMip = 17, FmtSquareTwiddledMipAlt = 18;

    /// <summary>Decodes a <c>PVRT</c> chunk. <paramref name="pvrt"/> must start at the "PVRT" magic.</summary>
    public static PvrTexture Decode(ReadOnlySpan<byte> pvrt, string name = "", uint globalIndex = 0)
    {
        if (pvrt.Length < 16 || pvrt[0] != 'P' || pvrt[1] != 'V' || pvrt[2] != 'R' || pvrt[3] != 'T')
            throw new InvalidDataException("Not a PVRT chunk.");
        byte pix = pvrt[8], fmt = pvrt[9];
        int w = BinaryPrimitives.ReadUInt16LittleEndian(pvrt[12..]);
        int h = BinaryPrimitives.ReadUInt16LittleEndian(pvrt[14..]);
        var data = pvrt[16..];
        byte[]? rgba = null;
        string? error = null;
        try { rgba = DecodePixels(data, pix, fmt, w, h); }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or ArgumentException)
        {
            error = ex.Message;
        }
        bool alpha = false;
        if (rgba is not null)
            for (int i = 3; i < rgba.Length; i += 4)
                if (rgba[i] != 255) { alpha = true; break; }
        return new PvrTexture
        {
            Name = name, GlobalIndex = globalIndex, Width = w, Height = h, PixelFormat = pix, DataFormat = fmt,
            Rgba = rgba, Error = error, HasAlpha = alpha,
        };
    }

    public static byte[] DecodePixels(ReadOnlySpan<byte> data, byte pix, byte fmt, int w, int h)
    {
        if (w <= 0 || h <= 0 || w > 4096 || h > 4096) throw new InvalidDataException($"Bad texture size {w}x{h}.");
        if (pix > PixArgb8888 && pix != PixRgb555) throw new NotSupportedException($"Pixel format {pix} is not supported.");
        if (pix == PixYuv422 || pix == PixBump) throw new NotSupportedException($"Pixel format {pix} is not supported.");
        var colors = new uint[w * h]; // packed RGBA as 0xAABBGGRR? see Store
        switch (fmt)
        {
            case FmtSquareTwiddled:
            case FmtSquareTwiddledMip:
            case FmtSquareTwiddledMipAlt:
            {
                if (w != h) throw new InvalidDataException("Square format with non-square size.");
                int off = fmt == FmtSquareTwiddled ? 0 : MipOffsetTwiddled(w, 2);
                Need(data, off + w * h * 2);
                for (int i = 0; i < w * h; i++)
                {
                    Untwiddle(i, out int x, out int y);
                    colors[y * w + x] = Convert16(pix, data, off + i * 2);
                }
                break;
            }
            case FmtRectangleTwiddled:
            {
                Need(data, w * h * 2);
                int m = Math.Min(w, h);
                for (int i = 0; i < w * h; i++)
                {
                    int block = i / (m * m), inner = i % (m * m);
                    Untwiddle(inner, out int x, out int y);
                    if (w > h) x += block * m; else y += block * m;
                    colors[y * w + x] = Convert16(pix, data, i * 2);
                }
                break;
            }
            case FmtRectangle:
            case FmtRectangleStride:
            {
                Need(data, w * h * 2);
                for (int i = 0; i < w * h; i++) colors[i] = Convert16(pix, data, i * 2);
                break;
            }
            case FmtVq:
            case FmtVqMip:
            case FmtSmallVq:
            case FmtSmallVqMip:
            {
                if (w != h) throw new InvalidDataException("VQ format with non-square size.");
                bool mip = fmt == FmtVqMip || fmt == FmtSmallVqMip;
                int entries = fmt is FmtVq or FmtVqMip ? 256 : SmallVqEntries(w, mip);
                int half = w / 2;
                int mipBytes = 0;
                if (mip)
                    for (int s = 1; s < w; s *= 2) mipBytes += Math.Max(1, (s / 2) * (s / 2));
                if (fmt is FmtSmallVq or FmtSmallVqMip && entries * 8 + mipBytes + half * half > data.Length)
                {
                    // Some files (32x32 small VQ in the DLC samples) use a smaller codebook than the usual table; infer it from the data size.
                    int fit = (data.Length - mipBytes - half * half) / 8;
                    entries = new[] { 256, 128, 64, 32, 16 }.FirstOrDefault(e => e <= fit, entries);
                }
                int indexOff = entries * 8 + mipBytes;
                Need(data, indexOff + half * half);
                for (int i = 0; i < half * half; i++)
                {
                    Untwiddle(i, out int bx, out int by);
                    int code = data[indexOff + i];
                    int cb = code * 8;
                    for (int k = 0; k < 4; k++)
                    {
                        // codebook entry holds its 4 texels in twiddled order: (0,0) (0,1) (1,0) (1,1) as (x,y)
                        int dx = (k >> 1) & 1, dy = k & 1;
                        colors[(by * 2 + dy) * w + bx * 2 + dx] = Convert16(pix, data, cb + k * 2);
                    }
                }
                break;
            }
            case FmtIndex4:
            case FmtIndex4Mip:
            case FmtIndex8:
            case FmtIndex8Mip:
                throw new NotSupportedException("Palettized PVR textures need an external palette and are not supported.");
            default:
                throw new NotSupportedException($"PVR data format {fmt} is not supported.");
        }
        var rgba = new byte[w * h * 4];
        for (int i = 0; i < colors.Length; i++)
        {
            uint c = colors[i];
            rgba[i * 4] = (byte)(c >> 16);
            rgba[i * 4 + 1] = (byte)(c >> 8);
            rgba[i * 4 + 2] = (byte)c;
            rgba[i * 4 + 3] = (byte)(c >> 24);
        }
        return rgba;
    }

    private static void Need(ReadOnlySpan<byte> data, int size)
    {
        if (data.Length < size) throw new InvalidDataException($"Texture data too short: need {size}, have {data.Length}.");
    }

    /// <summary>Byte offset of the full-size level inside a twiddled mipmapped texture (smaller levels come first).</summary>
    private static int MipOffsetTwiddled(int w, int bytesPerPixel)
    {
        int sum = 0;
        for (int s = 1; s < w; s *= 2) sum += s * s * bytesPerPixel;
        return sum + 6;
    }

    private static int SmallVqEntries(int w, bool mip)
    {
        if (mip) return w switch { <= 16 => 16, <= 32 => 64, _ => 256 };
        return w switch { <= 8 => 16, <= 16 => 32, <= 32 => 64, <= 64 => 128, _ => 256 };
    }

    /// <summary>Morton order: odd bits of the index are x, even bits are y.</summary>
    public static void Untwiddle(int index, out int x, out int y)
    {
        x = 0; y = 0;
        for (int bit = 0; bit < 16; bit++)
        {
            y |= ((index >> (2 * bit)) & 1) << bit;
            x |= ((index >> (2 * bit + 1)) & 1) << bit;
        }
    }

    /// <summary>Returns 0xAARRGGBB for one 16-bit texel.</summary>
    private static uint Convert16(byte pix, ReadOnlySpan<byte> d, int o)
    {
        uint v = (uint)(d[o] | d[o + 1] << 8);
        uint a, r, g, b;
        switch (pix)
        {
            case PixRgb565:
                a = 255; r = Expand((v >> 11) & 31, 5); g = Expand((v >> 5) & 63, 6); b = Expand(v & 31, 5); break;
            case PixArgb4444:
                a = Expand((v >> 12) & 15, 4); r = Expand((v >> 8) & 15, 4); g = Expand((v >> 4) & 15, 4); b = Expand(v & 15, 4); break;
            case PixRgb555:
                a = 255; r = Expand((v >> 10) & 31, 5); g = Expand((v >> 5) & 31, 5); b = Expand(v & 31, 5); break;
            default: // ARGB1555
                a = (v & 0x8000) != 0 ? 255u : 0u; r = Expand((v >> 10) & 31, 5); g = Expand((v >> 5) & 31, 5); b = Expand(v & 31, 5); break;
        }
        return a << 24 | r << 16 | g << 8 | b;
    }

    private static uint Expand(uint v, int bits) => bits switch
    {
        4 => v * 17,
        5 => (v << 3) | (v >> 2),
        _ => (v << 2) | (v >> 4),
    };
}


