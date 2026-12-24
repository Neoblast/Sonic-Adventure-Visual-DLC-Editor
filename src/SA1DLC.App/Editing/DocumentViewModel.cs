// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using SA1DLC.Core.Dlc;
using SA1DLC.Core.Export;
using SA1DLC.Core.Project;
namespace SA1DLC.App.Editing;

/// <summary>An undoable edit of the document.</summary>
public interface IEditCommand
{
    string Name { get; }
    void Do();
    void Undo();
    /// <summary>Folds <paramref name="next"/> into this command when both are the same kind of edit on the same object.</summary>
    bool TryMerge(IEditCommand next);
}

/// <summary>Why the document raised <see cref="DocumentViewModel.Changed"/>.</summary>
public enum DocumentChange { Items, Selection, Filter, Saved, Dlc }

/// <summary>Key of one map: DLC level ID and act index.</summary>
public readonly record struct MapKey(int Level, int Act);

/// <summary>
/// The open DLC with its edit history, selection and the current map filter. Holds no UI types so it can be tested directly.
/// Every change to <see cref="Dlc"/> must go through this class so the history and the dirty flag stay correct.
/// </summary>
public sealed class DocumentViewModel
{
    private readonly List<IEditCommand> _undo = new();
    private readonly List<IEditCommand> _redo = new();
    private DlcObject? _dragTarget;
    private DlcObject? _dragBefore;
    private int _cleanDepth;       // undo depth at the last save, or -1 when that state is unreachable

    public DocumentViewModel(DlcFile dlc, string? path = null)
    {
        Dlc = dlc;
        Path = path;
    }

    public DlcFile Dlc { get; }
    public string? Path { get; private set; }
    public DlcObject? Selected { get; private set; }
    /// <summary>Level of the map being viewed, or -1 for none.</summary>
    public int CurrentLevel { get; private set; } = -1;
    public int CurrentAct { get; private set; } = -1;
    private bool _showObjects = true;
    public bool ShowObjects
    {
        get => _showObjects;
        set { if (_showObjects == value) return; _showObjects = value; Changed?.Invoke(DocumentChange.Filter); }
    }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoName => _undo.Count > 0 ? _undo[^1].Name : null;
    public string? RedoName => _redo.Count > 0 ? _redo[^1].Name : null;
    public bool Dirty => _cleanDepth != _undo.Count;
    public List<DlcObject> Items => Dlc.Items;

    public event Action<DocumentChange>? Changed;

    /// <summary>A new, empty DLC: default header, no items, empty message slots, all six characters and all regions enabled.</summary>
    public static DocumentViewModel CreateNew(string title = "New DLC")
    {
        var dlc = new DlcFile
        {
            Title = title,
            EnableSonic = true, EnableTails = true, EnableKnuckles = true, EnableGamma = true, EnableAmy = true, EnableBig = true,
            Region = DlcRegion.All,
            // Not Japan-only (see DlcFile.FirstInternationalId); 520 is not used by any known original DLC.
            Identifier = 520,
        };
        return new DocumentViewModel(dlc);
    }

