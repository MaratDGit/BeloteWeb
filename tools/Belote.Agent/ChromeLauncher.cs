using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Belote.Agent;

/// <summary>
/// Opens Chrome with the agent's OWN profile (the person signs in to the card site there once) and a local debugging port,
/// through which the agent sees which site the person opened (<see cref="SiteDetect"/>) and later watches the game. The window
/// opens in split view: our site on the left, a new tab on the right where the person goes to the card site themselves.
/// Only this Chrome; the person's everyday profile is not touched.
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

    /// <param name="site">Our site (the agent's server). When this call starts Chrome, its window opens in split view: our site
    /// on the left, a new tab on the right for the card site. Null: Chrome opens as it is.</param>
    /// <returns>An error text, or null when Chrome was started.</returns>
    public static string? Open(string? site = null)
    {
        var chrome = FindChrome();
        if (chrome is null) return "Chrome не найден. Установите Google Chrome.";
        Directory.CreateDirectory(Profile);
        PinSplitViewButton();
        var running = DebugPortOpen();
        Process.Start(new ProcessStartInfo(chrome)
        {
            UseShellExecute = false,
            ArgumentList =
            {
                $"--user-data-dir={Profile}", $"--remote-debugging-port={DebugPort}", "--no-first-run", "--no-default-browser-check",
                // Lets the debugging port load the agent's helper extension (SplitAsync). The port already controls this browser
                // completely, so this adds no access; it is local (127.0.0.1) and only in the agent's own profile.
                "--enable-unsafe-extension-debugging",
            },
        });
        // A Chrome already running on this profile just opens another window (the flags above are ignored): leave it as is.
        if (site is not null && !running) _ = Task.Run(() => SplitAsync(site.TrimEnd('/') + "/"));
        return null;
    }

    private static bool DebugPortOpen()
    {
        try
        {
            using var tcp = new System.Net.Sockets.TcpClient();
            return tcp.ConnectAsync("127.0.0.1", DebugPort).Wait(300) && tcp.Connected;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Split view has no switch in Chrome's command line or debugging protocol; only extensions can make one
    /// (<c>chrome.tabs.create({ splitWithTabId })</c>, Chrome 155+). So the agent loads its tiny helper extension over the
    /// debugging port (for this session only) and asks it to put our site and a new tab side by side. Never fails the launch:
    /// on any problem Chrome simply stays an ordinary window.
    /// </summary>
    private static async Task SplitAsync(string url)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            string? browserWs = null;
            for (var i = 0; i < 60 && browserWs is null; i++)
            {
                try
                {
                    using var doc = JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{DebugPort}/json/version"));
                    browserWs = doc.RootElement.GetProperty("webSocketDebuggerUrl").GetString();
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
                {
                    await Task.Delay(250);
                }
            }
            if (browserWs is null)
            {
                Log.Write("chrome: split view skipped, no debugging port");
                return;
            }

            var timeout = TimeSpan.FromSeconds(5);
            using var cdp = await CdpClient.ConnectAsync(browserWs, CancellationToken.None);
            if (await cdp.CallAsync("Extensions.loadUnpacked", new { path = WriteHelperExtension() }, timeout) is not { } loaded
                || loaded.GetProperty("id").GetString() is not { } extensionId)
            {
                Log.Write("chrome: split view skipped, helper extension not loaded");
                return;
            }

            string? worker = null;
            for (var i = 0; i < 40 && worker is null; i++)
            {
                if (await cdp.CallAsync("Target.getTargets", new { }, timeout) is { } targets)
                    foreach (var t in targets.GetProperty("targetInfos").EnumerateArray())
                        if (t.GetProperty("type").GetString() == "service_worker" && t.GetProperty("url").GetString()?.Contains(extensionId) == true)
                            worker = t.GetProperty("targetId").GetString();
                if (worker is null) await Task.Delay(250);
            }
            if (worker is null
                || await cdp.CallAsync("Target.attachToTarget", new { targetId = worker, flatten = true }, timeout) is not { } attached
                || attached.GetProperty("sessionId").GetString() is not { } session)
            {
                Log.Write("chrome: split view skipped, helper extension did not start");
                return;
            }

            var res = await cdp.CallAsync("Runtime.evaluate",
                new { expression = $"beloteSplit({JsonSerializer.Serialize(url)})", awaitPromise = true, returnByValue = true },
                TimeSpan.FromSeconds(15), session);
            var outcome = res is { } r && r.TryGetProperty("result", out var v) && v.TryGetProperty("value", out var s) ? s.ToString() : "error";
            Log.Write($"chrome: split view {outcome}");
        }
        catch (Exception e)
        {
            Log.Write($"chrome: split view failed: {e.Message}");
        }
    }

    /// <summary>The helper extension's files, written on every launch (so an agent update updates them too).</summary>
    private static string WriteHelperExtension()
    {
        var dir = Path.Combine(AgentConfig.Folder, "chrome-helper");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "manifest.json"), """
            {"manifest_version":3,"name":"Belote Agent","version":"1.0","description":"Opens the agent's Chrome in split view.",
             "permissions":["tabs"],"background":{"service_worker":"sw.js"}}
            """);
        File.WriteAllText(Path.Combine(dir, "sw.js"), """
            // Called by Belote Agent over the debugging port right after it started Chrome: our site in the first pane,
            // a new tab beside it (the person opens the card site there). Leaves a window that is already split alone.
            async function beloteSplit(url) {
              let tab;
              for (let i = 0; i < 40 && !tab; i++) {
                [tab] = await chrome.tabs.query({ active: true, lastFocusedWindow: true });
                if (!tab) await new Promise(r => setTimeout(r, 250));
              }
              if (!tab) return 'skipped: no window';
              const tabs = await chrome.tabs.query({ windowId: tab.windowId });
              if (tabs.some(t => t.splitViewId !== undefined && t.splitViewId !== -1)) return 'skipped: already split';
              const address = tab.pendingUrl || tab.url || '';
              const blank = address === '' || address.startsWith('chrome://newtab') || address === 'about:blank';
              const site = blank ? await chrome.tabs.update(tab.id, { url }) : await chrome.tabs.create({ url, windowId: tab.windowId });
              await chrome.tabs.create({ splitWithTabId: site.id, index: site.index + 1, windowId: site.windowId });
              return 'opened';
            }
            """);
        return dir;
    }

    /// <summary>
    /// Pins Chrome's split view button (two tabs side by side) to the toolbar of the agent's profile, as it is in the person's
    /// everyday Chrome: a fresh profile has split view but no button, so the person does not find it. Set only when the profile
    /// has no such setting yet, so a button the person unpinned stays unpinned. Never fails the launch.
    /// </summary>
    private static void PinSplitViewButton()
    {
        try
        {
            var dir = Path.Combine(Profile, "Default");
            var file = Path.Combine(dir, "Preferences");
            var prefs = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) as JsonObject : new JsonObject();
            if (prefs is null) return;
            if (prefs["browser"] is not JsonObject browser) prefs["browser"] = browser = new JsonObject();
            if (browser.ContainsKey("pin_split_tab_button")) return;
            browser["pin_split_tab_button"] = true;
            Directory.CreateDirectory(dir);
            var tmp = file + ".agent-tmp";
            File.WriteAllText(tmp, prefs.ToJsonString());
            File.Move(tmp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // Chrome still opens; only the button is missing.
        }
    }
}
