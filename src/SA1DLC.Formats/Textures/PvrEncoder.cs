// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
using System.Text;
namespace SA1DLC.Formats.Textures;

/// <summary>
/// Encodes RGBA images as square twiddled PVR textures (RGB565 without alpha, ARGB4444 with alpha). VQ and palettes are not produced:
/// the output is larger than the game's own textures but valid for every PowerVR2 reader.
/// </summary>
public static class PvrEncoder
{
    public static bool IsPowerOfTwo(int v) => v > 0 && (v & (v - 1)) == 0;

    /// <summary>Smallest power of two (8..1024) that holds both sides, but no larger than <paramref name="maxSize"/>.</summary>
    public static int ChooseSize(int width, int height, int maxSize)
    {
        int size = 8;
        while (size < Math.Max(width, height) && size < maxSize) size *= 2;
        return size;
    }

    /// <summary>Returns a PVRT chunk for the image, scaled to size x size (bilinear) when it is not already that size.</summary>
    public static byte[] Encode(byte[] rgba, int width, int height, int size)
    {
        if (!IsPowerOfTwo(size) || size < 8 || size > 1024) throw new ArgumentException("Size must be a power of two from 8 to 1024.");
        if (width <= 0 || height <= 0 || rgba.Length < width * height * 4) throw new ArgumentException("Invalid image.");
        var px = width == size && height == size ? rgba : Resize(rgba, width, height, size);
        bool alpha = false;
        for (int i = 3; i < size * size * 4; i += 4) if (px[i] < 255) { alpha = true; break; }
        byte pix = alpha ? PvrDecoder.PixArgb4444 : PvrDecoder.PixRgb565;
        var chunk = new byte[16 + size * size * 2];
        Encoding.ASCII.GetBytes("PVRT").CopyTo(chunk, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(4), (uint)(chunk.Length - 8));
        chunk[8] = pix;
        chunk[9] = PvrDecoder.FmtSquareTwiddled;
        BinaryPrimitives.WriteUInt16LittleEndian(chunk.AsSpan(12), (ushort)size);
        BinaryPrimitives.WriteUInt16LittleEndian(chunk.AsSpan(14), (ushort)size);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int i = (y * size + x) * 4;
                int r = px[i], g = px[i + 1], b = px[i + 2], a = px[i + 3];
                ushort v = alpha
                    ? (ushort)(((a >> 4) << 12) | ((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4))
                    : (ushort)(((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3));
                BinaryPrimitives.WriteUInt16LittleEndian(chunk.AsSpan(16 + Twiddle(x, y) * 2), v);
            }
        return chunk;
    }

    /// <summary>Inverse of <see cref="PvrDecoder.Untwiddle"/>: x bits go to the odd positions, y bits to the even ones.</summary>
    public static int Twiddle(int x, int y)
    {
        int index = 0;
        for (int bit = 0; bit < 16; bit++)
            index |= (((y >> bit) & 1) << (2 * bit)) | (((x >> bit) & 1) << (2 * bit + 1));
        return index;
    }

    public static byte[] Resize(byte[] rgba, int width, int height, int size)
    {
        var dst = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            float fy = (y + 0.5f) * height / size - 0.5f;
            int y0 = Math.Clamp((int)MathF.Floor(fy), 0, height - 1), y1 = Math.Min(y0 + 1, height - 1);
            float ty = Math.Clamp(fy - y0, 0f, 1f);
            for (int x = 0; x < size; x++)
            {
                float fx = (x + 0.5f) * width / size - 0.5f;
                int x0 = Math.Clamp((int)MathF.Floor(fx), 0, width - 1), x1 = Math.Min(x0 + 1, width - 1);
                float tx = Math.Clamp(fx - x0, 0f, 1f);
                for (int c = 0; c < 4; c++)
                {
                    float top = rgba[(y0 * width + x0) * 4 + c] * (1 - tx) + rgba[(y0 * width + x1) * 4 + c] * tx;
                    float bot = rgba[(y1 * width + x0) * 4 + c] * (1 - tx) + rgba[(y1 * width + x1) * 4 + c] * tx;
                    dst[(y * size + x) * 4 + c] = (byte)Math.Clamp(MathF.Round(top * (1 - ty) + bot * ty), 0, 255);
                }
            }
        }
        return dst;
    }
}
