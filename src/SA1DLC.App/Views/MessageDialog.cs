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
using SA1DLC.App.Localization;
namespace SA1DLC.App.Views;

/// <summary>Small modal message box built in code.</summary>
public static class MessageDialog
{
    public static Task ShowAsync(Window owner, string title, string text) => Create(title, text).ShowDialog(owner);
    /// <summary>The message window without showing it (the autoshot mode renders it to a PNG).</summary>
    public static Window Create(string title, string text)
    {
        var ok = new Button { Content = Loc.Get("Dialog.Ok"), HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 80 };
        var win = new Window
        {
            Title = title, Width = 460, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = new StackPanel
            {
                Margin = new Thickness(16), Spacing = 14,
                Children = { new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, ok },
            },
        };
        ok.Click += (_, _) => win.Close();
        return win;
    }

    /// <summary>Question with several buttons. Returns the index of the button pressed, or -1 when the window is closed.</summary>
    public static async Task<int> ChooseAsync(Window owner, string title, string text, params string[] buttons)
    {
        int result = -1;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var win = new Window
        {
            Title = title, Width = 520, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = new StackPanel
            {
                Margin = new Thickness(16), Spacing = 14,
                Children = { new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, row },
            },
        };
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var b = new Button { Content = buttons[i], MinWidth = 80 };
            b.Click += (_, _) => { result = index; win.Close(); };
            row.Children.Add(b);
        }
        await win.ShowDialog(owner);
        return result;
    }
    /// <summary>Yes/No question. Returns true for Yes.</summary>
    public static async Task<bool> ConfirmAsync(Window owner, string title, string text)
    {
        bool result = false;
        var yes = new Button { Content = Loc.Get("Dialog.Yes"), MinWidth = 80 };
        var no = new Button { Content = Loc.Get("Dialog.No"), MinWidth = 80 };
        var win = new Window
        {
            Title = title, Width = 460, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = new StackPanel
            {
                Margin = new Thickness(16), Spacing = 14,
                Children =
                {
                    new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { yes, no } },
                },
            },
        };
        yes.Click += (_, _) => { result = true; win.Close(); };
        no.Click += (_, _) => win.Close();
        await win.ShowDialog(owner);
        return result;
    }}
