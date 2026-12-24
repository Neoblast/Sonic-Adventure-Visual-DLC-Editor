// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.Core.Dlc;

/// <summary>Converts RGBA pixels of any size to the 32x32, 16 colour, 4 bits per pixel icon of a VMS file. No imaging library needed.</summary>
public static class IconQuantizer
{
    public const int Size = 32;

    /// <summary>Returns the palette (ARGB4444) and the packed pixels (high nibble = left pixel).</summary>
    public static (ushort[] Palette, byte[] Pixels) Convert(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (width <= 0 || height <= 0 || rgba.Length < width * height * 4) throw new ArgumentException("Pixel buffer does not match the image size.");
        // Box-sample down (or nearest-sample up) to 32x32.
        var px = new (int R, int G, int B, int A)[Size * Size];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int x0 = x * width / Size, x1 = Math.Max(x0 + 1, (x + 1) * width / Size);
                int y0 = y * height / Size, y1 = Math.Max(y0 + 1, (y + 1) * height / Size);
                long r = 0, g = 0, b = 0, a = 0; int n = 0;
                for (int sy = y0; sy < y1 && sy < height; sy++)
                    for (int sx = x0; sx < x1 && sx < width; sx++)
                    {
                        int o = (sy * width + sx) * 4;
                        r += rgba[o] * rgba[o + 3]; g += rgba[o + 1] * rgba[o + 3]; b += rgba[o + 2] * rgba[o + 3]; a += rgba[o + 3]; n++;
                    }
                if (n == 0 || a == 0) px[y * Size + x] = (0, 0, 0, 0);
                else px[y * Size + x] = ((int)(r / a), (int)(g / a), (int)(b / a), (int)(a / n));
            }

        // RGB444 values; fully transparent pixels get palette index 0.
        bool hasTransparent = px.Any(p => p.A < 128);
        int colours = hasTransparent ? 15 : 16;
        var opaque = px.Where(p => p.A >= 128).Select(p => (R: p.R >> 4, G: p.G >> 4, B: p.B >> 4)).ToList();
        var boxes = new List<List<(int R, int G, int B)>>();
        if (opaque.Count > 0) boxes.Add(opaque);
        while (boxes.Count < colours)
        {
            var big = boxes.Where(b => b.Distinct().Count() > 1).OrderByDescending(b => b.Count).FirstOrDefault();
            if (big is null) break;
            int rr = big.Max(c => c.R) - big.Min(c => c.R), gr = big.Max(c => c.G) - big.Min(c => c.G), br = big.Max(c => c.B) - big.Min(c => c.B);
            var sorted = (rr >= gr && rr >= br ? big.OrderBy(c => c.R) : gr >= br ? big.OrderBy(c => c.G) : big.OrderBy(c => c.B)).ToList();
            int half = sorted.Count / 2;
            boxes.Remove(big);
            boxes.Add(sorted.Take(half).ToList());
            boxes.Add(sorted.Skip(half).ToList());
            boxes.RemoveAll(b => b.Count == 0);
        }
        var palette = new ushort[16];
        var means = new List<(int R, int G, int B)>();
        foreach (var b in boxes)
            means.Add(((int)Math.Round(b.Average(c => c.R)), (int)Math.Round(b.Average(c => c.G)), (int)Math.Round(b.Average(c => c.B))));
        int first = hasTransparent ? 1 : 0;
        for (int i = 0; i < means.Count; i++)
            palette[first + i] = (ushort)(0xF000 | (means[i].R << 8) | (means[i].G << 4) | means[i].B);

        var pixels = new byte[Size * Size / 2];
        for (int i = 0; i < px.Length; i++)
        {
            int index = 0;
            if (px[i].A >= 128 && means.Count > 0)
            {
                int r = px[i].R >> 4, g = px[i].G >> 4, b = px[i].B >> 4, best = int.MaxValue;
                for (int k = 0; k < means.Count; k++)
                {
                    int d = (means[k].R - r) * (means[k].R - r) + (means[k].G - g) * (means[k].G - g) + (means[k].B - b) * (means[k].B - b);
                    if (d < best) { best = d; index = first + k; }
                }
            }
            pixels[i / 2] |= (byte)(i % 2 == 0 ? index << 4 : index);
        }
        return (palette, pixels);
    }
}
