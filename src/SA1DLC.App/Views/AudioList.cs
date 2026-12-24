// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using SA1DLC.App.Localization;
using SA1DLC.App.Services;
using SA1DLC.Formats.Audio;
namespace SA1DLC.App.Views;

/// <summary>A list of decodable sounds with Play, Stop and Save WAV buttons. Items decode lazily on a worker thread.</summary>
public sealed class AudioList : StackPanel
{
    public sealed record Item(string Label, Func<AudioClip> Decode, string FileName);
    private readonly ListBox _list = new() { MaxHeight = 200 };
    private readonly TextBlock _status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private List<Item> _items = new();
    private int _token;

    public AudioList()
    {
        Spacing = 4;
        var play = new Button { Content = Loc.Get("Snd.Play") };
        var stop = new Button { Content = Loc.Get("Snd.Stop") };
        var save = new Button { Content = Loc.Get("Snd.SaveWav") };
        play.Click += async (_, _) => await PlayAsync();
        stop.Click += (_, _) => { _token++; AudioPlayer.Shared.Stop(); _status.Text = ""; };
        save.Click += async (_, _) => await SaveAsync();
        _list.DoubleTapped += async (_, _) => await PlayAsync();
        Children.Add(_list);
        Children.Add(new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6, Children = { play, stop, save } });
        Children.Add(_status);
    }

    public void SetItems(IEnumerable<Item> items)
    {
        _token++;
        AudioPlayer.Shared.Stop();
        _items = items.ToList();
        _list.ItemsSource = _items.Select(i => i.Label).ToList();
        _status.Text = "";
    }

    private Item? Selected => _list.SelectedIndex >= 0 && _list.SelectedIndex < _items.Count ? _items[_list.SelectedIndex] : null;

    private async Task PlayAsync()
    {
        if (Selected is not { } item) { _status.Text = Loc.Get("Snd.SelectSample"); return; }
        int token = ++_token;
        _status.Text = Loc.Get("Snd.Decoding");
        AudioClip clip;
        try { clip = await Task.Run(item.Decode); }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException) { _status.Text = Loc.Format("Snd.DecodeFailed", ex.Message); return; }
        if (token != _token) return;   // Stop or another selection was pressed while decoding
        _status.Text = AudioPlayer.Shared.Play(clip)
            ? Loc.Format("Snd.Playing", item.Label, clip.Seconds.ToString("F2"), clip.SampleRate)
            : Loc.Format("Snd.AudioUnavailable", AudioPlayer.Shared.Error ?? "");
    }

    private async Task SaveAsync()
    {
        if (Selected is not { } item) { _status.Text = Loc.Get("Snd.SelectSample"); return; }
        var top = TopLevel.GetTopLevel(this);
        if (top is null) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = Loc.Get("Snd.SaveWav"), DefaultExtension = "wav", SuggestedFileName = item.FileName + ".wav" });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            var clip = await Task.Run(item.Decode);
            File.WriteAllBytes(path, clip.ToWav());
            _status.Text = Loc.Format("Set.Exported", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { _status.Text = ex.Message; }
    }
}
