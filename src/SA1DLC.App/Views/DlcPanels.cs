// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using System.Runtime.InteropServices;
using SA1DLC.App.Editing;
using SA1DLC.App.Localization;
using SA1DLC.App.Services;
using SA1DLC.Core.Dlc;
using SA1DLC.Formats.Audio;
using SA1DLC.Formats.Textures;
namespace SA1DLC.App.Views;

/// <summary>Shared plumbing of the tab panels: document attachment, refresh guard and layout helpers.</summary>
public abstract class DlcPanelBase : UserControl
{
    protected readonly StackPanel Root = new() { Spacing = 4, Margin = new Thickness(8) };
    protected DocumentViewModel? Doc;
    protected bool Updating;

    protected DlcPanelBase()
    {
        Content = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = Root };
    }

    public void Attach(DocumentViewModel? doc)
    {
        if (Doc is not null) Doc.Changed -= OnChanged;
        Doc = doc;
        if (Doc is not null) Doc.Changed += OnChanged;
        RefreshSafe();
    }

    private void OnChanged(DocumentChange change)
    {
        if (change is DocumentChange.Selection or DocumentChange.Items or DocumentChange.Filter or DocumentChange.Dlc or DocumentChange.Saved) RefreshSafe();
    }

    private void RefreshSafe()
    {
        bool prev = Updating;
        Updating = true;
        try { Refresh(); }
        finally { Updating = prev; }
    }

    protected abstract void Refresh();

    protected static TextBlock Header(string key) => new() { Text = Loc.Get(key), FontWeight = FontWeight.Bold, Margin = new Thickness(0, 8, 0, 2) };
    protected static TextBlock Label(string key) => new() { Text = Loc.Get(key), Margin = new Thickness(0, 4, 0, 0) };
    protected static TextBlock Note(string text) => new() { Text = text, Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap };
    protected TopLevel? Top => TopLevel.GetTopLevel(this);
}

// ====================================================================== messages

/// <summary>Editor of the 16 message slots in the five languages, with the size limits of the format.</summary>
public sealed class MessagesPanel : DlcPanelBase
{
    private static readonly string[] LanguageKeys = { "Lang.Japanese", "Lang.English", "Lang.French", "Lang.Spanish", "Lang.German" };
    private readonly ComboBox _slot = new() { Width = 200 };
    private readonly TextBox[] _boxes = new TextBox[5];
    private readonly TextBlock[] _counters = new TextBlock[5];
    private readonly TextBlock _usedBy = Note("");

    public MessagesPanel()
    {
        Root.Children.Add(Header("Msg.Header"));
        Root.Children.Add(Note(Loc.Get("Msg.Limits")));
        Root.Children.Add(Label("Msg.Slot"));
        for (int i = 0; i < DlcFile.MessagesPerLanguage; i++) _slot.Items.Add(Loc.Format("Msg.SlotItem", i));
        _slot.SelectedIndex = 0;
        _slot.SelectionChanged += (_, _) => { if (!Updating) Refresh(); };
        Root.Children.Add(_slot);
        Root.Children.Add(_usedBy);
        for (int l = 0; l < 5; l++)
        {
            int lang = l;
            Root.Children.Add(new TextBlock { Text = Loc.Get(LanguageKeys[l]), Margin = new Thickness(0, 6, 0, 0) });
            var box = new TextBox { AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap, MinHeight = 56 };
            box.TextChanged += (_, _) => OnTextChanged(lang, box);
            _boxes[l] = box;
            _counters[l] = Note("");
            Root.Children.Add(box);
            Root.Children.Add(_counters[l]);
        }
        Root.Children.Add(Note(Loc.Get("Msg.EscapeHelp")));
    }

    /// <summary>Selects the slot in the combo (used when the selected object has a message).</summary>
    public void ShowSlot(int slot)
    {
        if (slot >= 0 && slot < DlcFile.MessagesPerLanguage && _slot.SelectedIndex != slot) _slot.SelectedIndex = slot;
    }

