// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using Silk.NET.OpenGL;
using System.Numerics;
using SA1DLC.App.Editing;
using SA1DLC.Core.Dlc;
using SA1DLC.Formats.Textures;
using SA1DLC.Rendering.Camera;
using SA1DLC.Rendering.Gl;
using SA1DLC.Rendering.Picking;
using SA1DLC.Rendering.Scene;
namespace SA1DLC.App.Views;

/// <summary>OpenGL viewport that shows one map. Map-style controls (see <see cref="ViewportInput"/>): left select/slide/pan, right drag orbit, right click menu, middle pan, wheel zoom to the cursor, WASD/QE fly.</summary>
public sealed class MapViewport : OpenGlControlBase
{
    private GL? _gl;
    private MapRenderer? _renderer;
    private readonly object _lock = new();
    private (MapMesh? Mesh, PvmFile? Textures)? _pending;
    private (MapMesh? Mesh, PvmFile? Textures)? _pendingSky;
    private (SetScene? Scene, bool Pending) _pendingSet;
    private readonly HashSet<Key> _keys = new();
    private Point? _lastPointer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _lastTime;
    private (int W, int H, TaskCompletionSource<byte[]> Done)? _capture;
    private MapMesh? _mapMesh;
    private DocumentViewModel? _document;
    private DlcSceneAssets _assets = DlcSceneAssets.Empty;
    private bool _assetsDirty;
    private readonly Gizmo _gizmo = new();
    private readonly RotateGizmo _rotGizmo = new();
    private bool _draggingRing;
    private EditTool _tool = EditTool.Move;
    /// <summary>Which gizmo the selected object shows: the move arrows or the rotation rings (keys G and R; W and E are camera keys).</summary>
    public EditTool Tool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            _tool = value;
            _gizmo.Hover = GizmoHandle.None; _rotGizmo.Hover = GizmoHandle.None;
            ToolChanged?.Invoke(value);
            RequestNextFrameRendering();
        }
    }
    public event Action<EditTool>? ToolChanged;
    /// <summary>Rotation ring step in degrees (0 = off). Shift while dragging a ring snaps to 15 degrees when this is off.</summary>
    public float RotationSnapDegrees { get; set; }
    /// <summary>Align to surface: dragged, placed and pasted objects turn their up axis to the face normal under the cursor. Alt held inverts it for that gesture.</summary>
    public bool AlignToSurface { get; set; }
    private bool AlignNow(KeyModifiers mods) => AlignToSurface ^ ((mods & KeyModifiers.Alt) != 0);
    private Point? _cursor;
    private bool _draggingGizmo;
    private DlcObject? _dragStart;
    private readonly RightClickTracker _rightClick = new();
    private Point _menuPoint;
    /// <summary>Model viewer behaviour: left drag orbits, right/middle drag pans, the wheel zooms, no keyboard fly.</summary>
    public bool OrbitMode { get => Rig.OrbitEnabled; set => Rig.OrbitEnabled = value; }
    private bool _orbitPan;
    private MapMesh? _framed;
    public FlyCamera Camera { get; }
    /// <summary>Camera modes (free camera with right-button pivot, character chase view) driving <see cref="Camera"/>.</summary>
    public CameraRig Rig { get; }
    public RenderOptions Options { get; } = new();
    /// <summary>When set, the objects of the DLC are drawn, picked and edited in the viewport.</summary>
    public DocumentViewModel? Document
    {
        get => _document;
        set
        {
            if (_document is not null) _document.Changed -= OnDocumentChanged;
            _document = value;
            _assets = value is null ? DlcSceneAssets.Empty : DlcSceneAssets.Load(value.Dlc);
            _assetsDirty = true;
            if (value is not null) value.Changed += OnDocumentChanged;
            RequestNextFrameRendering();
        }
    }
    public DlcSceneAssets Assets => _assets;

    /// <summary>Re-reads the model and textures of the document after a section was replaced.</summary>
    public void ReloadAssets()
    {
        _assets = _document is null ? DlcSceneAssets.Empty : DlcSceneAssets.Load(_document.Dlc);
        _assetsDirty = true;
        RequestNextFrameRendering();
    }
    /// <summary>Keep dragged objects on the ground below them (ray cast on the map).</summary>
    public bool SnapToGround { get; set; }
    /// <summary>Animate RotSpeed in the preview.</summary>
    public bool AnimateObjects { get; set; } = true;
    public DlcObjectType AddType { get; set; } = DlcObjectType.Model;
    public DlcObjectPreset AddPreset { get; set; } = DlcObjectPreset.None;
    /// <summary>The nearest map triangle mesh, for ground snapping and add-at-cursor.</summary>
    public MapMesh? MapMesh => _mapMesh;
    /// <summary>Raised when an edit needs a message in the status bar.</summary>
    public event Action<string>? Notice;
    /// <summary>Verification only: raised for every pointer event the control receives (used by the SA1DLC_INPUTPROBE mode).</summary>
    public event Action<string>? InputTrace;
    /// <summary>Raised after a left click selected an object (not for programmatic selection or empty clicks).</summary>
    public event Action<DlcObject>? ObjectClicked;

    private void OnDocumentChanged(DocumentChange change) => RequestNextFrameRendering();
    /// <summary>Number of frames drawn since the control was created.</summary>
    public int FramesRendered { get; private set; }
    /// <summary>Set when OpenGL could not be initialised; the message is shown in the status bar.</summary>
    public string? GlError { get; private set; }
    public event Action<string>? GlFailed;

    public MapViewport()
    {
        Camera = new FlyCamera();
        Rig = new CameraRig(Camera) { GroundHeight = GroundBelow };
        Focusable = true;
        ClipToBounds = true;
        InitDragDrop();
    }

    /// <summary>A control that draws nothing is skipped by pointer hit testing, so mouse and wheel events never reached the viewport. A transparent fill makes it hit-testable.</summary>
    public override void Render(Avalonia.Media.DrawingContext context)
    {
        context.FillRectangle(Avalonia.Media.Brushes.Transparent, new Rect(Bounds.Size));
        base.Render(context);
    }

    /// <summary>Hands a new map to the render thread. The camera is framed on its bounds.</summary>
    public void SetMap(MapMesh? mesh, PvmFile? textures)
    {
        lock (_lock) _pending = (mesh, textures);
        _mapMesh = mesh;
        if (mesh is not null && mesh.TriangleCount > 0) { _framed = mesh; ResetView(); }
        RequestNextFrameRendering();
    }

    /// <summary>Restores the auto-framed default view of the current model (orbit mode) or map.</summary>
    public void ResetView()
    {
        if (_framed is not { } m) return;
        if (OrbitMode) Rig.FrameOrbit(m.Center, m.Radius); else { Rig.FrameMap(m.Center, m.Radius); Rig.RefreshHeight(); }
        RequestNextFrameRendering();
    }

    /// <summary>Hands a sky (drawn behind the map around the camera) to the render thread. Null removes it.</summary>
    public void SetSky(MapMesh? mesh, PvmFile? textures)
    {
        lock (_lock) _pendingSky = (mesh, textures);
        RequestNextFrameRendering();
    }

    /// <summary>Hands the game's own objects (SET file, read-only, never picked) to the render thread. Null removes them.</summary>
    public void SetGameObjects(SetScene? scene)
    {
        lock (_lock) _pendingSet = (scene, true);
        RequestNextFrameRendering();
    }
    /// <summary>SET instances drawn in the last frame and the average frame time in milliseconds over the last 30 frames (0 until 30 frames were rendered).</summary>
    public int SetInstancesDrawn { get; private set; }
    public double AverageFrameMilliseconds { get; private set; }
    private readonly Queue<double> _frameTimes = new();
    /// <summary>Renders one off-screen frame of the given size on the next draw and returns RGBA pixels.</summary>
    public Task<byte[]> CaptureAsync(int width, int height)
    {
        var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock) _capture = (width, height, tcs);
        RequestNextFrameRendering();
        return tcs.Task;
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        try
        {
            _gl = GL.GetApi(gl.GetProcAddress);
            bool gles = gl.ContextInfo.Version.Type == GlProfileType.OpenGLES;
            _renderer = new MapRenderer(_gl, gles);
        }
        catch (Exception ex)
        {
            GlError = ex.Message;
            GlFailed?.Invoke(ex.Message);
        }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _renderer?.Dispose();
        _renderer = null;
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        var renderer = _renderer;
        if (renderer is null) return;
        try
        {
            (MapMesh? Mesh, PvmFile? Textures)? pending;
            (int W, int H, TaskCompletionSource<byte[]> Done)? capture;
            (MapMesh? Mesh, PvmFile? Textures)? pendingSky;
            lock (_lock) { pending = _pending; _pending = null; capture = _capture; _capture = null; pendingSky = _pendingSky; _pendingSky = null; }
            (SetScene? Scene, bool Pending) pendingSet;
            lock (_lock) { pendingSet = _pendingSet; _pendingSet = (null, false); }
            if (pendingSet.Pending) renderer.SetGameObjects(pendingSet.Scene);
            if (pendingSky is { } sky) renderer.SetSky(sky.Mesh, sky.Textures);
            if (pending is { } p) renderer.SetMap(p.Mesh, p.Textures);
            if (_assetsDirty) { renderer.SetDlcAssets(_assets); _assetsDirty = false; }

            double now = _clock.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(0.1, now - _lastTime);
            _lastTime = now;
            UpdateCamera(dt);

            if (capture is { } c)
            {
                try { c.Done.SetResult(renderer.RenderToImage(Camera, c.W, c.H, Options, fb, BuildFrame(c.W / (float)c.H))); }
                catch (Exception ex) { c.Done.SetException(ex); }
            }
            double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
            int w = Math.Max(1, (int)(Bounds.Width * scale)), h = Math.Max(1, (int)(Bounds.Height * scale));
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            renderer.Render(Camera, w, h, Options, BuildFrame(w / (float)h));
            _frameTimes.Enqueue(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            if (_frameTimes.Count > 30) _frameTimes.Dequeue();
            AverageFrameMilliseconds = _frameTimes.Count == 30 ? _frameTimes.Average() : 0;
            SetInstancesDrawn = renderer.LastSetInstancesDrawn;
            FramesRendered++;
        }
        catch (Exception ex)
        {
            GlError = ex.Message;
            GlFailed?.Invoke(ex.Message);
        }
        Dispatcher.UIThread.Post(RequestNextFrameRendering, DispatcherPriority.Background);
    }

    private float PreviewSeconds => AnimateObjects ? (float)_clock.Elapsed.TotalSeconds : 0f;

    private DlcObject? VisibleSelection =>
        _document is { Selected: { } s } d && d.ShowObjects && d.IsInCurrentMap(s) ? s : null;

    private float? GroundBelow(Vector3 p) =>
        _mapMesh is not null && MeshRaycaster.RaycastPoint(_mapMesh, new Ray(p, -Vector3.UnitY)) is { } hit ? hit.Y : null;

    /// <summary>Places the character stand-in on the map under the pointer (or the screen centre). Returns false when nothing was hit.</summary>
    public bool PlaceCharacterAtCursor()
    {
        var point = _cursor ?? new Point(Bounds.Width / 2, Bounds.Height / 2);
        if (_mapMesh is null || MeshRaycaster.RaycastPoint(_mapMesh, RayAt(point)) is not { } hit) return false;
        Rig.PlaceCharacter(hit);
        return true;
    }

    public void PlaceCharacterAtSelection()
    {
        if (VisibleSelection is { } s) Rig.PlaceCharacter(DlcPlacement.Position(s));
    }

    private SceneFrame? BuildFrame(float aspect)
    {
        if (_document is null)
        {
            if (!Rig.CharacterPlaced) return null;
            var only = new SceneFrame();
            Rig.AddCharacterLines(only.DepthLines);
            return only;
        }
        var frame = BuildDocumentFrame();
        Rig.AddCharacterLines(frame.DepthLines);
        return frame;
    }

    private SceneFrame BuildDocumentFrame()
    {
        if (_document is null) return new SceneFrame();
        var selected = VisibleSelection;
        Gizmo? gizmo = null;
        if (selected is not null)
        {
            _gizmo.Origin = DlcPlacement.Position(selected);
            _gizmo.Size = _draggingGizmo ? _gizmo.Size : Gizmo.SizeForDistance(Camera.Position, _gizmo.Origin, Camera.FovY);
            if (_tool == EditTool.Move) gizmo = _gizmo;
            else
            {
                _rotGizmo.Origin = _gizmo.Origin;
                if (!_draggingRing) { _rotGizmo.Radius = _gizmo.Size * 0.8f; _rotGizmo.Axes = DlcRotation.FieldAxes(selected); }
            }
        }
        var objects = _document.VisibleObjects.ToList();
        DlcObject? ghost = null;
        if ((_placement.Armed || _dragOver) && _ghost is { } gp && _document.CurrentLevel >= 0)
        {
            ghost = DlcPresets.Create(AddType, AddPreset, _document.CurrentLevel, _document.CurrentAct, gp.X, gp.Y, gp.Z);
            if (_ghostRotation is { } gr) { ghost.RotationX = gr.X; ghost.RotationY = gr.Y; ghost.RotationZ = gr.Z; }
            objects.Add(ghost);
        }
        var frame = DlcSceneBuilder.BuildFrame(objects, selected, _assets, PreviewSeconds, gizmo);
        if (selected is not null && _tool == EditTool.Rotate) _rotGizmo.Build(frame.TopLines);
        if (ghost is not null)
        {
            var t = DlcSceneBuilder.CreateTarget(ghost, _assets, PreviewSeconds);
            Overlay.WireBox(frame.TopLines, t.World, t.LocalMin, t.LocalMax, GhostColor);
            Overlay.GroundMarker(frame.TopLines, DlcPlacement.Position(ghost), ghost.Y, 12f, GhostColor);
        }
        if (_hover is { } hv && !ReferenceEquals(hv, selected) && objects.Contains(hv))
        {
            var t = DlcSceneBuilder.CreateTarget(hv, _assets, PreviewSeconds);
            Overlay.WireBox(frame.TopLines, t.World, t.LocalMin, t.LocalMax, HoverColor);
        }
        if (selected is not null && GroundUnder(selected) is { } groundY)
            Overlay.GroundMarker(frame.DepthLines, DlcPlacement.Position(selected), groundY, Math.Max(6f, _gizmo.Size * 0.25f), DropLineColor);
        return frame;
    }
    private static readonly Vector4 GhostColor = new(0.3f, 1f, 0.4f, 0.9f);
    private static readonly Vector4 HoverColor = new(1f, 1f, 1f, 0.75f);
    private static readonly Vector4 DropLineColor = new(1f, 0.55f, 0.1f, 1f);
    private (Vector3 Pos, float? Ground, MapMesh? Map)? _groundCache;
    /// <summary>Ground height below an object for the drop line, cached while the object does not move (the ray cast walks every triangle).</summary>
    private float? GroundUnder(DlcObject o)
    {
        var p = DlcPlacement.Position(o);
        if (_groundCache is { } c && c.Pos == p && ReferenceEquals(c.Map, _mapMesh)) return c.Ground;
        float? g = GroundSlide.GroundBelow(p, _mapMesh);
        _groundCache = (p, g, _mapMesh);
        return g;
    }
    /// <summary>Ground height used by the drop line of the selected object (verification).</summary>
    public float? SelectionGround => VisibleSelection is { } s ? GroundUnder(s) : null;

    private Ray RayAt(Point p) => ViewRay.FromScreen(Camera, (float)Bounds.Width, (float)Bounds.Height, (float)p.X, (float)p.Y);

    /// <summary>Frames the camera on the DLC objects of the current map. Returns false when there are none.</summary>
    public bool FrameObjects()
    {
        if (_document is null) return false;
        var list = _document.VisibleObjects.ToList();
        if (list.Count == 0) return false;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var o in list) { var p = DlcPlacement.Position(o); min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        // With a map loaded the speed stays scaled to the map, not to the spread of the objects.
        float speed = Camera.Speed, levelRadius = Camera.LevelRadius, near = Camera.Near, far = Camera.Far;
        Rig.FrameMap((min + max) * 0.5f, Math.Max(60f, (max - min).Length() * 0.5f));
        if (_mapMesh is { TriangleCount: > 0 }) { Camera.Speed = speed; Camera.LevelRadius = levelRadius; Camera.Near = Math.Min(near, Camera.Near); Camera.Far = Math.Max(far, Camera.Far); }
        Rig.RefreshHeight();
        return true;
    }

    /// <summary>Adds an object where the pointer is (a ray cast on the map; the screen centre when the pointer is outside).</summary>
    public DlcObject? AddAtCursor(DlcObjectType type, DlcObjectPreset preset) => AddAt(CursorOrCentre, type, preset, AlignToSurface);

    private Point CursorOrCentre => _cursor ?? new Point(Bounds.Width / 2, Bounds.Height / 2);

    /// <summary>The map point under a screen point (a ray cast on the map), or 200 units along the ray when nothing is hit.</summary>
    private Vector3 WorldPointAt(Point point) => WorldPointAt(point, out _);

    private Vector3 WorldPointAt(Point point, out bool hitMap)
    {
        var ray = RayAt(point);
        Vector3? hit = _mapMesh is null ? null : MeshRaycaster.RaycastPoint(_mapMesh, ray);
        hitMap = hit is not null;
        return hit ?? ray.Origin + ray.Direction * 200f;
    }

    /// <summary>The map point under a screen point with the face normal there (null when the ray misses the map; the point is then 200 units along the ray).</summary>
    private (Vector3 Point, Vector3? Normal, bool Hit) SurfaceAt(Point point)
    {
        var ray = RayAt(point);
        if (_mapMesh is not null && MeshRaycaster.RaycastSurface(_mapMesh, ray) is { } h) return (h.Point, h.Normal, true);
        return (ray.Origin + ray.Direction * 200f, null, false);
    }

    private DlcObject? AddAt(Point point, DlcObjectType type, DlcObjectPreset preset, bool align = false)
    {
        if (_document is null || _document.CurrentLevel < 0) return null;
        var (pos, normal, hitMap) = SurfaceAt(point);
        if (!hitMap) Notice?.Invoke("PlaceMissed");
        var obj = DlcPresets.Create(type, preset, _document.CurrentLevel, _document.CurrentAct, pos.X, pos.Y, pos.Z);
        if (align && normal is { } n && DlcRotation.CanAlign(obj)) PlaceAligned(obj, pos, n);
        _document.Add(obj);
        return obj;
    }

    /// <summary>Puts an object on a surface point with its up axis (a sprite's front) along the normal.</summary>
    private static void PlaceAligned(DlcObject o, Vector3 point, Vector3 normal)
    {
        ApplyRotation(o, DlcRotation.AlignTo(o, normal));
        var p = point + normal * DlcRotation.SurfaceLift(o);
        o.X = DocumentViewModel.ClampS16(p.X); o.Y = DocumentViewModel.ClampS16(p.Y); o.Z = DocumentViewModel.ClampS16(p.Z);
    }
    private static void ApplyRotation(DlcObject o, (ushort X, ushort Y, ushort Z) r) { o.RotationX = r.X; o.RotationY = r.Y; o.RotationZ = r.Z; }

    private readonly PlacementState _placement = new();
    /// <summary>True while the next left click on the map places a new object.</summary>
    public bool PlacementArmed => _placement.Armed;

    /// <summary>Arms placement: the next left click on the map adds an object of <see cref="AddType"/> under the pointer. Returns false when no map is being viewed.</summary>
    public bool BeginPlacement()
    {
        if (_document is null || _document.CurrentLevel < 0) return false;
        _placement.Arm();
        Cursor = new Cursor(StandardCursorType.Cross);
        Focus();
        Notice?.Invoke("PlaceArmed");
        return true;
    }

    /// <summary>Leaves placement mode without adding anything. Returns true when it was armed.</summary>
    public bool CancelPlacement()
    {
        bool was = _placement.Cancel();
        _ghost = null;
        Cursor = Cursor.Default;
        if (was) Notice?.Invoke("PlaceCancelled");
        return was;
    }

    /// <summary>Adds an object at a pixel given as a fraction of the control size (verification mode). Returns the object and the ray hit it was placed at.</summary>
    public (DlcObject? Object, Vector3 Point, bool HitMap) PlaceAtFraction(double fx, double fy)
    {
        var at = new Point(fx * Bounds.Width, fy * Bounds.Height);
        var point = WorldPointAt(at, out bool hitMap);
        return (AddAt(at, AddType, AddPreset, AlignToSurface), point, hitMap);
    }

    /// <summary>Copies the selected object. Reports in the status bar.</summary>
    public bool CopySelection()
    {
        bool ok = _document?.CopySelected() == true;
        Notice?.Invoke(ok ? "Copied" : "NothingSelected");
        return ok;
    }

    /// <summary>Pastes the copied object on the map point under <paramref name="point"/> (the pointer, or the screen centre when null).</summary>
    public DlcObject? PasteAt(Point? point = null) => PasteAt(point, AlignToSurface);

    /// <summary>Paste with an explicit align choice (the pasted object keeps its heading and turns its up axis to the surface normal).</summary>
    public DlcObject? PasteAt(Point? point, bool align)
    {
        if (_document is null) return null;
        if (_document.Clipboard is null) { Notice?.Invoke("NothingToPaste"); return null; }
        if (_document.CurrentLevel < 0) { Notice?.Invoke("NoMapForAdd"); return null; }
        var (pos, normal, hitMap) = SurfaceAt(point ?? CursorOrCentre);
        (ushort, ushort, ushort)? rot = null;
        if (align && normal is { } n && DlcRotation.CanAlign(_document.Clipboard)) { rot = DlcRotation.AlignTo(_document.Clipboard, n); pos += n * DlcRotation.SurfaceLift(_document.Clipboard); }
        var pasted = _document.Paste(_document.CurrentLevel, _document.CurrentAct, pos.X, pos.Y, pos.Z, rot);
        if (pasted is not null) Notice?.Invoke(hitMap ? "Pasted" : "PlaceMissed");
        return pasted;
    }

    public DlcObject? DuplicateSelection()
    {
        var copy = _document?.Duplicate();
        Notice?.Invoke(copy is null ? "NothingSelected" : "Duplicated");
        return copy;
    }

    public void DeleteSelection()
    {
        if (_document?.Selected is { } sel) _document.Delete(sel); else Notice?.Invoke("NothingSelected");
    }

    /// <summary>The gizmo origin is otherwise refreshed on the render thread only; a hit test right after an inspector edit would use the old one.</summary>
    private bool RefreshGizmoOrigin(DlcObject selected)
    {
        _gizmo.Origin = DlcPlacement.Position(selected);
        if (!_draggingRing)
        {
            _rotGizmo.Origin = _gizmo.Origin;
            _rotGizmo.Radius = Gizmo.SizeForDistance(Camera.Position, _gizmo.Origin, Camera.FovY) * 0.8f;
            _rotGizmo.Axes = DlcRotation.FieldAxes(selected);
        }
        return true;
    }

    /// <summary>A point of a rotation ring of the selected object, <paramref name="degrees"/> from the ring start (verification: drive a ring drag with pointer events).</summary>
    public Vector3 RingPoint(GizmoHandle handle, double degrees)
    {
        if (VisibleSelection is { } s) RefreshGizmoOrigin(s);
        var (u, v) = RotateGizmo.PlaneBasis(_rotGizmo.AxisOf(handle));
        double a = degrees * Math.PI / 180.0;
        return _rotGizmo.Origin + (u * (float)Math.Cos(a) + v * (float)Math.Sin(a)) * _rotGizmo.Radius;
    }

    private DlcObject? PickAt(Point p)
    {
        if (_document is null) return null;
        var targets = DlcSceneBuilder.CreateTargets(_document.VisibleObjects.ToList(), _assets, PreviewSeconds);
        return ObjectPicker.Pick(RayAt(p), targets)?.Id as DlcObject;
    }

    /// <summary>Opens the object menu at the pointer. A click on an object selects it first. Nothing opens without a document.</summary>
    private void ShowContextMenu(Point at)
    {
        if (_document is null) return;
        if (PickAt(at) is { } hit) _document.Select(hit);
        _menuPoint = at;
        bool selected = _document.Selected is not null;
        MenuItem Item(string key, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = Localization.Loc.Get(key), IsEnabled = enabled };
            item.Click += (_, _) => action();
            return item;
        }
        var menu = new ContextMenu();
        menu.Items.Add(Item("Ctx.Copy", () => CopySelection(), selected));
        menu.Items.Add(Item("Ctx.PasteHere", () => PasteAt(_menuPoint), _document.Clipboard is not null));
        menu.Items.Add(Item("Ctx.Duplicate", () => DuplicateSelection(), selected));
        menu.Items.Add(Item("Ctx.Delete", DeleteSelection, selected));
        menu.Items.Add(Item("Ctx.ResetRotation", () => ResetSelectionRotation(), selected));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Ctx.AddHere", () => { if (AddAt(_menuPoint, AddType, AddPreset) is null) Notice?.Invoke("NoMapForAdd"); }, _document.CurrentLevel >= 0));
        menu.Opened += (_, _) => InputTrace?.Invoke("menu opened");
        menu.Open(this);
    }

    private bool KeyHeld(params Key[] keys) => keys.Any(_keys.Contains);
    private bool MovementHeld => KeyHeld(Key.W, Key.A, Key.S, Key.D, Key.Q, Key.E, Key.Up, Key.Down, Key.Left, Key.Right);
    private void UpdateCamera(float dt)
    {
        float f = (KeyHeld(Key.W, Key.Up) ? 1 : 0) - (KeyHeld(Key.S, Key.Down) ? 1 : 0);
        float r = (KeyHeld(Key.D, Key.Right) ? 1 : 0) - (KeyHeld(Key.A, Key.Left) ? 1 : 0);
        float u = (KeyHeld(Key.E) ? 1 : 0) - (KeyHeld(Key.Q) ? 1 : 0);
        Rig.Update(f, r, u, dt, KeyHeld(Key.LeftShift, Key.RightShift), KeyHeld(Key.LeftCtrl, Key.RightCtrl));
    }
    /// <summary>Raised when the camera speed scale changed ([ and ] keys), so the window can save it.</summary>
    public event Action<float>? SpeedChanged;
    /// <summary>Multiplies the camera speed scale by 1.25 per step (negative steps slow down) and reports it.</summary>
    public void ChangeSpeed(float steps)
    {
        Camera.AdjustSpeed(steps);
        SpeedChanged?.Invoke(Camera.SpeedScale);
    }
    /// <summary>F: frames the selected object (and makes it the orbit pivot); without a selection frames all DLC objects of the map. Returns false when there was nothing to frame.</summary>
    public bool FocusSelection()
    {
        if (VisibleSelection is { } s)
        {
            var t = DlcSceneBuilder.CreateTarget(s, _assets, PreviewSeconds);
            var a = Vector3.Transform(t.LocalMin, t.World);
            var b = Vector3.Transform(t.LocalMax, t.World);
            var center = DlcPlacement.Position(s);
            float radius = Math.Max(10f, (b - a).Length() * 0.5f);
            Rig.Focus(center, radius);
            // Keep the camera in front of walls and ceilings between it and the object.
            var back = Camera.Position - center;
            float dist = back.Length();
            if (_mapMesh is not null && dist > 1f && MeshRaycaster.Raycast(_mapMesh, new Ray(center + back / dist * (radius * 0.5f), back / dist)) is { } hit && hit + radius * 0.5f < dist)
                Camera.Position = center + back / dist * Math.Max(radius * 0.5f, hit + radius * 0.5f - 2f);
            Rig.RefreshHeight();
            RequestNextFrameRendering();
            return true;
        }
        return FrameObjects();
    }
    /// <summary>Sets the selected object's three rotation angles to 0 as one undoable step. Returns false when nothing is selected.</summary>
    public bool ResetSelectionRotation()
    {
        if (_document?.Selected is not { } s) { Notice?.Invoke("NothingSelected"); return false; }
        _document.ResetRotation(s);
        Notice?.Invoke("RotationReset");
        return true;
    }
    /// <summary>End: puts the selected object on the ground below it as one undoable move. Returns false (and reports why) when nothing is selected or there is no ground.</summary>
    public bool DropSelectionToGround()
    {
        if (_document is null || VisibleSelection is not { } s) { Notice?.Invoke("NothingSelected"); return false; }
        if (GroundSlide.DropToGround(s, _mapMesh) is not { } y) { Notice?.Invoke("NoGround"); return false; }
        _document.Move(s, s.X, y, s.Z);
        Notice?.Invoke("Dropped");
        return true;
    }
    /// <summary>Grid size used to snap dragged and placed objects on the axes being moved (0 = off). Ground-slide never snaps Y.</summary>
    public float GridSize { get; set; }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;
        if (e.Key == Key.Escape && CancelPlacement()) { e.Handled = true; return; }
        if (e.Key == Key.Delete && _document?.Selected is { } sel) { _document.Delete(sel); e.Handled = true; return; }
        bool slowMove = ctrl && MovementHeld && e.Key is Key.W or Key.A or Key.S or Key.D or Key.Q or Key.E;
        if (ctrl && !slowMove && _document is not null && e.Key is Key.C or Key.V or Key.D)
        {
            if (e.Key == Key.C) CopySelection();
            else if (e.Key == Key.V) PasteAt();
            else DuplicateSelection();
            e.Handled = true;
            return;
        }
        if (!ctrl && !OrbitMode)
        {
            switch (e.Key)
            {
                case Key.Insert: if (AddAtCursor(AddType, AddPreset) is null) Notice?.Invoke("NoMapForAdd"); e.Handled = true; return;
                case Key.F: if (!FocusSelection()) Notice?.Invoke("NothingSelected"); e.Handled = true; return;
                case Key.End: DropSelectionToGround(); e.Handled = true; return;
                case Key.G: Tool = EditTool.Move; e.Handled = true; return;
                case Key.R: Tool = EditTool.Rotate; e.Handled = true; return;
                case Key.OemCloseBrackets or Key.OemPlus or Key.Add: ChangeSpeed(1); e.Handled = true; return;
                case Key.OemOpenBrackets or Key.OemMinus or Key.Subtract: ChangeSpeed(-1); e.Handled = true; return;
            }
        }
        _keys.Add(e.Key);
        if (slowMove) { e.Handled = true; return; }
        base.OnKeyDown(e);
    }
    protected override void OnKeyUp(KeyEventArgs e)
    {
        _keys.Remove(e.Key);
        base.OnKeyUp(e);
    }
    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e)
    {
        _keys.Clear();
        base.OnLostFocus(e);
    }
    // ------------------------------------------------------------------ pointer (map-style scheme, see ViewportInput)
    private (InputButton Button, InputAction Action, Point At, DlcObject? Object)? _press;
    private (Vector3 Point, bool OnGround)? _grab;
    private readonly GroundSlide _slide = new();
    private DlcObject? _hover;
    private Vector3? _ghost;
    private (ushort X, ushort Y, ushort Z)? _ghostRotation;
    private bool _dragOver;
    /// <summary>The gesture of the button held now (None when no button is held). Verification and tests.</summary>
    public InputAction CurrentGesture => _press?.Action ?? InputAction.None;
    /// <summary>The map point the placement ghost is drawn at, or null (placement off or the pointer misses the map).</summary>
    public Vector3? GhostPoint => _ghost;
    public DlcObject? Hovered => _hover;
    /// <summary>The control pixel a world point projects to (verification: pressing on an object).</summary>
    public Point ProjectToControl(Vector3 world)
    {
        float w = (float)Math.Max(1, Bounds.Width), h = (float)Math.Max(1, Bounds.Height);
        var c = Vector4.Transform(new Vector4(world, 1), Camera.ViewProjection(w / h));
        return new Point((c.X / c.W * 0.5f + 0.5f) * w, (0.5f - c.Y / c.W * 0.5f) * h);
    }
    /// <summary>The map point under a control pixel and whether the ray hit the map (verification).</summary>
    public (Vector3 Point, bool HitMap) MapPointAt(Point at) { var p = WorldPointAt(at, out bool hit); return (p, hit); }
    /// <summary>A pixel given as a fraction of the control size.</summary>
    public Point PointAtFraction(double fx, double fy) => new(fx * Bounds.Width, fy * Bounds.Height);
    private static InputButton? ButtonOf(PointerUpdateKind kind) => kind switch
    {
        PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.LeftButtonReleased => InputButton.Left,
        PointerUpdateKind.RightButtonPressed or PointerUpdateKind.RightButtonReleased => InputButton.Right,
        PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.MiddleButtonReleased => InputButton.Middle,
        _ => null,
    };
    /// <summary>Orbit pivot for a right drag: the map point under the cursor, else the last focus point, else a point ahead at the distance of the map centre.</summary>
    private Vector3 ChoosePivot(Point at)
    {
        var ray = RayAt(at);
        if (_mapMesh is not null && MeshRaycaster.RaycastPoint(_mapMesh, ray) is { } hit) return hit;
        if (Rig.FocusPoint is { } f) return f;
        float d = _mapMesh is not null ? Math.Max(50f, Vector3.Distance(Camera.Position, _mapMesh.Center)) : 200f;
        return Camera.Position + ray.Direction * d;
    }
    private GizmoHandle HitHandle(Ray ray) => _tool == EditTool.Rotate ? _rotGizmo.HitTest(ray) : _gizmo.HitTest(ray);
    private Vector3 Snapped(Vector3 p, bool x, bool y, bool z) => SnapMath.Grid(p, GridSize, x, y, z);
    /// <summary>Placement: adds one object at the map point under <paramref name="at"/> (grid snapped on X/Z) and keeps placement mode on.</summary>
    private DlcObject? StampAt(Point at, bool align = false)
    {
        if (_document is null || _document.CurrentLevel < 0) { Notice?.Invoke("NoMapForAdd"); return null; }
        var (hitPos, normal, hitMap) = SurfaceAt(at);
        if (!hitMap) Notice?.Invoke("PlaceMissed");
        var obj = DlcPresets.Create(AddType, AddPreset, _document.CurrentLevel, _document.CurrentAct, hitPos.X, hitPos.Y, hitPos.Z);
        // Aligned objects sit exactly on the surface point (grid snapping would pull them off a wall or slope).
        if (align && normal is { } n && DlcRotation.CanAlign(obj)) PlaceAligned(obj, hitPos, n);
        else
        {
            var pos = Snapped(hitPos, true, false, true);
            obj.X = DocumentViewModel.ClampS16(pos.X); obj.Y = DocumentViewModel.ClampS16(pos.Y); obj.Z = DocumentViewModel.ClampS16(pos.Z);
        }
        _document.Add(obj);
        return obj;
    }
    /// <summary>Button pressed at a point of the control (called by the pointer handlers; public so verification code can drive the viewport in-process).</summary>
    public void PointerDown(InputButton button, Point at, KeyModifiers mods = KeyModifiers.None, int clickCount = 1)
    {
        _cursor = at;
        if (_press is not null) return;   // one gesture at a time
        var ray = RayAt(at);
        bool doc = _document is not null;
        bool armed = doc && _placement.Armed;
        var handle = GizmoHandle.None;
        DlcObject? selected = VisibleSelection;
        if (button == InputButton.Left && !armed && selected is not null && RefreshGizmoOrigin(selected)) handle = HitHandle(ray);
        DlcObject? hitObject = button == InputButton.Left && doc && !armed && handle == GizmoHandle.None ? PickAt(at) : null;
        var ctx = new InputContext(hitObject is not null, handle != GizmoHandle.None, armed, Rig.Mode, (mods & KeyModifiers.Control) != 0, clickCount >= 2);
        var action = ViewportInput.Press(button, ctx);
        _press = (button, action, at, hitObject);
        _rightClick.Press(at.X, at.Y);
        _lastPointer = at;
        _hover = null;
        switch (action)
        {
            case InputAction.Stamp: StampAt(at, AlignNow(mods)); break;
            case InputAction.PlaceCharacter: if (!PlaceCharacterAtCursor()) Notice?.Invoke("NoMapForAdd"); break;
            case InputAction.GizmoDrag when selected is not null && _tool == EditTool.Rotate && _rotGizmo.BeginDrag(handle, ray):
                _draggingRing = true;
                _dragStart = selected.Clone();
                _document!.BeginDrag(selected);
                break;
            case InputAction.GizmoDrag when selected is not null && _tool == EditTool.Move && _gizmo.BeginDrag(handle, ray):
                _draggingGizmo = true;
                _dragStart = selected.Clone();
                _document!.BeginDrag(selected);
                break;
            case InputAction.Select when doc:
                _document!.Select(hitObject);
                if (hitObject is not null) ObjectClicked?.Invoke(hitObject);
                break;
            case InputAction.FlyTo:
                var target = WorldPointAt(at, out bool hitMap);
                if (hitMap) Rig.FlyTo(Rig.FlyDestination(target));
                _press = (button, InputAction.None, at, null);
                break;
            case InputAction.PanGrab:
                var p = WorldPointAt(at, out bool onMap);
                _grab = (p, onMap);
                break;
            case InputAction.Orbit: Rig.BeginPivot(ChoosePivot(at)); break;
        }
        RequestNextFrameRendering();
    }
    /// <summary>Pointer moved (with or without a button held).</summary>
    public void PointerMove(Point at, KeyModifiers mods = KeyModifiers.None)
    {
        _cursor = at;
        if (_press is not { } pr)
        {
            if (_placement.Armed || _dragOver) _ghost = GhostAt(at, AlignNow(mods));
            else { _ghost = null; _ghostRotation = null; }
            var hover = GizmoHandle.None;
            if (_document is not null && VisibleSelection is { } vs && RefreshGizmoOrigin(vs)) hover = HitHandle(RayAt(at));
            _gizmo.Hover = _tool == EditTool.Move ? hover : GizmoHandle.None;
            _rotGizmo.Hover = _tool == EditTool.Rotate ? hover : GizmoHandle.None;
            _hover = _document is not null && !_placement.Armed && hover == GizmoHandle.None ? PickAt(at) : null;
            return;
        }
        _rightClick.Move(at.X, at.Y);
        var last = _lastPointer ?? at;
        _lastPointer = at;
        if (_draggingRing)
        {
            float step = RotationSnapDegrees > 0 ? RotationSnapDegrees : (mods & KeyModifiers.Shift) != 0 ? RotationDragSolver.DefaultSnapDegrees : 0f;
            if (_document is not null && _dragStart is not null && RotationDragSolver.Resolve(_rotGizmo, RayAt(at), _dragStart, step) is { } r)
                _document.DragRotateTo(r.X, r.Y, r.Z);
            return;
        }
        if (_draggingGizmo)
        {
            if (_document is not null && _dragStart is not null && GizmoDragSolver.Resolve(_gizmo, RayAt(at), _dragStart, _mapMesh, SnapToGround) is { } t)
            {
                var (x, y, z) = SnapMath.Axes(_gizmo.Active);
                // Ground snap owns Y on the ground handle, so the grid never snaps it there.
                if (SnapToGround && _gizmo.Active is GizmoHandle.PlaneXZ or GizmoHandle.AxisX or GizmoHandle.AxisZ) y = false;
                t = Snapped(t, x, y, z);
                _document.DragTo(t.X, t.Y, t.Z);
            }
            return;
        }
        if (!_rightClick.Dragged) return;
        float dx = (float)(at.X - last.X), dy = (float)(at.Y - last.Y);
        switch (ViewportInput.Drag(pr.Action))
        {
            case InputAction.SlideObject when _document is not null && pr.Object is { } obj:
                if (!_slide.Active) { _slide.Begin(obj, _mapMesh, SnapToGround); _document.BeginDrag(obj); }
                bool shift = (mods & KeyModifiers.Shift) != 0;
                if (!shift && AlignNow(mods) && DlcRotation.CanAlign(obj))
                {
                    // Align to surface: sit on the hit point, up axis = hit normal. No grid snap (it would pull the object off a wall or slope).
                    if (_slide.ResolveAligned(RayAt(at), _mapMesh) is { } al)
                    {
                        _document.DragTo(al.Position.X, al.Position.Y, al.Position.Z);
                        _document.DragRotateTo(al.Rotation.X, al.Rotation.Y, al.Rotation.Z);
                    }
                }
                else if (_slide.Resolve(RayAt(at), shift, _mapMesh) is { } pos)
                {
                    var sr = _slide.StartRotation;
                    if (obj.RotationX != sr.X || obj.RotationY != sr.Y || obj.RotationZ != sr.Z) _document.DragRotateTo(sr.X, sr.Y, sr.Z);
                    pos = Snapped(pos, true, false, true);
                    _document.DragTo(pos.X, pos.Y, pos.Z);
                }
                break;
            case InputAction.PanGrab when _grab is { } g:
                Rig.GrabPan(RayAt(at), g.Point, g.OnGround);
                break;
            case InputAction.Orbit or InputAction.ChaseTurn:
                Rig.Look(dx, dy);
                break;
        }
        RequestNextFrameRendering();
    }
    /// <summary>Button released.</summary>
    public void PointerUp(InputButton button, Point at)
    {
        _cursor = at;
        if (_press is not { } pr || pr.Button != button) return;
        bool click = _rightClick.Release(at.X, at.Y);
        if (_draggingGizmo)
        {
            _draggingGizmo = false;
            _dragStart = null;
            _gizmo.EndDrag();
            _document?.EndDrag();
        }
        if (_draggingRing)
        {
            _draggingRing = false;
            _dragStart = null;
            _rotGizmo.EndDrag();
            _document?.EndDrag();
        }
        if (_slide.Active) { _slide.End(); _document?.EndDrag(); }
        if (pr.Action == InputAction.Orbit) Rig.EndPivot();
        _press = null;
        _grab = null;
        _lastPointer = null;
        switch (ViewportInput.Release(button, pr.Action, !click, _document is not null && _placement.Armed))
        {
            case InputAction.OpenMenu: ShowContextMenu(at); break;
            case InputAction.ExitPlacement: CancelPlacement(); _ghost = null; break;
            case InputAction.Select: _document?.Select(null); break;
        }
        RequestNextFrameRendering();
    }
    /// <summary>Wheel at a point: zoom toward the map point under it (free camera), chase distance (character view), dolly (model viewers).</summary>
    public void WheelAt(Point at, double notches)
    {
        _cursor = at;
        if (OrbitMode) { Rig.Dolly((float)notches); return; }
        if (Rig.Mode == CameraMode.Character) { Rig.Zoom((float)notches); return; }
        Rig.QueueZoom(WorldPointAt(at), (float)notches);
        RequestNextFrameRendering();
    }
    private Vector3? GhostAt(Point at, bool align)
    {
        var (p, normal, hit) = SurfaceAt(at);
        _ghostRotation = null;
        if (!hit) return null;
        if (align && normal is { } n)
        {
            var proto = DlcPresets.Create(AddType, AddPreset, 0, 0, 0, 0, 0);
            if (DlcRotation.CanAlign(proto)) { _ghostRotation = DlcRotation.AlignTo(proto, n); return p + n * DlcRotation.SurfaceLift(proto); }
        }
        return Snapped(p, true, false, true);
    }
    /// <summary>Drag from the catalog (Add button) over the map: shows the ghost at the point. Returns true when a drop there would place an object.</summary>
    public bool CatalogDragOver(Point at)
    {
        _dragOver = true;
        _cursor = at;
        _ghost = GhostAt(at, AlignToSurface);
        RequestNextFrameRendering();
        return _document is not null && _document.CurrentLevel >= 0;
    }
    public void CatalogDragLeave()
    {
        _dragOver = false;
        if (!_placement.Armed) _ghost = null;
    }
    /// <summary>Drop from the catalog: places one object of <see cref="AddType"/> at the point.</summary>
    public DlcObject? CatalogDrop(Point at)
    {
        _dragOver = false;
        if (!_placement.Armed) _ghost = null;
        return StampAt(at, AlignToSurface);
    }
    public const string CatalogDragFormat = "SA1DLC.AddObject";
    private void InitDragDrop()
    {
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (!e.Data.Contains(CatalogDragFormat)) { e.DragEffects = DragDropEffects.None; return; }
            e.DragEffects = CatalogDragOver(e.GetPosition(this)) ? DragDropEffects.Copy : DragDropEffects.None;
        });
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => CatalogDragLeave());
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (!e.Data.Contains(CatalogDragFormat)) return;
            CatalogDrop(e.GetPosition(this));
            Focus();
        });
    }
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint(this).Properties;
        InputTrace?.Invoke($"pressed {props.PointerUpdateKind}");
        Focus();
        if (OrbitMode)
        {
            if (props.IsLeftButtonPressed || props.IsRightButtonPressed || props.IsMiddleButtonPressed)
            {
                _lastPointer = e.GetPosition(this);
                _orbitPan = !props.IsLeftButtonPressed;
                e.Pointer.Capture(this);
            }
            e.Handled = true;
            return;
        }
        if (ButtonOf(props.PointerUpdateKind) is { } button && _press is null)
        {
            PointerDown(button, e.GetPosition(this), e.KeyModifiers, e.ClickCount);
            if (_press is not null) e.Pointer.Capture(this);
            e.Handled = true;
        }
        base.OnPointerPressed(e);
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        var props = e.GetCurrentPoint(this).Properties;
        InputTrace?.Invoke($"released {props.PointerUpdateKind}");
        if (OrbitMode)
        {
            if (!props.IsLeftButtonPressed && !props.IsRightButtonPressed && !props.IsMiddleButtonPressed) { _lastPointer = null; e.Pointer.Capture(null); }
            e.Handled = true;
            return;
        }
        if (ButtonOf(props.PointerUpdateKind) is { } button && _press is { } pr && pr.Button == button)
        {
            PointerUp(button, e.GetPosition(this));
            e.Pointer.Capture(null);
        }
        base.OnPointerReleased(e);
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        // Capture lost mid-gesture (another window, Alt+Tab): end it without the click action.
        if (_press is { } pr && !OrbitMode)
        {
            _rightClick.Cancel();
            if (_draggingGizmo) { _draggingGizmo = false; _dragStart = null; _gizmo.EndDrag(); _document?.EndDrag(); }
            if (_draggingRing) { _draggingRing = false; _dragStart = null; _rotGizmo.EndDrag(); _document?.EndDrag(); }
            if (_slide.Active) { _slide.End(); _document?.EndDrag(); }
            if (pr.Action == InputAction.Orbit) Rig.EndPivot();
            _press = null; _grab = null; _lastPointer = null;
        }
        base.OnPointerCaptureLost(e);
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var pos = e.GetPosition(this);
        if (OrbitMode)
        {
            _cursor = pos;
            if (_lastPointer is { } last)
            {
                float dx = (float)(pos.X - last.X), dy = (float)(pos.Y - last.Y);
                if (_orbitPan) Rig.PanOrbit(dx, dy); else Rig.Orbit(dx, dy);
                _lastPointer = pos;
            }
            base.OnPointerMoved(e);
            return;
        }
        PointerMove(pos, e.KeyModifiers);
        base.OnPointerMoved(e);
    }
    protected override void OnPointerExited(PointerEventArgs e)
    {
        if (_press is null) { _hover = null; if (!_dragOver) _ghost = null; }
        base.OnPointerExited(e);
    }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        WheelAt(e.GetPosition(this), e.Delta.Y);
        e.Handled = true;
        base.OnPointerWheelChanged(e);
    }
}
