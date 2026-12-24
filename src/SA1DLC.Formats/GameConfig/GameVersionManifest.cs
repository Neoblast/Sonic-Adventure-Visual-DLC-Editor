// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Xml.Linq;
namespace SA1DLC.Formats.GameConfig;
/// <summary>The part of a GameConfig version manifest the detector needs: game name, check file, data folder and known hashes.</summary>
public sealed record ManifestInfo(
    string GameName,
    string CheckFile,
    string GameDataFolder,
    string DataFolder,
    IReadOnlyList<string> CheckHashes);
/// <summary>
/// Reader for the <c>GameInfo</c> element of a GameConfig <c>*.xml</c> manifest. Only the known file hashes are used, by
/// <see cref="Detection.GameVersionDetector"/>. Nothing else of the manifest (file lists, project templates) is read.
/// </summary>
public sealed class GameVersionManifest
{
    public ManifestInfo Info { get; init; } = new("", "", "", "", Array.Empty<string>());
    public static GameVersionManifest Parse(string xml)
    {
        var doc = XDocument.Parse(xml);
        var root = doc.Root ?? throw new InvalidDataException("Empty XML document.");
        var gi = root.Element("GameInfo");
        string A(string name) => (string?)gi?.Attribute(name) ?? "";
        var hashes = A("checkHashes")
            .Split(new[] { ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(h => h.ToLowerInvariant()).ToList();
        return new GameVersionManifest
        {
            Info = new ManifestInfo(A("gameName"), A("checkFile"), A("gameDataFolder").Length > 0 ? A("gameDataFolder") : A("gameDataFolderName"), A("dataFolder"), hashes),
        };
    }
    public static GameVersionManifest Load(string path) => Parse(File.ReadAllText(path));
}
