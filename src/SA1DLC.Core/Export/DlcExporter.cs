// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
using SA1DLC.Core.Dlc;
using SA1DLC.Core.Vms;

namespace SA1DLC.Core.Export;

/// <summary>Result of an export: written paths plus the problems the validation step found (empty when the output is sound).</summary>
public sealed record ExportResult(string VmsPath, string VmiPath, IReadOnlyList<string> Errors)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>Writes a DLC as a VMS + VMI pair and re-reads the output to check it.</summary>
public static class DlcExporter
{
    /// <summary>VMI resource names hold at most 8 characters.</summary>
    public static string ResourceNameFor(string vmsPath)
    {
        string name = Path.GetFileNameWithoutExtension(vmsPath);
        return name.Length > 8 ? name[..8] : name;
    }

    public static VmiFile BuildVmi(DlcFile dlc, string vmsPath, int vmsLength, DateTime timestamp) =>
        VmiFile.ForDlc(new DlcFileInfo(dlc.Description, dlc.AppName, dlc.Identifier, (uint)vmsLength), ResourceNameFor(vmsPath), timestamp);

    /// <summary>Builds the encrypted VMS and the VMU file name (the VMI FileName) without touching the disk. Throws when the output fails validation.</summary>
    public static (byte[] Vms, string FileName) BuildVmuBytes(DlcFile dlc, DateTime? timestamp = null)
    {
        var vms = dlc.Write(true);
        var vmi = BuildVmi(dlc, "dlc", vms.Length, timestamp ?? DateTime.Now);
        var errors = DlcValidator.Validate(vms, vmi.ToBytes(), dlc);
        if (errors.Count > 0) throw new InvalidDataException("The DLC did not pass validation: " + string.Join(" ", errors));
        return (vms, vmi.FileName);
    }

    /// <summary>
    /// Writes <paramref name="vmsPath"/> (encrypted unless <paramref name="encrypt"/> is false) and a VMI with the same base name.
    /// The files are re-read afterwards; the problems found are returned, nothing is thrown for them.
    /// </summary>
    public static ExportResult Export(DlcFile dlc, string vmsPath, bool encrypt = true, DateTime? timestamp = null)
    {
        var vms = dlc.Write(encrypt);
        var vmi = BuildVmi(dlc, vmsPath, vms.Length, timestamp ?? DateTime.Now).ToBytes();
        string vmiPath = Path.ChangeExtension(vmsPath, ".VMI");
        File.WriteAllBytes(vmsPath, vms);
        File.WriteAllBytes(vmiPath, vmi);
        var errors = DlcValidator.Validate(File.ReadAllBytes(vmsPath), File.ReadAllBytes(vmiPath), dlc);
        return new ExportResult(vmsPath, vmiPath, errors);
    }
}

/// <summary>Structural checks of an exported DLC against the in-memory model it came from.</summary>
public static class DlcValidator
{
    public static List<string> Validate(byte[] vms, byte[]? vmi, DlcFile expected)
    {
        var errors = new List<string>();
        if (vms.Length % DlcFile.BlockSize != 0) errors.Add($"VMS size {vms.Length} is not a multiple of {DlcFile.BlockSize}.");
        DlcFile back;
        try { back = DlcFile.Read(vms); }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or ArgumentException)
        {
            errors.Add("The exported VMS cannot be read back: " + ex.Message);
            return errors;
        }

        var plain = (byte[])vms.Clone();
        if (back.Encrypted) VmsCrypto.Decrypt(plain.AsSpan(DlcFile.HeaderSize));
        uint stored = BinaryPrimitives.ReadUInt32LittleEndian(plain.AsSpan(0x2AC));
        if (stored != VmsChecksum.ComputeSignedSum(plain.AsSpan(DlcFile.ItemsOffset)))
            errors.Add("Stored checksum does not match the payload.");
        if (BinaryPrimitives.ReadUInt32LittleEndian(plain.AsSpan(0x48)) != (uint)(vms.Length - DlcFile.HeaderSize))
            errors.Add("Size field at 0x48 does not match the file length.");

