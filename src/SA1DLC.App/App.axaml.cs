// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SA1DLC.App.Localization;
using SA1DLC.App.Services;
using SA1DLC.App.Views;
using SA1DLC.Formats.Settings;
namespace SA1DLC.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            string settingsPath = Environment.GetEnvironmentVariable("SA1DLC_SETTINGS") is { Length: > 0 } s ? s : AppSettings.DefaultPath;
            var settings = AppSettings.Load(settingsPath);
            Loc.SetLanguage(settings.Language);

            if (AutoShot.Requested)
            {
                // Verification mode: no setup screen; the folder comes from SA1DLC_GAMEDATA or the saved settings and is never saved.
                var env = Environment.GetEnvironmentVariable("SA1DLC_GAMEDATA");
                if (!string.IsNullOrWhiteSpace(env)) settings.GameDataFolder = env;
                var main = new MainWindow(settings, Path.Combine(Path.GetTempPath(), "sa1dlc-autoshot-settings.json"));
                desktop.MainWindow = main;
                main.Opened += async (_, _) => await AutoShot.RunAsync(main, desktop);
            }
            else if (StartupFlow.NeedsSetup(settings, AppEnvironment.Detect))
            {
                desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown;
                var setup = new SetupWindow(settings.GameDataFolder, settings.Language, false);
                setup.Closed += (_, _) =>
                {
                    if (setup.Result is not { } r) { desktop.Shutdown(); return; }
                    settings.GameDataFolder = r.Folder;
                    settings.Language = r.Language;
                    settings.Save(settingsPath);
                    Loc.SetLanguage(r.Language);
                    var main = new MainWindow(settings, settingsPath);
                    desktop.MainWindow = main;
                    desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;
                    main.Show();
                };
                desktop.MainWindow = setup;
            }
            else desktop.MainWindow = new MainWindow(settings, settingsPath);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
