// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.Controls;
using Avalonia.VisualTree;
using SA1DLC.App.Views;
using SA1DLC.Rendering.Imaging;
namespace SA1DLC.App;

/// <summary>
/// Verification mode. <c>SA1DLC_AUTOSHOT=1:1,26:0</c> lists <c>levelId:mapIndex</c> pairs (mapIndex counts from 0 within the level).
/// Each map is loaded, rendered off-screen at 1280x720 and written as a PNG to <c>SA1DLC_AUTOSHOT_DIR</c> (default <c>artifacts</c>).
/// <c>SA1DLC_OPEN=path.vms</c> opens a DLC first; the entry <c>dlc</c> then stands for every map that has DLC objects. For maps with objects a second PNG<
/// (<c>_objects</c>) is framed on the objects with the first one selected, and a third (<c>_ui</c>) shows the window panels (<c>SA1DLC_AUTOSHOT_TAB=n</c> picks the side tab first).
/// <c>SA1DLC_AUTOSHOT_VIEWS=x,y,z,yaw,pitch;...</c> (degrees; yaw 0 looks along +Z, 90 along +X) adds one <c>_viewN</c> PNG per camera pose for every map.
/// <c>SA1DLC_AUTOSHOT_PLACE=fx,fy;...</c> (pixel fractions of the viewport) adds an object at each pixel through the same code path as a click, logs the pixel and the resulting X/Y/Z and writes <c>place_&lt;map&gt;_N.png</c>.
/// The game's own SET objects follow the View option: <c>SA1DLC_AUTOSHOT_SET=on</c> turns them on (they are off by default) and <c>SA1DLC_AUTOSHOT_SET_CHAR=Tails</c> picks the character (neither is saved to the settings).
/// For every map the SET report is printed and appended to <c>set-report.txt</c> in the output folder, and the average frame time of 30 frames is logged.
/// <c>SA1DLC_AUTOSHOT_PREFIX=set_</c> prefixes the map and view PNG names.
/// <c>SA1DLC_AUTOSHOT_CONTROLS=1</c> drives the viewport controls in-process on the last loaded map (focus, grab-pan, orbit, zoom, placement ghost, slide, Shift lock, drop) and writes <c>controls_*.png</c>.
/// <c>SA1DLC_AUTOSHOT_ROTATE=1</c> drives the rotation rings (with 15-degree snap), undo, and align-to-surface drags, placement and paste onto a wall, a floor and a ceiling in-process on the last loaded map and writes <c>rotate_*.png</c> and <c>align_*.png</c>.
/// The process exits with a non-zero code when any step fails.
/// </summary>
public static class AutoShot
{
    public static int ExitCode { get; private set; }
    public static bool Requested => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT"));

