// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using SA1DLC.Formats.GameConfig;

namespace SA1DLC.Formats.Detection;

public enum GameDetectionStatus
{
    /// <summary>1ST_READ.BIN hash matches a known version.</summary>
    Known,
    /// <summary>Hash is not known, but the address files of one GameConfig set fit the data.</summary>
    Probable,
    /// <summary>Folder looks like game data but the version could not be identified.</summary>
    Unknown,
    /// <summary>Folder missing, empty, or without 1ST_READ.BIN.</summary>
    Invalid,
}

/// <summary>A game build identified by the MD5 of its check file.</summary>
public sealed record KnownGameVersion(string GameName, string Label, string Md5, string AddressSet);

public sealed record GameDetectionResult(
    GameDetectionStatus Status,
    string Message,
    string? GameName = null,
    string? VersionLabel = null,
    /// <summary>GameConfig address set to use, e.g. "DC_SA1", "DC_SA1/INT".</summary>
    string? AddressSet = null,
    string? CheckFilePath = null,
    string? Md5 = null,
    long FileSize = 0,
    string? GameDataSubfolder = null,
    string? IpProductId = null,
    string? IpAreaSymbols = null,
    IReadOnlyList<string>? MarkersFound = null)
{
    public bool IsUsable => Status is GameDetectionStatus.Known or GameDetectionStatus.Probable;
}

public sealed class GameVersionDetectorOptions
{
    /// <summary>
    /// Optional folder with SA Tools GameConfig data (the XML templates and DC_SA1 address files).
    /// Used to learn extra known hashes and to probe address sets for unknown hashes.
    /// </summary>
    public string? GameConfigFolder { get; init; }
    public IReadOnlyList<KnownGameVersion> ExtraVersions { get; init; } = Array.Empty<KnownGameVersion>();
}

/// <summary>
/// Identifies a Sonic Adventure (Dreamcast) game-data folder. Looks for 1ST_READ.BIN, matches its MD5
/// against a table, and falls back to fingerprinting (SONICADV folder, STG01.PRS, ...). Never throws.
/// </summary>
public static class GameVersionDetector
{
    public const string CheckFileName = "1ST_READ.BIN";

    /// <summary>Hashes published in SA Tools' GameConfig templates for Sonic Adventure (Dreamcast).</summary>
    public static IReadOnlyList<KnownGameVersion> BuiltIn { get; } = new[]
    {
        new KnownGameVersion("SA1", "Sonic Adventure DC (SA Tools default build)", "060cad2ceefc07c7429085f30a356046", "DC_SA1"),
        new KnownGameVersion("SA1_v1004", "Sonic Adventure DC v1.004 (old US)", "a92c7748b8cb92f8222803f47d22b439", "DC_SA1/1004"),
    };

    private static readonly string[] MarkerFiles =
    {
        "SONICADV/STG01.PRS", "SONICADV/ADV00.PRS", "SONICADV/STG01.BIN", "SONICADV/ADVSS00.PRS",
    };

    /// <summary>Address sets that can be probed against a 1ST_READ.BIN: (set name, path relative to GameConfig).</summary>
    public static IReadOnlyList<(string Set, string RelativeIni)> ProbeSets { get; } = new[]
    {
        ("DC_SA1", "DC_SA1/1st_read.ini"),
        ("DC_SA1/1004", "DC_SA1/1004/1ST_READ.ini"),
        ("DC_SA1/INT", "DC_SA1/INT/1ST_READ_INT.ini"),
        ("DC_SA1/JP", "DC_SA1/JP/1ST_READ_JP.ini"),
    };

    public static GameDetectionResult Detect(string? folder, GameVersionDetectorOptions? options = null)
    {
        try
        {
            return DetectCore(folder, options ?? new GameVersionDetectorOptions());
        }
        catch (Exception ex)
        {
            return new GameDetectionResult(GameDetectionStatus.Invalid, $"Could not inspect the folder: {ex.Message}");
        }
    }

    private static GameDetectionResult DetectCore(string? folder, GameVersionDetectorOptions options)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return new GameDetectionResult(GameDetectionStatus.Invalid, "No game data folder selected.");
        if (!Directory.Exists(folder))
            return new GameDetectionResult(GameDetectionStatus.Invalid, $"Folder not found: {folder}");

        var markers = MarkerFiles.Where(m => FindCaseInsensitive(folder, m) is not null).ToList();
        string? ipProduct = null, ipArea = null;
        var ip = FindCaseInsensitive(folder, "IP.BIN");
        if (ip is not null) (ipProduct, ipArea) = ReadIpBin(ip);

        var check = FindCaseInsensitive(folder, CheckFileName);
        if (check is null)
            return new GameDetectionResult(GameDetectionStatus.Invalid,
                $"{CheckFileName} was not found in this folder. Select the folder that contains the extracted game files (1ST_READ.BIN and the SONICADV folder).",
                MarkersFound: markers, IpProductId: ipProduct, IpAreaSymbols: ipArea);

        long size = new FileInfo(check).Length;
        string md5;
        using (var fs = File.OpenRead(check)) md5 = Convert.ToHexString(MD5.HashData(fs)).ToLowerInvariant();
        string? subfolder = FindCaseInsensitive(folder, "SONICADV") is { } sub && Directory.Exists(sub) ? "SONICADV" : null;

        var table = BuiltIn.Concat(options.ExtraVersions).Concat(LoadVersionsFromConfig(options.GameConfigFolder)).ToList();
        var hit = table.FirstOrDefault(v => string.Equals(v.Md5, md5, StringComparison.OrdinalIgnoreCase));
        if (hit is not null)
            return new GameDetectionResult(GameDetectionStatus.Known, $"Recognised {hit.Label}.", hit.GameName, hit.Label, hit.AddressSet,
                check, md5, size, subfolder, ipProduct, ipArea, markers);