    private void OnTextChanged(int lang, TextBox box)
    {
        if (Updating || Doc is null) return;
        int slot = Math.Max(0, _slot.SelectedIndex);
        var dlc = Doc.Dlc;
        string newText = (box.Text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        string old = dlc.Languages[lang][slot];
        if (old == newText) return;
        int oldCount = dlc.TextSlotCount;
        Doc.EditDlc(Loc.Get("Msg.Header"),
            () => { dlc.Languages[lang][slot] = newText; dlc.TextSlotCount = Math.Max(dlc.TextSlotCount, 5 * DlcFile.MessagesPerLanguage); },
            () => { dlc.Languages[lang][slot] = old; dlc.TextSlotCount = oldCount; },
            $"msg{lang}/{slot}");
        UpdateCounter(lang, slot, newText);
    }

    private void UpdateCounter(int lang, int slot, string text)
    {
        bool fits = MessageLimits.Fits(text, lang, slot);
        int bytes = MessageLimits.StoredBytes(text, lang, slot);
        _counters[lang].Text = Loc.Format(lang == 0 ? "Msg.CounterJp" : "Msg.Counter", text.Length, bytes) + (fits ? "" : "  " + Loc.Get("Msg.TooLong"));
        _counters[lang].Foreground = fits ? Brushes.Gray : Brushes.OrangeRed;
    }

    protected override void Refresh()
    {
        bool has = Doc is not null;
        Root.IsEnabled = has;
        if (Doc is null) return;
        int slot = Math.Max(0, _slot.SelectedIndex);
        for (int l = 0; l < 5; l++)
        {
            string text = Doc.Dlc.Languages[l][slot];
            if (_boxes[l].Text != text) _boxes[l].Text = text;
            UpdateCounter(l, slot, text);
        }
        int users = Doc.Items.Count(o => (o.Flags & DlcObjectFlags.Message) != 0 && o.Message == slot);
        _usedBy.Text = Loc.Format("Msg.UsedBy", users);
    }
}

// ====================================================================== sound

/// <summary>Lists the embedded MLT sound bank with playback of its samples, the objects that use sounds, and the game's own MLT/ADX audio.</summary>
public sealed class SoundPanel : DlcPanelBase
{
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ListBox _entries = new() { MaxHeight = 220 };
    private readonly StackPanel _objects = new() { Spacing = 2 };
    private readonly TextBlock _objectStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _stage = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _exportStatus = new() { TextWrapping = TextWrapping.Wrap };
    private MltFile? _mlt;
    private readonly AudioList _dlcSamples = new();
    private readonly AudioList _gameAudio = new();
    private readonly ComboBox _gameFiles = new();
    private string? _gameFolder;
    /// <summary>Supplies the game data folder used to look up the stage track files.</summary>
    public Func<string?> GameFolder { get; set; } = () => null;

    public SoundPanel()
    {
        Root.Children.Add(Header("Snd.Header"));
        Root.Children.Add(_summary);
        Root.Children.Add(_entries);
        Root.Children.Add(Header("Snd.Samples"));
        Root.Children.Add(_dlcSamples);
        var exportEntry = new Button { Content = Loc.Get("Snd.ExportEntry") };
        exportEntry.Click += async (_, _) => await ExportEntryAsync();
        Root.Children.Add(exportEntry);
        Root.Children.Add(_exportStatus);
        Root.Children.Add(Header("Snd.Objects"));
        Root.Children.Add(_objects);
        Root.Children.Add(_objectStatus);
        Root.Children.Add(Header("Snd.Stage"));
        Root.Children.Add(_stage);
        Root.Children.Add(Header("Snd.GameAudio"));
        Root.Children.Add(_gameFiles);
        _gameFiles.SelectionChanged += (_, _) => LoadGameFile();
        Root.Children.Add(_gameAudio);
        Root.Children.Add(Note(Loc.Get("Snd.RateNote")));
    }
    /// <summary>Verification only: scrolls the object list with its Play buttons into view.</summary>
    public void BringObjectsIntoView() => _objects.BringIntoView();
    /// <summary>Fills the file picker with the game's MLT and ADX files once per game folder.</summary>
    private void LoadGameFiles()
    {
        string? folder = GameFolder();
        if (folder == _gameFolder) return;
        _gameFolder = folder;
        string dir = folder is null ? "" : Path.Combine(folder, "SONICADV");
        _gameFiles.ItemsSource = Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir).Where(p => p.EndsWith(".mlt", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".adx", StringComparison.OrdinalIgnoreCase))
                .Select(p => Path.GetFileName(p)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList()
            : null;
        _gameAudio.SetItems(Array.Empty<AudioList.Item>());
    }
    private void LoadGameFile()
    {
        if (_gameFiles.SelectedItem is not string name || _gameFolder is null) { _gameAudio.SetItems(Array.Empty<AudioList.Item>()); return; }
        string path = Path.Combine(_gameFolder, "SONICADV", name);
        string stem = Path.GetFileNameWithoutExtension(name);
        try
        {
            if (name.EndsWith(".adx", StringComparison.OrdinalIgnoreCase))
            {
                var info = AdxDecoder.ReadInfo(File.ReadAllBytes(path));
                string label = Loc.Format("Snd.AdxLabel", name, info.Channels, info.SampleRate, (info.TotalSamples / (double)info.SampleRate).ToString("F1"));
                _gameAudio.SetItems(new[] { new AudioList.Item(label, () => AdxDecoder.Decode(File.ReadAllBytes(path)), stem) });
            }
            else _gameAudio.SetItems(SampleItems(File.ReadAllBytes(path), stem));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            string message = ex.Message;
            _gameAudio.SetItems(new[] { new AudioList.Item(message, () => throw new InvalidDataException(message), stem) });
        }
    }
    private static List<AudioList.Item> SampleItems(byte[] data, string stem)
    {
        var mlt = MltFile.Parse(data);
        return MltSamples.Enumerate(data, mlt).Select((s, i) => new AudioList.Item($"#{i}  {s.Label}", () => MltSamples.Decode(data, s), $"{stem}_b{s.BankIndex}_p{s.Program}_{i}")).ToList();
    }

