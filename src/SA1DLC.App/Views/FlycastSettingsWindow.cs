// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using SA1DLC.App.Localization;
namespace SA1DLC.App.Views;

public sealed record FlycastSettingsResult(string? Executable, string? Image);

/// <summary>Dialog for the Flycast executable and the game image it boots.</summary>
public sealed class FlycastSettingsWindow : Window
{
    private readonly TextBox _exe = new();
    private readonly TextBox _image = new();
    public FlycastSettingsResult? Result { get; private set; }

    public FlycastSettingsWindow(string? exe, string? image)
    {
        Title = Loc.Get("Flycast.Title");
        Width = 620; SizeToContent = SizeToContent.Height; CanResize = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _exe.Text = exe; _image.Text = image;
        var ok = new Button { Content = Loc.Get("Dialog.Ok"), MinWidth = 80 };
        var cancel = new Button { Content = Loc.Get("Setup.Cancel"), MinWidth = 80 };
        ok.Click += (_, _) => { Result = new FlycastSettingsResult(Clean(_exe.Text), Clean(_image.Text)); Close(); };
        cancel.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 8,
            Children =
            {
                new TextBlock { Text = Loc.Get("Flycast.Help"), TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new TextBlock { Text = Loc.Get("Flycast.Exe") }, Row(_exe, async () => await Pick(_exe, "Flycast.Exe")),
                new TextBlock { Text = Loc.Get("Flycast.Image") }, Row(_image, async () => await Pick(_image, "Flycast.Image")),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } },
            },
        };
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static Grid Row(TextBox box, Func<Task> browse)
    {
        var button = new Button { Content = Loc.Get("Setup.Browse"), Margin = new Thickness(8, 0, 0, 0) };
        button.Click += async (_, _) => await browse();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(button, 1);
        grid.Children.Add(box);
        grid.Children.Add(button);
        return grid;
    }

    private async Task Pick(TextBox target, string titleKey)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = Loc.Get(titleKey), AllowMultiple = false });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) target.Text = path;
    }
}
