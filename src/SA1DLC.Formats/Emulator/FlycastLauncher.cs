// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Diagnostics;

namespace SA1DLC.Formats.Emulator;

/// <summary>Builds and starts the Flycast command line. Flycast takes the disc image path as its only positional argument.</summary>
public static class FlycastLauncher
{
    /// <summary>Returns an error message when the settings cannot start Flycast, otherwise null.</summary>
    public static string? Validate(string? flycastPath, string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(flycastPath)) return "The Flycast executable path is not set (Tools > Flycast settings).";
        if (!File.Exists(flycastPath)) return $"Flycast was not found at '{flycastPath}'.";
        if (string.IsNullOrWhiteSpace(imagePath)) return "The game image path (.gdi) is not set (Tools > Flycast settings).";
        if (!File.Exists(imagePath)) return $"The game image '{imagePath}' does not exist.";
        return null;
    }

    public static ProcessStartInfo BuildStartInfo(string flycastPath, string imagePath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = flycastPath,
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(flycastPath)) ?? "",
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(imagePath);   // ArgumentList quotes paths with spaces and brackets correctly
        return psi;
    }

    /// <summary>The command line as text, for the status bar and the tests.</summary>
    public static string DescribeCommandLine(string flycastPath, string imagePath) => $"\"{flycastPath}\" \"{imagePath}\"";

    /// <summary>Starts Flycast. Throws <see cref="InvalidOperationException"/> with a readable message on failure.</summary>
    public static Process Launch(string? flycastPath, string? imagePath)
    {
        string? error = Validate(flycastPath, imagePath);
        if (error is not null) throw new InvalidOperationException(error);
        try { return Process.Start(BuildStartInfo(flycastPath!, imagePath!)) ?? throw new InvalidOperationException("Flycast did not start."); }
        catch (System.ComponentModel.Win32Exception ex) { throw new InvalidOperationException("Flycast could not be started: " + ex.Message, ex); }
    }

    /// <summary>True when a Flycast process is running (matched by the configured exe name or "flycast"). False if the process list cannot be read.</summary>
    public static bool IsRunning(string? flycastPath)
    {
        var names = new List<string> { "flycast" };
        if (!string.IsNullOrWhiteSpace(flycastPath))
        {
            string n = Path.GetFileNameWithoutExtension(flycastPath);
            if (n.Length > 0) names.Add(n);
        }
        try
        {
            foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var found = Process.GetProcessesByName(name);
                bool any = found.Length > 0;
                foreach (var p in found) p.Dispose();
                if (any) return true;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException) { }
        return false;
    }
}