    protected override void Refresh()
    {
        if (Doc is null) { _summary.Text = Loc.Get("Insp.NoDocument"); _entries.ItemsSource = null; _objects.Children.Clear(); _objectStatus.Text = ""; _stage.Text = ""; return; }
        MltFile? mlt = null;
        if (Doc.Dlc.SoundData.Length == 0) _summary.Text = Loc.Get("Snd.NoSound");
        else
            try
            {
                mlt = MltFile.Parse(Doc.Dlc.SoundData);
                _summary.Text = Loc.Format("Snd.Summary", mlt.Entries.Count, mlt.TotalSize) + (mlt.Warnings.Count > 0 ? "\n" + mlt.Warnings[0] : "");
            }
            catch (InvalidDataException ex) { _summary.Text = Loc.Format("Snd.Invalid", ex.Message); }
        _mlt = mlt;
        _entries.ItemsSource = mlt?.Entries.Select(e => $"#{e.Index}  {e.Tag}  bank {e.BankIndex}  " + (e.HasData ? $"file 0x{e.FileOffset:X}  size {e.FileLength}" : Loc.Get("Snd.NotStored")) + $"  (AICA RAM 0x{e.Offset:X}, {e.Size})").ToList();
        _dlcSamples.SetItems(mlt is null ? Array.Empty<AudioList.Item>() : SampleItems(Doc.Dlc.SoundData, "dlc"));
        LoadGameFiles();

        _objects.Children.Clear();
        _objectStatus.Text = "";
        var resolver = SoundResolver.ForGameFolder(Doc.Dlc.SoundData, GameFolder());
        for (int i = 0; i < Doc.Items.Count; i++)
        {
            var o = Doc.Items[i];
            if ((o.Flags & DlcObjectFlags.Sound) == 0) continue;
            var r = resolver.Resolve(o.WarpLevelOrSoundbank, o.WarpActOrSoundId, o.Level);
            var play = new Button { Content = Loc.Get("Snd.Play"), IsEnabled = r.IsPlayable, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(play, ObjectSound.Describe(r));
            play.Click += async (_, _) => _objectStatus.Text = await ObjectSound.PlayAsync(r);
            var text = new TextBlock { Text = Loc.Format("Snd.ObjectLine", i, DlcLevels.NameOf(o.Level), o.WarpLevelOrSoundbank, o.WarpActOrSoundId, ObjectSound.Describe(r)), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(play, Dock.Left);
            play.Margin = new Thickness(0, 0, 6, 0);
            row.Children.Add(play);
            row.Children.Add(text);
            _objects.Children.Add(row);
        }
        if (_objects.Children.Count == 0) _objects.Children.Add(new TextBlock { Text = Loc.Get("Snd.NoObjects"), TextWrapping = TextWrapping.Wrap });
        if (Doc.CurrentLevel >= 0 && MltFile.StageTracks.TryGetValue(Doc.CurrentLevel, out var file))
        {
            string? folder = GameFolder();
            string path = folder is null ? "" : Path.Combine(folder, "SONICADV", file);
            string info = File.Exists(path) ? SafeSummary(path) : Loc.Get("Snd.TrackMissing");
            _stage.Text = Loc.Format("Snd.StageLine", DlcLevels.NameOf(Doc.CurrentLevel), file, info);
        }
        else _stage.Text = Loc.Get("Snd.NoStage");
    }

    /// <summary>Saves the bytes of the selected MLT table entry as they are stored.</summary>
    private async Task ExportEntryAsync()
    {
        if (Doc is null || Top is null || _mlt is null || _entries.SelectedIndex < 0 || _entries.SelectedIndex >= _mlt.Entries.Count) { _exportStatus.Text = Loc.Get("Snd.SelectEntry"); return; }
        var e = _mlt.Entries[_entries.SelectedIndex];
        var data = Doc.Dlc.SoundData;
        if (!e.HasData || (long)e.FileOffset + e.FileLength > data.Length) { _exportStatus.Text = Loc.Get("Snd.EntryOutOfRange"); return; }
        var file = await Top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = Loc.Get("Snd.ExportEntry"), DefaultExtension = "bin", SuggestedFileName = $"mlt_{e.Index:D2}_{e.Tag}.bin" });
        if (file?.TryGetLocalPath() is not { } path) return;
        try { File.WriteAllBytes(path, data.AsSpan(e.FileOffset, e.FileLength).ToArray()); _exportStatus.Text = Loc.Format("Set.Exported", path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _exportStatus.Text = ex.Message; }
    }

    private static string SafeSummary(string path)
    {
        try
        {
            var m = MltFile.Parse(File.ReadAllBytes(path));
            return Loc.Format("Snd.TrackInfo", m.Entries.Count, m.TotalSize);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException) { return ex.Message; }
    }
}

// ====================================================================== settings

/// <summary>Header, characters, region, icon and the embedded texture/sound sections.</summary>
public sealed class SettingsPanel : DlcPanelBase
{
    private readonly TextBox _title = new() { MaxLength = 16 };
    private readonly TextBox _description = new() { MaxLength = 32 };
    private readonly TextBox _app = new() { MaxLength = 16 };
    private readonly NumericUpDown _id = new() { Minimum = 0, Maximum = 999, FormatString = "0", Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _fileWarning = new() { TextWrapping = TextWrapping.Wrap, Foreground = Avalonia.Media.Brushes.Orange, FontSize = 12 };
    private readonly CheckBox[] _chars = new CheckBox[8];
    private readonly ComboBox _region = new() { Width = 200 };
    private readonly Image _icon = new() { Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _sections = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private static readonly DlcRegion[] Regions = { DlcRegion.All, DlcRegion.Japan, DlcRegion.US, DlcRegion.Europe, DlcRegion.Disabled };

    /// <summary>Raised after the texture, sound or model section was replaced so the viewport can reload its assets.</summary>
    public event Action? SectionsChanged;

    public SettingsPanel()
    {
        Root.Children.Add(Header("Set.Header"));
        Root.Children.Add(Label("Set.Title")); Root.Children.Add(_title);
        Root.Children.Add(Label("Set.Description")); Root.Children.Add(_description);
        Root.Children.Add(Label("Set.AppName")); Root.Children.Add(_app);
        Root.Children.Add(Label("Set.Id")); Root.Children.Add(_id);
        Root.Children.Add(_fileWarning);
        Root.Children.Add(new TextBlock { Text = Loc.Get("Set.FileNumberHint"), TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Avalonia.Media.Brushes.Gray });
        Bind(_title, "title", d => d.Title, (d, v) => d.Title = v);
        Bind(_description, "description", d => d.Description, (d, v) => d.Description = v);
        Bind(_app, "app", d => d.AppName, (d, v) => d.AppName = v);
        _id.ValueChanged += (_, e) =>
        {
            if (Updating || Doc is null || e.NewValue is not { } v) return;
            uint nv = (uint)v, old = Doc.Dlc.Identifier;
            if (nv == old) return;
            var dlc = Doc.Dlc;
            Doc.EditDlc(Loc.Get("Set.Id"), () => dlc.Identifier = nv, () => dlc.Identifier = old, "id");
        };

        Root.Children.Add(Header("Set.Characters"));
        string[] names = { "Sonic", "Tails", "Knuckles", "Gamma", "Amy", "Big", "Extra 1", "Extra 2" };
        for (int i = 0; i < 8; i++)
        {
            int index = i;
            var box = new CheckBox { Content = names[i] };
            box.IsCheckedChanged += (_, _) =>
            {
                if (Updating || Doc is null) return;
                bool on = box.IsChecked == true, old = GetChar(Doc.Dlc, index);
                if (on == old) return;
                var dlc = Doc.Dlc;
                Doc.EditDlc(names[index], () => SetChar(dlc, index, on), () => SetChar(dlc, index, old));
            };
            _chars[i] = box;
            Root.Children.Add(box);
        }

        Root.Children.Add(Label("Set.Region"));
        foreach (var r in Regions) _region.Items.Add(Loc.Get("Region." + r));
        _region.SelectionChanged += (_, _) =>
        {
            if (Updating || Doc is null || _region.SelectedIndex < 0) return;
            var nv = Regions[_region.SelectedIndex]; var dlc = Doc.Dlc; var old = dlc.Region;
            if (nv == old) return;
            Doc.EditDlc(Loc.Get("Set.Region"), () => dlc.Region = nv, () => dlc.Region = old);
        };
        Root.Children.Add(_region);

        Root.Children.Add(Header("Set.Icon"));
        Root.Children.Add(_icon);
        var importIcon = new Button { Content = Loc.Get("Set.ImportIcon") };
        importIcon.Click += async (_, _) => await ImportIconAsync();
        Root.Children.Add(importIcon);
        Root.Children.Add(Note(Loc.Get("Set.IconHelp")));

        Root.Children.Add(Header("Set.Sections"));
        Root.Children.Add(_sections);
        Root.Children.Add(SectionButtons("Set.Textures", ".pvm", d => d.TextureData, (d, b) => d.TextureData = b, validate: b => { PvmFile.Parse(b); }));
        Root.Children.Add(SectionButtons("Set.Sound", ".mlt", d => d.SoundData, (d, b) => { d.SoundData = b; d.ContainsSound = b.Length > 0; }, validate: b => { MltFile.Parse(b); }));
        Root.Children.Add(Note(Loc.Get("Set.ModelNote")));
        Root.Children.Add(_status);
    }

    private static bool GetChar(DlcFile d, int i) => i switch
    {
        0 => d.EnableSonic, 1 => d.EnableTails, 2 => d.EnableKnuckles, 3 => d.EnableGamma, 4 => d.EnableAmy, 5 => d.EnableBig, 6 => d.EnableExtra1, _ => d.EnableExtra2,
    };

    private static void SetChar(DlcFile d, int i, bool v)
    {
        switch (i)
        {
            case 0: d.EnableSonic = v; break; case 1: d.EnableTails = v; break; case 2: d.EnableKnuckles = v; break; case 3: d.EnableGamma = v; break;
            case 4: d.EnableAmy = v; break; case 5: d.EnableBig = v; break; case 6: d.EnableExtra1 = v; break; default: d.EnableExtra2 = v; break;
        }
    }

    private void Bind(TextBox box, string key, Func<DlcFile, string> get, Action<DlcFile, string> set)
    {
        box.TextChanged += (_, _) =>
        {
            if (Updating || Doc is null) return;
            string nv = box.Text ?? "", old = get(Doc.Dlc);
            if (nv == old) return;
            var dlc = Doc.Dlc;
            Doc.EditDlc(Loc.Get("Set." + char.ToUpper(key[0]) + key[1..]), () => set(dlc, nv), () => set(dlc, old), key);
        };
    }

    private Control SectionButtons(string key, string ext, Func<DlcFile, byte[]> get, Action<DlcFile, byte[]> set, Action<byte[]> validate)
    {
        var import = new Button { Content = Loc.Get(key + ".Import") };
        var export = new Button { Content = Loc.Get(key + ".Export") };
        var clear = new Button { Content = Loc.Get("Set.Clear") };
        import.Click += async (_, _) =>
        {
            if (Doc is null || Top is null) return;
            var files = await Top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = Loc.Get(key + ".Import"), AllowMultiple = false });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
            try
            {
                var bytes = File.ReadAllBytes(path);
                validate(bytes);
                Replace(key, get, set, bytes);
                _status.Text = Loc.Format("Set.Imported", Path.GetFileName(path), bytes.Length);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
            { _status.Text = Loc.Format("Set.ImportFailed", ex.Message); }
        };
        export.Click += async (_, _) =>
        {
            if (Doc is null || Top is null || get(Doc.Dlc).Length == 0) { _status.Text = Loc.Get("Set.NothingToExport"); return; }
            var file = await Top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = Loc.Get(key + ".Export"), DefaultExtension = ext.TrimStart('.'), SuggestedFileName = "dlc" + ext });
            if (file?.TryGetLocalPath() is not { } path) return;
            try { File.WriteAllBytes(path, get(Doc.Dlc)); _status.Text = Loc.Format("Set.Exported", path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = ex.Message; }
        };
        clear.Click += (_, _) => { if (Doc is not null && get(Doc.Dlc).Length > 0) Replace(key, get, set, Array.Empty<byte>()); };
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { import, export, clear } };
    }

