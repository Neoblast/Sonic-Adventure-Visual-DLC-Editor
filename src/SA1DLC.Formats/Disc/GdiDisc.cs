// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Globalization;

namespace SA1DLC.Formats.Disc;

/// <summary>One line of a .gdi file.</summary>
public sealed record GdiTrack(int Number, int Lba, int Type, int SectorSize, string FileName, string? FullPath)
{
    /// <summary>Control type 4 is data, 0 is audio.</summary>
    public bool IsData => Type == 4;
    public bool Exists => FullPath is not null && File.Exists(FullPath);
}

/// <summary>
/// A Dreamcast GD-ROM image described by a .gdi file. Sectors are addressed by absolute LBA. The data tracks of the
/// high density area (LBA 45000 and up) form one ISO9660 volume that can span several track files. Audio tracks are
/// never read, so a missing audio file is not an error. Sector size 2048 (cooked) and 2352 (raw) are supported.
/// </summary>
public sealed class GdiDisc : IDisposable
{
    public const int UserSectorSize = 2048;
    private readonly Dictionary<int, FileStream> _streams = new();
    private readonly Dictionary<int, long> _sectorCounts = new();

    public IReadOnlyList<GdiTrack> Tracks { get; }
    public string GdiPath { get; }

    private GdiDisc(string gdiPath, List<GdiTrack> tracks) { GdiPath = gdiPath; Tracks = tracks; }

    public static GdiDisc Open(string gdiPath)
    {
        if (!File.Exists(gdiPath)) throw new FileNotFoundException("GDI file not found.", gdiPath);
        string dir = Path.GetDirectoryName(Path.GetFullPath(gdiPath)) ?? ".";
        var lines = File.ReadAllLines(gdiPath).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0 || !int.TryParse(lines[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) || count < 1 || count > 99)
            throw new InvalidDataException("The .gdi file does not start with a track count.");
        var tracks = new List<GdiTrack>();
        foreach (var line in lines.Skip(1).Take(count))
        {
            // number lba type sectorSize fileName [offset]; the file name may be quoted and contain spaces.
            var parts = Tokenise(line);
            if (parts.Count < 5
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int lba)
                || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int type)
                || !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int size)
                || (size != 2048 && size != 2352))
                throw new InvalidDataException($"Cannot read GDI track line '{line}'.");
            string name = parts[4];
            if (name.IndexOfAny(new[] { '/', '\\' }) >= 0 || name == ".." ) throw new InvalidDataException($"Track file name '{name}' is not a plain file name.");
            tracks.Add(new GdiTrack(number, lba, type, size, name, Path.Combine(dir, name)));
        }
        if (tracks.Count == 0) throw new InvalidDataException("The .gdi file lists no tracks.");
        return new GdiDisc(gdiPath, tracks);
    }

    private static List<string> Tokenise(string line)
    {
        var result = new List<string>();
        int i = 0;
        while (i < line.Length)
        {
            if (char.IsWhiteSpace(line[i])) { i++; continue; }
            if (line[i] == '"')
            {
                int end = line.IndexOf('"', i + 1);
                if (end < 0) end = line.Length;
                result.Add(line[(i + 1)..end]);
                i = end + 1;
            }
            else
            {
                int start = i;
                while (i < line.Length && !char.IsWhiteSpace(line[i])) i++;
                result.Add(line[start..i]);
            }
        }
        return result;
    }

    /// <summary>The data tracks of the high density area that exist on disk, in LBA order.</summary>
    public IEnumerable<GdiTrack> HighDensityDataTracks => Tracks.Where(t => t.IsData && t.Lba >= 45000 && t.Exists).OrderBy(t => t.Lba);

    private FileStream Stream(GdiTrack t)
    {
        if (!_streams.TryGetValue(t.Number, out var s))
            _streams[t.Number] = s = new FileStream(t.FullPath!, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        return s;
    }

    /// <summary>The existing data track that holds <paramref name="lba"/>, or null.</summary>
    public GdiTrack? TrackFor(long lba)
    {
        GdiTrack? best = null;
        foreach (var t in Tracks.Where(t => t.IsData && t.Exists))
        {
            if (t.Lba > lba) continue;
            if (!_sectorCounts.TryGetValue(t.Number, out long sectors)) _sectorCounts[t.Number] = sectors = new FileInfo(t.FullPath!).Length / t.SectorSize;
            if (lba < t.Lba + sectors && (best is null || t.Lba > best.Lba)) best = t;
        }
        return best;
    }

    /// <summary>Reads the 2048 user bytes of one sector by absolute LBA. Throws when no track file holds it.</summary>
    public void ReadSector(long lba, Span<byte> destination)
    {
        var t = TrackFor(lba) ?? throw new InvalidDataException($"Sector {lba} is not inside any data track file of the image.");
        var s = Stream(t);
        long pos = (lba - t.Lba) * t.SectorSize;
        s.Position = pos;
        if (t.SectorSize == 2048)
        {
            s.ReadExactly(destination[..UserSectorSize]);
            return;
        }
        Span<byte> raw = stackalloc byte[2352];
        s.ReadExactly(raw);
        // Mode byte at 15: 1 = user data at 16, 2 (Mode 2 Form 1, as on GD-ROM) = user data at 24.
        int offset = raw[15] == 2 ? 24 : 16;
        raw.Slice(offset, UserSectorSize).CopyTo(destination);
    }

    public void Dispose()
    {
        foreach (var s in _streams.Values) s.Dispose();
        _streams.Clear();
    }
}