        string fingerprint = markers.Count > 0
            ? $"The folder looks like Sonic Adventure data ({string.Join(", ", markers)} present)"
            : "The folder does not contain the usual Sonic Adventure files (SONICADV\\STG01.PRS and others)";

        var probe = ProbeAddressSets(check, options.GameConfigFolder);
        if (probe is { } best && best.Score >= 0.9)
            return new GameDetectionResult(GameDetectionStatus.Probable,
                $"{CheckFileName} (MD5 {md5}, {size} bytes) is not in the known-hash table, but its contents fit the SA Tools address set '{best.Set}' ({best.Matched}/{best.Checked} models valid). {fingerprint}.",
                "SA1", $"Unrecognised build matching {best.Set}", best.Set, check, md5, size, subfolder, ipProduct, ipArea, markers);

        return new GameDetectionResult(GameDetectionStatus.Unknown,
            $"Unknown game version: {CheckFileName} has MD5 {md5} ({size} bytes), which is not in the known-hash table. {fingerprint}. Maps may not load correctly.",
            null, null, null, check, md5, size, subfolder, ipProduct, ipArea, markers);
    }

    /// <summary>Reads hashes from every GameConfig *.xml that describes an SA1 build.</summary>
    public static IEnumerable<KnownGameVersion> LoadVersionsFromConfig(string? gameConfigFolder)
    {
        if (string.IsNullOrEmpty(gameConfigFolder) || !Directory.Exists(gameConfigFolder)) yield break;
        foreach (var xml in Directory.EnumerateFiles(gameConfigFolder, "*.xml"))
        {
            GameVersionManifest t;
            try { t = GameVersionManifest.Load(xml); } catch (Exception) { continue; }
            if (!t.Info.GameName.StartsWith("SA1", StringComparison.OrdinalIgnoreCase) || t.Info.GameName == "SA1AD") continue;
            string set = t.Info.DataFolder.Length > 0 ? t.Info.DataFolder : "DC_SA1";
            if (t.Info.GameName.Contains("1004")) set += "/1004";
            foreach (var h in t.Info.CheckHashes)
                yield return new KnownGameVersion(t.Info.GameName, Path.GetFileNameWithoutExtension(xml), h, set);
        }
    }

    public readonly record struct ProbeResult(string Set, int Checked, int Matched)
    {
        public double Score => Checked == 0 ? 0 : (double)Matched / Checked;
    }

    /// <summary>
    /// Tests each 1ST_READ address set: every <c>basicmodel</c> entry must point at an NJS_OBJECT whose
    /// pointers are null or inside the file's address range and whose floats are finite and sane.
    /// </summary>
    public static ProbeResult? ProbeAddressSets(string checkFile, string? gameConfigFolder)
    {
        if (string.IsNullOrEmpty(gameConfigFolder) || !Directory.Exists(gameConfigFolder)) return null;
        var data = File.ReadAllBytes(checkFile);
        ProbeResult? best = null;
        foreach (var (set, rel) in ProbeSets)
        {
            var path = FindCaseInsensitive(gameConfigFolder, rel);
            if (path is null) continue;
            var r = Probe(data, GameIni.Load(path), set);
            if (best is null || r.Score > best.Value.Score) best = r;
        }
        return best;
    }

    public static ProbeResult Probe(byte[] data, GameIni ini, string set)
    {
        int checkedCount = 0, ok = 0;
        long key = ini.Key;
        foreach (var s in ini.Sections.Where(s => s.Type.Equals("basicmodel", StringComparison.OrdinalIgnoreCase)))
        {
            if (s.Address is not { } addr) continue;
            checkedCount++;
            if (addr < 0 || addr + 0x34 > data.Length) continue;
            if (LooksLikeObject(data, (int)addr, key)) ok++;
        }
        return new ProbeResult(set, checkedCount, ok);
    }

    private static bool LooksLikeObject(byte[] d, int at, long key)
    {
        bool Ptr(int off)
        {
            uint p = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at + off));
            return p == 0 || (p >= key && p - key < d.Length);
        }
        bool Flt(int off)
        {
            float f = BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(at + off));
            return float.IsFinite(f) && Math.Abs(f) < 1e7f;
        }
        if (BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at)) > 0xFFFF) return false;
        return Ptr(4) && Ptr(0x2C) && Ptr(0x30) && Flt(8) && Flt(12) && Flt(16) && Flt(0x20) && Flt(0x24) && Flt(0x28);
    }

    private static (string? Product, string? Area) ReadIpBin(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var buf = new byte[0x50];
            if (fs.Read(buf, 0, buf.Length) < 0x4A) return (null, null);
            if (Encoding.ASCII.GetString(buf, 0, 15) != "SEGA SEGAKATANA") return (null, null);
            return (Encoding.ASCII.GetString(buf, 0x40, 10).Trim(), Encoding.ASCII.GetString(buf, 0x30, 8).Trim());
        }
        catch (IOException) { return (null, null); }
    }

    /// <summary>Resolves a relative path (forward slashes) against a root, ignoring letter case on every segment.</summary>
    public static string? FindCaseInsensitive(string root, string relative)
    {
        string current = root;
        var parts = relative.Split('/', '\\');
        for (int i = 0; i < parts.Length; i++)
        {
            string? next;
            try
            {
                next = Directory.EnumerateFileSystemEntries(current)
                    .FirstOrDefault(e => string.Equals(Path.GetFileName(e), parts[i], StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception) { return null; }
            if (next is null) return null;
            current = next;
        }
        return current;
    }
}
