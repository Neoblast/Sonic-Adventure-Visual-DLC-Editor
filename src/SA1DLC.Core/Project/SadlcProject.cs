// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Text.Json;
using System.Text.Json.Serialization;
using SA1DLC.Core.Dlc;

namespace SA1DLC.Core.Project;

/// <summary>
/// The editor's own project file (<c>.sadlc</c>, JSON). Holds everything needed to rebuild the DLC (header, objects, messages,
/// embedded texture/sound/model sections) plus references to the game data and editor settings.
/// </summary>
public sealed class SadlcProject
{
    public const int CurrentVersion = 1;
    public const string Extension = ".sadlc";

    public int FormatVersion { get; set; } = CurrentVersion;
    public DlcSection Dlc { get; set; } = new();
    public GameReference Game { get; set; } = new();
    public EditorState Editor { get; set; } = new();

    public sealed class GameReference
    {
        /// <summary>Folder with the extracted game files the project was last used with (informational).</summary>
        public string? DataFolder { get; set; }
        public string? DetectedVersion { get; set; }
    }

    public sealed class EditorState
    {
        public int Level { get; set; } = -1;
        public int Act { get; set; } = -1;
        public string? CameraMode { get; set; }
    }

    public sealed class ItemSection
    {
        /// <summary>The 30-byte record, base64. Keeps every field including unknown bytes.</summary>
        public string Record { get; set; } = "";
        // Readable copies for diffs; the Record is authoritative.
        public int Level { get; set; }
        public int Act { get; set; }
        public string Type { get; set; } = "";
        public string Flags { get; set; } = "";
        public int X { get; set; }
        public int Y { get; set; }
        public int Z { get; set; }
        public int Message { get; set; }
    }

    public sealed class DlcSection
    {
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string AppName { get; set; } = "";
        public uint Identifier { get; set; }

        public bool[] Characters { get; set; } = new bool[8];
        public string Region { get; set; } = nameof(DlcRegion.All);
        public bool Encrypted { get; set; } = true;
        public int TextSlotCount { get; set; } = 80;
        public List<ItemSection> Items { get; set; } = new();
        /// <summary>Messages by language (Japanese, English, French, Spanish, German), 16 each.</summary>
        public string[][] Messages { get; set; } = Array.Empty<string[]>();
        public ushort[] IconPalette { get; set; } = new ushort[16];
        public string IconPixels { get; set; } = "";
        public string Textures { get; set; } = "";
        public string Sound { get; set; } = "";
        public bool ContainsSound { get; set; }
        public string Model { get; set; } = "";
        /// <summary>Opaque original bytes needed for byte-exact re-export (header, text slots), base64; optional.</summary>
        public string? Raw { get; set; }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    // ------------------------------------------------------------------ conversion

    public static SadlcProject FromDlc(DlcFile dlc, string? gameFolder = null, string? gameVersion = null)
    {
        var p = new SadlcProject { Game = { DataFolder = gameFolder, DetectedVersion = gameVersion } };
        var d = p.Dlc;
        d.Title = dlc.Title; d.Description = dlc.Description; d.AppName = dlc.AppName; d.Identifier = dlc.Identifier;
        d.Characters = new[] { dlc.EnableSonic, dlc.EnableTails, dlc.EnableKnuckles, dlc.EnableGamma, dlc.EnableAmy, dlc.EnableBig, dlc.EnableExtra1, dlc.EnableExtra2 };
        d.Region = dlc.Region.ToString();
        d.Encrypted = dlc.Encrypted;
        d.TextSlotCount = dlc.TextSlotCount;
        foreach (var o in dlc.Items)
        {
            var rec = new byte[DlcObject.RecordSize];
            o.Write(rec);
            d.Items.Add(new ItemSection
            {
                Record = Convert.ToBase64String(rec), Level = o.Level, Act = o.Act, Type = o.ObjectType switch { 0 => "model", 0x80 => "sprite", 0xFF => "invisible", _ => "0x" + o.ObjectType.ToString("X2") },
                Flags = o.Flags.ToString(), X = o.X, Y = o.Y, Z = o.Z, Message = o.Message,
            });
        }
        d.Messages = dlc.Languages.Select(l => (string[])l.Clone()).ToArray();
        d.IconPalette = (ushort[])dlc.IconPalette.Clone();
        d.IconPixels = Convert.ToBase64String(dlc.IconPixels);
        d.Textures = Convert.ToBase64String(dlc.TextureData);
        d.Sound = Convert.ToBase64String(dlc.SoundData);
        d.ContainsSound = dlc.ContainsSound;
        d.Model = Convert.ToBase64String(dlc.ModelData);
        return p;
    }

