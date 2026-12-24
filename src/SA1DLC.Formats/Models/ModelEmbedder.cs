// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using SA1DLC.Core.Compression;
using SA1DLC.Core.Dlc;
using SA1DLC.Formats.Textures;
namespace SA1DLC.Formats.Models;

/// <summary>A game model prepared for the DLC: the PRS model buffer and the source textures it uses (in their new order).</summary>
public sealed record EmbeddedModel(byte[] ModelPrs, IReadOnlyList<int> SourceTextureIds, int TriangleCount);

/// <summary>Builds the model buffer of a DLC from a model of the game (a copy with the textures it needs).</summary>
public static class ModelEmbedder
{
    /// <summary>Source texture ids used by textured materials, ascending.</summary>
    public static List<int> UsedTextures(NjObject root) =>
        root.Walk().Where(n => n.Model is not null).SelectMany(n => n.Model!.Materials).Where(m => m.UseTexture)
            .Select(m => m.TextureId).Distinct().OrderBy(i => i).ToList();

    /// <summary>
    /// Writes <paramref name="root"/> with the DLC base key. Used textures are renumbered to <paramref name="textureBase"/>, +1, ...
    /// (the position they take after the textures already in the DLC); ids outside <paramref name="sourceTextureCount"/> are left alone.
    /// </summary>
    public static EmbeddedModel Embed(NjObject root, int sourceTextureCount, int textureBase)
    {
        var used = UsedTextures(root).Where(i => i >= 0 && i < sourceTextureCount).ToList();
        var map = used.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => textureBase + x.i);
        var buffer = NjWriter.Write(root, DlcFile.ModelBaseKey, id => map.TryGetValue(id, out int n) ? n : id);
        int tris = root.Flatten().Sum(x => x.Model.TriangleCount);
        return new EmbeddedModel(Prs.Compress(buffer), used, tris);
    }
}
