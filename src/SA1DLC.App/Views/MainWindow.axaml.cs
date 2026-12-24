// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SA1DLC.App.Editing;
using SA1DLC.App.Localization;
using SA1DLC.App.Services;
using SA1DLC.Core.Dlc;
using SA1DLC.Formats.Detection;
using SA1DLC.Formats.GameData;
using SA1DLC.Formats.GameConfig;
using SA1DLC.Formats.Emulator;
using SA1DLC.Rendering.Camera;
using SA1DLC.Formats.Settings;
using SA1DLC.Formats.Levels;
using SA1DLC.Formats.Textures;
using SA1DLC.Rendering.Scene;
namespace SA1DLC.App.Views;

/// <summary>A node of the map browser: a group, a level or a single map. Shows how many DLC objects it holds.</summary>
public sealed class MapNode : INotifyPropertyChanged
{
    private readonly string _baseHeader;
    private int _count;
    public MapNode(string header, MapArea? area = null) { _baseHeader = header; Area = area; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Header => _count > 0 ? $"{_baseHeader}  [{_count}]" : _baseHeader;
    public MapArea? Area { get; }
    public int LevelId { get; init; } = -1;
    /// <summary>Act index inside the level, or -1 for group and level nodes.</summary>
    public int ActIndex { get; init; } = -1;
    public int Count
    {
        get => _count;
        set { if (_count == value) return; _count = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Header))); }
    }
    public ObservableCollection<MapNode> Children { get; } = new();
}