    private void Replace(string key, Func<DlcFile, byte[]> get, Action<DlcFile, byte[]> set, byte[] bytes)
    {
        var dlc = Doc!.Dlc;
        byte[] old = get(dlc);
        bool oldSound = dlc.ContainsSound;
        Doc.EditDlc(Loc.Get(key), () => set(dlc, bytes), () => { set(dlc, old); dlc.ContainsSound = oldSound; });
        SectionsChanged?.Invoke();
    }

    private async Task ImportIconAsync()
    {
        if (Doc is null || Top is null) return;
        var files = await Top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.Get("Set.ImportIcon"), AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("PNG") { Patterns = new[] { "*.png" } } },
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        try
        {
            using var stream = File.OpenRead(path);
            var (rgba, w, h) = DecodeImage(stream);
            var (palette, pixels) = IconQuantizer.Convert(rgba, w, h);
            var dlc = Doc.Dlc;
            var oldPal = (ushort[])dlc.IconPalette.Clone(); var oldPix = (byte[])dlc.IconPixels.Clone();
            Doc.EditDlc(Loc.Get("Set.Icon"), () => { dlc.IconPalette = palette; dlc.IconPixels = pixels; }, () => { dlc.IconPalette = oldPal; dlc.IconPixels = oldPix; });
            _status.Text = Loc.Format("Set.IconImported", w, h);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        { _status.Text = Loc.Format("Set.ImportFailed", ex.Message); }
    }