    public static async Task RunAsync(MainWindow window, IClassicDesktopStyleApplicationLifetime desktop)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            await RunCoreAsync(window, cts.Token);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("AUTOSHOT FAILED: " + ex.Message);
            ExitCode = 2;
        }
        Dispatcher.UIThread.Post(() => desktop.Shutdown(ExitCode));
    }

    private static async Task RunCoreAsync(MainWindow window, CancellationToken ct)
    {
        var vp = window.ViewportControl;
        string dir = Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_DIR") is { Length: > 0 } d ? d : Path.Combine(Directory.GetCurrentDirectory(), "artifacts");
        Directory.CreateDirectory(dir);
        var detection = window.Detection ?? throw new InvalidOperationException("No game data folder is configured (set SA1DLC_GAMEDATA).");
        Console.WriteLine($"Game data: {detection.Status} {detection.VersionLabel} md5={detection.Md5} size={detection.FileSize}");
        await WaitFor(() => vp.FramesRendered > 0 || vp.GlError is not null, ct, "the OpenGL context to start");
        if (vp.GlError is not null) throw new InvalidOperationException("OpenGL initialisation failed: " + vp.GlError);

        if (Environment.GetEnvironmentVariable("SA1DLC_OPEN") is { Length: > 0 } dlcPath)
        {
            if (!window.TryOpenDlc(dlcPath, out var error)) throw new InvalidOperationException($"Could not open DLC '{dlcPath}': {error}");
            var opened = window.Document!;
            Console.WriteLine($"DLC: '{opened.Dlc.Title}' {opened.Items.Count} objects");
            foreach (var (key, objs) in opened.GroupedByMap())
                Console.WriteLine($"  level {key.Level} ({SA1DLC.Core.Dlc.DlcLevels.NameOf(key.Level)}) act {key.Act}: {objs.Count} objects, map available: {window.FindArea(key.Level, key.Act) is not null}");
        }
        if (Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_SET") is { Length: > 0 } setMode || Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_SET_CHAR") is { Length: > 0 })
        {
            bool show = string.Equals(Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_SET"), "on", StringComparison.OrdinalIgnoreCase);
            var character = Enum.TryParse<SA1DLC.Formats.Levels.SetCharacter>(Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_SET_CHAR"), true, out var ch) ? ch : SA1DLC.Formats.Levels.SetCharacter.Sonic;
            window.ApplySetObjects(show, character);
            Console.WriteLine($"SET objects: {(show ? "on" : "off")}, character {character}");
        }
        string prefix = Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_PREFIX") ?? "";
        var specs = new List<string>();
        foreach (var raw in Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT")!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (raw == "dlc" && window.Document is { } doc)
                specs.AddRange(doc.GroupedByMap().Where(g => window.FindArea(g.Key.Level, g.Key.Act) is not null).Select(g => $"{g.Key.Level}:{g.Key.Act}"));
            else specs.Add(raw);
        }
        foreach (var spec in specs)
        {
            var parts = spec.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], out int level) || !int.TryParse(parts[1], out int act))
            {
                // A bare "1" (the plain on switch) is accepted and means "nothing to shoot".
                if (spec == "1") continue;
                throw new InvalidOperationException($"Bad autoshot entry '{spec}', expected levelId:mapIndex.");
            }
            var area = window.FindArea(level, act) ?? throw new InvalidOperationException($"No map for level {level} index {act}.");
            if (!await window.LoadAreaAsync(area)) throw new InvalidOperationException($"Loading '{area.Name}' failed.");
            await window.SetObjectsTask.WaitAsync(ct);
            if (window.LastSetReport is { } setReport)
            {
                Console.WriteLine("  " + setReport.Summary);
                File.AppendAllText(Path.Combine(dir, "set-report.txt"), setReport.ToText());
            }
            int start = vp.FramesRendered;
            await WaitFor(() => vp.FramesRendered >= start + 35 || vp.GlError is not null, ct, "frames to render");
            Console.WriteLine($"  frame time, average of 30 frames: {vp.AverageFrameMilliseconds:0.00} ms (CPU side of the draw call), SET instances drawn {vp.SetInstancesDrawn}");
            var rgba = await vp.CaptureAsync(1280, 720).WaitAsync(ct);
            string file = Path.Combine(dir, $"{prefix}{level:00}_{act}_{area.Name.Replace(' ', '_')}.png");
            await File.WriteAllBytesAsync(file, PngWriter.Encode(rgba, 1280, 720), ct);
            Console.WriteLine($"{area.Name}: {window.LastTriangleCount} triangles, {Distinct(rgba)} distinct colours, {window.LastLoadWarnings.Count} warnings, sky {window.LastSkyTriangleCount} triangles -> {file}");
            if (Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_CAMERAS") == "1")
            {
                foreach (var mode in new[] { SA1DLC.Rendering.Camera.CameraMode.Character })
                {
                    window.SetCameraMode(mode);
                    start = vp.FramesRendered;
                    await WaitFor(() => vp.FramesRendered >= start + 3 || vp.GlError is not null, ct, "frames to render");
                    rgba = await vp.CaptureAsync(1280, 720).WaitAsync(ct);
                    string camFile = Path.Combine(dir, $"{level:00}_{act}_{area.Name.Replace(' ', '_')}_cam_{mode}.png");
                    await File.WriteAllBytesAsync(camFile, PngWriter.Encode(rgba, 1280, 720), ct);
                    Console.WriteLine($"  camera {mode}: {Distinct(rgba)} distinct colours -> {camFile}");
                }
                window.SetCameraMode(SA1DLC.Rendering.Camera.CameraMode.Fly);
            }
            if (Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_VIEWS") is { Length: > 0 } views)
            {
                int vi = 0;
                foreach (var view in views.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var f = view.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    if (f.Length != 5) throw new InvalidOperationException($"Bad view '{view}', expected x,y,z,yawDegrees,pitchDegrees.");
                    var cam = vp.Camera;
                    cam.Position = new System.Numerics.Vector3(f[0], f[1], f[2]);
                    cam.Yaw = f[3] * MathF.PI / 180f;
                    cam.Pitch = f[4] * MathF.PI / 180f;
                    start = vp.FramesRendered;
                    await WaitFor(() => vp.FramesRendered >= start + 3 || vp.GlError is not null, ct, "frames to render");
                    rgba = await vp.CaptureAsync(1280, 720).WaitAsync(ct);
                    string viewFile = Path.Combine(dir, $"{prefix}{level:00}_{act}_{area.Name.Replace(' ', '_')}_view{vi++}.png");
                    await File.WriteAllBytesAsync(viewFile, PngWriter.Encode(rgba, 1280, 720), ct);
                    Console.WriteLine($"  view {view}: {Distinct(rgba)} distinct colours -> {viewFile}");
                }
            }
            if (Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_PLACE") is { Length: > 0 } places && window.Document is not null)
            {
                // Same code path as a click in the viewport (AddAt with the ray of that pixel). The capture keeps the control's aspect so pixel fractions match.
                int ph = Math.Max(1, (int)Math.Round(1280 * vp.Bounds.Height / Math.Max(1, vp.Bounds.Width)));
                int pi = 0;
                foreach (var spot in places.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var f = spot.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    if (f.Length != 2) throw new InvalidOperationException($"Bad place '{spot}', expected fx,fy (fractions of the viewport).");
                    var (placed, point, hitMap) = vp.PlaceAtFraction(f[0], f[1]);
                    if (placed is null) throw new InvalidOperationException("Placement needs an open DLC and a loaded map.");
                    window.Document.Select(placed);
                    start = vp.FramesRendered;
                    await WaitFor(() => vp.FramesRendered >= start + 3 || vp.GlError is not null, ct, "frames to render");
                    rgba = await vp.CaptureAsync(1280, ph).WaitAsync(ct);
                    string placeFile = Path.Combine(dir, $"place_{area.Name.Replace(' ', '_').ToLowerInvariant()}_{pi++}.png");
                    await File.WriteAllBytesAsync(placeFile, PngWriter.Encode(rgba, 1280, ph), ct);
                    Console.WriteLine($"  place pixel ({f[0] * 1280:0.#},{f[1] * ph:0.#}) of 1280x{ph}: ray hit map={hitMap} at ({point.X:0.###}, {point.Y:0.###}, {point.Z:0.###}) -> object X/Y/Z = {placed.X}/{placed.Y}/{placed.Z} -> {placeFile}");
                }
                window.Document.Select(null);
            }            if (window.Document is { } document && document.VisibleObjects.Any())
            {
                int shown = document.VisibleObjects.Count();
                document.Select(document.VisibleObjects.First());
                vp.FrameObjects();
                start = vp.FramesRendered;
                await WaitFor(() => vp.FramesRendered >= start + 3 || vp.GlError is not null, ct, "frames to render");
                rgba = await vp.CaptureAsync(1280, 720).WaitAsync(ct);
                string objFile = Path.Combine(dir, $"{level:00}_{act}_{area.Name.Replace(' ', '_')}_objects.png");
                await File.WriteAllBytesAsync(objFile, PngWriter.Encode(rgba, 1280, 720), ct);
                Console.WriteLine($"  {shown} DLC objects drawn, {Distinct(rgba)} distinct colours, selected #{document.Items.IndexOf(document.Selected!)} -> {objFile}");
                if (int.TryParse(Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_TAB"), out int tab)) { window.SelectSideTab(tab); Console.WriteLine($"  side tab {tab}"); }
                await Task.Delay(500, ct);
                var size = window.ClientSize;
                var rtb = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
                rtb.Render(window);
                string uiFile = Path.Combine(dir, $"{level:00}_{act}_{area.Name.Replace(' ', '_')}_ui.png");
                rtb.Save(uiFile);
                Console.WriteLine($"  window panels -> {uiFile}");
                document.Select(null);
            }        }
        if (Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_CONTROLS") == "1") await ShootControlsAsync(window, dir, ct);
        if (Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_ROTATE") == "1") await ShootRotationAsync(window, dir, ct);
        if (Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_PANELS") == "1") await ShootPanelsAsync(window, dir, ct);
        if (Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_MODELS") == "1") await ShootModelsAsync(window, dir, ct);
        if (Environment.GetEnvironmentVariable("SA1DLC_AUTOSHOT_VMU") is { Length: > 0 } vmu) await ShootVmuManagerAsync(window, vmu, dir, ct);
        if (Environment.GetEnvironmentVariable("SA1DLC_INPUTPROBE") is { Length: > 0 } log) await ProbeInputAsync(window, log);
    }

    /// <summary>
    /// SA1DLC_INPUTPROBE=logfile: keeps the window open for SA1DLC_INPUTPROBE_SECONDS (default 40) and appends every pointer event and every camera pose change to the file,
    /// so an external script can drive the real window with OS-level mouse and keyboard input and check that the camera reacted.
    /// </summary>
    private static async Task ProbeInputAsync(MainWindow window, string log)
    {
        var vp = window.ViewportControl;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        void Write(string s) { lock (log) File.AppendAllText(log, $"{sw.ElapsedMilliseconds} {s}\n"); }
        File.WriteAllText(log, "");
        vp.InputTrace += Write;
        var c = vp.Camera;
        string last = "";
        var origin = vp.PointToScreen(new Avalonia.Point(0, 0));
        var centre = vp.PointToScreen(new Avalonia.Point(vp.Bounds.Width / 2, vp.Bounds.Height / 2));
        Write($"ready centre {centre.X} {centre.Y} viewport-origin {origin.X} {origin.Y} scale {window.RenderScaling.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        int seconds = int.TryParse(Environment.GetEnvironmentVariable("SA1DLC_INPUTPROBE_SECONDS"), out int n) ? n : 40;
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            await Task.Delay(20);
            string now = $"cam yaw={c.Yaw:F3} pitch={c.Pitch:F3} pos={c.Position.X:F1},{c.Position.Y:F1},{c.Position.Z:F1} speed={c.Speed:F1}";
            if (now != last) { Write(now); last = now; }
        }
    }

    /// <summary>
    /// SA1DLC_AUTOSHOT_CONTROLS=1: calls the viewport's pointer and key entry points (the same methods the Avalonia pointer handlers call) on the loaded map,
    /// logs the numbers that show each control did what it should, and writes controls_frame/ghost/slide/dropline/help/ui PNGs. No OS input is sent.
    /// </summary>
    private static async Task ShootControlsAsync(MainWindow window, string dir, CancellationToken ct)
    {
        var vp = window.ViewportControl;
        var doc = window.Document ?? throw new InvalidOperationException("SA1DLC_AUTOSHOT_CONTROLS needs an open DLC (SA1DLC_OPEN).");
        if (doc.CurrentLevel < 0 || vp.MapMesh is null) throw new InvalidOperationException("SA1DLC_AUTOSHOT_CONTROLS needs a loaded map.");
        int ph = Math.Max(1, (int)Math.Round(1280 * vp.Bounds.Height / Math.Max(1, vp.Bounds.Width)));
        async Task Shot(string name)
        {
            int s = vp.FramesRendered;
            await WaitFor(() => vp.FramesRendered >= s + 3 || vp.GlError is not null, ct, "frames to render");
            var rgba = await vp.CaptureAsync(1280, ph).WaitAsync(ct);
            string file = Path.Combine(dir, name + ".png");
            await File.WriteAllBytesAsync(file, PngWriter.Encode(rgba, 1280, ph), ct);
            Console.WriteLine($"  {name}: {Distinct(rgba)} distinct colours -> {file}");
        }
        async Task Settle(double seconds)
        {
            var until = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < until) { ct.ThrowIfCancellationRequested(); await Task.Delay(30, ct); }
        }
        System.Numerics.Vector3 BodyCentre(SA1DLC.Core.Dlc.DlcObject o)
        {
            var tg = SA1DLC.Rendering.Scene.DlcSceneBuilder.CreateTarget(o, vp.Assets, 0f);
            return System.Numerics.Vector3.Transform((tg.LocalMin + tg.LocalMax) * 0.5f, tg.World);
        }
        string V(System.Numerics.Vector3 v) => $"({v.X:0.#}, {v.Y:0.#}, {v.Z:0.#})";
        var cam = vp.Camera;
        Console.WriteLine($"CONTROLS: base speed {cam.Speed:0.#} u/s for map radius {cam.LevelRadius:0}, scale x{cam.SpeedScale:0.##}, current {vp.Rig.CurrentSpeed:0.#} u/s");
        // 1. F focus on the first DLC object
        var first = doc.VisibleObjects.FirstOrDefault() ?? throw new InvalidOperationException("The map has no DLC objects to focus.");
        doc.Select(first);
        vp.FocusSelection();
        var fp = SA1DLC.Rendering.Scene.DlcPlacement.Position(first);
        Console.WriteLine($"  focus: object at {V(fp)}, camera {V(cam.Position)}, distance {System.Numerics.Vector3.Distance(cam.Position, fp):0.#}, centred dot {System.Numerics.Vector3.Dot(System.Numerics.Vector3.Normalize(fp - cam.Position), cam.Forward):0.0000}, pivot {V(vp.Rig.FocusPoint ?? default)}");
        await Shot("controls_frame");
        doc.Select(null);
        // 2. left drag on empty map = grab-pan
        var a = vp.PointAtFraction(0.2, 0.75);
        var (grab, hitA) = vp.MapPointAt(a);
        vp.PointerDown(Editing.InputButton.Left, a);
        var gesture = vp.CurrentGesture;
        var b = vp.PointAtFraction(0.45, 0.6);
        vp.PointerMove(new Avalonia.Point((a.X + b.X) / 2, (a.Y + b.Y) / 2));
        vp.PointerMove(b);
        var (under, hitB) = vp.MapPointAt(b);
        vp.PointerUp(Editing.InputButton.Left, b);
        Console.WriteLine($"  grab-pan ({gesture}): grabbed {V(grab)} (map hit {hitA}); after the drag the point under the cursor is {V(under)} (hit {hitB}), error {System.Numerics.Vector3.Distance(grab, under):0.###}");
        // 3. right drag = orbit around the point under the cursor
        var c0 = vp.PointAtFraction(0.5, 0.5);
        var (pivot, _) = vp.MapPointAt(c0);
        float d0 = System.Numerics.Vector3.Distance(cam.Position, pivot);
        vp.PointerDown(Editing.InputButton.Right, c0);
        for (int i = 1; i <= 10; i++) vp.PointerMove(new Avalonia.Point(c0.X + i * 15, c0.Y + i * 3));
        vp.PointerUp(Editing.InputButton.Right, new Avalonia.Point(c0.X + 150, c0.Y + 30));
        Console.WriteLine($"  orbit: pivot {V(pivot)}, distance before {d0:0.#} after {System.Numerics.Vector3.Distance(cam.Position, pivot):0.#}, pivot centred dot {System.Numerics.Vector3.Dot(System.Numerics.Vector3.Normalize(pivot - cam.Position), cam.Forward):0.0000}, menu opened: no (drag)");
        // 4. wheel = zoom toward the point under the cursor
        var z = vp.PointAtFraction(0.6, 0.6);
        var (zp, _) = vp.MapPointAt(z);
        float zd = System.Numerics.Vector3.Distance(cam.Position, zp);
        vp.WheelAt(z, 2);
        await Settle(0.6);
        Console.WriteLine($"  wheel +2 at {V(zp)}: distance {zd:0.#} -> {System.Numerics.Vector3.Distance(cam.Position, zp):0.#} (expected {zd * 0.85f * 0.85f:0.#})");
        // 5. placement ghost, then stamp twice (mode stays on), right click ends it
        vp.FocusSelection();
        doc.Select(null);
        vp.WheelAt(vp.PointAtFraction(0.5, 0.5), -6);   // zoom out to see the area around the objects
        await Settle(0.8);
        int before = doc.Items.Count;
        if (!vp.BeginPlacement()) throw new InvalidOperationException("Placement could not be armed.");
        var g = vp.PointAtFraction(0.5, 0.62);
        vp.PointerMove(g);
        Console.WriteLine($"  ghost at {V(vp.GhostPoint ?? default)} (null = miss: {vp.GhostPoint is null})");
        await Shot("controls_ghost");
        vp.PointerDown(Editing.InputButton.Left, g); vp.PointerUp(Editing.InputButton.Left, g);
        var stamped = doc.Selected!;
        var g2 = vp.PointAtFraction(0.4, 0.66);
        vp.PointerMove(g2);
        vp.PointerDown(Editing.InputButton.Left, g2); vp.PointerUp(Editing.InputButton.Left, g2);
        bool stillArmed = vp.PlacementArmed;
        var second = doc.Selected!;
        vp.PointerDown(Editing.InputButton.Right, g2); vp.PointerUp(Editing.InputButton.Right, g2);
        Console.WriteLine($"  stamps: {doc.Items.Count - before} objects added, armed after two stamps {stillArmed}, armed after right click {vp.PlacementArmed}");
        // 6. left drag on the object body slides it on the ground; Shift keeps the height (the second stamp is removed so it cannot be picked instead)
        doc.Delete(second);
        doc.Select(null);
        var start = SA1DLC.Rendering.Scene.DlcPlacement.Position(stamped);
        var groundStart = Editing.GroundSlide.GroundBelow(start, vp.MapMesh);
        var press = vp.ProjectToControl(BodyCentre(stamped));
        vp.PointerDown(Editing.InputButton.Left, press);
        var pressGesture = vp.CurrentGesture;
        bool pickedStamp = ReferenceEquals(doc.Selected, stamped);
        var to = vp.PointAtFraction(0.7, 0.7);
        for (int i = 1; i <= 8; i++) vp.PointerMove(new Avalonia.Point(press.X + (to.X - press.X) * i / 8, press.Y + (to.Y - press.Y) * i / 8));
        vp.PointerUp(Editing.InputButton.Left, to);
        var slid = SA1DLC.Rendering.Scene.DlcPlacement.Position(stamped);
        var groundSlid = Editing.GroundSlide.GroundBelow(slid, vp.MapMesh);
        Console.WriteLine($"  slide ({pressGesture} -> slide, picked the stamped object {pickedStamp}): {V(start)} ground {groundStart:0.#} -> {V(slid)} ground {groundSlid:0.#}; height above ground {start.Y - (groundStart ?? 0):0.#} -> {slid.Y - (groundSlid ?? 0):0.#}");
        await Shot("controls_slide");
        doc.Move(stamped, stamped.X, stamped.Y + 60, stamped.Z);
        doc.Select(null);
        var lifted = SA1DLC.Rendering.Scene.DlcPlacement.Position(stamped);
        press = vp.ProjectToControl(BodyCentre(stamped));
        vp.PointerDown(Editing.InputButton.Left, press);
        Console.WriteLine($"  shift slide press: {vp.CurrentGesture}, picked the stamped object {ReferenceEquals(doc.Selected, stamped)}");
        var to2 = new Avalonia.Point(press.X - 120, press.Y + 20);
        for (int i = 1; i <= 6; i++) vp.PointerMove(new Avalonia.Point(press.X + (to2.X - press.X) * i / 6, press.Y + (to2.Y - press.Y) * i / 6), Avalonia.Input.KeyModifiers.Shift);
        vp.PointerUp(Editing.InputButton.Left, to2);
        var locked = SA1DLC.Rendering.Scene.DlcPlacement.Position(stamped);
        Console.WriteLine($"  shift slide: {V(lifted)} -> {V(locked)}, Y unchanged {lifted.Y == locked.Y}");
        // 7. drop line, then End = drop to ground
        Console.WriteLine($"  drop line: object Y {stamped.Y}, ground below {vp.SelectionGround:0.#}");
        await Shot("controls_dropline");
        bool dropped = vp.DropSelectionToGround();
        Console.WriteLine($"  End: dropped {dropped}, Y now {stamped.Y} (ground {Editing.GroundSlide.GroundBelow(SA1DLC.Rendering.Scene.DlcPlacement.Position(stamped), vp.MapMesh):0.#}); undo restores {(doc.Undo() ? stamped.Y.ToString() : "-")}");
        doc.Redo();
        // 8. speed keys and indicator, cheat sheet
        float s0 = cam.SpeedScale;
        vp.ChangeSpeed(1);
        Console.WriteLine($"  speed: scale x{s0:0.##} -> x{cam.SpeedScale:0.##} after ], {vp.Rig.CurrentSpeed:0.#} u/s");
        vp.ChangeSpeed(-1);
        await Task.Delay(500, ct);
        var size = window.ClientSize;
        var rtb = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
        rtb.Render(window);
        rtb.Save(Path.Combine(dir, "controls_ui.png"));
        Console.WriteLine($"  window with the speed indicator -> controls_ui.png");
        var help = MessageDialog.Create(Localization.Loc.Get("Help.Controls.Title"), Localization.Loc.Get("Help.Controls.Body"));
        help.Show(window);
        await Task.Delay(800, ct);
        var hs = help.ClientSize;
        var hb = new RenderTargetBitmap(new PixelSize((int)hs.Width, (int)hs.Height), new Vector(96, 96));
        hb.Render(help);
        hb.Save(Path.Combine(dir, "controls_help.png"));
        help.Close();
        Console.WriteLine($"  cheat sheet {(int)hs.Width}x{(int)hs.Height} -> controls_help.png");
    }
    /// <summary>
    /// SA1DLC_AUTOSHOT_ROTATE=1: calls the viewport's pointer entry points (no OS input) to drag the rotation rings with and without the 15-degree snap, undo and reset,
    /// slide objects onto a wall and back onto the floor with Align to surface, use Alt to align for one drag, and place and paste on the wall with it.
    /// Logs the numbers and writes rotate_*.png / align_*.png.
    /// </summary>
    private static async Task ShootRotationAsync(MainWindow window, string dir, CancellationToken ct)
    {
        var vp = window.ViewportControl;
        var doc = window.Document ?? throw new InvalidOperationException("SA1DLC_AUTOSHOT_ROTATE needs an open DLC (SA1DLC_OPEN).");
        var map = vp.MapMesh;
        if (doc.CurrentLevel < 0 || map is null) throw new InvalidOperationException("SA1DLC_AUTOSHOT_ROTATE needs a loaded map.");
        int ph = Math.Max(1, (int)Math.Round(1280 * vp.Bounds.Height / Math.Max(1, vp.Bounds.Width)));
        async Task Frames(int n = 4) { int s = vp.FramesRendered; await WaitFor(() => vp.FramesRendered >= s + n || vp.GlError is not null, ct, "frames to render"); }
        async Task Shot(string name)
        {
            await Frames();
            var rgba = await vp.CaptureAsync(1280, ph).WaitAsync(ct);
            string file = Path.Combine(dir, name + ".png");
            await File.WriteAllBytesAsync(file, PngWriter.Encode(rgba, 1280, ph), ct);
            Console.WriteLine($"  {name}: {Distinct(rgba)} distinct colours -> {file}");
        }
        static string V(System.Numerics.Vector3 v) => $"({v.X:0.###}, {v.Y:0.###}, {v.Z:0.###})";
        static string Rot(SA1DLC.Core.Dlc.DlcObject o) => $"X {o.RotationX} ({SA1DLC.Rendering.Scene.DlcRotation.BamsToDegrees(o.RotationX):0.##}°) Y {o.RotationY} ({SA1DLC.Rendering.Scene.DlcRotation.BamsToDegrees(o.RotationY):0.##}°) Z {o.RotationZ} ({SA1DLC.Rendering.Scene.DlcRotation.BamsToDegrees(o.RotationZ):0.##}°)";
        System.Numerics.Vector3 BodyCentre(SA1DLC.Core.Dlc.DlcObject o)
        {
            var tg = SA1DLC.Rendering.Scene.DlcSceneBuilder.CreateTarget(o, vp.Assets, 0f);
            return System.Numerics.Vector3.Transform((tg.LocalMin + tg.LocalMax) * 0.5f, tg.World);
        }
        void LookAt(System.Numerics.Vector3 eye, System.Numerics.Vector3 target)
        {
            var fwd = System.Numerics.Vector3.Normalize(target - eye);
            vp.Camera.Position = eye;
            vp.Camera.Velocity = System.Numerics.Vector3.Zero;
            vp.Camera.Yaw = MathF.Atan2(fwd.X, fwd.Z);
            vp.Camera.Pitch = MathF.Asin(fwd.Y);
        }
        // Left drag on the object body from its centre to the pixel of a world point (the same calls the Avalonia pointer handlers make).
        string Slide(SA1DLC.Core.Dlc.DlcObject o, System.Numerics.Vector3 to, Avalonia.Input.KeyModifiers mods = Avalonia.Input.KeyModifiers.None)
        {
            doc.Select(null);
            var press = vp.ProjectToControl(BodyCentre(o));
            vp.PointerDown(Editing.InputButton.Left, press, mods);
            string info = $"press {vp.CurrentGesture}, picked {ReferenceEquals(doc.Selected, o)}";
            var target = vp.ProjectToControl(to);
            for (int i = 1; i <= 12; i++) vp.PointerMove(new Avalonia.Point(press.X + (target.X - press.X) * i / 12, press.Y + (target.Y - press.Y) * i / 12), mods);
            vp.PointerUp(Editing.InputButton.Left, target);
            return info;
        }
        SA1DLC.Core.Dlc.DlcObject Probe(SA1DLC.Core.Dlc.DlcObjectType type, SA1DLC.Core.Dlc.DlcObject? like, System.Numerics.Vector3 at)
        {
            var p = like?.Clone() ?? Editing.DlcPresets.Create(type, Editing.DlcObjectPreset.None, doc.CurrentLevel, doc.CurrentAct, 0, 0, 0);
            p.ObjectType = (byte)type;
            p.RotationX = p.RotationY = p.RotationZ = 0; p.RotSpeedX = p.RotSpeedY = p.RotSpeedZ = 0;
            p.X = (short)MathF.Round(at.X); p.Y = (short)MathF.Round(at.Y); p.Z = (short)MathF.Round(at.Z);
            doc.Add(p, select: false);
            return p;
        }
        static float Dot(System.Numerics.Vector3 a, System.Numerics.Vector3 b) => System.Numerics.Vector3.Dot(a, b);
        var down = -System.Numerics.Vector3.UnitY;
        vp.AnimateObjects = false;
        vp.AlignToSurface = false;
        var sprites = doc.VisibleObjects.Where(o => o.ObjectType == (byte)SA1DLC.Core.Dlc.DlcObjectType.Sprite).ToList();
        var spriteLike = sprites.FirstOrDefault();
        bool hasModel = vp.Assets.Model is not null;
        Console.WriteLine($"ROTATE: DLC model present {hasModel}, {sprites.Count} sprites on this map");
        var home = SA1DLC.Rendering.Scene.DlcPlacement.Position(doc.VisibleObjects.First());

        // ---- find a vertical wall seen from the front, with floor in front of it
        SA1DLC.Rendering.Picking.SurfaceHit? wallHit = null;
        System.Numerics.Vector3 floorPoint = default;
        for (int r = 0; r <= 6 && wallHit is null; r++)
            for (int k = 0; k < 48 && wallHit is null; k++)
            {
                float a = k * MathF.Tau / 48;
                var heading = new System.Numerics.Vector3(MathF.Cos(a), 0, MathF.Sin(a));
                var from = home + new System.Numerics.Vector3(MathF.Cos(a * 3) * r * 80, 25, MathF.Sin(a * 3) * r * 80);
                if (SA1DLC.Rendering.Picking.MeshRaycaster.RaycastSurface(map, new SA1DLC.Rendering.Camera.Ray(from, heading)) is not { } h
                    || h.Distance is < 120 or > 600 || MathF.Abs(h.Normal.Y) > 0.05f) continue;
                // A wall wide enough: hits 40 units to either side land on the same plane.
                var side = System.Numerics.Vector3.Cross(System.Numerics.Vector3.UnitY, h.Normal);
                bool flat = true;
                foreach (var off in new[] { side * 40f, -side * 40f, new System.Numerics.Vector3(0, 40, 0) })
                    if (SA1DLC.Rendering.Picking.MeshRaycaster.RaycastSurface(map, new SA1DLC.Rendering.Camera.Ray(h.Point + h.Normal * 30f + off, -h.Normal)) is not { } s2
                        || MathF.Abs(s2.Distance - 30f) > 1f || Dot(s2.Normal, h.Normal) < 0.999f) flat = false;
                if (!flat) continue;
                if (SA1DLC.Rendering.Picking.MeshRaycaster.RaycastSurface(map, new SA1DLC.Rendering.Camera.Ray(h.Point + h.Normal * 110f + new System.Numerics.Vector3(0, 10, 0), down)) is not { } fl
                    || fl.Normal.Y < 0.99f || h.Point.Y - fl.Point.Y > 60) continue;
                var eye = h.Point + h.Normal * 260f + new System.Numerics.Vector3(0, 90, 0);
                if (SA1DLC.Rendering.Picking.MeshRaycaster.RaycastSurface(map, new SA1DLC.Rendering.Camera.Ray(eye, System.Numerics.Vector3.Normalize(h.Point - eye))) is { } seen
                    && MathF.Abs(seen.Distance - (h.Point - eye).Length()) > 2f) continue;
                wallHit = h; floorPoint = fl.Point;
            }
        if (wallHit is not { } wall) throw new InvalidOperationException("No flat wall with floor in front of it found near the DLC objects of this map.");
        var wallSide = System.Numerics.Vector3.Cross(System.Numerics.Vector3.UnitY, wall.Normal);
        var wallTarget = wall.Point + new System.Numerics.Vector3(0, 20, 0);
        var viewEye = floorPoint + wall.Normal * 150f + wallSide * 60f + new System.Numerics.Vector3(0, 70, 0);
        var viewAt = (floorPoint + wallTarget) * 0.5f;
        Console.WriteLine($"  wall at {V(wall.Point)} normal {V(wall.Normal)}; floor in front of it at {V(floorPoint)}");

        // ---- 1. rotation rings on a sprite standing on the floor
        var ringType = hasModel ? SA1DLC.Core.Dlc.DlcObjectType.Model : SA1DLC.Core.Dlc.DlcObjectType.Sprite;
        var probe = Probe(ringType, hasModel ? null : spriteLike, floorPoint + new System.Numerics.Vector3(0, 12, 0) - wallSide * 30f);
        vp.Tool = Editing.EditTool.Rotate;
        doc.Select(probe);
        LookAt(viewEye, SA1DLC.Rendering.Scene.DlcPlacement.Position(probe));
        await Shot("rotate_1_rings");
        Console.WriteLine($"  rings shown on a {ringType} at {V(SA1DLC.Rendering.Scene.DlcPlacement.Position(probe))}, tool {vp.Tool}");
        string Ring(SA1DLC.Rendering.Picking.GizmoHandle h, double degrees, float snapSetting, Avalonia.Input.KeyModifiers mods)
        {
            vp.RotationSnapDegrees = snapSetting;
            var p0 = vp.ProjectToControl(vp.RingPoint(h, 45));
            vp.PointerMove(p0);
            vp.PointerDown(Editing.InputButton.Left, p0, mods);
            string g = vp.CurrentGesture.ToString();
            var last = p0;
            for (int i = 1; i <= 10; i++) { last = vp.ProjectToControl(vp.RingPoint(h, 45 + degrees * i / 10)); vp.PointerMove(last, mods); }
            vp.PointerUp(Editing.InputButton.Left, last);
            vp.RotationSnapDegrees = 0;
            return g;
        }
        var g1 = Ring(SA1DLC.Rendering.Picking.GizmoHandle.AxisY, 47, 15f, Avalonia.Input.KeyModifiers.None);
        Console.WriteLine($"  Y ring dragged 47° with 'Snap rotation 15°' on ({g1}): {Rot(probe)}  (expected Y 45° = 8192), history '{doc.UndoName}'");
        await Shot("rotate_2_y45_snapped");
        var g2 = Ring(SA1DLC.Rendering.Picking.GizmoHandle.AxisX, 32, 0f, Avalonia.Input.KeyModifiers.None);
        Console.WriteLine($"  X ring dragged 32° without snap ({g2}): {Rot(probe)}  (expected X near {SA1DLC.Rendering.Scene.DlcRotation.DegreesToBams(32)})");
        var g3 = Ring(SA1DLC.Rendering.Picking.GizmoHandle.AxisZ, 20, 0f, Avalonia.Input.KeyModifiers.Shift);
        Console.WriteLine($"  Z ring dragged 20° holding Shift ({g3}): {Rot(probe)}  (expected Z 15° = {SA1DLC.Rendering.Scene.DlcRotation.DegreesToBams(15)})");
        await Shot("rotate_3_xyz");
        window.SelectSideTab(0);
        await Task.Delay(700, ct);
        var size = window.ClientSize;
        var rtb = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
        rtb.Render(window);
        rtb.Save(Path.Combine(dir, "rotate_4_ui_inspector.png"));
        Console.WriteLine("  window with the toolbar and the inspector rotation fields -> rotate_4_ui_inspector.png");
        int undone = 0;
        while (doc.UndoName is "Rotate") { doc.Undo(); undone++; }
        Console.WriteLine($"  undo x{undone}: {Rot(probe)} (expected 0, 0, 0)");
        while (doc.Redo() && doc.UndoName is "Rotate") { }
        Console.WriteLine($"  redo all: {Rot(probe)}");
        doc.ResetRotation(probe);
        Console.WriteLine($"  Reset rotation: {Rot(probe)}; undo of '{doc.UndoName}' -> {(doc.Undo() ? Rot(probe) : "-")}");
        await Shot("rotate_5_before_reset");
        doc.Delete(probe);
        vp.Tool = Editing.EditTool.Move;

        // ---- 2. Align to surface: slide onto the wall, then back onto the floor
        vp.AlignToSurface = true;
        var kinds = new List<(SA1DLC.Core.Dlc.DlcObjectType Type, string Name)>();
        if (hasModel) kinds.Add((SA1DLC.Core.Dlc.DlcObjectType.Model, "model"));
        kinds.Add((SA1DLC.Core.Dlc.DlcObjectType.Sprite, "sprite"));
        foreach (var (type, name) in kinds)
        {
            var o = Probe(type, type == SA1DLC.Core.Dlc.DlcObjectType.Sprite ? spriteLike : null, floorPoint + new System.Numerics.Vector3(0, 20, 0) + wallSide * 25f);
            o.RotationY = 0x2000;   // a heading of its own (45°), to show it is kept
            LookAt(viewEye, viewAt);
            doc.Select(o);
            await Shot($"align_{name}_0_start");
            string info = Slide(o, wallTarget);
            var axis = SA1DLC.Rendering.Scene.DlcRotation.SurfaceAxis(o);
            var pos = SA1DLC.Rendering.Scene.DlcPlacement.Position(o);
            Console.WriteLine($"  {name} slid onto the wall ({info}): position {V(pos)}, {Rot(o)}, {(type == SA1DLC.Core.Dlc.DlcObjectType.Sprite ? "facing" : "up")} {V(axis)} · wall normal = {Dot(axis, wall.Normal):0.0000}, distance from the wall plane {Dot(pos - wall.Point, wall.Normal):0.##}, history '{doc.UndoName}'");
            doc.Select(o);
            await Shot($"align_{name}_1_on_wall");
            var floorTarget = floorPoint + wallSide * -20f;
            info = Slide(o, floorTarget);
            axis = SA1DLC.Rendering.Scene.DlcRotation.SurfaceAxis(o);
            pos = SA1DLC.Rendering.Scene.DlcPlacement.Position(o);
            var floorNormal = SA1DLC.Rendering.Picking.MeshRaycaster.RaycastSurface(map, new SA1DLC.Rendering.Camera.Ray(pos + new System.Numerics.Vector3(0, 8, 0), down))?.Normal ?? default;
            Console.WriteLine($"  {name} slid back onto the floor ({info}): position {V(pos)}, {Rot(o)}, axis {V(axis)} · floor normal {V(floorNormal)} = {Dot(axis, floorNormal):0.0000}, height above the floor {pos.Y - floorTarget.Y:0.##}");
            doc.Select(o);
            await Shot($"align_{name}_2_on_floor");
            doc.Undo();
            Console.WriteLine($"  undo of the floor slide: back on the wall {Dot(SA1DLC.Rendering.Scene.DlcRotation.SurfaceAxis(o), wall.Normal):0.0000}");
            doc.Delete(o);
        }

        // ---- 3. Alt aligns for one drag when the toggle is off; without Alt nothing turns
        vp.AlignToSurface = false;
        var alt = Probe(SA1DLC.Core.Dlc.DlcObjectType.Sprite, spriteLike, floorPoint + new System.Numerics.Vector3(0, 20, 0) + wallSide * 25f);
        LookAt(viewEye, viewAt);
        await Frames();
        string altInfo = Slide(alt, wallTarget, Avalonia.Input.KeyModifiers.Alt);
        Console.WriteLine($"  toggle off + Alt ({altInfo}): facing · wall normal = {Dot(SA1DLC.Rendering.Scene.DlcRotation.SurfaceAxis(alt), wall.Normal):0.0000}");
        doc.Undo();
        string plainInfo = Slide(alt, wallTarget);
        Console.WriteLine($"  toggle off, no Alt ({plainInfo}): {Rot(alt)} (unchanged: the plain slide never turns the object)");
        doc.Delete(alt);

        // ---- 4. placement and paste on the wall with the toggle on
        vp.AlignToSurface = true;
        vp.AddType = hasModel ? SA1DLC.Core.Dlc.DlcObjectType.Model : SA1DLC.Core.Dlc.DlcObjectType.Sprite;
        doc.Select(null);
        LookAt(viewEye, viewAt);
        await Frames();
        vp.BeginPlacement();
        var at = vp.ProjectToControl(wallTarget + wallSide * 30f);
        vp.PointerMove(at);
        await Shot("align_3_placement_ghost_on_wall");
        vp.PointerDown(Editing.InputButton.Left, at); vp.PointerUp(Editing.InputButton.Left, at);
        var stamped = doc.Selected!;
        vp.CancelPlacement();
        Console.WriteLine($"  placement on the wall ({vp.AddType}): position {V(SA1DLC.Rendering.Scene.DlcPlacement.Position(stamped))}, axis · wall normal = {Dot(SA1DLC.Rendering.Scene.DlcRotation.SurfaceAxis(stamped), wall.Normal):0.0000}, history '{doc.UndoName}'");
        doc.Select(stamped);
        doc.CopySelected();
        var pasted = vp.PasteAt(vp.ProjectToControl(floorPoint - wallSide * 30f))!;
        Console.WriteLine($"  paste on the floor: axis · up = {Dot(SA1DLC.Rendering.Scene.DlcRotation.SurfaceAxis(pasted), System.Numerics.Vector3.UnitY):0.0000}");
        doc.Select(pasted);
        await Shot("align_4_placed_on_wall_pasted_on_floor");
        doc.Undo(); doc.Undo();
        doc.Select(null);
        vp.AlignToSurface = false;
    }
    /// <summary>SA1DLC_AUTOSHOT_PANELS=1: saves every side tab (with the first object selected) at the default and at the maximised window size as panels_&lt;tab&gt;_&lt;default|maximised&gt;.png.</summary>
    private static async Task ShootPanelsAsync(MainWindow window, string dir, CancellationToken ct)
    {
        string[] tabs = { "object", "messages", "sound", "assets", "settings" };
        if (window.Document is { } doc && doc.Items.Count > 0) doc.Select(doc.Items[0]);
        var originalState = window.WindowState;
        foreach (var (state, label) in new[] { (Avalonia.Controls.WindowState.Normal, "default"), (Avalonia.Controls.WindowState.Maximized, "maximised") })
        {
            window.WindowState = state;
            await Task.Delay(800, ct);
            for (int i = 0; i < tabs.Length; i++)
            {
                window.SelectSideTab(i);
                await Task.Delay(500, ct);
                var size = window.ClientSize;
                var rtb = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
                rtb.Render(window);
                string file = Path.Combine(dir, $"panels_{tabs[i]}_{label}.png");
                rtb.Save(file);
                Console.WriteLine($"  panel {tabs[i]} {label} {(int)size.Width}x{(int)size.Height} -> {file}");
            }
        }
        window.WindowState = originalState;
    }

    /// <summary>SA1DLC_AUTOSHOT_MODELS=1: renders the DLC model (when a DLC with one is open) and two game models in the model viewer windows.</summary>
    private static async Task ShootModelsAsync(MainWindow window, string dir, CancellationToken ct)
    {
        async Task Shoot(ModelViewerWindow win, string name)
        {
            var vp = win.Viewport;
            await WaitFor(() => vp.FramesRendered >= 4 || vp.GlError is not null, ct, "model frames");
            int start = vp.FramesRendered;
            await WaitFor(() => vp.FramesRendered >= start + 3, ct, "model frames");
            var rgba = await vp.CaptureAsync(900, 700).WaitAsync(ct);
            string file = Path.Combine(dir, name + ".png");
            await File.WriteAllBytesAsync(file, PngWriter.Encode(rgba, 900, 700), ct);
            Console.WriteLine($"  model view {name}: {Distinct(rgba)} distinct colours -> {file}");
            win.Close();
        }
        if (window.Document is { } doc && doc.Dlc.ModelData.Length > 0 && window.ShowDlcModel() is { } dlcWin)
            await Shoot(dlcWin, "model_dlc_" + SA1DLC.Core.Dlc.DlcLevels.NameOf(doc.Items.FirstOrDefault()?.Level ?? 0).Replace(" ", "_"));
        foreach (var (file, name) in new[] { ("STG01.PRS", "Palm Tree (Tall)"), ("ADV00.PRS", "ss_haikei_sky_d"), ("1ST_READ.bin", "pen_pen") })
        {
            var entry = SA1DLC.Formats.GameData.ModelCatalog.All.FirstOrDefault(m => string.Equals(m.File, file, StringComparison.OrdinalIgnoreCase) && m.Name == name);
            if (entry is null) { Console.WriteLine($"  catalog entry {name} not found"); continue; }
            var browser = window.ShowGameModels() ?? throw new InvalidOperationException("Game model browser did not open.");
            if (!await browser.ShowAsync(entry)) throw new InvalidOperationException($"Could not show {name}.");
            Console.WriteLine($"  {name}: suggested [{string.Join(", ", browser.SuggestedTextures)}], selected {browser.SelectedTextureArchive ?? "(none)"}");
            await Shoot(browser, "model_game_" + name.Replace(" ", "_").Replace("(", "").Replace(")", ""));
            if (window.Document is { } d)
            {
                int before = d.Dlc.TextureData.Length == 0 ? 0 : SA1DLC.Formats.Textures.PvmFile.Parse(d.Dlc.TextureData).Textures.Count;
                browser.AutoTextureAnswer = 0;
                Console.WriteLine($"  use {name}: {await browser.UseAsync()}");
                int after = d.Dlc.TextureData.Length == 0 ? 0 : SA1DLC.Formats.Textures.PvmFile.Parse(d.Dlc.TextureData).Textures.Count;
                Console.WriteLine($"  DLC textures {before} -> {after}");
                if (window.ShowDlcModel() is { } used) await Shoot(used, "model_used_" + name.Replace(" ", "_").Replace("(", "").Replace(")", ""));
            }
        }
    }
    /// <summary>SA1DLC_AUTOSHOT_VMU=image: opens the VMU manager on that image (read only), selects each file and saves vmu_manager_N.png.</summary>
    private static async Task ShootVmuManagerAsync(MainWindow window, string vmuPath, string dir, CancellationToken ct)
    {
        var settings = new SA1DLC.Formats.Settings.AppSettings { LastVmuPath = vmuPath };
        var win = new VmuManagerWindow(settings, Path.Combine(Path.GetTempPath(), "sa1dlc_autoshot_settings.json"), () => window.Document?.Dlc, () => { });
        win.Show(window);
        await Task.Delay(800, ct);
        var list = win.GetVisualDescendants().OfType<ListBox>().First();
        int n = list.ItemCount;
        Console.WriteLine($"  VMU manager: {n} files");
        for (int i = 0; i < n; i++)
        {
            list.SelectedIndex = i;
            await Task.Delay(300, ct);
            var s = win.ClientSize;
            var rtb = new RenderTargetBitmap(new PixelSize((int)s.Width, (int)s.Height), new Vector(96, 96));
            rtb.Render(win);
            rtb.Save(Path.Combine(dir, $"vmu_manager_{i}.png"));
        }
        win.Close();
    }
    private static int Distinct(byte[] rgba)
    {
        var set = new HashSet<uint>();
        for (int i = 0; i + 3 < rgba.Length; i += 4) set.Add((uint)(rgba[i] << 16 | rgba[i + 1] << 8 | rgba[i + 2]));
        return set.Count;
    }

    private static async Task WaitFor(Func<bool> condition, CancellationToken ct, string what)
    {
        while (!condition())
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(50, ct);
        }
    }
}