    /// <summary>
    /// Opens a <c>.sadlc</c> project, a <c>.vms</c> file or a <c>.vmi</c> (its <c>.vms</c> sibling is read).
    /// A VMS opened this way has no project path: saving asks for a name.
    /// </summary>
    public static DocumentViewModel Open(string path)
    {
        string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (ext == SadlcProject.Extension)
        {
            var project = SadlcProject.Load(path);
            return new DocumentViewModel(project.ToDlc(), path) { GameFolder = project.Game.DataFolder, GameVersion = project.Game.DetectedVersion };
        }
        if (ext == ".vmi")
        {
            string dir = System.IO.Path.GetDirectoryName(path) ?? ".";
            string stem = System.IO.Path.GetFileNameWithoutExtension(path);
            string? vms = Directory.EnumerateFiles(dir).FirstOrDefault(f => string.Equals(System.IO.Path.GetFileNameWithoutExtension(f), stem, StringComparison.OrdinalIgnoreCase)
                && string.Equals(System.IO.Path.GetExtension(f), ".vms", StringComparison.OrdinalIgnoreCase));
            if (vms is null) throw new FileNotFoundException("The VMI file has no .vms next to it.", path);
            path = vms;
        }
        var dlc = DlcFile.Read(File.ReadAllBytes(path));
        // Many original files store ID 0 and keep the real number only in the VMI file name (EULaunch: SONICADV_501).
        if (dlc.Identifier == 0 && VmiFileNumberNextTo(path) is { } n) dlc.Identifier = n;
        return new DocumentViewModel(dlc, path);
    }
    /// <summary>The SONICADV_nnn number of the .vmi next to a .vms (same base name), or null when there is none.</summary>
    public static uint? VmiFileNumberNextTo(string vmsPath)
    {
        string dir = System.IO.Path.GetDirectoryName(vmsPath) ?? ".";
        string stem = System.IO.Path.GetFileNameWithoutExtension(vmsPath);
        string? vmi = Directory.EnumerateFiles(dir).FirstOrDefault(f => string.Equals(System.IO.Path.GetFileNameWithoutExtension(f), stem, StringComparison.OrdinalIgnoreCase)
            && string.Equals(System.IO.Path.GetExtension(f), ".vmi", StringComparison.OrdinalIgnoreCase));
        if (vmi is null) return null;
        try { return ParseFileNumber(SA1DLC.Core.Vms.VmiFile.Read(File.ReadAllBytes(vmi)).FileName); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException) { return null; }
    }
    public static uint? ParseFileNumber(string? fileName)
    {
        if (fileName is null || !fileName.StartsWith("SONICADV_", StringComparison.OrdinalIgnoreCase)) return null;
        return uint.TryParse(fileName.Substring(9).Trim('\0', ' '), out uint n) ? n : null;
    }

    /// <summary>Set when the document was imported from a VMS/VMI and has not been saved as a project yet.</summary>
    public string? ImportedFrom { get; private set; }
    public string? GameFolder { get; set; }
    public string? GameVersion { get; set; }

