// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using SA1DLC.Formats.Audio;
using Silk.NET.OpenAL;
namespace SA1DLC.App.Services;

/// <summary>
/// Plays decoded clips through OpenAL (OpenAL Soft is bundled for Windows; Linux and macOS use the system libopenal).
/// One clip at a time. All calls come from the UI thread.
/// </summary>
public sealed unsafe class AudioPlayer : IDisposable
{
    private AL? _al;
    private ALContext? _alc;
    private Device* _device;
    private Context* _context;
    private uint _source, _buffer;
    private bool _ready;

    public static AudioPlayer Shared { get; } = new();

    /// <summary>Why playback is unavailable (no device, library missing), or null.</summary>
    public string? Error { get; private set; }

    private bool Init()
    {
        if (_ready) return true;
        if (Error is not null) return false;
        try
        {
            _alc = ALContext.GetApi(true);
            _al = AL.GetApi(true);
            _device = _alc.OpenDevice("");
            if (_device == null) throw new InvalidOperationException("No audio output device was found.");
            _context = _alc.CreateContext(_device, null);
            _alc.MakeContextCurrent(_context);
            _source = _al.GenSource();
            _ready = true;
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or InvalidOperationException or EntryPointNotFoundException or TypeInitializationException or Silk.NET.Core.Loader.SymbolLoadingException)
        {
            Error = ex.Message;
            return false;
        }
    }

    public bool IsPlaying
    {
        get
        {
            if (!_ready) return false;
            _al!.GetSourceProperty(_source, GetSourceInteger.SourceState, out int state);
            return state == (int)SourceState.Playing;
        }
    }

    /// <summary>Starts the clip, replacing the one that is playing. Returns false and sets <see cref="Error"/> when audio is unavailable.</summary>
    public bool Play(AudioClip clip)
    {
        if (!Init()) return false;
        if (clip.Samples.Length == 0 || clip.Channels is < 1 or > 2) { Error = "The clip is empty."; return false; }
        Stop();
        var al = _al!;
        _buffer = al.GenBuffer();
        fixed (short* p = clip.Samples)
            al.BufferData(_buffer, clip.Channels == 1 ? BufferFormat.Mono16 : BufferFormat.Stereo16, p, clip.Samples.Length * 2, clip.SampleRate);
        if (al.GetError() != AudioError.NoError) { Error = "OpenAL rejected the audio data."; return false; }
        al.SetSourceProperty(_source, SourceInteger.Buffer, (int)_buffer);
        al.SourcePlay(_source);
        Error = null;
        return true;
    }

    public void Stop()
    {
        if (!_ready) return;
        _al!.SourceStop(_source);
        _al.SetSourceProperty(_source, SourceInteger.Buffer, 0);
        if (_buffer != 0) { _al.DeleteBuffer(_buffer); _buffer = 0; }
    }

    public void Dispose()
    {
        if (!_ready) return;
        Stop();
        _al!.DeleteSource(_source);
        _alc!.MakeContextCurrent(null);
        _alc.DestroyContext(_context);
        _alc.CloseDevice(_device);
        _ready = false;
    }
}
