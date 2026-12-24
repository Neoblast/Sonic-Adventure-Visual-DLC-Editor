// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Globalization;
using System.Reflection;
using System.Resources;
using Avalonia.Markup.Xaml;
namespace SA1DLC.App.Localization;

/// <summary>Looks up UI strings from <c>Resources/Strings.resx</c> (English) and satellite files such as <c>Strings.es.resx</c>.</summary>
public static class Loc
{
    private static readonly ResourceManager Manager = new("SA1DLC.App.Resources.Strings", Assembly.GetExecutingAssembly());

    public static void SetLanguage(string? code)
    {
        try { CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo(string.IsNullOrWhiteSpace(code) ? "en" : code); }
        catch (CultureNotFoundException) { CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("en"); }
    }

    public static string Get(string key) => Manager.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    public static string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentUICulture, Get(key), args);
}

/// <summary>XAML access: <c>Text="{loc:T Menu.File}"</c>.</summary>
public sealed class T : MarkupExtension
{
    public T(string key) => Key = key;
    public string Key { get; set; }
    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.Get(Key);
}
