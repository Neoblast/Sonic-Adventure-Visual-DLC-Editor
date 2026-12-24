// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using SA1DLC.App.Localization;
using SA1DLC.App.Views;
using SA1DLC.Core.Dlc;
using SA1DLC.Core.Export;
using SA1DLC.Core.Vms;
using SA1DLC.Formats.Emulator;
using SA1DLC.Formats.Settings;
namespace SA1DLC.App.Services;

/// <summary>The Tools menu flows that write to a VMU image: write the captured 130-emblem save, capture it, inject the open DLC.</summary>
public static class VmuToolsService
{
    private static string AppDataFolder => Path.GetDirectoryName(AppSettings.DefaultPath)!;

    /// <summary>Where the captured save lives. It is user data and never part of the program or its source package.</summary>
    public static string TemplatePath(string? appDataFolder = null) =>
        Path.Combine(appDataFolder ?? AppDataFolder, "Templates", "sa1-130emblems.vmufile");

    public static string BackupFolder(string? appDataFolder = null) => Path.Combine(appDataFolder ?? AppDataFolder, "VmuBackups");

    /// <summary>Folder the picker opens in: the last used VMU, else Flycast's <c>data</c> folder, else null.</summary>
    public static string? DefaultVmuFolder(string? lastVmuPath, string? flycastPath)
    {
        if (!string.IsNullOrWhiteSpace(lastVmuPath) && Path.GetDirectoryName(lastVmuPath) is { Length: > 0 } last && Directory.Exists(last)) return last;
        if (!string.IsNullOrWhiteSpace(flycastPath) && Path.GetDirectoryName(flycastPath) is { Length: > 0 } dir)
        {
            string data = Path.Combine(dir, "data");
            if (Directory.Exists(data)) return data;
        }
        return null;
    }

    public static string Listing(VmuImage image) =>
        string.Join("\n", image.Files.Select(f => $"  {f.Name}: {f.SizeBlocks}"));

    // ------------------------------------------------------------------ flows

    /// <summary>Tools > Write a 130-emblem SA1 save. Returns a status line (or null when cancelled).</summary>
    public static async Task WriteEmblemSaveAsync(Window owner, AppSettings settings, string settingsPath, Action launchFlycast)
    {
        string tpl = TemplatePath();
        if (!File.Exists(tpl))
        {
            if (!await MessageDialog.ConfirmAsync(owner, Loc.Get("Vmu.EmblemTitle"), Loc.Get("Vmu.NoTemplate"))) return;
            if (!await CaptureAsync(owner, settings, settingsPath)) return;
        }
        byte[] template;
        try { template = File.ReadAllBytes(tpl); VmuOperations.ParseTemplate(template); }
        catch (Exception ex) when (ex is IOException or VmuException)
        {
            await MessageDialog.ShowAsync(owner, Loc.Get("Vmu.EmblemTitle"), Loc.Format("Vmu.TemplateBad", tpl, ex.Message));
            return;
        }
        var target = await OpenTargetAsync(owner, settings, settingsPath, Loc.Get("Vmu.EmblemTitle"));
        if (target is null) return;
        var (path, image) = target.Value;
        bool replace = image.Find(VmuOperations.Sa1SaveName) is not null;
        if (replace && !await MessageDialog.ConfirmAsync(owner, Loc.Get("Vmu.EmblemTitle"), Loc.Format("Vmu.ReplaceSave", VmuOperations.Sa1SaveName)))
            return;
        try { VmuOperations.ApplyTemplate(image, template, replace); }
        catch (VmuFullException ex)
        {
            await MessageDialog.ShowAsync(owner, Loc.Get("Vmu.EmblemTitle"), Loc.Format("Vmu.Full", ex.BlocksNeeded, ex.BlocksFree, Listing(image)));
            return;
        }
        await CommitAsync(owner, path, image, Loc.Get("Vmu.EmblemTitle"), Loc.Format("Vmu.SaveWritten", VmuOperations.Sa1SaveName), settings, launchFlycast);
    }