/// <summary>A row of the DLC object list: a map header or an object.</summary>
public sealed class ObjectRow
{
    public string Text { get; init; } = "";
    public double Opacity { get; init; } = 1;
    public FontWeight Weight { get; init; } = FontWeight.Normal;
    public DlcObject? Object { get; init; }
    public MapKey Map { get; init; }
}

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly string _settingsPath;
    private GameDataLoader? _loader;
    private GameDetectionResult? _detection;
    private List<LevelDefinition> _levels = new();
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private int _loadSerial;
    private DocumentViewModel? _doc;
    private ObservableCollection<MapNode>? _tree;
    private MapNode? _unmappedGroup;
    private string _unmappedSignature = "";
    private bool _refreshPending;
    private bool _syncingSelection;
    private bool _forceClose;

    public MainWindow() : this(new AppSettings(), AppSettings.DefaultPath) { }

    public MainWindow(AppSettings settings, string settingsPath)
    {
        _settings = settings;
        _settingsPath = settingsPath;
        InitializeComponent();
        HintText.Text = Loc.Get("Viewport.Help");
        StatusText.Text = Loc.Get("Status.Ready");
        foreach (var key in new[] { "Insp.TypeModel", "Insp.TypeSprite", "Insp.TypeInvisible" }) AddTypeBox.Items.Add(Loc.Get(key));
        foreach (var name in Enum.GetNames<DlcObjectPreset>()) AddPresetBox.Items.Add(Loc.Get("Preset." + name));
        AddTypeBox.SelectedIndex = 0;
        AddPresetBox.SelectedIndex = 0;
        UpdateDlcText();
        Inspector.Attach(null, () => Viewport.Assets);
        Inspector.GoToMapRequested += async o => await GoToMapAsync(o);
        Viewport.Notice += key => StatusText.Text = Loc.Get("Status." + key);

        NewItem.Click += async (_, _) => await NewDlcAsync();
        OpenItem.Click += async (_, _) => await OpenDlcAsync();
        SaveItem.Click += async (_, _) => await SaveAsync(false);
        SaveAsItem.Click += async (_, _) => await SaveAsync(true);
        CloseItem.Click += async (_, _) => await CloseDlcAsync();
        ExportItem.Click += async (_, _) => await ExportAsync();
        InitCameraMenu();
        InitSidePanels();
        RunFlycastItem.Click += (_, _) => RunFlycast();
        FlycastSettingsItem.Click += async (_, _) => await ShowFlycastSettingsAsync();
        VmuManagerItem.Click += (_, _) => new VmuManagerWindow(_settings, _settingsPath, () => _doc?.Dlc, RunFlycast).Show(this);
        WriteEmblemSaveItem.Click += async (_, _) => await VmuToolsService.WriteEmblemSaveAsync(this, _settings, _settingsPath, RunFlycast);
        InjectDlcItem.Click += async (_, _) => { if (_doc is not null) await VmuToolsService.InjectDlcAsync(this, _doc.Dlc, _settings, _settingsPath, RunFlycast); };
        CaptureTemplateItem.Click += async (_, _) => await VmuToolsService.CaptureAsync(this, _settings, _settingsPath);
        SettingsItem.Click += async (_, _) => await ShowSettingsAsync();
        ExitItem.Click += (_, _) => Close();
        UndoItem.Click += (_, _) => _doc?.Undo();
        RedoItem.Click += (_, _) => _doc?.Redo();
        UndoButton.Click += (_, _) => _doc?.Undo();
        RedoButton.Click += (_, _) => _doc?.Redo();
        CopyItem.Click += (_, _) => Viewport.CopySelection();
        PasteItem.Click += (_, _) => Viewport.PasteAt();
        DuplicateItem.Click += (_, _) => Viewport.DuplicateSelection();
        DeleteItem.Click += (_, _) => DeleteSelected();
        DeleteButton.Click += (_, _) => DeleteSelected();
        AddItem.Click += (_, _) => AddObject();
        AddButton.Click += (_, _) => AddObject();
        TexturesItem.Click += (_, _) => Viewport.Options.Textured = TexturesItem.IsChecked;
        CullingItem.Click += (_, _) => Viewport.Options.BackfaceCulling = CullingItem.IsChecked;
        SkyItem.Click += (_, _) => Viewport.Options.ShowSky = SkyItem.IsChecked;
        GameModelsItem.Click += (_, _) => ShowGameModels();
        AnimateItem.Click += (_, _) => Viewport.AnimateObjects = AnimateItem.IsChecked;
        InitSetObjectsMenu();
        InitControlsUi();
        PlaySoundItem.IsChecked = _settings.PlaySoundOnSelect;
        PlaySoundItem.Click += (_, _) => { _settings.PlaySoundOnSelect = PlaySoundItem.IsChecked; _settings.Save(_settingsPath); };
        Viewport.ObjectClicked += async o => await PlayClickedSoundAsync(o);
        ShowDlcCheck.IsCheckedChanged += (_, _) => { if (_doc is not null) _doc.ShowObjects = ShowDlcCheck.IsChecked == true; };
        SnapCheck.IsCheckedChanged += (_, _) => Viewport.SnapToGround = SnapCheck.IsChecked == true;
        AlignCheck.IsCheckedChanged += (_, _) => Viewport.AlignToSurface = AlignCheck.IsChecked == true;
        SnapRotItem.Click += (_, _) => Viewport.RotationSnapDegrees = SnapRotItem.IsChecked ? RotationDragSolver.DefaultSnapDegrees : 0f;
        MoveToolButton.Click += (_, _) => { Viewport.Tool = EditTool.Move; SyncToolButtons(Viewport.Tool); Viewport.Focus(); };
        RotateToolButton.Click += (_, _) => { Viewport.Tool = EditTool.Rotate; SyncToolButtons(Viewport.Tool); Viewport.Focus(); };
        Viewport.ToolChanged += SyncToolButtons;
        AddTypeBox.SelectionChanged += (_, _) => SyncAddSettings();
        AddPresetBox.SelectionChanged += (_, _) => SyncAddSettings();
        MapTree.SelectionChanged += async (_, _) => { _mapLoadTask = OnMapSelectedAsync(); await _mapLoadTask; };
        ObjectList.SelectionChanged += (_, _) => OnObjectRowSelected();
        ObjectList.DoubleTapped += async (_, _) => { if (ObjectList.SelectedItem is ObjectRow row) await FocusRowAsync(row); };
        ObjectList.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete) { DeleteSelected(); e.Handled = true; }
        };
        Viewport.GlFailed += msg => Dispatcher.UIThread.Post(() => StatusText.Text = Loc.Format("Status.GlFailed", msg));
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) =>
        {
            var c = Viewport.Camera;
            CameraText.Text = Loc.Format("Status.Camera", c.Position.X, c.Position.Y, c.Position.Z, Viewport.Rig.CurrentSpeed);
            SpeedText.Text = Loc.Format("Viewport.Speed", Viewport.Rig.CurrentSpeed, c.SpeedScale);
        };
        timer.Start();
        Opened += (_, _) => Viewport.Focus();
        ReloadGameData();
    }

    public MapViewport ViewportControl => Viewport;
    public GameDetectionResult? Detection => _detection;
    public DocumentViewModel? Document => _doc;
    public ObjectInspector InspectorControl => Inspector;
    public ListBox ObjectListControl => ObjectList;

    /// <summary>Verification only: selects a side tab by index (0 Object, 1 Messages, 2 Sound, 3 Assets, 4 DLC settings).</summary>
    public void SelectSideTab(int index)
    {
        SideTabs.SelectedIndex = index;
        if (index == 2) Avalonia.Threading.Dispatcher.UIThread.Post(SoundTab.BringObjectsIntoView, Avalonia.Threading.DispatcherPriority.Background);
    }
    /// <summary>Plays the sound of an object picked by a left click when the View option is on.</summary>
    private async Task PlayClickedSoundAsync(DlcObject o)
    {
        if (_doc is null || !ObjectSound.ShouldPlayOnSelect(_settings.PlaySoundOnSelect, o)) return;
        StatusText.Text = await ObjectSound.PlayAsync(ObjectSound.Resolve(_doc.Dlc, o, _settings.GameDataFolder));
    }
    private void SyncAddSettings()
    {
        Viewport.AddType = AddTypeBox.SelectedIndex switch { 1 => DlcObjectType.Sprite, 2 => DlcObjectType.Invisible, _ => DlcObjectType.Model };
        Viewport.AddPreset = (DlcObjectPreset)Math.Max(0, AddPresetBox.SelectedIndex);
    }

    // ------------------------------------------------------------------ document

    private void UpdateDlcText()
    {
        if (_doc is null) { DlcText.Text = Loc.Get("Dlc.None"); }
        else
        {
            var dlc = _doc.Dlc;
            DlcText.Text = Loc.Format("Dlc.Loaded", string.IsNullOrWhiteSpace(dlc.Title) ? "(untitled)" : dlc.Title, dlc.Items.Count) + (_doc.Dirty ? " *" : "");
        }
        UndoButton.IsEnabled = UndoItem.IsEnabled = _doc?.CanUndo == true;
        RedoButton.IsEnabled = RedoItem.IsEnabled = _doc?.CanRedo == true;
        foreach (var item in new[] { SaveItem, SaveAsItem, CloseItem, ExportItem, InjectDlcItem, CopyItem, PasteItem, DuplicateItem, DeleteItem, AddItem })
            item.IsEnabled = _doc is not null;
    }

    /// <summary>Makes <paramref name="doc"/> the open document (or closes the current one when null).</summary>
    public void SetDocument(DocumentViewModel? doc)
    {
        if (_doc is not null) _doc.Changed -= OnDocumentChanged;
        _doc = doc;
        Viewport.Document = doc;
        Inspector.Attach(doc, () => Viewport.Assets);
        MessagesTab.Attach(doc);
        SoundTab.Attach(doc);
        SettingsTab.Attach(doc);
        AssetsTab.Attach(doc);
        UpdateMessageBubble();
        if (doc is not null)
        {
            doc.ShowObjects = ShowDlcCheck.IsChecked == true;
            doc.SetCurrentMap(_mapLevel, _mapAct);
            doc.Changed += OnDocumentChanged;
        }
        RefreshDocumentViews();
    }

    private int _mapLevel = -1, _mapAct = -1;

    private void SetCurrentMap(int level, int act)
    {
        _mapLevel = level;
        _mapAct = act;
        _doc?.SetCurrentMap(level, act);
    }

    private void OnDocumentChanged(DocumentChange change)
    {
        if (change == DocumentChange.Selection) { SyncListSelection(); UpdateMessageBubble(); return; }
        if (_refreshPending) return;
        _refreshPending = true;
        Dispatcher.UIThread.Post(() => { _refreshPending = false; RefreshDocumentViews(); }, DispatcherPriority.Background);
    }

    private void RefreshDocumentViews()
    {
        UpdateDlcText();
        UpdateBlockCounter();
        RebuildObjectList();
        RefreshBadges();
        Title = (_doc is { Path: { } p } ? Path.GetFileName(p) + " - " : "") + Loc.Get("App.Title");
    }

    private string MapName(int level, int act) =>
        FindArea(level, act)?.Name ?? $"{DlcLevels.NameOf(level)} / {Loc.Format("Objects.ActLabel", act)}";

    private static string TypeName(DlcObject o) => (DlcObjectType)o.ObjectType switch
    {
        DlcObjectType.Model => Loc.Get("Insp.TypeModel"),
        DlcObjectType.Sprite => Loc.Get("Insp.TypeSprite"),
        DlcObjectType.Invisible => Loc.Get("Insp.TypeInvisible"),
        _ => $"0x{o.ObjectType:X2}",
    };

    private static string FlagsText(DlcObject o)
    {
        var names = new List<string>();
        foreach (var f in new[] { DlcObjectFlags.Solid, DlcObjectFlags.Sound, DlcObjectFlags.Message, DlcObjectFlags.CollisionOnly, DlcObjectFlags.Warp, DlcObjectFlags.Collectible, DlcObjectFlags.Timer, DlcObjectFlags.Challenge })
            if ((o.Flags & f) != 0) names.Add(f.ToString());
        return names.Count == 0 ? "" : " [" + string.Join(",", names) + "]";
    }

    private void RebuildObjectList()
    {
        _syncingSelection = true;
        try
        {
            var rows = new List<ObjectRow>();
            if (_doc is not null)
                foreach (var (key, objects) in _doc.GroupedByMap())
                {
                    bool current = key.Level == _doc.CurrentLevel && key.Act == _doc.CurrentAct;
                    rows.Add(new ObjectRow { Text = $"{MapName(key.Level, key.Act)}  ({objects.Count})", Opacity = current ? 1 : 0.6, Weight = FontWeight.Bold, Map = key });
                    foreach (var o in objects)
                        rows.Add(new ObjectRow
                        {
                            Text = $"   #{_doc.Items.IndexOf(o)} {TypeName(o)}{FlagsText(o)}  ({o.X}, {o.Y}, {o.Z})",
                            Opacity = current ? 1 : 0.45, Object = o, Map = key,
                        });
                }
            ObjectList.ItemsSource = rows;
            SyncListSelection(false);
        }
        finally { _syncingSelection = false; }
    }

    private void SyncListSelection(bool guard = true)
    {
        if (guard && _syncingSelection) return;
        bool prev = _syncingSelection;
        _syncingSelection = true;
        try
        {
            var sel = _doc?.Selected;
            ObjectList.SelectedItem = sel is null ? null : (ObjectList.ItemsSource as IEnumerable<ObjectRow>)?.FirstOrDefault(r => ReferenceEquals(r.Object, sel));
        }
        finally { _syncingSelection = prev; }
    }

    private void OnObjectRowSelected()
    {
        if (_syncingSelection || _doc is null) return;
        if (ObjectList.SelectedItem is ObjectRow { Object: { } o }) _doc.Select(o);
    }

    /// <summary>Updates the DLC object counts of the map tree and lists levels that have objects but no browsable map.</summary>
    private void RefreshBadges()
    {
        if (_tree is null) return;
        var mapped = new HashSet<MapKey>();
        foreach (var group in _tree.Where(g => !ReferenceEquals(g, _unmappedGroup)))
            foreach (var level in group.Children)
            {
                level.Count = _doc?.CountForLevel(level.LevelId) ?? 0;
                foreach (var map in level.Children)
                {
                    map.Count = _doc?.CountFor(level.LevelId, map.ActIndex) ?? 0;
                    mapped.Add(new MapKey(level.LevelId, map.ActIndex));
                }
            }
        var missing = _doc is null ? new List<MapKey>() : _doc.GroupedByMap().Select(g => g.Key).Where(k => !mapped.Contains(k)).ToList();
        string signature = string.Join(";", missing.Select(k => $"{k.Level}:{k.Act}"));
        if (signature != _unmappedSignature)
        {
            _unmappedSignature = signature;
            if (_unmappedGroup is not null) _tree.Remove(_unmappedGroup);
            _unmappedGroup = null;
            if (missing.Count > 0)
            {
                _unmappedGroup = new MapNode(Loc.Get("Maps.NoGeometry"));
                foreach (var k in missing)
                    _unmappedGroup.Children.Add(new MapNode(MapName(k.Level, k.Act)) { LevelId = k.Level, ActIndex = k.Act });
                _tree.Add(_unmappedGroup);
            }
        }
        if (_unmappedGroup is not null)
            foreach (var n in _unmappedGroup.Children) n.Count = _doc?.CountFor(n.LevelId, n.ActIndex) ?? 0;
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        if (_doc is not { Dirty: true }) return true;
        return await MessageDialog.ConfirmAsync(this, Loc.Get("Dlc.UnsavedTitle"), Loc.Get("Dlc.UnsavedText"));
    }

    private async Task NewDlcAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        SetDocument(DocumentViewModel.CreateNew(Loc.Get("Dlc.NewTitle")));
        StatusText.Text = Loc.Get("Status.NewDlc");
    }

    /// <summary>File > Close DLC: asks before discarding unsaved changes, then returns to the empty state (no DLC, no selection, no block count). The map being browsed stays.</summary>
    public async Task<bool> CloseDlcAsync()
    {
        switch (CloseDlcDecision.Decide(_doc))
        {
            case CloseDlcAction.Nothing: return false;
            case CloseDlcAction.ConfirmThenClose: if (!await ConfirmDiscardAsync()) return false; break;
        }
        SetDocument(null);
        StatusText.Text = Loc.Get("Status.ClosedDlc");
        return true;
    }

    private async Task OpenDlcAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.Get("Dlc.OpenTitle"), AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType(Loc.Get("Dlc.AnyFileType")) { Patterns = new[] { "*.sadlc", "*.vms", "*.VMS", "*.vmi", "*.VMI" } } },
        });
        if (files.Count == 0) return;
        var path = files[0].TryGetLocalPath();
        if (path is null) return;
        if (!TryOpenDlc(path, out var error))
            await MessageDialog.ShowAsync(this, Loc.Get("Dlc.OpenTitle"), Loc.Format("Dlc.OpenFailed", error ?? ""));
        else
        {
            _settings.DlcFolder = Path.GetDirectoryName(path);
            _settings.Save(_settingsPath);
        }
    }

    /// <summary>Loads a VMS file as the open document. Used by File > Open and by the autoshot verification mode.</summary>
    public bool TryOpenDlc(string path, out string? error)
    {
        try
        {
            SetDocument(DocumentViewModel.Open(path));
            error = null;
            StatusText.Text = Loc.Format("Status.OpenedDlc", path);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }
    }

    private async Task SaveAsync(bool saveAs)
    {
        if (_doc is null) return;
        var path = _doc.Path;
        if (saveAs || path is null)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Loc.Get("Dlc.SaveTitle"), DefaultExtension = "sadlc", SuggestedFileName = (_doc.Dlc.Title.Length > 0 ? _doc.Dlc.Title : "SONICADV_DLC"),
                FileTypeChoices = new[]
                {
                    new FilePickerFileType(Loc.Get("Dlc.ProjectType")) { Patterns = new[] { "*.sadlc" } },
                    new FilePickerFileType(Loc.Get("Dlc.FileType")) { Patterns = new[] { "*.vms", "*.VMS" } },
                },
            });
            path = file?.TryGetLocalPath();
            if (path is null) return;
            if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".sadlc";
        }
        try
        {
            _doc.GameFolder = _settings.GameDataFolder;
            _doc.GameVersion = _detection?.VersionLabel;
            _doc.Save(path);
            StatusText.Text = Loc.Format("Status.SavedDlc", path);
            RefreshDocumentViews();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await MessageDialog.ShowAsync(this, Loc.Get("Dlc.SaveTitle"), Loc.Format("Dlc.SaveFailed", ex.Message));
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_forceClose && _doc is { Dirty: true })
        {
            e.Cancel = true;
            _ = CloseAfterConfirmAsync();
        }
        base.OnClosing(e);
    }

    private async Task CloseAfterConfirmAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        _forceClose = true;
        Close();
    }

    private void DeleteSelected()
    {
        if (_doc?.Selected is { } o) _doc.Delete(o);
    }

    private void AddObject()
    {
        if (_doc is null) { StatusText.Text = Loc.Get("Status.NoDocument"); return; }
        SyncAddSettings();
        if (!Viewport.BeginPlacement()) StatusText.Text = Loc.Get("Status.NoMapForAdd");
    }

    // ------------------------------------------------------------------ maps

    /// <summary>Re-reads the folder from the settings: detects the version, rebuilds the map list and validates it in the background.</summary>
    public void ReloadGameData()
    {
        MapTree.ItemsSource = null;
        _tree = null;
        _unmappedGroup = null;
        _unmappedSignature = "";
        _levels = new List<LevelDefinition>();
        _loader = null;
        _setFile = null;
        if (string.IsNullOrWhiteSpace(_settings.GameDataFolder)) return;
        _detection = AppEnvironment.Detect(_settings.GameDataFolder);
        VersionText.Text = Loc.Format("Status.Version", _detection.VersionLabel ?? _detection.Status.ToString());
        if (_detection.Status == GameDetectionStatus.Invalid) { StatusText.Text = _detection.Message; return; }
        _loader = new GameDataLoader(_settings.GameDataFolder);
        UnparsedMaps.Clear();
        var levels = new List<LevelDefinition>(GameDataLoader.AllLevels);
        var addressFolder = AppEnvironment.FindAddressFolder(_settings.GameDataFolder, _detection.AddressSet);
        if (addressFolder is not null)
            foreach (var l in GameDataLoader.DiscoverFromConfig(addressFolder))
                if (l.DlcLevelId < 0 || levels.All(x => x.DlcLevelId != l.DlcLevelId)) levels.Add(l);
        _levels = levels;
        var builtInIds = GameDataLoader.BuiltInLevels.Select(l => l.DlcLevelId).ToHashSet();
        var nodes = BuildTree(levels);
        _tree = nodes;
        MapTree.ItemsSource = nodes;
        RefreshBadges();
        CheckDiscoveredMapsAsync(nodes, builtInIds);
    }

    private static ObservableCollection<MapNode> BuildTree(IEnumerable<LevelDefinition> levels)
    {
        var root = new ObservableCollection<MapNode>();
        foreach (var (kind, key) in new[] { (LevelKind.ActionStage, "Maps.ActionStages"), (LevelKind.AdventureField, "Maps.AdventureFields") })
        {
            var group = new MapNode(Loc.Get(key));
            foreach (var l in levels.Where(l => l.Kind == kind).OrderBy(l => l.DlcLevelId < 0 ? int.MaxValue : l.DlcLevelId).ThenBy(l => l.Name))
            {
                var node = new MapNode(l.Name) { LevelId = l.DlcLevelId };
                foreach (var a in l.Areas) node.Children.Add(new MapNode(a.Name, a) { LevelId = l.DlcLevelId, ActIndex = a.Act });
                group.Children.Add(node);
            }
            if (group.Children.Count > 0) root.Add(group);
        }
        return root;
    }

    /// <summary>Maps from address files are only listed when they parse; the built-in ones are trusted.</summary>
    private async void CheckDiscoveredMapsAsync(ObservableCollection<MapNode> tree, HashSet<int> builtInIds)
    {
        var loader = _loader;
        if (loader is null) return;
        var work = tree.SelectMany(g => g.Children.Select(level => (g, level)))
            .Where(x => !builtInIds.Contains(x.level.LevelId))
            .SelectMany(x => x.level.Children.Select(m => (x.g, x.level, m))).ToList();
        if (work.Count == 0) return;
        CheckingText.IsVisible = true;
        foreach (var (group, level, map) in work)
        {
            string? failure = await Task.Run(async () =>
            {
                await _loadLock.WaitAsync();
                try
                {
                    var loaded = loader.LoadMap(map.Area!);
                    if (loaded.LandTable.EntryCount == 0) return "the landtable has no entries";
                    return MapMeshBuilder.Build(loaded).TriangleCount == 0 ? "the landtable has no drawable triangles" : null;
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException) { return ex.Message; }
                finally { _loadLock.Release(); }
            });
            bool ok = failure is null;
            if (!ok) UnparsedMaps.Add($"{map.Area!.Name} ({map.Area.SourceFile} 0x{map.Area.Address:X}): {failure}");
            if (_loader != loader) return;
            if (!ok)
            {
                level.Children.Remove(map);
                if (level.Children.Count == 0) group.Children.Remove(level);
                if (group.Children.Count == 0) tree.Remove(group);
            }
        }
        CheckingText.IsVisible = false;
        RefreshBadges();
        if (UnparsedMaps.Count > 0) StatusText.Text = Loc.Format("Maps.Unparsed", UnparsedMaps.Count);
    }

    /// <summary>Maps that were listed but could not be read or have nothing to draw, with the reason. Filled by the background check.</summary>
    public List<string> UnparsedMaps { get; } = new();
    public bool MapCheckRunning => CheckingText.IsVisible;
    public MapArea? FindArea(int levelId, int actIndex)
    {
        var level = _levels.FirstOrDefault(l => l.DlcLevelId == levelId);
        return level is not null && actIndex >= 0 && actIndex < level.Areas.Count ? level.Areas[actIndex] : null;
    }

    private async Task OnMapSelectedAsync()
    {
        if (MapTree.SelectedItem is not MapNode node) return;
        if (node.Area is { } area) await LoadAreaAsync(area);
        else if (node.ActIndex >= 0) ShowMapWithoutGeometry(node.LevelId, node.ActIndex);
    }

    /// <summary>A level/act that has DLC objects but no map data: show the objects on an empty background.</summary>
    private void ShowMapWithoutGeometry(int level, int act)
    {
        SetCurrentMap(level, act);
        Viewport.SetMap(null, null);
        Viewport.SetSky(null, null);
        NoMapText.Text = Loc.Get("Viewport.NoGeometry");
        NoMapText.IsVisible = true;
        if (Viewport.FrameObjects()) Viewport.Camera.Far = Math.Max(Viewport.Camera.Far, 20000f);
        StatusText.Text = Loc.Format("Status.NoGeometry", MapName(level, act));
    }

    /// <summary>Selects the map in the tree (which loads it) and returns when it is shown.</summary>
    public async Task GoToMapAsync(int level, int act)
    {
        MapNode? node = null;
        if (_tree is not null)
            foreach (var group in _tree)
                foreach (var l in group.Children)
                {
                    if (l.LevelId == level && l.ActIndex == act) node = l;
                    foreach (var m in l.Children) if (m.LevelId == level && m.ActIndex == act) node = m;
                    if (node is not null && !ReferenceEquals(node, l) && MapTree.ContainerFromItem(group) is TreeViewItem g) { g.IsExpanded = true; if (g.ContainerFromItem(l) is TreeViewItem li) li.IsExpanded = true; }
                }
        if (node is not null && !ReferenceEquals(MapTree.SelectedItem, node)) { MapTree.SelectedItem = node; await _mapLoadTask; }
        else if (FindArea(level, act) is { } area) await LoadAreaAsync(area);
        else ShowMapWithoutGeometry(level, act);
    }

    public async Task GoToMapAsync(DlcObject o)
    {
        await GoToMapAsync(o.Level, o.Act);
        _doc?.Select(o);
        Viewport.FocusSelection();
    }
    private Task _mapLoadTask = Task.CompletedTask;
    /// <summary>Double click in the object list: show its map, select the object and frame it (it becomes the orbit pivot).</summary>
    public async Task FocusRowAsync(ObjectRow row)
    {
        if (row.Object is not { } o) { await GoToMapAsync(row.Map.Level, row.Map.Act); return; }
        await GoToMapAsync(o);
        Viewport.Focus();
    }
    // ------------------------------------------------------------------ controls: speed, snapping, cheat sheet, catalog drag
    private void InitControlsUi()
    {
        Viewport.Camera.SpeedScale = CameraSpeed.ClampScale(_settings.CameraSpeedScale);
        Viewport.SpeedChanged += scale =>
        {
            _settings.CameraSpeedScale = scale;
            _settings.Save(_settingsPath);
            StatusText.Text = Loc.Format("Status.Speed", Viewport.Rig.CurrentSpeed, scale);
        };
        var gridItems = new List<MenuItem>();
        foreach (var size in new[] { 0f, 10f, 50f, 100f })
        {
            var item = new MenuItem
            {
                Header = size == 0 ? Loc.Get("Menu.SnapGridOff") : Loc.Format("Menu.SnapGridSize", size),
                ToggleType = MenuItemToggleType.Radio, GroupName = "grid", IsChecked = size == 0,
            };
            item.Click += (_, _) =>
            {
                Viewport.GridSize = size;
                foreach (var other in gridItems) other.IsChecked = ReferenceEquals(other, item);
            };
            gridItems.Add(item);
            SnapGridMenu.Items.Add(item);
        }
        ControlsItem.Click += async (_, _) => await ShowControlsAsync();
        AboutItem.Click += async (_, _) => await AboutWindow.ShowAsync(this);
        // Drag from the catalog (Add button) onto the map; a plain click still arms placement mode.
        Avalonia.Point? press = null;
        AddButton.AddHandler(PointerPressedEvent, (_, e) => { if (e.GetCurrentPoint(AddButton).Properties.IsLeftButtonPressed) press = e.GetPosition(AddButton); },
            Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        AddButton.AddHandler(PointerReleasedEvent, (_, _) => press = null, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        AddButton.AddHandler(PointerMovedEvent, async (_, e) =>
        {
            if (press is not { } p0 || _doc is null) return;
            var d = e.GetPosition(AddButton) - p0;
            if (d.X * d.X + d.Y * d.Y <= RightClickTracker.Threshold * RightClickTracker.Threshold) return;
            press = null;
            SyncAddSettings();
            var data = new DataObject();
            data.Set(MapViewport.CatalogDragFormat, "add");
            await DragDrop.DoDragDrop(e, data, DragDropEffects.Copy);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
    }
    private void SyncToolButtons(EditTool tool)
    {
        MoveToolButton.IsChecked = tool == EditTool.Move;
        RotateToolButton.IsChecked = tool == EditTool.Rotate;
    }
    /// <summary>Help > Controls (F12): the compact cheat sheet of the viewport controls.</summary>
    public Task ShowControlsAsync() => MessageDialog.ShowAsync(this, Loc.Get("Help.Controls.Title"), Loc.Get("Help.Controls.Body"));

    /// <summary>Loads and shows one map. Returns false and shows a status message when it fails.</summary>
    public async Task<bool> LoadAreaAsync(MapArea area)
    {
        var loader = _loader;
        if (loader is null) return false;
        var level = _levels.FirstOrDefault(l => l.Areas.Contains(area));
        if (level is not null) SetCurrentMap(level.DlcLevelId, area.Act);
        int serial = ++_loadSerial;
        StatusText.Text = Loc.Format("Status.Loading", area.Name);
        try
        {
            var (mesh, map, skyMesh, skyTextures) = await Task.Run(async () =>
            {
                await _loadLock.WaitAsync();
                try
                {
                    var m = loader.LoadMap(area);
                    MapMesh? skyMesh = null;
                    PvmFile? skyTex = null;
                    if (level is not null && loader.LoadSky(level.DlcLevelId) is { } sky)
                    {
                        skyMesh = MapMeshBuilder.BuildFromObjects(sky.Objects);
                        skyTex = sky.Textures;
                    }
                    return (MapMeshBuilder.Build(m), m, skyMesh, skyTex);
                }
                finally { _loadLock.Release(); }
            });
            if (serial != _loadSerial) return false;
            if (mesh.TriangleCount == 0) throw new InvalidDataException("The map has no drawable triangles.");
            Viewport.SetMap(mesh, map.Textures);
            Viewport.SetSky(skyMesh is { TriangleCount: > 0 } ? skyMesh : null, skyTextures);
            LastSkyTriangleCount = skyMesh?.TriangleCount ?? 0;
            NoMapText.IsVisible = false;
            StatusText.Text = Loc.Format("Status.Loaded", area.Name, mesh.TriangleCount, map.Textures?.Textures.Count ?? 0)
                + (map.Warnings.Count > 0 ? "  (" + map.Warnings.Count + " warnings: " + map.Warnings[0] + ")" : "");
            LastLoadWarnings = map.Warnings;
            LastTriangleCount = mesh.TriangleCount;
            if (level is not null) SetObjectsTask = RefreshSetObjectsAsync(loadedMessage: StatusText.Text);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException)
        {
            StatusText.Text = Loc.Format("Status.LoadFailed", area.Name, ex.Message);
            return false;
        }
    }

    // ------------------------------------------------------------------ game objects (SET)
    private int _setSerial;
    private string? _setFile;
    /// <summary>The build of the game's own objects started by the last map load or setting change (awaited by the autoshot mode and tests).</summary>
    public Task SetObjectsTask { get; private set; } = Task.CompletedTask;
    public SetReport? LastSetReport { get; private set; }
    public SetScene? LastSetScene { get; private set; }

    /// <summary>Sets the View options for the game's own objects without saving them (used by the autoshot mode).</summary>
    public void ApplySetObjects(bool show, SetCharacter character)
    {
        _settings.ShowSetObjects = show;
        _settings.SetCharacter = character;
        SetObjectsItem.IsChecked = show;
        for (int i = 0; i < SetCharacterMenu.Items.Count; i++)
            if (SetCharacterMenu.Items[i] is MenuItem m) m.IsChecked = Enum.GetValues<SetCharacter>()[i] == character;
        SetObjectsTask = RefreshSetObjectsAsync();
    }

    private void InitSetObjectsMenu()
    {
        SetObjectsItem.IsChecked = _settings.ShowSetObjects;
        SetObjectsItem.Click += (_, _) =>
        {
            _settings.ShowSetObjects = SetObjectsItem.IsChecked;
            _settings.Save(_settingsPath);
            SetObjectsTask = RefreshSetObjectsAsync();
        };
        var items = new List<MenuItem>();
        foreach (var c in Enum.GetValues<SetCharacter>())
        {
            var item = new MenuItem { Header = Loc.Get("Set.Char." + c), ToggleType = MenuItemToggleType.Radio, GroupName = "setchar", IsChecked = c == _settings.SetCharacter };
            item.Click += (_, _) =>
            {
                _settings.SetCharacter = c;
                _settings.Save(_settingsPath);
                foreach (var other in items) other.IsChecked = ReferenceEquals(other, item);
                SetObjectsTask = RefreshSetObjectsAsync();
            };
            items.Add(item);
            SetCharacterMenu.Items.Add(item);
        }
    }

    /// <summary>Builds the SET scene of the current map on a background task and hands it to the viewport. Superseded builds are dropped.</summary>
    public async Task RefreshSetObjectsAsync(string? loadedMessage = null)
    {
        var loader = _loader;
        string? file = SetObjectsPolicy.FileFor(_settings.ShowSetObjects, _mapLevel, _mapAct, _settings.SetCharacter);
        int serial = ++_setSerial;
        if (loader is null || file is null)
        {
            _setFile = null;
            LastSetScene = null; LastSetReport = null;
            Viewport.SetGameObjects(null);
            return;
        }
        if (!SetObjectsPolicy.NeedsRebuild(_setFile, file) && LastSetScene is not null) return;
        int level = _mapLevel, act = _mapAct;
        var character = _settings.SetCharacter;
        try
        {
            var scene = await Task.Run(async () =>
            {
                await _loadLock.WaitAsync();
                try { return SetScene.Build(loader, level, act, character); }
                finally { _loadLock.Release(); }
            });
            if (serial != _setSerial) return;
            _setFile = file;
            LastSetScene = scene;
            LastSetReport = scene.Report;
            Viewport.SetGameObjects(scene);
            Console.WriteLine("SET: " + scene.Report.Summary);
            string status = scene.Report.File is null
                ? Loc.Get("Status.SetObjectsNone")
                : Loc.Format("Status.SetObjects", scene.Report.Resolved, scene.Report.Placeholders);
            StatusText.Text = loadedMessage is null ? status : loadedMessage + "  |  " + status;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            if (serial != _setSerial) return;
            _setFile = null;
            LastSetScene = null; LastSetReport = null;
            Viewport.SetGameObjects(null);
            StatusText.Text = Loc.Format("Status.SetObjectsFailed", ex.Message);
        }
    }
    public IReadOnlyList<string> LastLoadWarnings { get; private set; } = Array.Empty<string>();
    public int LastTriangleCount { get; private set; }
    public int LastSkyTriangleCount { get; private set; }

    // ------------------------------------------------------------------ side panels, bubble

    private void InitSidePanels()
    {
        SoundTab.GameFolder = () => _settings.GameDataFolder;
        Inspector.GameFolder = () => _settings.GameDataFolder;
        AssetsTab.Assets = () => Viewport.Assets;
        SettingsTab.SectionsChanged += OnSectionsChanged;
        AssetsTab.SectionsChanged += OnSectionsChanged;
        AssetsTab.ViewModelRequested += () => ShowDlcModel();
        AssetsTab.BrowseModelsRequested += () => ShowGameModels();
        MessagesTab.Attach(null);
    }

    private void OnSectionsChanged()
    {
        Viewport.ReloadAssets();
        AssetsTab.Attach(_doc);
        Inspector.Attach(_doc, () => Viewport.Assets);
    }

    /// <summary>Opens the 3D viewer with the DLC model and the DLC textures applied.</summary>
    public ModelViewerWindow? ShowDlcModel()
    {
        var assets = Viewport.Assets;
        if (assets.Model is null)
        {
            AssetsTab.ShowStatus(Loc.Get("Assets.NoModel"));
            return null;
        }
        string info = Loc.Format("Assets.ModelInfo", _doc?.Dlc.ModelData.Length ?? 0, assets.Model.TriangleCount)
            + "  " + Loc.Format("Model.Textures", assets.Textures?.Textures.Count ?? 0);
        var win = new ModelViewerWindow(Loc.Get("Assets.ViewModel"), assets.Model, assets.Textures, info);
        win.Show(this);
        return win;
    }

    /// <summary>Opens the browser of the game's models; with a DLC open, a model can be embedded in it.</summary>
    public GameModelWindow? ShowGameModels()
    {
        if (string.IsNullOrWhiteSpace(_settings.GameDataFolder)) { StatusText.Text = Loc.Get("Models.NoGameData"); return null; }
        Func<SA1DLC.Formats.Models.NjObject, PvmFile?, string, string>? assign = null;
        if (_doc is { } doc)
            assign = (obj, pvm, name) =>
            {
                try
                {
                    int added = DlcAssetOps.UseGameModel(doc, obj, pvm, Loc.Get("Models.Use"));
                    OnSectionsChanged();
                    var usage = SA1DLC.Core.Export.DlcBlockCounter.Compute(doc.Dlc);
                    return Loc.Format("Models.Used", name, added, usage.Blocks) + (usage.OverLimit ? "  " + Loc.Get("Models.OverLimit") : "");
                }
                catch (Exception ex) when (ex is InvalidDataException or ArgumentException or InvalidOperationException)
                { return Loc.Format("Models.UseFailed", ex.Message); }
            };
        var win = new GameModelWindow(_settings.GameDataFolder, assign, () => _doc?.Dlc.ModelData.Length > 0);
        win.Show(this);
        return win;
    }

    /// <summary>Shows the message of the selected object (when it has the message flag) as an in-game style box over the viewport.</summary>
    private void UpdateMessageBubble()
    {
        var o = _doc?.Selected;
        if (_doc is null || o is null || (o.Flags & DlcObjectFlags.Message) == 0 || o.Message >= DlcFile.MessagesPerLanguage)
        {
            MessageBubble.IsVisible = false;
            return;
        }
        MessagesTab.ShowSlot(o.Message);
        var langs = _doc.Dlc.Languages;
        int preferred = _settings.Language == "es" ? 3 : 1;
        string text = new[] { preferred, 1, 0, 2, 3, 4 }.Select(l => langs[l][o.Message]).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? Loc.Get("Insp.Empty");
        MessageBubbleText.Text = text.Replace('\t', ' ');
        MessageBubble.IsVisible = true;
    }

    /// <summary>Live VMU block count of the DLC as it would be exported, with the per-section breakdown as tooltip.</summary>
    private void UpdateBlockCounter()
    {
        if (_doc is null) { BlocksText.Text = ""; ToolTip.SetTip(BlocksText, null); return; }
        var u = SA1DLC.Core.Export.DlcBlockCounter.Compute(_doc.Dlc);
        BlocksText.Text = Loc.Format("Blocks.Text", u.Blocks, SA1DLC.Core.Export.BlockUsage.VmuBlocks, u.FreeOnEmptyVmu);
        BlocksText.Foreground = u.OverLimit ? Brushes.OrangeRed : u.AboveKnownSamples ? Brushes.Khaki : Brushes.LightGreen;
        string breakdown = string.Join("\n", u.Parts.Select(p => $"{Loc.Get("Blocks.Part." + p.Name.Replace(" ", ""))}: {p.Bytes} B ({(p.Bytes + 511) / 512})"));
        ToolTip.SetTip(BlocksText, breakdown + (u.OverLimit ? "\n" + Loc.Get("Blocks.Over") : u.AboveKnownSamples ? "\n" + Loc.Get("Blocks.Large") : ""));
    }

    // ------------------------------------------------------------------ cameras


    private void InitCameraMenu()
    {
        void Mode(MenuItem item, CameraMode mode) => item.Click += (_, _) => SetCameraMode(mode);
        Mode(CamFlyItem, CameraMode.Fly); Mode(CamCharItem, CameraMode.Character);
        foreach (var spec in CharacterSpec.All)
        {
            var item = new MenuItem { Header = $"{spec.Name} ({spec.Height:0.#})" };
            item.Click += (_, _) => { Viewport.Rig.Character = spec; SetCameraMode(CameraMode.Character); };
            CharacterMenu.Items.Add(item);
        }
        PlaceAtObjectItem.Click += (_, _) => { Viewport.PlaceCharacterAtSelection(); SetCameraMode(CameraMode.Character); };
        PlaceAtCenterItem.Click += (_, _) =>
        {
            if (Viewport.MapMesh is { } m) Viewport.Rig.PlaceCharacter(m.Center);
            SetCameraMode(CameraMode.Character);
        };
    }

    public void SetCameraMode(CameraMode mode)
    {
        Viewport.Rig.SetMode(mode);
        CamFlyItem.IsChecked = mode == CameraMode.Fly;
        CamCharItem.IsChecked = mode == CameraMode.Character;
        HintText.Text = Loc.Get("Viewport.Help." + mode);
        Viewport.Focus();
    }

    // ------------------------------------------------------------------ export, Flycast

    private async Task ExportAsync()
    {
        if (_doc is null) { StatusText.Text = Loc.Get("Status.NoDocument"); return; }
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.Get("Export.Title"), DefaultExtension = "VMS",
            SuggestedFileName = "SONICADV_" + _doc.Dlc.Identifier.ToString("D3") + ".VMS",
            FileTypeChoices = new[] { new FilePickerFileType(Loc.Get("Dlc.FileType")) { Patterns = new[] { "*.vms", "*.VMS" } } },
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".VMS";
        try
        {
            var result = _doc.Export(path);
            if (result.Ok)
            {
                StatusText.Text = Loc.Format("Export.Ok", Path.GetFileName(result.VmsPath), Path.GetFileName(result.VmiPath));
                await MessageDialog.ShowAsync(this, Loc.Get("Export.Title"), Loc.Format("Export.Ok", result.VmsPath, result.VmiPath));
            }
            else await MessageDialog.ShowAsync(this, Loc.Get("Export.Title"), Loc.Format("Export.Problems", string.Join("\n", result.Errors)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await MessageDialog.ShowAsync(this, Loc.Get("Export.Title"), Loc.Format("Dlc.SaveFailed", ex.Message));
        }
    }

    private void RunFlycast()
    {
        string? error = FlycastLauncher.Validate(_settings.FlycastPath, _settings.FlycastImagePath);
        if (error is not null) { StatusText.Text = error; _ = ShowFlycastSettingsAsync(); return; }
        try
        {
            FlycastLauncher.Launch(_settings.FlycastPath, _settings.FlycastImagePath);
            StatusText.Text = Loc.Format("Flycast.Started", FlycastLauncher.DescribeCommandLine(_settings.FlycastPath!, _settings.FlycastImagePath!));
        }
        catch (InvalidOperationException ex) { StatusText.Text = ex.Message; }
    }

    private async Task ShowFlycastSettingsAsync()
    {
        var dlg = new FlycastSettingsWindow(_settings.FlycastPath, _settings.FlycastImagePath);
        await dlg.ShowDialog(this);
        if (dlg.Result is not { } r) return;
        _settings.FlycastPath = r.Executable;
        _settings.FlycastImagePath = r.Image;
        _settings.Save(_settingsPath);
    }

    private async Task ShowSettingsAsync()
    {
        var dlg = new SetupWindow(_settings.GameDataFolder, _settings.Language, true);
        await dlg.ShowDialog(this);
        if (dlg.Result is not { } r) return;
        bool changed = !string.Equals(r.Folder, _settings.GameDataFolder, StringComparison.OrdinalIgnoreCase);
        _settings.GameDataFolder = r.Folder;
        _settings.Language = r.Language;
        _settings.Save(_settingsPath);
        if (changed) ReloadGameData();
    }
}

