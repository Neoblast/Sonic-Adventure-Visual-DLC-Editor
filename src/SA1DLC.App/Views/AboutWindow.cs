// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SA1DLC.App.Localization;
namespace SA1DLC.App.Views;
/// <summary>Help &gt; About: authorship and credits.</summary>
public static class AboutWindow
{
    /// <summary>SA Tools contributors (github.com/X-Hax/sa_tools), whose tools and format research this editor builds on.</summary>
    public static readonly string[] SaToolsCredits =
    {
        "MainMemory", "PkR (PiKeyAr)", "ItsEasyActually", "jcorvinus", "End-User-Person", "michael-fadely (SonicFreak94)",
        "Sora-yx", "Exant64", "Shadowth117", "jahorta", "kellsnc", "calephelis", "Sage-of-Mirrors", "Justin113D",
        "IsaacMarovitz", "GibHaltmannKill", "cypressru", "Marswastakenwastaken", "SarahKirksey", "VeritasDL",
        "CrashOveride95", "Dylan2Vert", "SkyNinja", "Sewer56", "jhtyuchao",
    };

    public static Task ShowAsync(Window owner) => Create().ShowDialog(owner);

    public static Window Create()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(2) ?? "";
        var ok = new Button { Content = Loc.Get("Dialog.Ok"), HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 80 };
        TextBlock Text(string s, double size = 13, FontWeight weight = FontWeight.Normal) =>
            new() { Text = s, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap };
        var body = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 10,
            Children =
            {
                Text(Loc.Get("App.Title"), 22, FontWeight.Bold),
                Text(Loc.Format("About.Version", version), 12),
                Text(Loc.Get("About.Author"), 15, FontWeight.SemiBold),
                Text("https://dreamcast.es", 13),
                Text(Loc.Get("About.Thanks.Title"), 15, FontWeight.SemiBold),
                Text(string.Join(", ", SaToolsCredits), 12),
                Text(Loc.Get("About.Community")),
                Text(Loc.Get("About.License"), 11),
                Text(Loc.Get("About.Disclaimer"), 11),
                ok,
            },
        };
        var win = new Window
        {
            Title = Loc.Get("About.Title"), Width = 560, Height = 620, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = true, Content = new ScrollViewer { Content = body },
        };
        ok.Click += (_, _) => win.Close();
        return win;
    }
}
