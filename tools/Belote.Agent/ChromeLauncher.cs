using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Belote.Agent;

/// <summary>
/// Opens Chrome with the agent's OWN profile (the person signs in to the card site there once) and a local debugging port,
/// through which the agent sees which site the person opened (<see cref="SiteDetect"/>) and later watches the game. The window
/// opens in split view: our site on the left, a new tab on the right where the person goes to the card site themselves.
/// The agent's helper extension is loaded into it for the split view; the desktop bot is a window of the agent above this Chrome
/// (<see cref="DesktopBotWindow"/>). Only this Chrome; the person's everyday profile is not touched.
/// </summary>
public static class ChromeLauncher
{
    /// <summary>The debugging port of the agent's Chrome (a test run may set another one: BELOTE_AGENT_CHROME_PORT).</summary>
    public static readonly int DebugPort = int.TryParse(Environment.GetEnvironmentVariable("BELOTE_AGENT_CHROME_PORT"), out var p) ? p : 9222;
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

    /// <param name="config">Our site and this computer's key. When this call starts Chrome, its window opens in split view (our
    /// site on the left, a new tab on the right for the card site) and the desktop bot appears; when it already runs, its split
    /// window comes to the front, or a new one opens. Null: Chrome opens as it is.</param>
    /// <returns>An error text, or null when Chrome was started.</returns>
    public static string? Open(AgentConfig? config = null)
    {
        var chrome = FindChrome();
        if (chrome is null) return "Chrome не найден. Установите Google Chrome.";
        Directory.CreateDirectory(Profile);
        if (config is not null && DebugPortOpen())
        {
            // The agent's Chrome already runs (also in the background, without a window): started again it would only open one more
            // ordinary window. The helper extension shows the split window there is, or opens a new one.
            AllowSetForegroundWindow(-1); // the person has just clicked our menu: Chrome may come to the front
            _ = Task.Run(async () =>
            {
                if (!await SetUpAsync(config, "beloteShow")) Start(chrome);
            });
            return null;
        }
        PinSplitViewButton();
        Start(chrome);
        if (config is not null) _ = Task.Run(() => SetUpAsync(config, "beloteSplit"));
        return null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

    private static void Start(string chrome) =>
        Process.Start(new ProcessStartInfo(chrome)
        {
            UseShellExecute = false,
            ArgumentList =
            {
                $"--user-data-dir={Profile}", $"--remote-debugging-port={DebugPort}", "--no-first-run", "--no-default-browser-check",
                // Lets the debugging port load the agent's helper extension (SetUpAsync). The port already controls this browser
                // completely, so this adds no access; it is local (127.0.0.1) and only in the agent's own profile.
                "--enable-unsafe-extension-debugging",
            },
        });

    /// <summary>
    /// At the agent's start (also right after a self-update): a Chrome of the agent that is already open gets the helper
    /// extension of THIS agent version (also: the in-page bot of 0.4.0 - 0.4.5 goes away without restarting Chrome).
    /// </summary>
    public static void RefreshExtension(AgentConfig config)
    {
        if (DebugPortOpen()) _ = Task.Run(() => SetUpAsync(config, null));
    }

    private static readonly HttpClient PidHttp = new() { Timeout = TimeSpan.FromSeconds(2) };

    /// <summary>The browser process of the agent's Chrome, asked over its debugging port (the person's own Chrome has none); 0 = not running.</summary>
    public static async Task<int> PidAsync()
    {
        try
        {
            using var doc = JsonDocument.Parse(await PidHttp.GetStringAsync($"http://127.0.0.1:{DebugPort}/json/version"));
            var ws = doc.RootElement.GetProperty("webSocketDebuggerUrl").GetString();
            if (ws is null) return 0;
            using var cdp = await CdpClient.ConnectAsync(ws, CancellationToken.None);
            if (await cdp.CallAsync("SystemInfo.getProcessInfo", new { }, TimeSpan.FromSeconds(3)) is { } info)
                foreach (var p in info.GetProperty("processInfo").EnumerateArray())
                    if (p.GetProperty("type").GetString() == "browser") return p.GetProperty("id").GetInt32();
            return 0;
        }
        catch (Exception e)
        {
            if (e is not HttpRequestException and not TaskCanceledException) Log.Write("bot: Chrome not found: " + e.Message);
            return 0;
        }
    }

    private static readonly SemaphoreSlim SetUpLock = new(1, 1);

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
    /// Loads the agent's helper extension over the debugging port (for this session of Chrome): the desktop bot starts with it,
    /// and the extension puts our site and a new tab side by side. Split view has no switch in Chrome's command line or debugging
    /// protocol; only extensions can make one (<c>chrome.tabs.create({ splitWithTabId })</c>, Chrome 155+). Never fails the
    /// launch: on any problem Chrome simply stays an ordinary window.
    /// </summary>
    /// <param name="function">The extension's function to call: beloteSplit (Chrome just started), beloteShow (it was running), null: none.</param>
    /// <returns>True when all was done.</returns>
    private static async Task<bool> SetUpAsync(AgentConfig config, string? function)
    {
        await SetUpLock.WaitAsync(); // a second click waits, then finds the window of the first
        var url = config.Server.TrimEnd('/') + "/";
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
                return false;
            }

            var timeout = TimeSpan.FromSeconds(5);
            using var cdp = await CdpClient.ConnectAsync(browserWs, CancellationToken.None);
            var (extensionDir, workerFile) = WriteHelperExtension();
            async Task<List<string>> Workers()
            {
                var ids = new List<string>();
                if (await cdp.CallAsync("Target.getTargets", new { }, timeout) is { } targets)
                    foreach (var t in targets.GetProperty("targetInfos").EnumerateArray())
                        if (t.GetProperty("type").GetString() == "service_worker" && t.GetProperty("url").GetString() is { } u && u.StartsWith("chrome-extension://") && u.EndsWith("/" + workerFile))
                            ids.Add(t.GetProperty("targetId").GetString()!);
                return ids;
            }
            var before = await Workers();
            if (await cdp.CallAsync("Extensions.loadUnpacked", new { path = extensionDir }, timeout) is not { } loaded
                || !loaded.TryGetProperty("id", out _))
            {
                Log.Write("chrome: helper extension not loaded (no split view)");
                return false;
            }
            if (function is null)
            {
                Log.Write("chrome: helper extension reloaded into the open Chrome");
                return true;
            }

            // Loading stops the worker that ran before and starts a new one, whose script is there a moment later: wait for a
            // worker that knows the function (one from before the loading only when no other comes for 3 s).
            string? session = null;
            for (var i = 0; i < 60 && session is null; i++)
            {
                foreach (var id in await Workers())
                {
                    if (before.Contains(id) && i < 20) continue;
                    if (await cdp.CallAsync("Target.attachToTarget", new { targetId = id, flatten = true }, timeout) is not { } attached
                        || attached.GetProperty("sessionId").GetString() is not { } candidate) continue;
                    var ready = await cdp.CallAsync("Runtime.evaluate", new { expression = $"typeof {function}", returnByValue = true }, TimeSpan.FromSeconds(2), candidate);
                    if (ready is { } q && q.TryGetProperty("result", out var type) && type.TryGetProperty("value", out var name) && name.ToString() == "function")
                    {
                        session = candidate;
                        break;
                    }
                }
                if (session is null) await Task.Delay(150);
            }
            if (session is null)
            {
                Log.Write("chrome: split view skipped, helper extension did not start");
                return false;
            }

            var res = await cdp.CallAsync("Runtime.evaluate",
                new { expression = $"{function}({JsonSerializer.Serialize(url)})", awaitPromise = true, returnByValue = true },
                TimeSpan.FromSeconds(15), session);
            var outcome = res is { } r && r.TryGetProperty("result", out var v) && v.TryGetProperty("value", out var s) ? s.ToString()
                : res is { } rr && rr.TryGetProperty("exceptionDetails", out var x) ? "error: " + x.ToString()[..Math.Min(300, x.ToString().Length)] : "error";
            Log.Write($"chrome: split view {outcome}");
            // a split made just now is half and half: the width the person chose last
            if (outcome.StartsWith("opened") || outcome == "skipped: already split") await SplitMemory.RestoreAsync();
            return !outcome.StartsWith("error");
        }
        catch (Exception e)
        {
            Log.Write($"chrome: split view failed: {e.Message}");
            return false;
        }
        finally
        {
            SetUpLock.Release();
        }
    }

    /// <summary>
    /// The helper extension's files, written on every launch (so an agent update updates them too): split view only (the desktop
    /// bot is a window of the agent, <see cref="DesktopBotWindow"/>). Returns the folder and the worker's file name.
    /// </summary>
    private static (string Dir, string Worker) WriteHelperExtension()
    {
        var dir = Path.Combine(AgentConfig.Folder, "chrome-helper");
        Directory.CreateDirectory(dir);
        // files of the earlier in-page bot (agent 0.4.0 - 0.4.5)
        foreach (var old in new[] { "bot-overlay.js", "bot-worker.js", "config.json" }) File.Delete(Path.Combine(dir, old));
        var code = """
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

            // Called when Chrome was running already: the split window with our site comes to the front; without one, a new
            // window opens in split view. The person's other windows and tabs stay as they are.
            async function beloteShow(url) {
              const split = (await chrome.tabs.query({})).filter(t => t.splitViewId !== undefined && t.splitViewId !== -1);
              const ours = split.find(t => (t.pendingUrl || t.url || '').startsWith(url));
              if (ours) {
                if (!split.some(t => t.active && t.splitViewId === ours.splitViewId)) await chrome.tabs.update(ours.id, { active: true });
                await chrome.windows.update(ours.windowId, { focused: true });
                return 'shown';
              }
              const w = await chrome.windows.create({ url, focused: true, state: 'maximized' });
              const [site] = await chrome.tabs.query({ windowId: w.id });
              await chrome.tabs.create({ splitWithTabId: site.id, index: site.index + 1, windowId: w.id });
              return 'opened in a new window';
            }
            """;
        // Chrome kept running an old sw.js although the file was rewritten (seen 2026-12-21: the split-only script of December 18
        // still ran under agent 0.4.4). A worker under a NEW name is always registered anew.
        var name = "sw-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(code)))[..12].ToLowerInvariant() + ".js";
        foreach (var old in Directory.GetFiles(dir, "sw*.js"))
            if (Path.GetFileName(old) != name) File.Delete(old);
        File.WriteAllText(Path.Combine(dir, name), code);
        var manifest = new JsonObject
        {
            ["manifest_version"] = 3,
            ["name"] = "Belote Agent",
            ["version"] = ExtensionVersion,
            ["description"] = "Opens the agent's Chrome in split view.",
            ["permissions"] = new JsonArray("tabs"),
            ["background"] = new JsonObject { ["service_worker"] = name },
        };
        File.WriteAllText(Path.Combine(dir, "manifest.json"), manifest.ToJsonString());
        return (dir, name);
    }

    /// <summary>The extension's version = the agent's (four numbers at most, as Chrome wants).</summary>
    private static string ExtensionVersion => typeof(ChromeLauncher).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.1";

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