    /// <summary>Tools > Capture the save from a VMU. Returns true when the template was stored.</summary>
    public static async Task<bool> CaptureAsync(Window owner, AppSettings settings, string settingsPath)
    {
        string title = Loc.Get("Vmu.CaptureTitle");
        string? path = await PickImageAsync(owner, settings, settingsPath, title);
        if (path is null) return false;
        VmuImage image;
        try { image = VmuImage.Load(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VmuException)
        {
            await MessageDialog.ShowAsync(owner, title, Loc.Format("Vmu.BadImage", path, ex.Message));
            return false;
        }
        var template = VmuOperations.ExtractTemplate(image);
        if (template is null)
        {
            await MessageDialog.ShowAsync(owner, title, Loc.Format("Vmu.NoSave", VmuOperations.Sa1SaveName, path, Listing(image)));
            return false;
        }
        try
        {
            string tpl = TemplatePath();
            Directory.CreateDirectory(Path.GetDirectoryName(tpl)!);
            File.WriteAllBytes(tpl, template);
            await MessageDialog.ShowAsync(owner, title, Loc.Format("Vmu.Captured", VmuOperations.Sa1SaveName, template.Length / VmuImage.BlockSize, tpl));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await MessageDialog.ShowAsync(owner, title, Loc.Format("Dlc.SaveFailed", ex.Message));
            return false;
        }
    }

    /// <summary>Tools > Inject the current DLC into a VMU.</summary>
    public static async Task InjectDlcAsync(Window owner, DlcFile dlc, AppSettings settings, string settingsPath, Action launchFlycast) =>
        await InjectIntoAsync(owner, dlc, settings, settingsPath, launchFlycast, null);
    /// <summary>Injects the DLC into <paramref name="target"/>, or into a VMU image the user picks when it is null. Returns true when written.</summary>
    public static async Task<bool> InjectIntoAsync(Window owner, DlcFile dlc, AppSettings settings, string settingsPath, Action launchFlycast, string? target)
    {
        string title = Loc.Get("Vmu.InjectTitle");
        if (dlc.HasJapaneseIdWithOtherText)
        {
            uint suggested = 500 + dlc.Identifier;   // international range, the original DLCs use 5xx
            int answer = await MessageDialog.ChooseAsync(owner, Loc.Get("Vmu.JapaneseNumberTitle"),
                Loc.Format("Vmu.JapaneseNumberText", $"SONICADV_{dlc.Identifier:D3}", $"SONICADV_{suggested:D3}"),
                $"SONICADV_{suggested:D3}", $"SONICADV_{dlc.Identifier:D3}", Loc.Get("Dialog.Cancel"));
            if (answer is < 0 or 2) return false;
            if (answer == 0) dlc.Identifier = suggested;
        }
        byte[] vms; string name;
        try { (vms, name) = DlcExporter.BuildVmuBytes(dlc); }
        catch (InvalidDataException ex)
        {
            await MessageDialog.ShowAsync(owner, title, Loc.Format("Export.Problems", ex.Message));
            return false;
        }
        var opened = target is null ? await OpenTargetAsync(owner, settings, settingsPath, title) : await OpenPathAsync(owner, settings, target, title);
        if (opened is null) return false;
        var (path, image) = opened.Value;
        var plan = VmuOperations.PlanDlcInjection(image, vms, name);
        if (!plan.CanFit)
        {
            await MessageDialog.ShowAsync(owner, title, Loc.Format("Vmu.Full", plan.BlocksNeeded, plan.BlocksAvailable, Listing(image)));
            return false;
        }
        string question = Loc.Format("Vmu.InjectConfirm", name, plan.BlocksNeeded, plan.BlocksFree, plan.BlocksUsed, Path.GetFileName(path));
        if (plan.ReplacesExisting) question += "\n\n" + Loc.Format("Vmu.ReplaceDlc", name, plan.ReplacedBlocks);
        if (!await MessageDialog.ConfirmAsync(owner, title, question)) return false;
        VmuOperations.InjectDlc(image, vms, name);
        return await CommitAsync(owner, path, image, title, Loc.Format("Vmu.DlcWritten", name, plan.BlocksNeeded, image.FreeBlocks), settings, launchFlycast);
    }
    /// <summary>Removes a file from a VMU image after confirmation, with a backup. Returns true when written.</summary>
    public static async Task<bool> DeleteFileAsync(Window owner, AppSettings settings, string path, string fileName, Action launchFlycast)
    {
        string title = Loc.Get("Vmu.DeleteTitle");
        var opened = await OpenPathAsync(owner, settings, path, title);
        if (opened is null) return false;
        var (p, image) = opened.Value;
        if (image.Find(fileName) is not { } entry) return false;
        string extra = fileName == VmuOperations.Sa1SaveName ? "\n\n" + Loc.Get("Vmu.DeleteSaveWarning") : "";
        if (!await MessageDialog.ConfirmAsync(owner, title, Loc.Format("Vmu.DeleteConfirm", fileName, entry.SizeBlocks, Path.GetFileName(p)) + extra)) return false;
        image.RemoveFile(fileName);
        return await CommitAsync(owner, p, image, title, Loc.Format("Vmu.Deleted", fileName, image.FreeBlocks), settings, launchFlycast);
    }
    /// <summary>Reads a VMU image even while another program (Flycast) has it open.</summary>
    public static VmuImage LoadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buf = new byte[fs.Length];
        fs.ReadExactly(buf);
        return VmuImage.Load(buf);
    }
    private static async Task<(string Path, VmuImage Image)?> OpenPathAsync(Window owner, AppSettings settings, string path, string title)
    {
        if (FlycastLauncher.IsRunning(settings.FlycastPath))
        {
            await MessageDialog.ShowAsync(owner, title, Loc.Get("Vmu.FlycastRunning"));
            return null;
        }
        try { return (path, VmuImage.Load(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VmuException)
        {
            await MessageDialog.ShowAsync(owner, title, Loc.Format("Vmu.BadImage", path, ex.Message));
            return null;
        }
    }

    // ------------------------------------------------------------------ helpers

    private static async Task<(string Path, VmuImage Image)?> OpenTargetAsync(Window owner, AppSettings settings, string settingsPath, string title)
    {
        string? path = await PickImageAsync(owner, settings, settingsPath, title);
        if (path is null) return null;
        if (FlycastLauncher.IsRunning(settings.FlycastPath))
        {
            await MessageDialog.ShowAsync(owner, title, Loc.Get("Vmu.FlycastRunning"));
            return null;
        }
        try { return (path, VmuImage.Load(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VmuException)
        {
            await MessageDialog.ShowAsync(owner, title, Loc.Format("Vmu.BadImage", path, ex.Message));
            return null;
        }
    }

    private static async Task<string?> PickImageAsync(Window owner, AppSettings settings, string settingsPath, string title)
    {
        var options = new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(Loc.Get("Vmu.FileType")) { Patterns = new[] { "*.bin", "*.vmu" } },
                FilePickerFileTypes.All,
            },
        };
        if (DefaultVmuFolder(settings.LastVmuPath, settings.FlycastPath) is { } folder)
            options.SuggestedStartLocation = await owner.StorageProvider.TryGetFolderFromPathAsync(folder);
        var files = await owner.StorageProvider.OpenFilePickerAsync(options);
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return null;
        settings.LastVmuPath = path;
        settings.Save(settingsPath);
        return path;
    }

    private static async Task<bool> CommitAsync(Window owner, string path, VmuImage image, string title, string what, AppSettings settings, Action launchFlycast)
    {
        try
        {
            string backup = VmuOperations.BackupImage(path, BackupFolder(), DateTime.Now);
            VmuOperations.WriteImageAtomically(path, image.ToBytes());
            string text = what + "\n\n" + Loc.Format("Vmu.Done", path, backup);
            int pick = await MessageDialog.ChooseAsync(owner, title, text, Loc.Get("Vmu.LaunchFlycast"), Loc.Get("Vmu.Close"));
            if (pick == 0) launchFlycast();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await MessageDialog.ShowAsync(owner, title, Loc.Format("Vmu.WriteFailed", ex.Message));
            return false;
        }
    }
}
