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
using SA1DLC.App.Localization;
using SA1DLC.Formats.GameData;
using SA1DLC.Formats.Models;
using SA1DLC.Formats.Textures;
using SA1DLC.Rendering.Camera;
using SA1DLC.Rendering.Scene;
namespace SA1DLC.App.Views;

/// <summary>Window with a textured 3D view of one model and an orbit camera (left drag rotates, right/middle drag pans, wheel zooms, Reset view re-frames).</summary>
public class ModelViewerWindow : Window
{
    protected readonly MapViewport View = new() { MinWidth = 300, MinHeight = 300 };
    protected readonly TextBlock Info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 4) };
    private readonly CheckBox _textured = new() { Content = Loc.Get("Model.Textured"), IsChecked = true, Margin = new Thickness(8, 0) };

    public MapViewport Viewport => View;

    public ModelViewerWindow(string title, MapMesh? mesh, PvmFile? textures, string info) : this()
    {
        Title = title;
        Show3D(mesh, textures);
        Info.Text = info;
    }

    protected ModelViewerWindow()
    {
        Width = 760; Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        View.OrbitMode = true;
        _textured.IsCheckedChanged += (_, _) => View.Options.Textured = _textured.IsChecked == true;
        View.Options.ClearColor = new System.Numerics.Vector3(0.28f, 0.30f, 0.36f);
        var reset = new Button { Content = Loc.Get("Model.ResetView"), Margin = new Thickness(8, 0) };
        reset.Click += (_, _) => View.ResetView();
        var bottom = new StackPanel { Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { _textured, reset } }, Info, new TextBlock { Text = Loc.Get("Model.Help"), Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(8, 0, 8, 6), TextWrapping = TextWrapping.Wrap } } };
        DockPanel.SetDock(bottom, Dock.Bottom);
        Content = BuildContent(bottom);
    }

    protected virtual Control BuildContent(Control bottom) => new DockPanel { Children = { bottom, View } };

    protected void Show3D(MapMesh? mesh, PvmFile? textures)
    {
        View.SetMap(mesh, textures);
    }
}
/// <summary>Browser of the game's models: pick one, choose its texture archive, look at it textured and use it as the DLC's model.</summary>
public sealed class GameModelWindow : ModelViewerWindow
{
    /// <summary>One entry of the texture archive list. Suggested archives (same name as the model, or the usual archive of its file) are starred and listed first.</summary>
    public sealed record TextureChoice(string? Name, bool Suggested)
    {
        public override string ToString() => Name is null ? Loc.Get("Models.NoTexture") : Suggested ? "\u2605 " + Name : Name;
    }
    private const string Letters = "#ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private readonly GameDataLoader _loader;
    private readonly Func<NjObject, PvmFile?, string, string>? _assign;
    private readonly Func<bool>? _hasModel;
    private readonly TextBox _search = new() { Watermark = Loc.Get("Models.Search") };
    private readonly WrapPanel _letters = new() { Orientation = Orientation.Horizontal };
    private readonly ListBox _list = new();
    private readonly TextBox _texSearch = new() { Watermark = Loc.Get("Models.TextureSearch") };
    private readonly ComboBox _textures = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _use = new() { Content = Loc.Get("Models.Use") };
    private readonly TextBlock _useNote = new() { Text = Loc.Get("Models.OneModelNote"), TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Brushes.Gray };
    private readonly IReadOnlyList<CatalogModel> _all;
    private readonly List<string> _archives;
    private List<string> _suggested = new();
    private List<CatalogModel> _shown = new();
    private NjObject? _object;
    private PvmFile? _pvm;
    private string? _pvmName;
    private CatalogModel? _current;
    private bool _suppress;
    private int _serial;
    /// <summary>Set by the verification mode instead of showing the "add the textures?" question: 0 = add them, 1 = model only, 2 = cancel.</summary>
    public int? AutoTextureAnswer { get; set; }
    /// <summary>The texture archive currently selected, or null.</summary>
    public string? SelectedTextureArchive => _pvmName;
    public IReadOnlyList<string> SuggestedTextures => _suggested;