    public static bool IsProjectPath(string path) => string.Equals(System.IO.Path.GetExtension(path), SadlcProject.Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Writes the document: a <c>.sadlc</c> project for that extension, otherwise a plain VMS file. Marks the document clean.</summary>
    public void Save(string? path = null)
    {
        path ??= Path ?? throw new InvalidOperationException("No file name. Use Save As.");
        if (IsProjectPath(path))
        {
            var project = SadlcProject.FromDlc(Dlc, GameFolder, GameVersion);
            project.Editor.Level = CurrentLevel; project.Editor.Act = CurrentAct;
            project.Save(path);
        }
        else File.WriteAllBytes(path, Dlc.Write());
        Path = path;
        _cleanDepth = _undo.Count;
        Changed?.Invoke(DocumentChange.Saved);
    }

    /// <summary>Exports a VMS + VMI pair (encrypted like the original DLC files) and validates what was written.</summary>
    public ExportResult Export(string vmsPath, bool encrypt = true) => DlcExporter.Export(Dlc, vmsPath, encrypt);

    /// <summary>
    /// Applies a change to the DLC header, messages or sections as one undoable step. <paramref name="revert"/> must restore
    /// exactly what <paramref name="apply"/> changed. Steps with the same <paramref name="mergeKey"/> in a row become one.
    /// </summary>
    public void EditDlc(string name, Action apply, Action revert, string? mergeKey = null) =>
        Push(new ActionCommand(name, apply, revert, mergeKey));
    // ------------------------------------------------------------ s16 helpers

    public static short ClampS16(double value) =>
        double.IsNaN(value) ? (short)0 : (short)Math.Clamp(Math.Round(value), short.MinValue, short.MaxValue);

    // ------------------------------------------------------------ map filter

    public void SetCurrentMap(int level, int act)
    {
        if (CurrentLevel == level && CurrentAct == act) return;
        CurrentLevel = level;
        CurrentAct = act;
        Changed?.Invoke(DocumentChange.Filter);
    }

    public bool IsInCurrentMap(DlcObject o) => o.Level == CurrentLevel && o.Act == CurrentAct;

    /// <summary>Objects of the current map. Empty when objects are hidden.</summary>
    public IEnumerable<DlcObject> VisibleObjects => ShowObjects ? Items.Where(IsInCurrentMap) : Enumerable.Empty<DlcObject>();

    public int CountFor(int level, int act) => Items.Count(o => o.Level == level && o.Act == act);

    public int CountForLevel(int level) => Items.Count(o => o.Level == level);

    /// <summary>Objects grouped by (level, act), ordered by level then act.</summary>
    public IReadOnlyList<(MapKey Key, IReadOnlyList<DlcObject> Objects)> GroupedByMap() =>
        Items.GroupBy(o => new MapKey(o.Level, o.Act))
            .OrderBy(g => g.Key.Level).ThenBy(g => g.Key.Act)
            .Select(g => (g.Key, (IReadOnlyList<DlcObject>)g.ToList()))
            .ToList();

    // ------------------------------------------------------------ selection

    public void Select(DlcObject? o)
    {
        if (o is not null && !Items.Contains(o)) o = null;
        if (ReferenceEquals(Selected, o)) return;
        Selected = o;
        Changed?.Invoke(DocumentChange.Selection);
    }

    // ------------------------------------------------------------ edits

    private void Push(IEditCommand cmd)
    {
        cmd.Do();
        if (_undo.Count > 0 && _undo[^1].TryMerge(cmd))
        {
            // Merged into the previous entry: the saved state (if it was that entry) no longer matches.
            if (_cleanDepth >= _undo.Count) _cleanDepth = -1;
        }
        else
        {
            if (_cleanDepth > _undo.Count) _cleanDepth = -1;
            _undo.Add(cmd);
        }
        _redo.Clear();
        AfterEdit();
    }

    private void AfterEdit()
    {
        if (Selected is not null && !Items.Contains(Selected)) Selected = null;
        Changed?.Invoke(DocumentChange.Items);
    }

    public void Add(DlcObject o, bool select = true)
    {
        Push(new AddCommand(Dlc.Items, o, Dlc.Items.Count));
        if (select) Select(o);
    }

    public void Delete(DlcObject o)
    {
        int index = Dlc.Items.IndexOf(o);
        if (index < 0) return;
        Push(new DeleteCommand(Dlc.Items, o, index));
    }

    /// <summary>The copied object (a private clone), or null when nothing was copied yet.</summary>
    public DlcObject? Clipboard { get; private set; }

    /// <summary>Distance in DLC units between an object and the copy made by <see cref="Duplicate"/>.</summary>
    public const int DuplicateOffset = 16;

    /// <summary>Copies the selected object to the clipboard. Returns false when nothing is selected.</summary>
    public bool CopySelected()
    {
        if (Selected is not { } o) return false;
        Clipboard = o.Clone();
        return true;
    }

    /// <summary>Adds a copy of the clipboard object to the given map at the given position (clamped to s16) as one undoable step and selects it.</summary>
    public DlcObject? Paste(int level, int act, double x, double y, double z, (ushort X, ushort Y, ushort Z)? rotation = null)
    {
        if (Clipboard is not { } src || level < 0 || act < 0) return null;
        var copy = src.Clone();
        copy.Level = (byte)level;
        copy.Act = (byte)act;
        copy.X = ClampS16(x); copy.Y = ClampS16(y); copy.Z = ClampS16(z);
        if (rotation is { } r) { copy.RotationX = r.X; copy.RotationY = r.Y; copy.RotationZ = r.Z; }
        Add(copy);
        return copy;
    }

    /// <summary>Adds a copy of the selected object next to it (same map) and selects the copy. The clipboard is left alone.</summary>
    public DlcObject? Duplicate()
    {
        if (Selected is not { } o) return null;
        var copy = o.Clone();
        copy.X = ClampS16(o.X + DuplicateOffset);
        copy.Z = ClampS16(o.Z + DuplicateOffset);
        Add(copy);
        return copy;
    }

    /// <summary>Applies <paramref name="change"/> to the object as one undoable step. Edits with the same key on the same object merge (typing in a field).</summary>
    public void Edit(DlcObject o, string name, Action<DlcObject> change, string? mergeKey = null)
    {
        var before = o.Clone();
        var after = o.Clone();
        change(after);
        Push(new ModifyCommand(o, before, after, name, mergeKey));
    }

    /// <summary>Moves an object to a position clamped to the s16 range.</summary>
    public void Move(DlcObject o, double x, double y, double z) =>
        Edit(o, "Move", t => { t.X = ClampS16(x); t.Y = ClampS16(y); t.Z = ClampS16(z); });

    /// <summary>Sets the three rotation angles (BAMS) as one undoable step.</summary>
    public void Rotate(DlcObject o, ushort rx, ushort ry, ushort rz) =>
        Edit(o, "Rotate", t => { t.RotationX = rx; t.RotationY = ry; t.RotationZ = rz; });
    /// <summary>Quick reset: all three rotation angles to 0 as one undoable step.</summary>
    public void ResetRotation(DlcObject o) => Edit(o, "Reset rotation", t => { t.RotationX = 0; t.RotationY = 0; t.RotationZ = 0; });
    // Dragging: the object follows the pointer without history entries; EndDrag records one Move step.
    public void BeginDrag(DlcObject o)
    {
        _dragTarget = o;
        _dragBefore = o.Clone();
    }

    public void DragTo(double x, double y, double z)
    {
        if (_dragTarget is null) return;
        _dragTarget.X = ClampS16(x);
        _dragTarget.Y = ClampS16(y);
        _dragTarget.Z = ClampS16(z);
        Changed?.Invoke(DocumentChange.Items);
    }

    /// <summary>During a drag: sets the rotation of the dragged object (no history entry until <see cref="EndDrag"/>).</summary>
    public void DragRotateTo(ushort rx, ushort ry, ushort rz)
    {
        if (_dragTarget is null) return;
        _dragTarget.RotationX = rx;
        _dragTarget.RotationY = ry;
        _dragTarget.RotationZ = rz;
        Changed?.Invoke(DocumentChange.Items);
    }
    public void EndDrag()
    {
        if (_dragTarget is null || _dragBefore is null) return;
        var target = _dragTarget;
        var before = _dragBefore;
        _dragTarget = null;
        _dragBefore = null;
        var after = target.Clone();
        bool moved = after.X != before.X || after.Y != before.Y || after.Z != before.Z;
        bool turned = after.RotationX != before.RotationX || after.RotationY != before.RotationY || after.RotationZ != before.RotationZ;
        if (!moved && !turned) return;
        // The object already holds the final state; record the step without re-running it.
        var cmd = new ModifyCommand(target, before, after, turned ? (moved ? "Move and rotate" : "Rotate") : "Move", null);
        if (_cleanDepth > _undo.Count) _cleanDepth = -1;
        _undo.Add(cmd);
        _redo.Clear();
        AfterEdit();
    }

    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        var cmd = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        cmd.Undo();
        _redo.Add(cmd);
        AfterEdit();
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        var cmd = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        cmd.Do();
        _undo.Add(cmd);
        AfterEdit();
        return true;
    }