    /// <summary>Decodes an image file to RGBA8888 with Avalonia's own decoder (no System.Drawing).</summary>
    public static (byte[] Rgba, int Width, int Height) DecodeImage(Stream stream)
    {
        using var bmp = new Bitmap(stream);
        var size = bmp.PixelSize;
        using var wb = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        using (var fb = wb.Lock()) bmp.CopyPixels(fb, AlphaFormat.Unpremul);
        var rgba = new byte[size.Width * size.Height * 4];
        using (var fb = wb.Lock())
            for (int y = 0; y < size.Height; y++) Marshal.Copy(fb.Address + y * fb.RowBytes, rgba, y * size.Width * 4, size.Width * 4);
        return (rgba, size.Width, size.Height);
    }

    protected override void Refresh()
    {
        Root.IsEnabled = Doc is not null;
        if (Doc is null) return;
        var d = Doc.Dlc;
        if (_title.Text != d.Title) _title.Text = d.Title;
        if (_description.Text != d.Description) _description.Text = d.Description;
        if (_app.Text != d.AppName) _app.Text = d.AppName;
        _id.Value = d.Identifier;
        _fileWarning.Text = d.HasJapaneseIdWithOtherText ? Loc.Get("Set.FileNumberJapanese") : "";
        _fileWarning.IsVisible = d.HasJapaneseIdWithOtherText;
        for (int i = 0; i < 8; i++) _chars[i].IsChecked = GetChar(d, i);
        _region.SelectedIndex = Math.Max(0, Array.IndexOf(Regions, d.Region));
        var rgba = d.GetIconRgba();
        var bmp = new WriteableBitmap(new PixelSize(32, 32), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        using (var fb = bmp.Lock())
            for (int y = 0; y < 32; y++) Marshal.Copy(rgba, y * 128, fb.Address + y * fb.RowBytes, 128);
        _icon.Source = bmp;
        _sections.Text = Loc.Format("Set.SectionInfo", d.TextureData.Length, d.SoundData.Length, d.ModelData.Length);
    }
}


// ====================================================================== assets

/// <summary>Read-side view of everything embedded in the DLC: texture gallery with PNG export, model summary with export.</summary>
public sealed class AssetsPanel : DlcPanelBase
{
    private readonly StackPanel _gallery = new() { Spacing = 6 };
    private readonly TextBlock _model = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    /// <summary>Supplies the decoded assets of the open document (the viewport owns them).</summary>
    public Func<SA1DLC.Rendering.Scene.DlcSceneAssets> Assets { get; set; } = () => SA1DLC.Rendering.Scene.DlcSceneAssets.Empty;

