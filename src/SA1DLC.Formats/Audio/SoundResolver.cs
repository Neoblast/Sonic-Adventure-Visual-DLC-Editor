// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Buffers.Binary;
namespace SA1DLC.Formats.Audio;

public enum SoundSourceKind { DlcMlt, GameMlt, GameAdx }

/// <summary>Why a (bank, id) pair could not be turned into a clip.</summary>
public enum SoundFailure
{
    None,
    /// <summary>Bank number above the 0-8 MLT slots (the game's shared effect banks): no data source is known for it.</summary>
    UnsupportedBank,
    /// <summary>The bank is not stored in the DLC MLT and no game file for the map was available.</summary>
    BankNotLoaded,
    /// <summary>The bank exists but has fewer sequences than the id asks for.</summary>
    IdOutOfRange,
    /// <summary>The sequence names no program that has a decodable sample.</summary>
    NoSample,
    /// <summary>The MLT could not be read.</summary>
    Unreadable,
    /// <summary>Bank 15 id 110: not a sound, it stops the stage music.</summary>
    StopsMusic,
    /// <summary>Bank 15: the ADX file of that music id is not in the game folder.</summary>
    MusicFileMissing,
}

/// <summary>A resolved sound: where it comes from and how to decode it, or the reason it could not be resolved.</summary>
public sealed record SoundResolution(SoundSourceKind? Kind, string? Origin, MltSample? Sample, Func<AudioClip>? Decode, SoundFailure Failure, string? Detail)
{
    public bool IsPlayable => Decode is not null;
    public static SoundResolution Fail(SoundFailure f, string detail) => new(null, null, null, null, f, detail);
}

/// <summary>
/// Maps an object's sound (bank byte, id byte) to a sample. Proven by the data: bank 8 is the DLC slot of its own MLT, the id is the index of a
/// sequence in that bank's SMSB table (the sample DLCs use ids below the sequence count), and the sequence's opening program changes
/// (event 0xCn, program, delta) name the SMPB programs it plays. NOT proven: that the same slot numbers address the stage MLT of the object's
/// map (slots 0-5), that the first program is the sound heard in game, the sample rate, and everything for banks above 8.
/// </summary>
public sealed class SoundResolver
{
    private readonly byte[] _dlcMlt;
    private readonly Func<string, byte[]?> _gameFile;
    private readonly Dictionary<string, Parsed?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Lazy<AudioClip>?> _music = new(StringComparer.OrdinalIgnoreCase);
    private sealed record Parsed(byte[] Data, MltFile Table, IReadOnlyList<MltSample> Samples);

    /// <param name="dlcMlt">The MLT section of the DLC (may be empty).</param>
    /// <param name="gameFile">Reads a file of the game's SONICADV folder by name, or null when it is not available. Must not throw for missing files.</param>
    public SoundResolver(byte[] dlcMlt, Func<string, byte[]?> gameFile)
    {
        _dlcMlt = dlcMlt ?? Array.Empty<byte>();
        _gameFile = gameFile ?? (_ => null);
    }