        Compare(errors, "title", expected.Title, back.Title);
        Compare(errors, "description", expected.Description, back.Description);
        Compare(errors, "application name", expected.AppName, back.AppName);
        Compare(errors, "identifier", expected.Identifier, back.Identifier);
        Compare(errors, "region", expected.Region, back.Region);
        Compare(errors, "character flags",
            new[] { expected.EnableSonic, expected.EnableTails, expected.EnableKnuckles, expected.EnableGamma, expected.EnableAmy, expected.EnableBig, expected.EnableExtra1, expected.EnableExtra2 }.Select(b => b ? "1" : "0").Aggregate("", (a, b) => a + b),
            new[] { back.EnableSonic, back.EnableTails, back.EnableKnuckles, back.EnableGamma, back.EnableAmy, back.EnableBig, back.EnableExtra1, back.EnableExtra2 }.Select(b => b ? "1" : "0").Aggregate("", (a, b) => a + b));
        if (expected.Items.Count != back.Items.Count) errors.Add($"Item count {expected.Items.Count} became {back.Items.Count}.");
        else
            for (int i = 0; i < expected.Items.Count; i++)
            {
                var a = new byte[DlcObject.RecordSize]; var b = new byte[DlcObject.RecordSize];
                expected.Items[i].Write(a); back.Items[i].Write(b);
                if (!a.AsSpan().SequenceEqual(b)) errors.Add($"Item #{i} differs after re-reading.");
            }
        if (!expected.TextureData.AsSpan().SequenceEqual(back.TextureData)) errors.Add("Texture section differs after re-reading.");
        if (!expected.SoundData.AsSpan().SequenceEqual(back.SoundData)) errors.Add("Sound section differs after re-reading.");
        if (!expected.ModelData.AsSpan().TrimEnd((byte)0).SequenceEqual(back.ModelData.AsSpan().TrimEnd((byte)0))) errors.Add("Model section differs after re-reading.");
        if (!expected.IconPixels.AsSpan().SequenceEqual(back.IconPixels) || !expected.IconPalette.AsSpan().SequenceEqual(back.IconPalette))
            errors.Add("Icon differs after re-reading.");
        var el = expected.Languages; var bl = back.Languages;
        for (int l = 0; l < 5; l++)
            for (int i = 0; i < DlcFile.MessagesPerLanguage; i++)
            {
                if (l * DlcFile.MessagesPerLanguage + i >= expected.TextSlotCount) continue;
                string want = MessageLimits.Normalize(el[l][i], l == 0);
                if (want != bl[l][i] && el[l][i] != bl[l][i]) errors.Add($"Message {i} of language {l} differs after re-reading.");
            }
        if (back.ModelData.Length > 0)
            try { back.DecompressModel(); }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or IndexOutOfRangeException)
            { errors.Add("The model section does not decompress: " + ex.Message); }

        if (vmi is not null)
        {
            try
            {
                var v = VmiFile.Read(vmi);
                if (v.FileSize != (uint)vms.Length) errors.Add($"VMI size field {v.FileSize} does not match VMS length {vms.Length}.");
                if (vmi.Length != VmiFile.Size) errors.Add("VMI is not 108 bytes.");
                for (int i = 0; i < 4; i++)
                    if (vmi[i] != (vmi[0x50 + i] & "SEGA"u8[i])) { errors.Add("VMI checksum word does not match the resource name."); break; }
            }
            catch (InvalidDataException ex) { errors.Add("VMI: " + ex.Message); }
        }
        return errors;
    }

    private static void Compare<T>(List<string> errors, string what, T want, T got)
    {
        if (!EqualityComparer<T>.Default.Equals(want, got)) errors.Add($"{what}: '{want}' became '{got}'.");
    }
}