    /// <summary>Raised after a texture or the model was added, replaced or removed so the viewport can reload its assets.</summary>
    public event Action? SectionsChanged;
    /// <summary>Raised when the user asks for the 3D model viewer.</summary>
    public event Action? ViewModelRequested;
    /// <summary>Raised when the user asks for the browser of the game's models.</summary>
    public event Action? BrowseModelsRequested;

    public AssetsPanel()
    {
        Root.Children.Add(Header("Assets.Textures"));
        var all = new Button { Content = Loc.Get("Assets.ExportAll") };
        all.Click += async (_, _) => await ExportAllAsync();
        var exportPvm = new Button { Content = Loc.Get("Assets.ExportPvm") };
        exportPvm.Click += async (_, _) => await ExportBytesAsync(Doc?.Dlc.TextureData, "pvm", "dlc_textures.pvm");
        var addImage = new Button { Content = Loc.Get("Assets.AddTexture") };
        addImage.Click += async (_, _) => await AddTextureAsync();
        Root.Children.Add(new WrapPanel { Children = { addImage, all, exportPvm } });
        Root.Children.Add(_gallery);
        Root.Children.Add(Header("Assets.Model"));
        Root.Children.Add(_model);
        var view = new Button { Content = Loc.Get("Assets.ViewModel") };
        view.Click += (_, _) => ViewModelRequested?.Invoke();
        var browse = new Button { Content = Loc.Get("Assets.BrowseModels") };
        browse.Click += (_, _) => BrowseModelsRequested?.Invoke();
        var import = new Button { Content = Loc.Get("Assets.ImportModel") };
        import.Click += async (_, _) => await ImportModelAsync();
        var export = new Button { Content = Loc.Get("Assets.ExportModel") };
        export.Click += async (_, _) => await ExportModelAsync();
        Root.Children.Add(new WrapPanel { Children = { view, browse, import, export } });
        Root.Children.Add(Note(Loc.Get("Assets.ModelHelp")));
        Root.Children.Add(_status);
    }

