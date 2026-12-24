// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using SA1DLC.Core.Dlc;
using SA1DLC.Formats.IO;
using SA1DLC.Formats.Models;
using SA1DLC.Formats.Textures;
namespace SA1DLC.App.Editing;

/// <summary>Edits of the DLC's embedded textures and model. Every change is one undoable step on the document.</summary>
public static class DlcAssetOps
{
    /// <summary>Largest side of an imported image. Bigger textures cost many VMU blocks (a 128x128 RGB565 texture is 32 KiB, 64 blocks).</summary>
    public const int MaxImageSize = 256;

    private static PvmFile ParseCurrent(DlcFile dlc) => dlc.TextureData.Length == 0 ? new PvmFile() : PvmFile.Parse(dlc.TextureData);

    private static byte[] BuildPvm(IReadOnlyList<PvmEntry> entries) => entries.Count == 0 ? Array.Empty<byte>() : PvmWriter.Build(entries);

    private static void SetTextures(DocumentViewModel doc, string name, byte[] data)
    {
        var dlc = doc.Dlc;
        byte[] old = dlc.TextureData;
        doc.EditDlc(name, () => dlc.TextureData = data, () => dlc.TextureData = old);
    }

    private static string SafeName(string name)
    {
        var chars = name.Where(c => c is >= ' ' and < (char)127).Take(27).ToArray();
        return chars.Length == 0 ? "texture" : new string(chars);
    }

    /// <summary>Appends a texture (a PVRT chunk) to the DLC's PVM archive and returns its index.</summary>
    public static int AddTexture(DocumentViewModel doc, string name, byte[] pvrt, string editName)
    {
        if (pvrt.Length < 16 || pvrt[0] != 'P' || pvrt[1] != 'V' || pvrt[2] != 'R' || pvrt[3] != 'T') throw new InvalidDataException("Not a PVRT texture.");
        var entries = PvmWriter.EntriesOf(ParseCurrent(doc.Dlc));
        uint gbix = entries.Count == 0 ? 1000u : entries.Max(e => e.GlobalIndex) + 1;
        entries.Add(new PvmEntry(SafeName(name), gbix, pvrt));
        SetTextures(doc, editName, BuildPvm(entries));
        return entries.Count - 1;
    }

    /// <summary>Converts an RGBA image to PVR (RGB565 or ARGB4444, square, power of two) and appends it.</summary>
    public static int AddImage(DocumentViewModel doc, string name, byte[] rgba, int width, int height, string editName)
    {
        int size = PvrEncoder.ChooseSize(width, height, MaxImageSize);
        return AddTexture(doc, name, PvrEncoder.Encode(rgba, width, height, size), editName);
    }

    /// <summary>Appends the textures of a .pvr file or the whole contents of a .pvm file. Returns how many were added.</summary>
    public static int AddPvrOrPvm(DocumentViewModel doc, string name, byte[] file, string editName)
    {
        if (PvmFile.LooksLikePvm(file))
        {
            var entries = PvmWriter.EntriesOf(ParseCurrent(doc.Dlc));
            var add = PvmFile.Parse(file);
            uint gbix = entries.Count == 0 ? 1000u : entries.Max(e => e.GlobalIndex) + 1;
            foreach (var t in add.Textures) entries.Add(new PvmEntry(t.Name, gbix++, t.RawChunk!));
            SetTextures(doc, editName, BuildPvm(entries));
            return add.Textures.Count;
        }
        int pvrt = file.AsSpan().IndexOf("PVRT"u8);
        if (pvrt < 0) throw new InvalidDataException("The file is not a PVR texture or a PVM archive.");
        var chunk = file.AsSpan(pvrt).ToArray();
        int len = (int)BitConverter.ToUInt32(chunk, 4) + 8;
        if (len > chunk.Length || len < 16) throw new InvalidDataException("The PVR texture is truncated.");
        AddTexture(doc, name, chunk[..len], editName);
        return 1;
    }

    /// <summary>Removes one texture. Models and sprite objects that use later textures keep their old numbers, so they must be checked afterwards.</summary>
    public static void RemoveTexture(DocumentViewModel doc, int index, string editName)
    {
        var entries = PvmWriter.EntriesOf(ParseCurrent(doc.Dlc));
        if (index < 0 || index >= entries.Count) throw new ArgumentOutOfRangeException(nameof(index));
        entries.RemoveAt(index);
        SetTextures(doc, editName, BuildPvm(entries));
    }

    /// <summary>Checks that a PRS buffer is a DLC model (pointer to a Basic NJS_OBJECT with the DLC key) and returns its triangle count.</summary>
    public static int ValidateModel(byte[] modelPrs)
    {
        var probe = new DlcFile { ModelData = modelPrs };
        var (buffer, offset) = probe.DecompressModel();
        var obj = NjObject.Read(new DataReader(buffer, DlcFile.ModelBaseKey), offset);
        int tris = obj.Flatten().Sum(x => x.Model.TriangleCount);
        if (tris == 0) throw new InvalidDataException("The model has no triangles.");
        return tris;
    }

    /// <summary>Replaces the DLC's model with a PRS buffer in the DLC's own format (validated first).</summary>
    public static int ReplaceModel(DocumentViewModel doc, byte[] modelPrs, string editName)
    {
        int tris = ValidateModel(modelPrs);
        SetModel(doc, modelPrs, editName);
        return tris;
    }

    /// <summary>
    /// Embeds a copy of a game model as the DLC's model. The textures it uses are appended to the DLC's archive (existing textures keep
    /// their numbers) and the model's texture numbers are renumbered to match. Returns the number of textures added.
    /// </summary>
    public static int UseGameModel(DocumentViewModel doc, NjObject root, PvmFile? sourceTextures, string editName)
    {
        var entries = PvmWriter.EntriesOf(ParseCurrent(doc.Dlc));
        var emb = ModelEmbedder.Embed(root, sourceTextures?.Textures.Count ?? 0, entries.Count);
        if (emb.TriangleCount == 0) throw new InvalidDataException("The model has no triangles.");
        uint gbix = entries.Count == 0 ? 1000u : entries.Max(e => e.GlobalIndex) + 1;
        foreach (int id in emb.SourceTextureIds)
        {
            var t = sourceTextures!.Textures[id];
            entries.Add(new PvmEntry(string.IsNullOrEmpty(t.Name) ? $"tex{id}" : SafeName(t.Name), gbix++, t.RawChunk ?? throw new InvalidDataException($"Texture {id} cannot be copied.")));
        }
        var dlc = doc.Dlc;
        byte[] oldModel = dlc.ModelData, oldTex = dlc.TextureData, newTex = BuildPvm(entries);
        doc.EditDlc(editName, () => { dlc.ModelData = emb.ModelPrs; dlc.TextureData = newTex; }, () => { dlc.ModelData = oldModel; dlc.TextureData = oldTex; });
        return emb.SourceTextureIds.Count;
    }

    private static void SetModel(DocumentViewModel doc, byte[] data, string editName)
    {
        var dlc = doc.Dlc;
        byte[] old = dlc.ModelData;
        doc.EditDlc(editName, () => dlc.ModelData = data, () => dlc.ModelData = old);
    }
}