    public DlcFile ToDlc()
    {
        var d = Dlc;
        var dlc = new DlcFile
        {
            Title = d.Title, Description = d.Description, AppName = d.AppName, Identifier = d.Identifier,
            Encrypted = d.Encrypted, TextSlotCount = d.TextSlotCount, ContainsSound = d.ContainsSound,
            Region = Enum.TryParse<DlcRegion>(d.Region, out var r) ? r : DlcRegion.All,
        };
        var c = d.Characters.Length >= 8 ? d.Characters : d.Characters.Concat(new bool[8]).Take(8).ToArray();
        dlc.EnableSonic = c[0]; dlc.EnableTails = c[1]; dlc.EnableKnuckles = c[2]; dlc.EnableGamma = c[3];
        dlc.EnableAmy = c[4]; dlc.EnableBig = c[5]; dlc.EnableExtra1 = c[6]; dlc.EnableExtra2 = c[7];
        foreach (var i in d.Items)
        {
            var rec = Convert.FromBase64String(i.Record);
            if (rec.Length != DlcObject.RecordSize) throw new InvalidDataException("An item record in the project is not 30 bytes.");
            dlc.Items.Add(DlcObject.Read(rec));
        }
        var langs = dlc.Languages;
        for (int l = 0; l < 5 && l < d.Messages.Length; l++)
            for (int i = 0; i < DlcFile.MessagesPerLanguage && i < d.Messages[l].Length; i++) langs[l][i] = d.Messages[l][i] ?? "";
        if (d.IconPalette.Length == 16) dlc.IconPalette = (ushort[])d.IconPalette.Clone();
        var pix = Convert.FromBase64String(d.IconPixels);
        if (pix.Length == DlcFile.IconPixelBytes) dlc.IconPixels = pix;
        dlc.TextureData = Convert.FromBase64String(d.Textures);
        dlc.SoundData = Convert.FromBase64String(d.Sound);
        dlc.ModelData = Convert.FromBase64String(d.Model);
        return dlc;
    }

    // ------------------------------------------------------------------ files

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static SadlcProject FromJson(string json)
    {
        try
        {
            var p = JsonSerializer.Deserialize<SadlcProject>(json, Options) ?? throw new InvalidDataException("Empty project file.");
            if (p.FormatVersion > CurrentVersion) throw new InvalidDataException($"Project format version {p.FormatVersion} is newer than this editor supports ({CurrentVersion}).");
            return p;
        }
        catch (JsonException ex) { throw new InvalidDataException("Not a valid .sadlc project: " + ex.Message, ex); }
        catch (FormatException ex) { throw new InvalidDataException("Not a valid .sadlc project: " + ex.Message, ex); }
    }

    public void Save(string path) => File.WriteAllText(path, ToJson());

    public static SadlcProject Load(string path) => FromJson(File.ReadAllText(path));

    /// <summary>Imports a .vms (and optionally its .vmi sibling is ignored: the VMI is regenerated on export) into a new project.</summary>
    public static SadlcProject ImportVms(string vmsPath) => FromDlc(DlcFile.Read(File.ReadAllBytes(vmsPath)));
}