    public void ShowStatus(string text) => _status.Text = text;

    private async Task ExportBytesAsync(byte[]? bytes, string ext, string suggested)
    {
        if (Top is null || bytes is null || bytes.Length == 0) { _status.Text = Loc.Get("Set.NothingToExport"); return; }
        var file = await Top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = suggested, DefaultExtension = ext, SuggestedFileName = suggested });
        if (file?.TryGetLocalPath() is not { } path) return;
        try { File.WriteAllBytes(path, bytes); _status.Text = Loc.Format("Set.Exported", path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = ex.Message; }
    }

    private async Task AddTextureAsync()
    {
        if (Doc is null || Top is null) return;
        var files = await Top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.Get("Assets.AddTexture"), AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(Loc.Get("Assets.TextureFiles")) { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.pvr", "*.pvm" } },
            },
        });
        int added = 0;
        string? error = null;
        foreach (var item in files)
        {
            if (item.TryGetLocalPath() is not { } path) continue;
            try
            {
                string name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext is ".pvr" or ".pvm") added += DlcAssetOps.AddPvrOrPvm(Doc, name, File.ReadAllBytes(path), Loc.Get("Assets.AddTexture"));
                else
                {
                    using var stream = File.OpenRead(path);
                    var (rgba, w, h) = SettingsPanel.DecodeImage(stream);
                    DlcAssetOps.AddImage(Doc, name, rgba, w, h, Loc.Get("Assets.AddTexture"));
                    added++;
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
            { error = $"{Path.GetFileName(path)}: {ex.Message}"; }
        }
        _status.Text = error is null ? Loc.Format("Assets.TexturesAdded", added) : Loc.Format("Set.ImportFailed", error);
        if (added > 0) SectionsChanged?.Invoke();
    }

