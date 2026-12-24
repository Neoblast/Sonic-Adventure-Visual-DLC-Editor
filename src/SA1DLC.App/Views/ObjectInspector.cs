// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SA1DLC.App.Editing;
using SA1DLC.App.Localization;
using SA1DLC.App.Services;
using SA1DLC.Core.Dlc;
using SA1DLC.Formats.Audio;
using SA1DLC.Rendering.Scene;
namespace SA1DLC.App.Views;

/// <summary>
/// Side panel with every field of the selected DLC record, its message text in all five languages, the sound or warp target,
/// a texture preview and the unknown fields under "Advanced". Edits go through <see cref="DocumentViewModel.Edit"/>.
/// </summary>
public sealed class ObjectInspector : UserControl
{
    private static readonly string[] LanguageKeys = { "Lang.Japanese", "Lang.English", "Lang.French", "Lang.Spanish", "Lang.German" };

    private readonly StackPanel _content = new() { Spacing = 4, Margin = new Thickness(8) };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _objectPanel = new() { Spacing = 4 };
    private readonly List<Action<DlcObject>> _refreshers = new();
    private readonly StackPanel _warpPanel = new() { Spacing = 2 };
    private readonly StackPanel _soundPanel = new() { Spacing = 2 };
    private readonly StackPanel _messagePanel = new() { Spacing = 2 };
    private readonly TextBox[] _messageBoxes = new TextBox[5];
    private readonly Image _preview = new() { Width = 96, Height = 96, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _previewText = new() { Foreground = Brushes.Gray };
    private readonly Button _goTo = new();
    private readonly Button _playSound = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _soundStatus = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, FontSize = 11 };
    private SoundResolution? _soundResolution;
    /// <summary>Supplies the game data folder used to find the game's MLT files for the Play button.</summary>
    public Func<string?> GameFolder { get; set; } = () => null;
    private DocumentViewModel? _doc;
    private Func<DlcSceneAssets>? _assets;
    private bool _updating;

    /// <summary>Raised by the "go to map" button.</summary>
    public event Action<DlcObject>? GoToMapRequested;

