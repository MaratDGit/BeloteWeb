using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Reflection;

namespace Belote.Agent;

/// <summary>The tray icon and its right-click menu: open Chrome, version, update, exit. Updates itself every few hours.</summary>
public sealed class TrayApp : ApplicationContext
{
    public static readonly string Version = (Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0)).ToString(3);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);

    private readonly NotifyIcon _tray;
    private readonly AgentConfig? _config;
    private readonly SiteClient? _site;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly ToolStripMenuItem _versionItem;
    private readonly ToolStripMenuItem _updateItem;
    private readonly ToolStripMenuItem _siteItem;
    private readonly System.Windows.Forms.Timer _watch;
    private readonly HttpClient _chromeHttp = new() { Timeout = TimeSpan.FromMilliseconds(900) };
    private SiteStatus? _site0;
    private readonly LiveReader? _live;
    private readonly System.Windows.Forms.Timer _liveTimer;
    private readonly DesktopBot? _bot;
    private readonly DesktopBotWindow? _botWindow;
    private SplitWindow? _splitWindow;
    private bool _liveBusy;
    private bool _watching;
    private bool _busy;

    public TrayApp()
    {
        _config = AgentConfig.Load();
        _site = _config is null ? null : new SiteClient(_config);
        _live = _site is null ? null : new LiveReader(_site);
        // the menu, an update: tables that still wait for the site are kept for the next start
        Application.ApplicationExit += (_, _) => _live?.Save();

        _versionItem = new ToolStripMenuItem($"Версия {Version}");
        _versionItem.Click += (_, _) => Say($"Belote Agent, версия {Version}" + (_config is null ? "\nНет настроек: скачайте программу на сайте." : $"\nСайт: {_config.Server}"));
        _updateItem = new ToolStripMenuItem("Обновить");
        _updateItem.Click += async (_, _) => await CheckUpdateAsync(manual: true);
        var chrome = new ToolStripMenuItem("Открыть Chrome");
        chrome.Click += (_, _) =>
        {
            try
            {
                if (ChromeLauncher.Open(_config) is { } error) Say(error);
            }
            catch (Exception ex)
            {
                Say("Не удалось открыть Chrome: " + ex.Message);
            }
        };
        _siteItem = new ToolStripMenuItem("Сайт: Chrome не открыт агентом") { Enabled = false };
        // the desktop bot: a smiley above the agent's Chrome that comments the person's game (DesktopBotWindow)
        if (_site is not null)
        {
            _bot = new DesktopBot(_site);
            _botWindow = new DesktopBotWindow(_bot);
            // a changed table on the site = new lines, maybe: ask at once instead of waiting for the next second
            if (_live is not null) _live.Sent += _botWindow.PollNow;
        }
        var botItem = new ToolStripMenuItem("Бот-подсказчик") { Checked = _bot?.Settings.Enabled ?? false, Enabled = _bot is not null, CheckOnClick = true };
        botItem.CheckedChanged += (_, _) => _bot?.Update(s => s.Enabled = botItem.Checked);
        var placeItem = new ToolStripMenuItem("Расположение окон…") { Enabled = _bot is not null };
        placeItem.Click += (_, _) =>
        {
            if (_botWindow?.Arrange() == false)
                Say(_bot!.Settings.Enabled ? "Откройте Chrome через агента: окна бота показываются над ним." : "Сначала включите «Бот-подсказчик».");
        };
        var splitItem = new ToolStripMenuItem("Ширина сторон Chrome…");
        splitItem.Click += (_, _) =>
        {
            if (_splitWindow is null || _splitWindow.IsDisposed) _splitWindow = new SplitWindow();
            _splitWindow.Show();
            _splitWindow.Activate();
        };
        var exit = new ToolStripMenuItem("Выход");
        exit.Click += (_, _) =>
        {
            _tray!.Visible = false;
            Application.Exit();
        };

        var menu = new ContextMenuStrip();
        menu.Items.AddRange([chrome, splitItem, botItem, placeItem, _siteItem, _versionItem, _updateItem, new ToolStripSeparator(), exit]);

        _tray = new NotifyIcon { Icon = MakeIcon(), Text = $"Belote Agent {Version}", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => chrome.PerformClick();

        _timer = new System.Windows.Forms.Timer { Interval = (int)CheckEvery.TotalMilliseconds };
        _timer.Tick += async (_, _) => await CheckUpdateAsync(manual: false);
        _timer.Start();

        // Every 2 s: which known site is open in the Chrome this agent started?
        _watch = new System.Windows.Forms.Timer { Interval = 2000 };
        _watch.Tick += async (_, _) => await WatchChromeAsync();
        _watch.Start();

        // The game table: read four times a second while a game frame is open (sent only when it changed, or every 4 s).
        _liveTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _liveTimer.Tick += async (_, _) =>
        {
            if (_live is null || _liveBusy) return;
            if (_site0 is not { GameOpen: true })
            {
                _live.Idle();
                return;
            }
            _liveBusy = true;
            try { await _live.TickAsync(); }
            catch (Exception ex) { Log.Write("live tick: " + ex.GetType().Name); }
            finally { _liveBusy = false; }
        };
        _liveTimer.Start();

        if (_config is null) Say("Нет настроек. Скачайте программу на сайте: Настройки → Агент.");
        else _ = StartupAsync();
    }

    private async Task StartupAsync()
    {
        ChromeLauncher.RefreshExtension(_config!);
        // a test run opens its own Chrome at once (no tray click needed)
        if (AgentConfig.TestRun) ChromeLauncher.Open(_config);
        await Task.Delay(3000);
        await CheckUpdateAsync(manual: false);
    }

    /// <summary>Reads Chrome's tab list over the debugging port and tells the person when a known site (Totogaming) shows up.</summary>
    private async Task WatchChromeAsync()
    {
        if (_watching) return;
        _watching = true;
        try
        {
            SiteStatus? now = null;
            var chromeUp = false;
            try
            {
                var json = await _chromeHttp.GetStringAsync($"http://127.0.0.1:{ChromeLauncher.DebugPort}/json");
                chromeUp = true;
                now = SiteDetect.Detect(json);
            }
            catch { /* Chrome of the agent is not running */ }

            if (chromeUp) await SplitMemory.WatchAsync();

            if (now == _site0) return;
            var before = _site0;
            _site0 = now;
            _siteItem.Text = now is null ? (chromeUp ? "Сайт: известный сайт не открыт" : "Сайт: Chrome не открыт агентом") : now.Text;
            _tray.Text = now is null ? $"Belote Agent {Version}" : $"Belote Agent: {now.Text}"[..Math.Min(63, $"Belote Agent: {now.Text}".Length)];
            Log.Write(now is null ? "site: none" : $"site: {now.Text}");
            if (now is not null && (before is null || before.Site != now.Site || before.GameOpen != now.GameOpen)) Say(now.Text);
        }
        finally
        {
            _watching = false;
        }
    }

    private void Say(string text) => _tray.ShowBalloonTip(5000, "Belote Agent", text, ToolTipIcon.Info);

    /// <summary>Asks the site for the latest build; a newer one is downloaded and swapped in, then the agent restarts.</summary>
    private async Task CheckUpdateAsync(bool manual)
    {
        if (_site is null)
        {
            if (manual) Say("Нет настроек: скачайте программу на сайте.");
            return;
        }
        if (_busy) return;
        _busy = true;
        _updateItem.Enabled = false;
        try
        {
            _ = _site.PingAsync(Version).ContinueWith(_ => { }); // tells the site this computer is alive
            var latest = await _site.LatestAsync();
            if (latest is null || !System.Version.TryParse(latest.Version, out var v) || !System.Version.TryParse(Version, out var mine) || v <= mine)
            {
                if (manual) Say($"Установлена последняя версия ({Version}).");
                return;
            }
            // a restart would lose the tables that still wait for the site: they go first, the update comes at the next check
            if (!manual && _live is { Waiting: > 1 }) return;
            Say($"Обновление до версии {latest.Version}…");
            var exe = Environment.ProcessPath!;
            var next = exe + ".new";
            await _site.DownloadExeAsync(latest, next);
            ApplyAndRestart(exe, next);
        }
        catch (Exception ex)
        {
            if (manual) Say("Не удалось обновить: " + ex.Message);
        }
        finally
        {
            _busy = false;
            _updateItem.Enabled = true;
        }
    }

    /// <summary>Windows cannot replace a running exe: a tiny script waits for this process to end, swaps the file and starts it again.</summary>
    private void ApplyAndRestart(string exe, string next)
    {
        var cmd = $"/c timeout /t 2 /nobreak >nul & move /y \"{next}\" \"{exe}\" >nul & start \"\" \"{exe}\"";
        Process.Start(new ProcessStartInfo("cmd.exe", cmd) { CreateNoWindow = true, UseShellExecute = false });
        _tray.Visible = false;
        Application.Exit();
    }

    /// <summary>A small card-shaped icon drawn in code (no resource file).</summary>
    private static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = new GraphicsPath();
            path.AddArc(5, 1, 8, 8, 180, 90);
            path.AddArc(19, 1, 8, 8, 270, 90);
            path.AddArc(19, 23, 8, 8, 0, 90);
            path.AddArc(5, 23, 8, 8, 90, 90);
            path.CloseFigure();
            g.FillPath(Brushes.White, path);
            using var pen = new Pen(Color.FromArgb(20, 90, 60), 2);
            g.DrawPath(pen, path);
            using var font = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel);
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("♠", font, Brushes.Black, new RectangleF(5, 3, 22, 26), fmt);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
