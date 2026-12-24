// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
namespace SA1DLC.Core.Vms;

/// <summary>What injecting a DLC into a VMU image would do. Nothing is written by planning.</summary>
public sealed record VmuInjectionPlan(string FileName, int BlocksNeeded, int BlocksFree, int BlocksUsed, bool ReplacesExisting, int ReplacedBlocks)
{
    /// <summary>Free blocks once the same-name file (if any) is gone.</summary>
    public int BlocksAvailable => BlocksFree + ReplacedBlocks;
    public bool CanFit => BlocksNeeded <= BlocksAvailable;
}

/// <summary>Backup, safe writing and the two high-level VMU tools (inject a DLC, write a captured save).</summary>
public static class VmuOperations
{
    /// <summary>Name of the live Sonic Adventure save file on a VMU.</summary>
    public const string Sa1SaveName = "SONICADV_INT";

    /// <summary>Copies <paramref name="imagePath"/> to <c>folder\name.yyyyMMdd-HHmmss.bak</c> and returns the new path. Never overwrites.</summary>
    public static string BackupImage(string imagePath, string backupFolder, DateTime now)
    {
        Directory.CreateDirectory(backupFolder);
        string baseName = Path.GetFileName(imagePath) + "." + now.ToString("yyyyMMdd-HHmmss");
        string target = Path.Combine(backupFolder, baseName + ".bak");
        for (int i = 2; File.Exists(target); i++) target = Path.Combine(backupFolder, $"{baseName}-{i}.bak");
        File.Copy(imagePath, target, overwrite: false);
        return target;
    }

    /// <summary>Writes to a temp file beside the target and then swaps it in, so a failure leaves the original intact.</summary>
    public static void WriteImageAtomically(string path, byte[] bytes)
    {
        string tmp = path + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    /// <summary>
    /// Captures a file as a template: the 32-byte directory entry followed by the file bytes.
    /// Returns null when the image has no such file.
    /// </summary>
    public static byte[]? ExtractTemplate(VmuImage image, string name = Sa1SaveName)
    {
        var e = image.Find(name);
        if (e is null) return null;
        var data = image.ReadFile(name);
        var t = new byte[VmuImage.EntrySize + data.Length];
        t[0] = e.FileType; t[1] = e.CopyFlag;
        BinaryPrimitives.WriteUInt16LittleEndian(t.AsSpan(0x1A), (ushort)e.HeaderOffset);
        System.Text.Encoding.Latin1.GetBytes(e.Name.PadRight(12)).CopyTo(t, 4);
        data.CopyTo(t, VmuImage.EntrySize);
        return t;
    }

    public static (string Name, byte FileType, byte CopyFlag, int HeaderOffset, byte[] Data) ParseTemplate(byte[] template)
    {
        if (template.Length <= VmuImage.EntrySize || (template.Length - VmuImage.EntrySize) % VmuImage.BlockSize != 0)
            throw new VmuException("The saved template is damaged (wrong size).");
        string name = System.Text.Encoding.Latin1.GetString(template, 4, 12).TrimEnd(' ', '\0');
        return (name, template[0], template[1], BinaryPrimitives.ReadUInt16LittleEndian(template.AsSpan(0x1A)), template[VmuImage.EntrySize..]);
    }

    /// <summary>Adds the template file to the image. With <paramref name="replace"/> an existing file of the same name is replaced.</summary>
    public static void ApplyTemplate(VmuImage image, byte[] template, bool replace, DateTime? timestamp = null)
    {
        var t = ParseTemplate(template);
        if (replace) image.ReplaceFile(t.Name, t.Data, t.FileType, t.CopyFlag, t.HeaderOffset, timestamp);
        else image.AddFile(t.Name, t.Data, t.FileType, t.CopyFlag, t.HeaderOffset, timestamp);
    }

    public static VmuInjectionPlan PlanDlcInjection(VmuImage image, byte[] vmsBytes, string vmuFileName)
    {
        VmuImage.ValidateName(vmuFileName);
        if (vmsBytes.Length == 0 || vmsBytes.Length % VmuImage.BlockSize != 0) throw new VmuException("The DLC size is not a multiple of 512 bytes.");
        var old = image.Find(vmuFileName);
        return new VmuInjectionPlan(vmuFileName, vmsBytes.Length / VmuImage.BlockSize, image.FreeBlocks, image.UsedBlocks, old is not null, old?.SizeBlocks ?? 0);
    }

    /// <summary>Writes the DLC as a data file (0x33, copyable, header offset 0, like the DLC files on a real VMU). Replaces a same-name file.</summary>
    public static void InjectDlc(VmuImage image, byte[] vmsBytes, string vmuFileName, DateTime? timestamp = null) =>
        image.ReplaceFile(vmuFileName, vmsBytes, VmuFileEntry.TypeData, VmuFileEntry.Copyable, 0, timestamp);
}