    public static SoundResolver ForGameFolder(byte[] dlcMlt, string? gameDataFolder) => new(dlcMlt, name =>
    {
        try
        {
            if (string.IsNullOrEmpty(gameDataFolder)) return null;
            string path = Path.Combine(gameDataFolder, "SONICADV", name);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    });

    /// <summary>Resolves the sound; the DLC's own MLT is tried before the game's stage MLT of <paramref name="level"/>. Never throws.</summary>
    public SoundResolution Resolve(int bank, int id, int level)
    {
        try
        {
            if (bank == MusicList.Bank) return ResolveMusic(id);
            if (bank is < 0 or > 8) return SoundResolution.Fail(SoundFailure.UnsupportedBank, $"bank {bank}");
            SoundResolution? dlc = null;
            if (_dlcMlt.Length > 0)
            {
                dlc = From(Load("", () => _dlcMlt)!, bank, id, SoundSourceKind.DlcMlt, "DLC");
                if (dlc.IsPlayable) return dlc;
            }
            if (MltFile.StageTracks.TryGetValue(level, out var file) && Load(file, () => _gameFile(file)) is { } data)
            {
                var game = From(data, bank, id, SoundSourceKind.GameMlt, file);
                if (game.IsPlayable || dlc is null || dlc.Failure == SoundFailure.BankNotLoaded) return game;
            }
            return dlc ?? SoundResolution.Fail(SoundFailure.BankNotLoaded, $"bank {bank}");
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            return SoundResolution.Fail(SoundFailure.Unreadable, ex.Message);
        }
    }

    /// <summary>Bank 15: ADX music of the game (see <see cref="MusicList"/>).</summary>
    private SoundResolution ResolveMusic(int id)
    {
        if (id == MusicList.StopMusicId) return SoundResolution.Fail(SoundFailure.StopsMusic, $"bank 15 id {id}");
        if (MusicList.FileFor(id) is not { } file) return SoundResolution.Fail(SoundFailure.IdOutOfRange, $"music id {id} of {MusicList.Names.Length}");
        if (!_music.TryGetValue(file, out var clip))
        {
            var data = _gameFile(file);
            _music[file] = clip = data is null ? null : new Lazy<AudioClip>(() => AdxDecoder.Decode(data));   // a song is decoded once per resolver
        }
        if (clip is null) return SoundResolution.Fail(SoundFailure.MusicFileMissing, file);
        return new SoundResolution(SoundSourceKind.GameAdx, file, null, () => clip.Value, SoundFailure.None, null);
    }
    /// <summary>Reads and parses an MLT once per resolver ("" is the DLC MLT). A parse error is rethrown on every call.</summary>
    private Parsed? Load(string key, Func<byte[]?> read)
    {
        if (_cache.TryGetValue(key, out var hit)) return hit;
        var data = read();
        Parsed? p = null;
        if (data is not null) { var table = MltFile.Parse(data); p = new Parsed(data, table, MltSamples.Enumerate(data, table)); }
        _cache[key] = p;
        return p;
    }

    private static SoundResolution From(Parsed parsed, int bank, int id, SoundSourceKind kind, string origin)
    {
        var (mlt, table, all) = (parsed.Data, parsed.Table, parsed.Samples);
        var smpb = table.Entries.FirstOrDefault(e => e.Tag == "SMPB" && e.BankIndex == bank && e.HasData);
        var smsb = table.Entries.FirstOrDefault(e => e.Tag == "SMSB" && e.BankIndex == bank && e.HasData);
        if (smpb is null || smsb is null || (long)smsb.FileOffset + smsb.FileLength > mlt.Length) return SoundResolution.Fail(SoundFailure.BankNotLoaded, $"bank {bank} not in {origin}");
        var programs = SequencePrograms(mlt.AsSpan(smsb.FileOffset, smsb.FileLength), id, out int count);
        if (programs is null) return SoundResolution.Fail(SoundFailure.IdOutOfRange, $"id {id} of {count} sequences in {origin} bank {bank}");
        var samples = all.Where(s => s.BankIndex == bank).ToList();
        foreach (int p in programs)
        {
            var s = samples.Where(x => x.Program == p).OrderBy(x => x.Layer).FirstOrDefault();
            if (s is not null) return new SoundResolution(kind, origin, s, () => MltSamples.Decode(mlt, s), SoundFailure.None, null);
        }
        return SoundResolution.Fail(SoundFailure.NoSample, $"sequence {id} of {origin} bank {bank}");
    }

    /// <summary>Number of sequences in an SMSB bank (u32 at 0x0C), or 0 when it is not one.</summary>
    public static int SequenceCount(ReadOnlySpan<byte> smsb) =>
        smsb.Length >= 0x10 && smsb[..4].SequenceEqual("SMSB"u8) ? (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(smsb[0xC..]), 4096) : 0;

    /// <summary>
    /// Program numbers of the program-change events at the start of sequence <paramref name="id"/>, in order, or null when the id is out of range.
    /// The sequence data ("SMSD", 12 header bytes) opens with setup events: controller 0xBn = 4 bytes (status, controller, value, delta) and
    /// program change 0xCn = 3 bytes (status, program, delta). Reading stops at the first other event.
    /// </summary>
    public static IReadOnlyList<int>? SequencePrograms(ReadOnlySpan<byte> smsb, int id, out int count)
    {
        count = SequenceCount(smsb);
        if (id < 0 || id >= count || 0x10 + id * 4 + 4 > smsb.Length) return null;
        long at = BinaryPrimitives.ReadUInt32LittleEndian(smsb[(0x10 + id * 4)..]);
        if (at + 16 > smsb.Length || !smsb.Slice((int)at, 4).SequenceEqual("SMSD"u8)) return Array.Empty<int>();
        var result = new List<int>();
        int pos = (int)at + 16;
        while (pos < smsb.Length)
        {
            byte status = smsb[pos];
            if ((status & 0xF0) == 0xB0) pos += 4;
            else if ((status & 0xF0) == 0xC0) { if (pos + 1 < smsb.Length) result.Add(smsb[pos + 1]); pos += 3; }
            else break;
        }
        return result;
    }
}
