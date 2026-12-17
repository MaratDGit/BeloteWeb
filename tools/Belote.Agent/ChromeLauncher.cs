using System.Diagnostics;
using Microsoft.Win32;

namespace Belote.Agent;

/// <summary>
/// Opens Chrome with the agent's OWN profile (the person signs in to the card site there once) and a local debugging port,
/// through which the agent sees which site the person opened (<see cref="SiteDetect"/>) and later watches the game. No page is
/// opened for the person: they go to the site themselves. Only this Chrome; the person's everyday profile is not touched.
/// </summary>
public static class ChromeLauncher
{
    public const int DebugPort = 9222;
    public static string Profile => Path.Combine(AgentConfig.Folder, "chrome-profile");

    public static string? FindChrome()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe"),
        };
        foreach (var c in candidates) if (File.Exists(c)) return c;
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe");
            if (key?.GetValue(null) is string p && File.Exists(p)) return p;
        }
        return null;
    }

    /// <returns>An error text, or null when Chrome was started.</returns>
    public static string? Open()
    {
        var chrome = FindChrome();
        if (chrome is null) return "Chrome не найден. Установите Google Chrome.";
        Directory.CreateDirectory(Profile);
        Process.Start(new ProcessStartInfo(chrome)
        {
            UseShellExecute = false,
            ArgumentList = { $"--user-data-dir={Profile}", $"--remote-debugging-port={DebugPort}", "--no-first-run", "--no-default-browser-check" },
        });
        return null;
    }
}