    /// <param name="assign">Embeds the model in the open DLC and returns a message, or null to hide the button (no DLC open).</param>
    /// <param name="hasModel">Tells whether the open DLC already has a model; using a game model then asks for confirmation because it replaces it.</param>
    public GameModelWindow(string gameFolder, Func<NjObject, PvmFile?, string, string>? assign, Func<bool>? hasModel = null)
    {
        _hasModel = hasModel;
        _loader = new GameDataLoader(gameFolder);
        _assign = assign;
        _all = ModelCatalog.Available(_loader).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Group).ToList();
        _archives = _loader.TextureArchiveNames().ToList();
        Title = Loc.Get("Models.Title");
        foreach (char c in Letters)
        {
            var b = new Button { Content = c.ToString(), Padding = new Thickness(5, 1), Margin = new Thickness(1), FontSize = 11, MinWidth = 22 };
            b.Click += (_, _) => JumpTo(c);
            _letters.Children.Add(b);
        }
        FillTextures();
        _use.IsEnabled = false;
        _use.IsVisible = assign is not null;
        _search.TextChanged += (_, _) => Filter();
        _texSearch.TextChanged += (_, _) => FillTextures();
        _list.SelectionChanged += async (_, _) => await OnSelectedAsync();
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyModifiers != Avalonia.Input.KeyModifiers.None) return;
            string k = e.Key.ToString();
            char? c = k.Length == 1 && char.IsLetter(k[0]) ? k[0] : k.Length == 2 && k[0] == 'D' && char.IsDigit(k[1]) ? '#' : null;
            if (c is { } ch) { JumpTo(ch); e.Handled = true; }
        };
        _textures.SelectionChanged += async (_, _) => { if (!_suppress) await ReloadTexturesAsync(); };
        _use.Click += async (_, _) => await UseAsync();
        Filter();
        Info.Text = _all.Count == 0 ? Loc.Get("Models.None") : Loc.Format("Models.Count", _all.Count);
    }
    protected override Control BuildContent(Control bottom)
    {
        var left = new DockPanel { Margin = new Thickness(6) };
        var top = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 4), Children = { _search, _letters } };
        DockPanel.SetDock(top, Dock.Top);
        var tex = new StackPanel { Spacing = 4, Margin = new Thickness(0, 4, 0, 0), Children = { new TextBlock { Text = Loc.Get("Models.Texture"), TextWrapping = TextWrapping.Wrap }, _texSearch, _textures, _use, _useNote } };
        DockPanel.SetDock(tex, Dock.Bottom);
        left.Children.Add(top); left.Children.Add(tex); left.Children.Add(_list);
        var right = new DockPanel { Children = { bottom, View } };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("340,*") };
        Grid.SetColumn(right, 1);
        grid.Children.Add(left); grid.Children.Add(right);
        Width = 1100; Height = 720;
        return grid;
    }
    private void Filter()
    {
        string q = _search.Text?.Trim() ?? "";
        _shown = _all.Where(m => q.Length == 0 || m.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || m.Group.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        _list.ItemsSource = _shown;
        var present = new HashSet<char>(_shown.Select(m => Initial(m.Name)));
        foreach (var b in _letters.Children.OfType<Button>()) b.IsEnabled = present.Contains(((string)b.Content!)[0]);
    }
    private static char Initial(string name) => name.Length > 0 && char.IsLetter(name[0]) ? char.ToUpperInvariant(name[0]) : '#';
    /// <summary>Selects the next shown model whose name starts with <paramref name="letter"/> ('#' = not a letter), wrapping around.</summary>
    public bool JumpTo(char letter)
    {
        if (_shown.Count == 0) return false;
        int start = _list.SelectedIndex;
        bool sameLetter = start >= 0 && start < _shown.Count && Initial(_shown[start].Name) == letter;
        for (int i = 0; i < _shown.Count; i++)
        {
            int idx = ((sameLetter ? start + 1 : 0) + i) % _shown.Count;
            if (Initial(_shown[idx].Name) != letter) continue;
            _list.SelectedIndex = idx;
            _list.ScrollIntoView(idx);
            _list.Focus();
            return true;
        }
        return false;
    }
    /// <summary>Rebuilds the archive list: "no texture", the suggestions for the current model, then every archive matching the filter.</summary>
    private void FillTextures()
    {
        string q = _texSearch.Text?.Trim() ?? "";
        bool Match(string n) => q.Length == 0 || n.Contains(q, StringComparison.OrdinalIgnoreCase);
        var items = new List<TextureChoice> { new(null, false) };
        items.AddRange(_suggested.Where(Match).Select(n => new TextureChoice(n, true)));
        items.AddRange(_archives.Where(n => Match(n) && !_suggested.Contains(n, StringComparer.OrdinalIgnoreCase)).Select(n => new TextureChoice(n, false)));
        _suppress = true;
        _textures.ItemsSource = items;
        int sel = items.FindIndex(t => t.Name is not null && string.Equals(t.Name, _pvmName, StringComparison.OrdinalIgnoreCase));
        _textures.SelectedIndex = sel >= 0 ? sel : 0;
        _suppress = false;
    }
    /// <summary>The first suggested archive that has enough textures for every texture number the model uses; otherwise the first that loads.</summary>
    private (string? Name, PvmFile? Pvm) DefaultTexture(NjObject obj)
    {
        var used = ModelEmbedder.UsedTextures(obj);
        int need = used.Count == 0 ? 0 : used.Max() + 1;
        (string?, PvmFile?) fallback = (null, null);
        foreach (var name in _suggested)
        {
            if (_loader.LoadTextures(name) is not { } pvm) continue;
            if (pvm.Textures.Count >= need) return (name, pvm);
            if (fallback.Item1 is null) fallback = (name, pvm);
        }
        return fallback;
    }
    /// <summary>Selects a model programmatically (used by the verification mode). Returns false when the model cannot be shown.</summary>
    public async Task<bool> ShowAsync(CatalogModel m)
    {
        _current = m;
        int serial = ++_serial;
        try
        {
            var obj = await Task.Run(() => _loader.LoadObject(m));
            _suggested = TextureSuggester.Suggest(m, _archives);
            var (texName, pvm) = await Task.Run(() => DefaultTexture(obj));
            if (serial != _serial) return false;
            _object = obj;
            _pvmName = texName;
            _pvm = pvm;
            FillTextures();
            Render(m);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException)
        {
            _object = null; _use.IsEnabled = false;
            Info.Text = Loc.Format("Models.Failed", m.Name, ex.Message);
            return false;
        }
    }
    private async Task OnSelectedAsync()
    {
        if (_list.SelectedItem is CatalogModel m) await ShowAsync(m);
    }
    /// <summary>Selects a texture archive by name (used by the verification mode).</summary>
    public async Task SelectTextureAsync(string? name)
    {
        _pvmName = name;
        _pvm = name is null ? null : await Task.Run(() => _loader.LoadTextures(name));
        FillTextures();
        if (_current is not null) Render(_current);
    }
    private async Task ReloadTexturesAsync()
    {
        if (_object is null || _current is null) return;
        await SelectTextureAsync((_textures.SelectedItem as TextureChoice)?.Name);
    }
    /// <summary>Uses the model in the DLC. When it uses textures, asks whether to add them to the DLC's texture archive too.</summary>
    public async Task<string?> UseAsync()
    {
        if (_object is null || _current is null || _assign is null) return null;
        if (AutoTextureAnswer is null && _hasModel?.Invoke() == true
            && !await MessageDialog.ConfirmAsync(this, Loc.Get("Models.ReplaceTitle"), Loc.Format("Models.ReplaceText", _current.Name))) return null;
        var used = ModelEmbedder.UsedTextures(_object);
        PvmFile? textures = null;
        if (used.Count > 0)
        {
            int copyable = _pvm is null ? 0 : used.Count(i => i >= 0 && i < _pvm.Textures.Count);
            int answer;
            if (copyable == 0)
                answer = AutoTextureAnswer ?? (await MessageDialog.ConfirmAsync(this, Loc.Get("Models.TexturesTitle"), Loc.Format("Models.NoTexturesText", used.Count)) ? 1 : 2);
            else
            {
                long bytes = used.Where(i => i >= 0 && i < _pvm!.Textures.Count).Sum(i => (long)(_pvm!.Textures[i].RawChunk?.Length ?? 0));
                answer = AutoTextureAnswer ?? await MessageDialog.ChooseAsync(this, Loc.Get("Models.TexturesTitle"),
                    Loc.Format("Models.AddTexturesText", copyable, _pvmName ?? "", (bytes + 511) / 512),
                    Loc.Get("Models.AddTextures"), Loc.Get("Models.ModelOnly"), Loc.Get("Dialog.Cancel"));
            }
            if (answer is 2 or < 0) return null;
            if (answer == 0) textures = _pvm;
        }
        string msg = _assign(_object, textures, _current.Name);
        Info.Text = msg;
        return msg;
    }
    private void Render(CatalogModel m)
    {
        if (_object is null) return;
        var mesh = SA1DLC.Rendering.Scene.MapMeshBuilder.BuildFromObject(_object);
        Show3D(mesh.TriangleCount == 0 ? null : mesh, _pvm);
        int used = ModelEmbedder.UsedTextures(_object).Count;
        _use.IsEnabled = mesh.TriangleCount > 0;
        Info.Text = Loc.Format("Models.Info", m.Name, m.Group, m.Address.ToString("X"), mesh.TriangleCount, used, _pvm?.Textures.Count ?? 0);
    }
}