    private async Task ImportModelAsync()
    {
        if (Doc is null || Top is null) return;
        var files = await Top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = Loc.Get("Assets.ImportModel"), AllowMultiple = false });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        try
        {
            int tris = DlcAssetOps.ReplaceModel(Doc, File.ReadAllBytes(path), Loc.Get("Assets.ImportModel"));
            _status.Text = Loc.Format("Assets.ModelImported", Path.GetFileName(path), tris);
            SectionsChanged?.Invoke();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or IndexOutOfRangeException)
        { _status.Text = Loc.Format("Assets.ModelRejected", ex.Message); }
    }

    private void RemoveTexture(int index)
    {
        if (Doc is null) return;
        try { DlcAssetOps.RemoveTexture(Doc, index, Loc.Get("Assets.RemoveTexture")); _status.Text = Loc.Format("Assets.TextureRemoved", index); SectionsChanged?.Invoke(); }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException) { _status.Text = ex.Message; }
    }

    private static Bitmap? ToBitmap(PvrTexture t)
    {
        if (t.Rgba is not { Length: > 0 } rgba || t.Width <= 0 || t.Height <= 0 || rgba.Length != t.Width * t.Height * 4) return null;
        var bmp = new WriteableBitmap(new PixelSize(t.Width, t.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        using var fb = bmp.Lock();
        for (int y = 0; y < t.Height; y++) Marshal.Copy(rgba, y * t.Width * 4, fb.Address + y * fb.RowBytes, t.Width * 4);
        return bmp;
    }

    protected override void Refresh()
    {
        _gallery.Children.Clear();
        if (Doc is null) { _model.Text = Loc.Get("Insp.NoDocument"); return; }
        var assets = Assets();
        if (assets.Textures is not { } pvm || pvm.Textures.Count == 0) _gallery.Children.Add(Note(Loc.Get("Assets.NoTextures")));
        else
            for (int i = 0; i < pvm.Textures.Count; i++)
            {
                var t = pvm.Textures[i];
                int index = i;
                // Image on the left; name above a wrapping button row on the right, so the buttons never leave the panel.
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto") };
                var image = new Image { Width = 64, Height = 64, Stretch = Stretch.Uniform, Source = ToBitmap(t), Margin = new Thickness(0, 0, 8, 0) };
                Grid.SetRowSpan(image, 2);
                row.Children.Add(image);
                var info = new TextBlock { Text = $"#{i} {(string.IsNullOrEmpty(t.Name) ? "" : t.Name)}  {t.Width}x{t.Height}{(t.Error is null ? "" : "  " + t.Error)}", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(info, 1);
                row.Children.Add(info);
                var save = new Button { Content = "PNG" };
                save.Click += async (_, _) => await ExportOneAsync(index);
                var savePvr = new Button { Content = "PVR" };
                savePvr.Click += async (_, _) => await ExportBytesAsync(t.RawChunk, "pvr", (string.IsNullOrEmpty(t.Name) ? "texture" + index : t.Name) + ".pvr");
                var remove = new Button { Content = "X" };
                ToolTip.SetTip(remove, Loc.Get("Assets.RemoveTexture"));
                remove.Click += (_, _) => RemoveTexture(index);
                var buttons = new WrapPanel { Children = { save, savePvr, remove } };
                Grid.SetColumn(buttons, 1);
                Grid.SetRow(buttons, 1);
                row.Children.Add(buttons);
                _gallery.Children.Add(row);
            }
        var m = assets.Model;
        _model.Text = Doc.Dlc.ModelData.Length == 0 ? Loc.Get("Assets.NoModel")
            : m is null ? Loc.Format("Assets.ModelFailed", string.Join("; ", assets.Warnings))
            : Loc.Format("Assets.ModelInfo", Doc.Dlc.ModelData.Length, m.TriangleCount);
    }

    private async Task ExportOneAsync(int index)
    {
        if (Top is null || Assets().Textures is not { } pvm || index >= pvm.Textures.Count) return;
        var t = pvm.Textures[index];
        if (t.Rgba is null) { _status.Text = t.Error ?? ""; return; }
        var file = await Top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "PNG", DefaultExtension = "png", SuggestedFileName = (string.IsNullOrEmpty(t.Name) ? "texture" + index : t.Name) + ".png" });
        if (file?.TryGetLocalPath() is not { } path) return;
        try { File.WriteAllBytes(path, SA1DLC.Rendering.Imaging.PngWriter.Encode(t.Rgba, t.Width, t.Height)); _status.Text = Loc.Format("Set.Exported", path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = ex.Message; }
    }

    private async Task ExportAllAsync()
    {
        if (Top is null || Assets().Textures is not { } pvm || pvm.Textures.Count == 0) { _status.Text = Loc.Get("Set.NothingToExport"); return; }
        var folders = await Top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } dir) return;
        int n = 0;
        try
        {
            for (int i = 0; i < pvm.Textures.Count; i++)
            {
                var t = pvm.Textures[i];
                if (t.Rgba is null) continue;
                string name = string.IsNullOrEmpty(t.Name) ? "texture" : string.Concat(t.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                File.WriteAllBytes(Path.Combine(dir, $"{i:D2}_{name}.png"), SA1DLC.Rendering.Imaging.PngWriter.Encode(t.Rgba, t.Width, t.Height));
                n++;
            }
            _status.Text = Loc.Format("Assets.ExportedMany", n, dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = ex.Message; }
    }

    private async Task ExportModelAsync()
    {
        if (Doc is null || Top is null || Doc.Dlc.ModelData.Length == 0) { _status.Text = Loc.Get("Set.NothingToExport"); return; }
        var file = await Top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = Loc.Get("Assets.ExportModel"), DefaultExtension = "prs", SuggestedFileName = "dlc_model.prs" });
        if (file?.TryGetLocalPath() is not { } path) return;
        try { File.WriteAllBytes(path, Doc.Dlc.ModelData); _status.Text = Loc.Format("Set.Exported", path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = ex.Message; }
    }
}
