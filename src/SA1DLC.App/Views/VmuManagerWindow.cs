// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using SA1DLC.App.Localization;
using SA1DLC.App.Services;
using SA1DLC.Core.Dlc;
using SA1DLC.Core.Vms;
using SA1DLC.Formats.Settings;
namespace SA1DLC.App.Views;
/// <summary>Tools &gt; VMU manager: pick a VMU image (.bin/.vmu), list its files with details (DLC title, ID, languages...), delete them and inject the open DLC.</summary>
public sealed class VmuManagerWindow : Window
{
    private readonly AppSettings _settings;
    private readonly string _settingsPath;
    private readonly Func<DlcFile?> _currentDlc;
    private readonly Action _launchFlycast;
    private readonly TextBox _path = new() { IsReadOnly = true, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _summary = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 4) };
    private readonly ListBox _list = new();
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas,Menlo,monospace"), FontSize = 12 };
    private readonly Button _inject = new() { Content = Loc.Get("VmuMgr.Inject") };
    private readonly Button _delete = new() { Content = Loc.Get("VmuMgr.Delete") };
    private VmuImage? _image;

    public sealed record Row(VmuFileEntry Entry, string Text)
    {
        public override string ToString() => Text;
    }

    public VmuManagerWindow(AppSettings settings, string settingsPath, Func<DlcFile?> currentDlc, Action launchFlycast)
    {
        _settings = settings; _settingsPath = settingsPath; _currentDlc = currentDlc; _launchFlycast = launchFlycast;
        Title = Loc.Get("VmuMgr.Title");
        Width = 980; Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var pick = new Button { Content = Loc.Get("VmuMgr.Pick") };
        var reload = new Button { Content = Loc.Get("VmuMgr.Reload") };
        pick.Click += async (_, _) => await PickAsync();
        reload.Click += (_, _) => Reload();
        _list.SelectionChanged += (_, _) => ShowInfo();
        _delete.Click += async (_, _) =>
        {
            if (_path.Text is not { Length: > 0 } p || _list.SelectedItem is not Row r) return;
            if (await VmuToolsService.DeleteFileAsync(this, _settings, p, r.Entry.Name, _launchFlycast)) Reload();
        };
        _inject.Click += async (_, _) =>
        {
            if (_path.Text is not { Length: > 0 } p || _currentDlc() is not { } dlc) return;
            if (await VmuToolsService.InjectIntoAsync(this, dlc, _settings, _settingsPath, _launchFlycast, p)) Reload();
        };
        var top = new DockPanel { Margin = new Thickness(8, 8, 8, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 0, 0, 0), Children = { pick, reload } };
        DockPanel.SetDock(buttons, Dock.Right);
        top.Children.Add(buttons); top.Children.Add(_path);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0), Children = { _inject, _delete } };
        var left = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(_summary, Dock.Top); DockPanel.SetDock(actions, Dock.Bottom);
        left.Children.Add(_summary); left.Children.Add(actions); left.Children.Add(_list);
        var right = new ScrollViewer { Margin = new Thickness(8), Content = _info };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        Grid.SetColumn(right, 1);
        grid.Children.Add(left); grid.Children.Add(right);
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top); root.Children.Add(grid);
        Content = root;
        _path.Text = settings.LastVmuPath is { Length: > 0 } last && File.Exists(last) ? last : "";
        Reload();
    }

    private async Task PickAsync()
    {
        var options = new FilePickerOpenOptions
        {
            Title = Loc.Get("VmuMgr.Pick"), AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType(Loc.Get("Vmu.FileType")) { Patterns = new[] { "*.bin", "*.vmu" } }, FilePickerFileTypes.All },
        };
        if (VmuToolsService.DefaultVmuFolder(_settings.LastVmuPath, _settings.FlycastPath) is { } folder)
            options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(folder);
        var files = await StorageProvider.OpenFilePickerAsync(options);
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        _settings.LastVmuPath = path;
        _settings.Save(_settingsPath);
        _path.Text = path;
        Reload();
    }

    /// <summary>Loads the selected image again (read-only, works while Flycast has it open).</summary>
    public void Reload()
    {
        _image = null;
        _list.ItemsSource = null;
        _info.Text = "";
        string? p = _path.Text;
        if (string.IsNullOrEmpty(p)) { _summary.Text = Loc.Get("VmuMgr.NoImage"); UpdateButtons(); return; }
        try { _image = VmuToolsService.LoadShared(p); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VmuException)
        {
            _summary.Text = Loc.Format("Vmu.BadImage", p, ex.Message);
            UpdateButtons();
            return;
        }
        _summary.Text = Loc.Format("VmuMgr.Summary", _image.Files.Count, _image.UsedBlocks, _image.FreeBlocks);
        _list.ItemsSource = _image.Files.OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => new Row(f, RowText(_image, f))).ToList();
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _delete.IsEnabled = _image is not null && _list.SelectedItem is Row;
        _inject.IsEnabled = _image is not null && _currentDlc() is not null;
    }

    private static DlcFile? TryDlc(VmuImage image, VmuFileEntry f)
    {
        if (!f.Name.StartsWith("SONICADV_", StringComparison.Ordinal) || f.Name == VmuOperations.Sa1SaveName) return null;
        try { return DlcFile.Read(image.ReadFile(f.Name)); }
        catch (Exception) { return null; }
    }

    private static string RowText(VmuImage image, VmuFileEntry f)
    {
        string kind = f.Name == VmuOperations.Sa1SaveName ? Loc.Get("VmuMgr.KindSave")
            : TryDlc(image, f) is { } d ? Loc.Format("VmuMgr.KindDlc", d.Title.Trim())
            : f.FileType == VmuFileEntry.TypeGame ? Loc.Get("VmuMgr.KindGame") : Loc.Get("VmuMgr.KindData");
        return $"{f.Name,-12}  {f.SizeBlocks,3} {Loc.Get("VmuMgr.Blocks")}  {kind}";
    }

    private void ShowInfo()
    {
        UpdateButtons();
        if (_image is null || _list.SelectedItem is not Row r) { _info.Text = ""; return; }
        var f = r.Entry;
        var sb = new StringBuilder();
        sb.AppendLine(Loc.Format("VmuMgr.InfoFile", f.Name, f.SizeBlocks, f.StartBlock, f.FileType == VmuFileEntry.TypeGame ? "game" : "data", f.Timestamp?.ToString("yyyy-MM-dd HH:mm:ss") ?? "-"));
        if (f.Name == VmuOperations.Sa1SaveName) sb.AppendLine().AppendLine(Loc.Get("VmuMgr.InfoSave"));
        else if (TryDlc(_image, f) is { } d)
        {
            uint fileNumber = uint.TryParse(f.Name.AsSpan(9), out uint n) ? n : d.Identifier;
            string[] langNames = { "JP", "EN", "FR", "ES", "DE" };
            var langs = d.Languages.Select((l, i) => (Name: langNames[i], Count: l.Count(s => !string.IsNullOrWhiteSpace(s)))).Where(x => x.Count > 0).Select(x => $"{x.Name} {x.Count}");
            string[] charNames = { "Sonic", "Tails", "Knuckles", "Gamma", "Amy", "Big" };
            bool[] chars = { d.EnableSonic, d.EnableTails, d.EnableKnuckles, d.EnableGamma, d.EnableAmy, d.EnableBig };
            var levels = d.Items.Select(o => DlcLevels.NameOf(o.Level)).Distinct();
            sb.AppendLine();
            sb.AppendLine(Loc.Format("VmuMgr.InfoDlc", d.Title.Trim(), d.Description.Trim(), d.AppName.Trim(), d.Identifier, fileNumber, Loc.Get("Region." + d.Region),
                string.Join(", ", charNames.Where((_, i) => chars[i])), d.Items.Count, string.Join(", ", levels),
                d.TextureData.Length > 0 ? Loc.Get("Dialog.Yes") : Loc.Get("Dialog.No"),
                d.SoundData.Length > 0 ? Loc.Get("Dialog.Yes") : Loc.Get("Dialog.No"),
                d.ModelData.Length > 0 ? Loc.Get("Dialog.Yes") : Loc.Get("Dialog.No"),
                string.Join(", ", langs)));
            bool otherText = d.Languages.Skip(1).Any(l => l.Any(s => !string.IsNullOrWhiteSpace(s)));
            if (fileNumber < DlcFile.FirstInternationalId && otherText) sb.AppendLine().AppendLine(Loc.Get("Set.FileNumberJapanese"));
            int lang = _settings.Language == "es" ? 3 : 1;
            var first = new[] { lang, 1, 0 }.Select(i => d.Languages[i].FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))).FirstOrDefault(s => s is not null);
            if (first is not null) sb.AppendLine().AppendLine(Loc.Get("VmuMgr.FirstMessage")).AppendLine(first.Replace('\t', ' '));
        }
        _info.Text = sb.ToString();
    }
}
