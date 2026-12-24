// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
using System.Text;

namespace SA1DLC.Formats.Disc;

/// <summary>A file or directory of the ISO9660 volume.</summary>
public sealed record IsoEntry(string Path, bool IsDirectory, uint Lba, uint Size);

/// <summary>Reads the ISO9660 directory tree of a GD-ROM data area (extents are absolute LBAs).</summary>
public sealed class Iso9660
{
    private readonly GdiDisc _disc;
    public IReadOnlyList<IsoEntry> Entries { get; }
    /// <summary>LBA of the first sector of the volume (the system area holding IP.BIN).</summary>
    public int VolumeStartLba { get; }

    private Iso9660(GdiDisc disc, int start, List<IsoEntry> entries) { _disc = disc; VolumeStartLba = start; Entries = entries; }

    public static Iso9660 Open(GdiDisc disc)
    {
        var buf = new byte[GdiDisc.UserSectorSize];
        foreach (var track in disc.HighDensityDataTracks)
        {
            try { disc.ReadSector(track.Lba + 16, buf); }
            catch (InvalidDataException) { continue; }
            if (buf[0] != 1 || !buf.AsSpan(1, 5).SequenceEqual("CD001"u8)) continue;
            uint rootLba = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(156 + 2));
            uint rootSize = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(156 + 10));
            var entries = new List<IsoEntry>();
            Walk(disc, "", rootLba, rootSize, entries, 0);
            return new Iso9660(disc, track.Lba, entries);
        }
        throw new InvalidDataException("No ISO9660 volume found in the data tracks of this disc image (expected at LBA 45000+16).");
    }

    private static void Walk(GdiDisc disc, string prefix, uint lba, uint size, List<IsoEntry> output, int depth)
    {
        if (depth > 16) throw new InvalidDataException("Directory tree is too deep.");
        if (size > 64 * 1024 * 1024) throw new InvalidDataException("A directory is implausibly large.");
        int sectors = (int)((size + 2047) / 2048);
        var dir = new byte[sectors * 2048];
        for (int i = 0; i < sectors; i++) disc.ReadSector(lba + i, dir.AsSpan(i * 2048, 2048));
        int pos = 0;
        while (pos < size)
        {
            int len = dir[pos];
            if (len == 0) { pos = (pos / 2048 + 1) * 2048; continue; }   // records never cross a sector
            if (pos + len > dir.Length || len < 34) throw new InvalidDataException("Corrupt directory record.");
            uint extent = BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(pos + 2));
            uint fsize = BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(pos + 10));
            bool isDir = (dir[pos + 25] & 2) != 0;
            int idLen = dir[pos + 32];
            if (33 + idLen > len) throw new InvalidDataException("Corrupt directory record name.");
            if (!(idLen == 1 && dir[pos + 33] <= 1))
            {
                string name = Encoding.ASCII.GetString(dir, pos + 33, idLen);
                int semi = name.IndexOf(';');
                if (semi >= 0) name = name[..semi];
                if (name.EndsWith('.')) name = name[..^1];
                if (name.Length == 0 || name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || name is "." or "..")
                    throw new InvalidDataException($"Unsafe file name '{name}' in the disc image.");
                string path = prefix.Length == 0 ? name : prefix + "/" + name;
                output.Add(new IsoEntry(path, isDir, extent, fsize));
                if (isDir) Walk(disc, path, extent, fsize, output, depth + 1);
            }
            pos += len;
        }
    }

    /// <summary>Copies one file's bytes to <paramref name="output"/>.</summary>
    public void CopyFile(IsoEntry file, Stream output, Action<int>? bytesWritten = null)
    {
        var buf = new byte[GdiDisc.UserSectorSize];
        long remaining = file.Size;
        for (uint i = 0; remaining > 0; i++)
        {
            _disc.ReadSector(file.Lba + i, buf);
            int n = (int)Math.Min(remaining, buf.Length);
            output.Write(buf, 0, n);
            bytesWritten?.Invoke(n);
            remaining -= n;
        }
    }

    /// <summary>The 16 sectors (32 KiB) before the volume descriptors, where IP.BIN lives.</summary>
    public byte[] ReadSystemArea()
    {
        var data = new byte[16 * GdiDisc.UserSectorSize];
        for (int i = 0; i < 16; i++) _disc.ReadSector(VolumeStartLba + i, data.AsSpan(i * GdiDisc.UserSectorSize, GdiDisc.UserSectorSize));
        return data;
    }
}

/// <summary>Progress of a disc extraction.</summary>
public readonly record struct ExtractProgress(string CurrentFile, long BytesDone, long BytesTotal, int FilesDone, int FilesTotal);

public sealed record ExtractResult(int Files, long Bytes, IReadOnlyList<string> Skipped);

/// <summary>Extracts the game files of a GDI image into a folder owned by the app.</summary>
public static class GdiExtractor
{
    public static ExtractResult Extract(string gdiPath, string outputFolder, IProgress<ExtractProgress>? progress = null, CancellationToken cancel = default)
    {
        using var disc = GdiDisc.Open(gdiPath);
        var iso = Iso9660.Open(disc);
        string root = Path.GetFullPath(outputFolder);
        Directory.CreateDirectory(root);
        var files = iso.Entries.Where(e => !e.IsDirectory).ToList();
        long total = files.Sum(f => (long)f.Size);
        long done = 0;
        int count = 0;
        var skipped = new List<string>();

        File.WriteAllBytes(Path.Combine(root, "IP.BIN"), iso.ReadSystemArea());
        foreach (var file in files)
        {
            cancel.ThrowIfCancellationRequested();
            string target = Path.GetFullPath(Path.Combine(root, file.Path.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"File '{file.Path}' would be written outside the target folder.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            try
            {
                using var fs = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
                iso.CopyFile(file, fs, n =>
                {
                    done += n;
                    if ((done & 0xFFFFF) < n) progress?.Report(new ExtractProgress(file.Path, done, total, count, files.Count));
                    cancel.ThrowIfCancellationRequested();
                });
            }
            catch (InvalidDataException)
            {
                // A sector lies in a track file that is not present: report the file instead of failing the whole extraction.
                skipped.Add(file.Path);
                try { File.Delete(target); } catch (IOException) { }
                continue;
            }
            count++;
            progress?.Report(new ExtractProgress(file.Path, done, total, count, files.Count));
        }
        return new ExtractResult(count, done, skipped);
    }
}
