// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
namespace SA1DLC.Formats.Textures;

/// <summary>One decoded texture: tightly packed RGBA8 (R,G,B,A byte order), row 0 at the top.</summary>
public sealed class PvrTexture
{
    public string Name { get; init; } = "";
    public uint GlobalIndex { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public byte PixelFormat { get; init; }
    public byte DataFormat { get; init; }
    /// <summary>RGBA8 pixels, or null when the data format is not supported (see <see cref="Error"/>).</summary>
    public byte[]? Rgba { get; init; }
    public string? Error { get; init; }
    public bool HasAlpha { get; init; }
    /// <summary>The original PVRT chunk (from the "PVRT" magic), kept so the texture can be written into another archive unchanged.</summary>
    public byte[]? RawChunk { get; set; }
}