    // ------------------------------------------------------------ commands

    private sealed class ActionCommand : IEditCommand
    {
        private readonly Action _apply; private readonly Action _revert; private readonly string? _key;
        private Action _latest;
        public ActionCommand(string name, Action apply, Action revert, string? key) { Name = name; _apply = apply; _latest = apply; _revert = revert; _key = key; }
        public string Name { get; }
        public void Do() => _latest();
        public void Undo() => _revert();
        public bool TryMerge(IEditCommand next)
        {
            if (next is not ActionCommand a || _key is null || a._key != _key) return false;
            _latest = a._apply;
            return true;
        }
    }

    private sealed class AddCommand : IEditCommand
    {
        private readonly List<DlcObject> _list; private readonly DlcObject _item; private readonly int _index;
        public AddCommand(List<DlcObject> list, DlcObject item, int index) { _list = list; _item = item; _index = index; }
        public string Name => "Add object";
        public void Do() => _list.Insert(Math.Min(_index, _list.Count), _item);
        public void Undo() => _list.Remove(_item);
        public bool TryMerge(IEditCommand next) => false;
    }

    private sealed class DeleteCommand : IEditCommand
    {
        private readonly List<DlcObject> _list; private readonly DlcObject _item; private readonly int _index;
        public DeleteCommand(List<DlcObject> list, DlcObject item, int index) { _list = list; _item = item; _index = index; }
        public string Name => "Delete object";
        public void Do() => _list.Remove(_item);
        public void Undo() => _list.Insert(Math.Min(_index, _list.Count), _item);
        public bool TryMerge(IEditCommand next) => false;
    }

    private sealed class ModifyCommand : IEditCommand
    {
        private readonly DlcObject _target; private readonly DlcObject _before; private DlcObject _after; private readonly string? _key;
        public ModifyCommand(DlcObject target, DlcObject before, DlcObject after, string name, string? key)
        { _target = target; _before = before; _after = after; Name = name; _key = key; }
        public string Name { get; }
        public void Do() => _target.CopyFrom(_after);
        public void Undo() => _target.CopyFrom(_before);
        public bool TryMerge(IEditCommand next)
        {
            if (next is not ModifyCommand m || _key is null || m._key != _key || !ReferenceEquals(m._target, _target)) return false;
            _after = m._after;
            return true;
        }
    }
}


