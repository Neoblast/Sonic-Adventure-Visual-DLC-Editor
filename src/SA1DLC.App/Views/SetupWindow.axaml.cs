// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using SA1DLC.App.Localization;
using SA1DLC.App.Services;
using SA1DLC.Formats.Detection;
using SA1DLC.Formats.Disc;
using SA1DLC.Formats.Settings;
namespace SA1DLC.App.Views;

/// <summary>Result of the setup dialog.</summary>
public sealed record SetupResult(string Folder, string Language);

/// <summary>First-run (and Settings) dialog that asks for the game data folder and shows the detected version.</summary>
public partial class SetupWindow : Window
{
    private static readonly (string Code, string Name)[] Languages = { ("en", "English"), ("es", "Español") };
    private GameDetectionResult? _detected;
    /// <summary>Set when the user pressed Continue; null when the dialog was cancelled.</summary>
    public SetupResult? Result { get; private set; }

    public SetupWindow() : this(null, "en", false) { }

    public SetupWindow(string? currentFolder, string language, bool isSettings)
    {
        InitializeComponent();
        Intro.Text = Loc.Get("Setup.Intro");
        ExitButton.Content = Loc.Get(isSettings ? "Setup.Cancel" : "Setup.Exit");
        foreach (var l in Languages) LanguageBox.Items.Add(l.Name);
        LanguageBox.SelectedIndex = Math.Max(0, Array.FindIndex(Languages, l => l.Code == language));
        var suggestion = AppEnvironment.SuggestedFolder();
        if (string.IsNullOrWhiteSpace(currentFolder) && suggestion is not null)
        {
            SuggestionText.Text = Loc.Format("Setup.Suggestion", suggestion);
            SuggestionText.IsVisible = true;
            currentFolder = suggestion;
        }
        PathBox.Text = currentFolder ?? "";
        PathBox.TextChanged += (_, _) => Validate();
        BrowseButton.Click += async (_, _) => await BrowseAsync();
        ContinueButton.Click += (_, _) => { Result = new SetupResult(PathBox.Text!.Trim(), Languages[Math.Max(0, LanguageBox.SelectedIndex)].Code); Close(Result); };
        ExitButton.Click += (_, _) => Close(null);
        GdiButton.Click += async (_, _) => await ImportGdiAsync();
        Closing += (_, _) => _cancel.Cancel();
        Validate();
    }

    private readonly CancellationTokenSource _cancel = new();

    /// <summary>The folder the extracted game files go to: inside the per-user application data folder, never next to the disc image.</summary>
    public static string ManagedFolderFor(string gdiPath)
    {
        string name = Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(gdiPath))) ?? "disc";
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        if (name.Length == 0) name = "disc";
        return Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath)!, "GameData", name);
    }

    private async Task ImportGdiAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.Get("Setup.PickGdi"), AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType(Loc.Get("Setup.GdiType")) { Patterns = new[] { "*.gdi", "*.GDI" } } },
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } gdi) return;
        string target = ManagedFolderFor(gdi);
        GdiButton.IsEnabled = ContinueButton.IsEnabled = false;
        GdiProgress.IsVisible = GdiStatus.IsVisible = true;
        GdiProgress.Value = 0;
        GdiStatus.Text = Loc.Format("Setup.Extracting", target);
        try
        {
            var progress = new Progress<ExtractProgress>(p =>
            {
                GdiProgress.Value = p.BytesTotal == 0 ? 0 : (double)p.BytesDone / p.BytesTotal;
                GdiStatus.Text = Loc.Format("Setup.ExtractingFile", p.CurrentFile, p.FilesDone, p.FilesTotal);
            });
            var result = await Task.Run(() => GdiExtractor.Extract(gdi, target, progress, _cancel.Token));
            GdiStatus.Text = Loc.Format("Setup.ExtractDone", result.Files, result.Bytes / (1024 * 1024)) + (result.Skipped.Count > 0 ? " " + Loc.Format("Setup.ExtractSkipped", result.Skipped.Count) : "");
            PathBox.Text = target;
        }
        catch (OperationCanceledException) { GdiStatus.Text = Loc.Get("Setup.ExtractCancelled"); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            GdiStatus.Text = Loc.Format("Setup.ExtractFailed", ex.Message);
        }
        finally
        {
            GdiButton.IsEnabled = true;
            GdiProgress.IsVisible = false;
            Validate();
        }
    }

    private async Task BrowseAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Loc.Get("Setup.PickTitle"), AllowMultiple = false });
        if (folders.Count > 0) PathBox.Text = folders[0].TryGetLocalPath() ?? PathBox.Text;
    }

    private void Validate()
    {
        string path = PathBox.Text?.Trim() ?? "";
        if (path.Length == 0)
        {
            StatusText.Text = Loc.Get("Setup.Empty");
            StatusText.Foreground = Brushes.Gray;
            ContinueButton.IsEnabled = false;
            return;
        }
        _detected = AppEnvironment.Detect(path);
        var r = _detected;
        string text = r.Message;
        if (r.Status == GameDetectionStatus.Unknown) text += " " + Loc.Get("Setup.UnknownWarn");
        StatusText.Text = text;
        StatusText.Foreground = r.Status switch
        {
            GameDetectionStatus.Known => Brushes.LightGreen,
            GameDetectionStatus.Probable => Brushes.Khaki,
            GameDetectionStatus.Unknown => Brushes.Orange,
            _ => Brushes.IndianRed,
        };
        ContinueButton.IsEnabled = r.Status != GameDetectionStatus.Invalid;
    }
}