    public ObjectInspector()
    {
        Content = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = _content };
        _content.Children.Add(_info);
        _content.Children.Add(_objectPanel);
        BuildObjectPanel();
        Refresh();
    }

    public void Attach(DocumentViewModel? doc, Func<DlcSceneAssets> assets)
    {
        if (_doc is not null) _doc.Changed -= OnChanged;
        _doc = doc;
        _assets = assets;
        if (_doc is not null) _doc.Changed += OnChanged;
        Refresh();
    }

    private void OnChanged(DocumentChange change)
    {
        if (change is DocumentChange.Items or DocumentChange.Selection or DocumentChange.Filter) Refresh();
    }

    // ------------------------------------------------------------------ building

    private static TextBlock Header(string key) => new() { Text = Loc.Get(key), FontWeight = FontWeight.Bold, Margin = new Thickness(0, 8, 0, 2) };
    private static TextBlock Label(string key) => new() { Text = Loc.Get(key), Margin = new Thickness(0, 4, 0, 0) };

    private NumericUpDown Num(string key, decimal min, decimal max, Func<DlcObject, decimal> get, Action<DlcObject, decimal> set, double width = 100)
    {
        var box = new NumericUpDown { Minimum = min, Maximum = max, Increment = 1, FormatString = "0", Width = width, Value = 0, ShowButtonSpinner = false, HorizontalContentAlignment = HorizontalAlignment.Left };
        box.ValueChanged += (_, e) =>
        {
            if (_updating || _doc?.Selected is not { } o || e.NewValue is not { } v) return;
            _doc.Edit(o, Loc.Get(key), t => set(t, v), key + "#" + box.GetHashCode());
        };
        _refreshers.Add(o => box.Value = get(o));
        return box;
    }

    private Control Triple(string key, decimal min, decimal max, Func<DlcObject, int, decimal> get, Action<DlcObject, int, decimal> set, Func<DlcObject, int, string>? note = null)
    {
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(Label(key));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var notes = new TextBlock { Foreground = Brushes.Gray, FontSize = 11 };
        for (int i = 0; i < 3; i++)
        {
            int axis = i;
            row.Children.Add(Num(key, min, max, o => get(o, axis), (o, v) => set(o, axis, v), 86));
        }
        panel.Children.Add(row);
        if (note is not null)
        {
            panel.Children.Add(notes);
            _refreshers.Add(o => notes.Text = string.Join("   ", Enumerable.Range(0, 3).Select(i => note(o, i))));
        }
        return panel;
    }

    private CheckBox Flag(DlcObjectFlags flag, string text)
    {
        var box = new CheckBox { Content = text };
        box.IsCheckedChanged += (_, _) =>
        {
            if (_updating || _doc?.Selected is not { } o) return;
            bool on = box.IsChecked == true;
            _doc.Edit(o, text, t => t.Flags = on ? t.Flags | flag : t.Flags & ~flag);
        };
        _refreshers.Add(o => box.IsChecked = (o.Flags & flag) != 0);
        return box;
    }

    private ComboBox LevelCombo(Func<DlcObject, int> get, Action<DlcObject, byte> set, string name)
    {
        var combo = new ComboBox { Width = 240 };
        for (int i = 0; i < DlcLevels.Names.Count; i++) combo.Items.Add($"{i}: {DlcLevels.Names[i]}");
        combo.SelectionChanged += (_, _) =>
        {
            if (_updating || _doc?.Selected is not { } o || combo.SelectedIndex < 0) return;
            byte v = (byte)combo.SelectedIndex;
            _doc.Edit(o, name, t => set(t, v));
        };
        _refreshers.Add(o => { int v = get(o); combo.SelectedIndex = v < DlcLevels.Names.Count ? v : -1; });
        return combo;
    }

    private void BuildObjectPanel()
    {
        var p = _objectPanel;
        _goTo.Content = Loc.Get("Insp.GoToMap");
        _goTo.Click += (_, _) => { if (_doc?.Selected is { } o) GoToMapRequested?.Invoke(o); };
        p.Children.Add(_goTo);

        // Placement
        p.Children.Add(Header("Insp.Placement"));
        p.Children.Add(Label("Insp.Level"));
        p.Children.Add(LevelCombo(o => o.Level, (o, v) => o.Level = v, Loc.Get("Insp.Level")));
        p.Children.Add(Label("Insp.Act"));
        p.Children.Add(Num("Insp.Act", 0, 255, o => o.Act, (o, v) => o.Act = (byte)v));
        p.Children.Add(Label("Insp.Type"));
        var type = new ComboBox { Width = 240 };
        type.Items.Add(Loc.Get("Insp.TypeModel"));
        type.Items.Add(Loc.Get("Insp.TypeSprite"));
        type.Items.Add(Loc.Get("Insp.TypeInvisible"));
        type.SelectionChanged += (_, _) =>
        {
            if (_updating || _doc?.Selected is not { } o || type.SelectedIndex < 0) return;
            byte v = type.SelectedIndex switch { 0 => (byte)DlcObjectType.Model, 1 => (byte)DlcObjectType.Sprite, _ => (byte)DlcObjectType.Invisible };
            _doc.Edit(o, Loc.Get("Insp.Type"), t => t.ObjectType = v);
        };
        _refreshers.Add(o => type.SelectedIndex = o.ObjectType switch { (byte)DlcObjectType.Model => 0, (byte)DlcObjectType.Sprite => 1, (byte)DlcObjectType.Invisible => 2, _ => -1 });
        p.Children.Add(type);

        p.Children.Add(Triple("Insp.Position", short.MinValue, short.MaxValue,
            (o, i) => i == 0 ? o.X : i == 1 ? o.Y : o.Z,
            (o, i, v) => { short s = DocumentViewModel.ClampS16((double)v); if (i == 0) o.X = s; else if (i == 1) o.Y = s; else o.Z = s; }));
        p.Children.Add(Triple("Insp.Rotation", 0, 65535,
            (o, i) => i == 0 ? o.RotationX : i == 1 ? o.RotationY : o.RotationZ,
            (o, i, v) => { ushort s = (ushort)v; if (i == 0) o.RotationX = s; else if (i == 1) o.RotationY = s; else o.RotationZ = s; },
            (o, i) => $"{(i == 0 ? o.RotationX : i == 1 ? o.RotationY : o.RotationZ) * 360.0 / 65536.0:0.0}\u00B0"));
        var resetRotation = new Button { Content = Loc.Get("Insp.ResetRotation"), HorizontalAlignment = HorizontalAlignment.Left };
        resetRotation.Click += (_, _) => { if (_doc?.Selected is { } o) _doc.ResetRotation(o); };
        p.Children.Add(resetRotation);
        p.Children.Add(Triple("Insp.Scale", 0, 255,
            (o, i) => i == 0 ? o.ScaleX : i == 1 ? o.ScaleY : o.ScaleZ,
            (o, i, v) => { byte s = (byte)v; if (i == 0) o.ScaleX = s; else if (i == 1) o.ScaleY = s; else o.ScaleZ = s; },
            (o, i) => $"x{(i == 0 ? o.ScaleX : i == 1 ? o.ScaleY : o.ScaleZ) / 10.0:0.0}"));
        p.Children.Add(Triple("Insp.RotSpeed", -128, 127,
            (o, i) => i == 0 ? o.RotSpeedX : i == 1 ? o.RotSpeedY : o.RotSpeedZ,
            (o, i, v) => { sbyte s = (sbyte)v; if (i == 0) o.RotSpeedX = s; else if (i == 1) o.RotSpeedY = s; else o.RotSpeedZ = s; }));

        // Texture
        p.Children.Add(Header("Insp.Texture"));
        p.Children.Add(Num("Insp.Texture", 0, 255, o => o.Texture, (o, v) => o.Texture = (byte)v));
        p.Children.Add(_preview);
        p.Children.Add(_previewText);
        _refreshers.Add(UpdatePreview);

        // Behaviour
        p.Children.Add(Header("Insp.Behaviour"));
        foreach (var (flag, key) in new[]
        {
            (DlcObjectFlags.Solid, "Insp.Flag.Solid"), (DlcObjectFlags.Sound, "Insp.Flag.Sound"), (DlcObjectFlags.Message, "Insp.Flag.Message"),
            (DlcObjectFlags.CollisionOnly, "Insp.Flag.CollisionOnly"), (DlcObjectFlags.Warp, "Insp.Flag.Warp"),
            (DlcObjectFlags.Collectible, "Insp.Flag.Collectible"), (DlcObjectFlags.Timer, "Insp.Flag.Timer"), (DlcObjectFlags.Challenge, "Insp.Flag.Challenge"),
        })
            p.Children.Add(Flag(flag, Loc.Get(key)));
        p.Children.Add(Label("Insp.InternalId"));
        p.Children.Add(Num("Insp.InternalId", 0, 255, o => o.InternalId, (o, v) => o.InternalId = (byte)v));
        p.Children.Add(Label("Insp.Trigger"));
        p.Children.Add(Num("Insp.Trigger", 0, 255, o => o.TriggerDistance, (o, v) => o.TriggerDistance = (byte)v));

        // Message (flag dependent, but the text is always resolved so nothing is hidden)
        _messagePanel.Children.Add(Header("Insp.MessageHeader"));
        _messagePanel.Children.Add(Label("Insp.MessageIndex"));
        _messagePanel.Children.Add(Num("Insp.MessageIndex", 0, 255, o => o.Message, (o, v) => o.Message = (byte)v));
        for (int l = 0; l < 5; l++)
        {
            _messagePanel.Children.Add(new TextBlock { Text = Loc.Get(LanguageKeys[l]), Foreground = Brushes.Gray, FontSize = 11 });
            _messageBoxes[l] = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 28 };
            _messagePanel.Children.Add(_messageBoxes[l]);
        }
        _refreshers.Add(UpdateMessages);
        p.Children.Add(_messagePanel);

        // Warp / sound
        _warpPanel.Children.Add(Header("Insp.WarpTarget"));
        _warpPanel.Children.Add(Label("Insp.WarpLevel"));
        _warpPanel.Children.Add(LevelCombo(o => o.WarpLevelOrSoundbank, (o, v) => o.WarpLevelOrSoundbank = v, Loc.Get("Insp.WarpLevel")));
        _warpPanel.Children.Add(Label("Insp.WarpAct"));
        _warpPanel.Children.Add(Num("Insp.WarpAct", 0, 255, o => o.WarpActOrSoundId, (o, v) => o.WarpActOrSoundId = (byte)v));
        p.Children.Add(_warpPanel);
        _soundPanel.Children.Add(Header("Insp.SoundHeader"));
        _soundPanel.Children.Add(Label("Insp.SoundBank"));
        _soundPanel.Children.Add(Num("Insp.SoundBank", 0, 255, o => o.WarpLevelOrSoundbank, (o, v) => o.WarpLevelOrSoundbank = (byte)v));
        _soundPanel.Children.Add(Label("Insp.SoundId"));
        _soundPanel.Children.Add(Num("Insp.SoundId", 0, 255, o => o.WarpActOrSoundId, (o, v) => o.WarpActOrSoundId = (byte)v));
        _playSound.Content = Loc.Get("Snd.Play");
        _playSound.Click += async (_, _) => { if (_soundResolution is { } r) _soundStatus.Text = await ObjectSound.PlayAsync(r); };
        _soundPanel.Children.Add(_playSound);
        _soundPanel.Children.Add(_soundStatus);
        p.Children.Add(_soundPanel);

        // Advanced: everything not covered above
        var adv = new StackPanel { Spacing = 4, Margin = new Thickness(0, 4, 0, 0) };
        adv.Children.Add(Label("Insp.RawType"));
        adv.Children.Add(Num("Insp.RawType", 0, 255, o => o.ObjectType, (o, v) => o.ObjectType = (byte)v));
        adv.Children.Add(Label("Insp.Unknown3"));
        adv.Children.Add(Num("Insp.Unknown3", 0, 255, o => o.Unknown3, (o, v) => o.Unknown3 = (byte)v));
        adv.Children.Add(Label("Insp.RawByte16"));
        adv.Children.Add(Num("Insp.RawByte16", 0, 255, o => o.WarpLevelOrSoundbank, (o, v) => o.WarpLevelOrSoundbank = (byte)v));
        adv.Children.Add(Label("Insp.RawByte17"));
        adv.Children.Add(Num("Insp.RawByte17", 0, 255, o => o.WarpActOrSoundId, (o, v) => o.WarpActOrSoundId = (byte)v));
        adv.Children.Add(Label("Insp.RawFlags"));
        for (int bit = 0; bit < 8; bit++)
            adv.Children.Add(Flag((DlcObjectFlags)(1 << bit), Loc.Format("Insp.FlagBit", bit)));
        p.Children.Add(new Expander { Header = Loc.Get("Insp.Advanced"), Content = adv, Margin = new Thickness(0, 8, 0, 0) });
    }

    // ------------------------------------------------------------------ refreshing

    private void Refresh()
    {
        _updating = true;
        try
        {
            var o = _doc?.Selected;
            _info.IsVisible = o is null;
            _objectPanel.IsVisible = o is not null;
            if (o is null)
            {
                _info.Text = _doc is null ? Loc.Get("Insp.NoDocument") : DescribeDlc(_doc.Dlc) + "\n\n" + Loc.Get("Insp.NoSelection");
                return;
            }
            foreach (var r in _refreshers) r(o);
            _warpPanel.IsVisible = (o.Flags & DlcObjectFlags.Warp) != 0;
            _soundPanel.IsVisible = (o.Flags & DlcObjectFlags.Sound) != 0;
            if (_soundPanel.IsVisible && _doc is not null)
            {
                _soundResolution = ObjectSound.Resolve(_doc.Dlc, o, GameFolder());
                _playSound.IsEnabled = _soundResolution.IsPlayable;
                _soundStatus.Text = ObjectSound.Describe(_soundResolution);
            }
            _messagePanel.IsVisible = (o.Flags & DlcObjectFlags.Message) != 0 || o.Message != 0;
        }
        finally { _updating = false; }
    }

    private static string DescribeDlc(DlcFile d)
    {
        var chars = new List<string>();
        if (d.EnableSonic) chars.Add("Sonic");
        if (d.EnableTails) chars.Add("Tails");
        if (d.EnableKnuckles) chars.Add("Knuckles");
        if (d.EnableGamma) chars.Add("Gamma");
        if (d.EnableAmy) chars.Add("Amy");
        if (d.EnableBig) chars.Add("Big");
        if (d.EnableExtra1) chars.Add("Extra 1");
        if (d.EnableExtra2) chars.Add("Extra 2");
        return Loc.Format("Insp.InfoText", d.Title, d.Description, d.AppName, d.Identifier, string.Join(", ", chars), Loc.Get("Region." + d.Region),
            d.Items.Count, d.TextureData.Length, d.ModelData.Length, d.SoundData.Length, d.TextSlotCount);
    }

    private void UpdateMessages(DlcObject o)
    {
        var dlc = _doc!.Dlc;
        var langs = dlc.Languages;
        for (int l = 0; l < 5; l++)
        {
            string text = o.Message < DlcFile.MessagesPerLanguage ? langs[l][o.Message] : Loc.Get("Insp.OutOfRange");
            _messageBoxes[l].Text = string.IsNullOrEmpty(text) ? Loc.Get("Insp.Empty") : text;
        }
    }

    private void UpdatePreview(DlcObject o)
    {
        _preview.Source = null;
        var pvm = _assets?.Invoke().Textures;
        if (pvm is null || o.Texture >= pvm.Textures.Count) { _previewText.Text = Loc.Get("Insp.NoTexture"); return; }
        var tex = pvm.Textures[o.Texture];
        if (tex.Rgba is not { Length: > 0 } rgba || tex.Width <= 0 || tex.Height <= 0 || rgba.Length != tex.Width * tex.Height * 4)
        {
            _previewText.Text = tex.Error ?? Loc.Get("Insp.NoTexture");
            return;
        }
        var bmp = new WriteableBitmap(new PixelSize(tex.Width, tex.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        using (var fb = bmp.Lock())
            for (int y = 0; y < tex.Height; y++)
                Marshal.Copy(rgba, y * tex.Width * 4, fb.Address + y * fb.RowBytes, tex.Width * 4);
        _preview.Source = bmp;
        _previewText.Text = $"{(string.IsNullOrEmpty(tex.Name) ? "#" + o.Texture : tex.Name)}  {tex.Width}x{tex.Height}";
    }
}
