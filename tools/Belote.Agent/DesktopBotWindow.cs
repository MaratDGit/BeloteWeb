using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Belote.Agent;

/// <summary>
/// The desktop bot: a yellow smiley (the bottom player's bot of the site, drawn here from the same SVG) in a window of its own just
/// above the agent's Chrome. It shows only while that Chrome has a window on the screen, stays inside that window (dragged by the
/// face, its place kept as fractions of the window), stays on top of the screen (always-on-top), never takes the focus. Under the face: icon buttons for the text, the voice, the
/// cards (<see cref="CardsWindow"/>) and making it small (a click on the small face opens it again). A layered window: per-pixel transparency, clicks pass where nothing is drawn.
/// </summary>
public sealed class DesktopBotWindow : Form
{
    private readonly DesktopBot _bot;
    private readonly System.Windows.Forms.Timer _frame;
    private readonly System.Windows.Forms.Timer _track;
    private readonly System.Windows.Forms.Timer _poll;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(2) };

    private int _chromePid;
    private IntPtr _chrome;
    private Rectangle _chromeRect;
    private bool _finding;
    private bool _shown;
    private bool _chromeActive;
    // Windows tells at once when another window becomes active or a window of Chrome moves (the timer is the fallback)
    private readonly WinEventProc _onEvent;
    private IntPtr _fgHook, _moveHook;

    /// <summary>the face's top-left on the screen</summary>
    private Point _face;
    private bool _bubbleLeft;
    private Rectangle _faceBox, _textBtn, _voiceBtn, _cardsBtn, _smallBtn;
    /// <summary>the arrows beside the face that change the hint's card; empty = not shown</summary>
    private Rectangle _prevBtn, _nextBtn;
    private Rectangle _doneBtn, _resetBtn, _cancelBtn;
    private readonly CardsWindow _cards;
    private readonly HintWindow _hint;

    /// <summary>The places being chosen (<see cref="Arrange"/>): nothing is saved before the person confirms.</summary>
    private sealed class Draft
    {
        public double X, Y;
        public WindowOffset? Hint, Cards;
        public bool WasSmall;
    }

    private Draft? _draft;
    private const string ArrangeText = "Здесь будет подсказка.\nПеретащите меня, карты и бота.\n✓ сохранить   ✕ отмена\n↻ вернуть к боту";
    private Point? _dragFrom;
    private Point _dragFace;
    private bool _dragged;
    private string? _lastKey;
    private long _lineAt;
    private string _lastMood = "";
    private long _moodAt;

    private float S => DeviceDpi / 96f;
    private int FaceW => (int)(64 * S * (_bot.Settings.Collapsed ? 0.62f : 1f));
    private int FaceH => (int)(80 * S * (_bot.Settings.Collapsed ? 0.62f : 1f));
    private int BodyH => _bot.Settings.Collapsed ? FaceH : FaceH + (int)(30 * S);
    private int BodyW => _bot.Settings.Collapsed ? FaceW : Math.Max(FaceW, (int)(112 * S));

    /// <summary>the face and the buttons on the screen</summary>
    private Rectangle Body => new(_face, new Size(BodyW, BodyH));

    public DesktopBotWindow(DesktopBot bot)
    {
        _bot = bot;
        _cards = new CardsWindow(bot.Site, this);
        _hint = new HintWindow(this);
        _cards.CameUp += () => Stack(_chromeActive, false);
        _hint.CameUp += () => Stack(_chromeActive, false);
        _cards.Dragged += r => { if (_draft is { } d) { d.Cards = WindowOffset.Of(r, Body, S); Render(); } };
        _hint.Dragged += r => { if (_draft is { } d) { d.Hint = WindowOffset.Of(r, Body, S); Render(); } };
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "Belote bot";
        _bot.Changed += () =>
        {
            if (_bot.LineKey != _lastKey)
            {
                _lastKey = _bot.LineKey;
                _lineAt = _clock.ElapsedMilliseconds;
            }
            if (_bot.Mood != _lastMood)
            {
                _lastMood = _bot.Mood;
                _moodAt = _clock.ElapsedMilliseconds;
            }
        };
        _frame = new System.Windows.Forms.Timer { Interval = 40 };
        _frame.Tick += (_, _) => { if (_shown) Render(); };
        _track = new System.Windows.Forms.Timer { Interval = 250 };
        _track.Tick += async (_, _) => await TrackChromeAsync();
        _poll = new System.Windows.Forms.Timer { Interval = 1000 };
        _poll.Tick += async (_, _) => { if (!_shown) return; _cards.Poll(); await _bot.PollAsync(); };
        _onEvent = (_, ev, hwnd, idObject, _, _, _) =>
        {
            if (ev == EVENT_OBJECT_LOCATIONCHANGE && (idObject != 0 || hwnd != _chrome)) return;
            _ = TrackChromeAsync();
        };
        _fgHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _onEvent, 0, 0, WINEVENT_OUTOFCONTEXT);
        _frame.Start();
        _track.Start();
        _poll.Start();
    }

    /// <summary>Asks the site for the hands now (the agent just sent a changed table), while the bot is shown.</summary>
    public void PollNow()
    {
        if (!_shown) return;
        _cards.Poll();
        _ = _bot.PollAsync();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            return cp;
        }
    }

    // ---- where Chrome is

    /// <summary>Follows the agent's Chrome: shows the bot over its window, keeps it inside, and above Chrome while Chrome is active.</summary>
    private async Task TrackChromeAsync()
    {
        if (!_bot.Settings.Enabled)
        {
            EndArrange(save: false);
            Hide2();
            return;
        }
        if (_chromePid == 0 || !Alive(_chromePid))
        {
            _chromePid = 0;
            Hide2();
            if (!_finding)
            {
                _chromePid = await FindChromePidAsync();
                if (_chromePid != 0)
                {
                    Log.Write($"bot: the agent's Chrome is process {_chromePid}");
                    if (_moveHook != IntPtr.Zero) UnhookWinEvent(_moveHook);
                    _moveHook = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _onEvent, (uint)_chromePid, 0, WINEVENT_OUTOFCONTEXT);
                }
            }
            return;
        }
        var fg = GetForegroundWindow();
        _ = GetWindowThreadProcessId(fg, out var fgPid);
        var chromeActive = fgPid == _chromePid && IsMainChromeWindow(fg);
        if (chromeActive) _chrome = fg;
        if (_chrome == IntPtr.Zero || !IsWindow(_chrome) || !IsWindowVisible(_chrome) || IsIconic(_chrome)) _chrome = BestChromeWindow();
        if (_chrome == IntPtr.Zero)
        {
            Hide2();
            return;
        }
        GetWindowRect(_chrome, out var r);
        var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        if (rect != _chromeRect || !_shown)
        {
            _chromeRect = rect;
            PlaceFromSettings();
        }
        if (!_shown)
        {
            Log.Write($"bot: shown over Chrome window {_chromeRect}");
            _shown = true;
            Render();
            ShowWindow(Handle, SW_SHOWNOACTIVATE);
        }
        Stack(chromeActive, fgPid == Environment.ProcessId);
    }

    /// <summary>
    /// Where the bot is in the order of windows. While the agent's Chrome is the active window: on top of the screen (a click on
    /// Chrome must never cover it; put on top again at every check, since another always-on-top window may come above it).
    /// Otherwise: just above the agent's Chrome, like a part of it, so another program (the person's own browser, ...) that covers
    /// Chrome covers the bot too (agent 0.4.9; 0.4.7 - 0.4.8 stayed on top of everything). The agent's own windows (tray menu)
    /// change nothing.
    /// </summary>
    private void Stack(bool chromeActive, bool ownActive)
    {
        _chromeActive = chromeActive;
        if (chromeActive)
        {
            Order(HWND_TOPMOST);
            return;
        }
        if (ownActive) return;
        var above = Above(_chrome);
        // already right above Chrome, in order
        if (above == Handle && !OnTop(Handle) && InOrder(out _)) return;
        while (above != IntPtr.Zero && (above == Handle || above == _cards.Handle || above == _hint.Handle)) above = Above(above);
        // "after" a window = just below it; after the window above Chrome = just above Chrome. Chrome at the top of the normal
        // windows (only always-on-top ones above it): the top of the normal windows, which also takes the always-on-top away.
        var after = above == IntPtr.Zero || OnTop(above) ? HWND_NOTOPMOST : above;
        Order(after);
    }

    private static bool OnTop(IntPtr handle) => (GetWindowLong(handle, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;

    /// <summary>
    /// The bot's windows one above another: the bot, the cards, the hint, so the cards never cover the hint, wherever the person put
    /// them. All three go to the same spot (just below <paramref name="after"/>, or the top of a layer) from the lowest up, in one
    /// step. (Putting one "after" the other does not do: below the last always-on-top window Windows takes that layer away.)
    /// </summary>
    private void Order(IntPtr after)
    {
        // (WinForms gives the three one hidden owner: without NOOWNERZORDER moving one moves the others)
        const uint flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER;
        if (after == HWND_TOPMOST && OnTop(Handle) && InOrder(out var highest) && Above(highest) == IntPtr.Zero) return;
        var batch = BeginDeferWindowPos(3);
        foreach (var h in new[] { Handle, _cards.Handle, _hint.Handle })
            if (batch != IntPtr.Zero) batch = DeferWindowPos(batch, h, after, 0, 0, 0, 0, flags);
        if (batch != IntPtr.Zero) EndDeferWindowPos(batch);
    }

    /// <summary>The shown ones of the three stand right one above another; <paramref name="highest"/> = the uppermost of them.</summary>
    private bool InOrder(out IntPtr highest)
    {
        highest = Handle;
        foreach (var h in new[] { _cards.Handle, _hint.Handle })
        {
            if (!IsWindowVisible(h)) continue;
            if (Above(highest) != h) return false;
            highest = h;
        }
        return true;
    }

    /// <summary>The next window on the screen above this one (hidden ones, of which Windows keeps many, do not count).</summary>
    private static IntPtr Above(IntPtr window)
    {
        do window = GetWindow(window, GW_HWNDPREV);
        while (window != IntPtr.Zero && !IsWindowVisible(window));
        return window;
    }

    /// <summary>Puts a window about to be shown on top of the screen, or not, as <paramref name="like"/> is.</summary>
    internal static void SameLayer(IntPtr handle, IntPtr like) =>
        SetWindowPos(handle, OnTop(like) ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);

    private void Hide2()
    {
        if (!_shown) return;
        _shown = false;
        ShowWindow(Handle, SW_HIDE);
        _cards.HideNow();
        _hint.HideNow();
    }

    private static bool Alive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The browser process of the agent's Chrome, asked over its debugging port (the person's own Chrome has none).</summary>
    private async Task<int> FindChromePidAsync()
    {
        _finding = true;
        try
        {
            using var doc = JsonDocument.Parse(await _http.GetStringAsync($"http://127.0.0.1:{ChromeLauncher.DebugPort}/json/version"));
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
        finally
        {
            _finding = false;
        }
    }

    private bool IsMainChromeWindow(IntPtr h)
    {
        if (!IsWindowVisible(h) || IsIconic(h) || GetWindowTextLength(h) == 0) return false;
        var cls = new System.Text.StringBuilder(64);
        GetClassName(h, cls, cls.Capacity);
        if (cls.ToString() != "Chrome_WidgetWin_1") return false;
        GetWindowRect(h, out var r);
        return r.Right - r.Left > 300 && r.Bottom - r.Top > 200;
    }

    /// <summary>The largest visible main window of the agent's Chrome.</summary>
    private IntPtr BestChromeWindow()
    {
        IntPtr best = IntPtr.Zero;
        long area = 0;
        EnumWindows((h, lp) =>
        {
            _ = GetWindowThreadProcessId(h, out var pid);
            if (pid != _chromePid || !IsMainChromeWindow(h)) return true;
            GetWindowRect(h, out var r);
            long a = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
            if (a > area)
            {
                area = a;
                best = h;
            }
            return true;
        }, IntPtr.Zero);
        return best;
    }

    // ---- place

    private void PlaceFromSettings()
    {
        var roomX = Math.Max(0, _chromeRect.Width - BodyW);
        var roomY = Math.Max(0, _chromeRect.Height - BodyH);
        _face = new Point(_chromeRect.Left + (int)(Math.Clamp(_draft?.X ?? _bot.Settings.X, 0, 1) * roomX), _chromeRect.Top + (int)(Math.Clamp(_draft?.Y ?? _bot.Settings.Y, 0, 1) * roomY));
    }

    private Point Clamp(Point p) => new(
        Math.Clamp(p.X, _chromeRect.Left, Math.Max(_chromeRect.Left, _chromeRect.Right - BodyW)),
        Math.Clamp(p.Y, _chromeRect.Top, Math.Max(_chromeRect.Top, _chromeRect.Bottom - BodyH)));

    private void SavePlace()
    {
        var roomX = Math.Max(1, _chromeRect.Width - BodyW);
        var roomY = Math.Max(1, _chromeRect.Height - BodyH);
        var x = Math.Clamp((_face.X - _chromeRect.Left) / (double)roomX, 0, 1);
        var y = Math.Clamp((_face.Y - _chromeRect.Top) / (double)roomY, 0, 1);
        if (_draft is { } d) (d.X, d.Y) = (x, y);
        else _bot.Update(s => (s.X, s.Y) = (x, y));
    }

    /// <summary>
    /// The person arranges the windows (tray menu): the hint, the cards and the bot are dragged with the mouse, the buttons under
    /// the face save, put the windows back beside the bot, or cancel. False: the bot is not on the screen now.
    /// </summary>
    public bool Arrange()
    {
        if (!_shown) return false;
        if (_draft is not null) return true;
        var small = _bot.Settings.Collapsed;
        if (small) SetSmall(false);
        FromOldPlaces();
        var s = _bot.Settings;
        _draft = new Draft { X = s.X, Y = s.Y, Hint = s.HintOffset, Cards = s.CardsOffset, WasSmall = small };
        Render();
        return true;
    }

    /// <summary>The places agent 0.6.1 saved (in Chrome's window) become distances from the bot, with the sizes the person saw then.</summary>
    private void FromOldPlaces()
    {
        var s = _bot.Settings;
        if ((s.HintPlace is null && s.CardsPlace is null) || s.Collapsed || _dragFrom is not null) return;
        WindowOffset? Offset(WindowPlace? p, Size size) => p is null ? null : WindowOffset.Of(new Rectangle(p.At(_chromeRect, size), size), Body, S);
        var hint = s.HintOffset ?? Offset(s.HintPlace, HintWindow.WindowSize(ArrangeText, S));
        var cards = s.CardsOffset ?? Offset(s.CardsPlace, CardsWindow.ExampleSize(S));
        _bot.Update(x => (x.HintOffset, x.CardsOffset, x.HintPlace, x.CardsPlace) = (hint, cards, null, null));
    }

    private void EndArrange(bool save)
    {
        if (_draft is not { } d) return;
        _draft = null;
        if (save) _bot.Update(s => (s.X, s.Y, s.HintOffset, s.CardsOffset) = (d.X, d.Y, d.Hint, d.Cards));
        PlaceFromSettings();
        if (d.WasSmall) SetSmall(true);
        Render();
    }

    // ---- mouse

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (_faceBox.Contains(e.Location))
        {
            _dragFrom = PointToScreen(e.Location);
            _dragFace = _face;
            _dragged = false;
            Capture = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragFrom is not { } from) return;
        var now = PointToScreen(e.Location);
        if (!_dragged && Math.Abs(now.X - from.X) + Math.Abs(now.Y - from.Y) < 4) return;
        _dragged = true;
        _face = Clamp(new Point(_dragFace.X + now.X - from.X, _dragFace.Y + now.Y - from.Y));
        Render();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (_dragFrom is not null)
        {
            _dragFrom = null;
            Capture = false;
            if (_dragged) SavePlace();
            else if (_bot.Settings.Collapsed) SetSmall(false);
            return;
        }
        if (_bot.Settings.Collapsed) return;
        if (_draft is { } d)
        {
            if (_doneBtn.Contains(e.Location)) EndArrange(save: true);
            else if (_cancelBtn.Contains(e.Location)) EndArrange(save: false);
            else if (_resetBtn.Contains(e.Location))
            {
                (d.Hint, d.Cards) = (null, null);
                Render();
            }
            return;
        }
        if (_prevBtn.Contains(e.Location)) _bot.ChangeHint(-1);
        else if (_nextBtn.Contains(e.Location)) _bot.ChangeHint(1);
        else if (_textBtn.Contains(e.Location)) _bot.Update(s => s.Text = !s.Text);
        else if (_voiceBtn.Contains(e.Location)) _bot.SetVoice(!_bot.Settings.Voice);
        else if (_cardsBtn.Contains(e.Location)) _bot.Update(s => s.Cards = !s.Cards);
        else if (_smallBtn.Contains(e.Location)) SetSmall(true);
        Render();
    }

    private void SetSmall(bool small)
    {
        // the face keeps its centre
        var (w, h) = (BodyW, FaceH);
        _bot.Update(s => s.Collapsed = small);
        _face = Clamp(new Point(_face.X + (w - BodyW) / 2, _face.Y + (h - FaceH) / 2));
        SavePlace();
        Render();
    }

    // ---- drawing

    private static readonly Font? Icons = Pick("Segoe Fluent Icons", "Segoe MDL2 Assets");

    private static Font? Pick(params string[] names)
    {
        using var installed = new InstalledFontCollection();
        foreach (var n in names)
            if (installed.Families.Any(f => f.Name == n)) return new Font(n, 10f, GraphicsUnit.Point);
        return null;
    }

    /// <summary>Draws the bot into a transparent bitmap and puts it on the screen (UpdateLayeredWindow); the hint and the cards follow.</summary>
    private void Render()
    {
        if (_chromeRect.IsEmpty) return;
        FromOldPlaces();
        var small = _bot.Settings.Collapsed;
        var arranging = _draft is not null;
        var hintPlace = _draft is { } d ? d.Hint : _bot.Settings.HintOffset;
        var cardsPlace = _draft is { } d2 ? d2.Cards : _bot.Settings.CardsOffset;
        var text = arranging ? ArrangeText : _bot.Settings.Text && !small ? _bot.LineText : null;
        // the bubble is a part of the bot's picture, unless it has a place of its own
        var attached = !arranging && hintPlace is null;
        // the bubble goes to the side of the Chrome window with more room
        _bubbleLeft = _face.X + BodyW / 2 > _chromeRect.Left + _chromeRect.Width / 2;
        var alpha = arranging || _bot.Speaking ? 255 : _bot.Sleepy ? 200 : 235;
        using var bmp = Draw(attached ? text : null, alpha, out var at);
        // the mouse handlers work in window coordinates
        Push(Handle, bmp, at);
        if (!_shown) return;
        var beside = Point.Empty;
        if (!attached && text is not null)
            beside = new Point(_bubbleLeft ? _face.X - (int)(10 * S) - HintWindow.Measure(text, S).Width : _face.X + BodyW + (int)(10 * S), _face.Y + (int)(14 * S));
        var hint = _hint.Follow(attached ? null : text, hintPlace, beside, Body, _chromeRect, S, alpha, arranging);
        // the cards stand clear of the whole picture (face, buttons, the bubble beside them) and of a hint elsewhere
        var picture = new Rectangle(at, bmp.Size);
        if (hintPlace is null && !hint.IsEmpty) picture = Rectangle.Union(picture, hint);
        _cards.Follow(arranging || (_bot.Settings.Cards && !small), picture, Body,
            hintPlace is null ? Rectangle.Empty : hint, _chromeRect, S, cardsPlace, arranging);
    }

    private Bitmap Draw(string? text, int alpha, out Point at)
    {
        var s = S;
        var small = _bot.Settings.Collapsed;
        var bubble = text is null ? Size.Empty : HintWindow.Measure(text, s);
        var gap = (int)(10 * s);
        var w = BodyW + (text is null ? 0 : gap + bubble.Width) + (int)(8 * s);
        var h = Math.Max(BodyH, bubble.Height + (int)(20 * s)) + (int)(16 * s);
        var bodyX = text is not null && _bubbleLeft ? bubble.Width + gap : 0;
        var bodyY = (int)(8 * s);
        at = new Point(_face.X - bodyX, _face.Y - bodyY);

        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            var t = _clock.ElapsedMilliseconds;
            var face = new Rectangle(bodyX + (BodyW - FaceW) / 2, bodyY, FaceW, FaceH);
            _faceBox = face;
            DrawFace(g, face, t);
            (_prevBtn, _nextBtn) = (Rectangle.Empty, Rectangle.Empty);
            if (!small && _draft is null && _bot.CanChangeHint && (_bot.Settings.Text || _bot.Settings.Voice))
            {
                // in the free room at both sides of the face
                var side = (int)(22 * s);
                var y = face.Y + (face.Height - side) / 2;
                (_prevBtn, _nextBtn) = (new Rectangle(bodyX, y, side, side), new Rectangle(bodyX + BodyW - side, y, side, side));
                Button(g, _prevBtn, "\uE76B", true, strike: false);
                Button(g, _nextBtn, "\uE76C", true, strike: false);
            }
            if (!small)
            {
                var r = (int)(13 * s);
                var cy = face.Bottom + (int)(4 * s) + r;
                var cx = bodyX + BodyW / 2;
                var step = 2 * r + (int)(2 * s);
                Rectangle Place(int i, int of) => new(cx - of * step / 2 + (int)s + i * step, cy - r, 2 * r, 2 * r);
                if (_draft is not null)
                {
                    (_doneBtn, _resetBtn, _cancelBtn) = (Place(0, 3), Place(1, 3), Place(2, 3));
                    Button(g, _doneBtn, "\uE73E", true, strike: false);
                    Button(g, _resetBtn, "\uE72C", false, strike: false);
                    Button(g, _cancelBtn, "\uE711", false, strike: false);
                }
                else
                {
                    (_textBtn, _voiceBtn, _cardsBtn, _smallBtn) = (Place(0, 4), Place(1, 4), Place(2, 4), Place(3, 4));
                    Button(g, _textBtn, "\uE8BD", _bot.Settings.Text, strike: !_bot.Settings.Text);
                    Button(g, _voiceBtn, _bot.Settings.Voice ? "\uE767" : "\uE74F", _bot.Settings.Voice, strike: false);
                    Button(g, _cardsBtn, "", _bot.Settings.Cards, strike: false);
                    CardsIcon(g, _cardsBtn, _bot.Settings.Cards);
                    Button(g, _smallBtn, "\uE921", false, strike: false);
                }
            }
            if (text is not null)
                HintWindow.DrawBubble(g, new Rectangle(new Point(_bubbleLeft ? 0 : bodyX + BodyW + gap, bodyY + (int)(14 * s)), bubble), text, s, alpha, tailRight: _bubbleLeft);
        }
        return bmp;
    }

    /// <summary>Two playing cards, fanned (the icon fonts have none).</summary>
    private void CardsIcon(Graphics g, Rectangle r, bool on)
    {
        using var ink = new Pen(Color.FromArgb(on ? 230 : 150, 0x33, 0x33, 0x33), 1.3f * S);
        using var back = new SolidBrush(Color.FromArgb(0xff, 0xfd, 0xf3));
        foreach (var (angle, dx) in new[] { (-14f, -2.2f), (12f, 2.2f) })
        {
            var state = g.Save();
            g.TranslateTransform(r.X + r.Width / 2f + dx * S, r.Y + r.Height / 2f);
            g.RotateTransform(angle);
            using var card = Round(new Rectangle((int)(-3.5f * S), (int)(-5.5f * S), (int)(7 * S), (int)(11 * S)), Math.Max(1, (int)(1.5f * S)));
            g.FillPath(back, card);
            g.DrawPath(ink, card);
            g.Restore(state);
        }
    }

    private void Button(Graphics g, Rectangle r, string glyph, bool on, bool strike)
    {
        var s = S;
        using var back = new SolidBrush(Color.FromArgb(235, 0xff, 0xfd, 0xf3));
        using var shadow = new SolidBrush(Color.FromArgb(50, 0, 0, 0));
        g.FillEllipse(shadow, r.X, r.Y + 1.5f * s, r.Width, r.Height);
        g.FillEllipse(back, r);
        using var border = new Pen(on ? Color.FromArgb(200, 0x3c, 0xb3, 0x71) : Color.FromArgb(60, 0, 0, 0), 1.2f * s);
        g.DrawEllipse(border, r);
        using var ink = new SolidBrush(Color.FromArgb(on ? 230 : 150, 0x33, 0x33, 0x33));
        if (Icons is not null)
        {
            using var f = new Font(Icons.FontFamily, 9.5f, GraphicsUnit.Point);
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(glyph, f, ink, new RectangleF(r.X, r.Y + 0.5f * s, r.Width, r.Height), fmt);
        }
        if (strike)
        {
            using var p = new Pen(Color.FromArgb(200, 0xb0, 0x30, 0x30), 1.8f * s);
            g.DrawLine(p, r.Left + r.Width * 0.25f, r.Top + r.Height * 0.25f, r.Right - r.Width * 0.25f, r.Bottom - r.Height * 0.25f);
        }
    }

    internal static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        var d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>
    /// The face of SunFace (src/Belote.Web/src/LiveBot.tsx, viewBox 0 0 64 72, drawn 8 units lower): head, antenna with a bulb, ears,
    /// cheeks, eyes looking up at the table, brows and mouth by mood; it floats, blinks, hops when happy and moves its mouth while it talks.
    /// </summary>
    private void DrawFace(Graphics g, Rectangle box, long t)
    {
        var mood = _bot.Sleepy && !_bot.Speaking ? "idle" : _bot.Mood;
        var talking = _bot.Speaking;
        var state = g.Save();
        var k = box.Width / 64f;
        // float (idle slower), a hop when happy, a droop when sad
        var period = mood == "idle" ? 5000.0 : 3200.0;
        var dy = (float)(Math.Sin(t / period * 2 * Math.PI) * 2.5);
        var since = t - _moodAt;
        if (mood == "happy" && since < 1100) dy -= (float)(Math.Abs(Math.Sin(since / 550.0 * Math.PI)) * 10);
        if (mood == "sad") dy += (float)Math.Min(4, since / 150.0);
        g.TranslateTransform(box.X, box.Y + dy * k);
        g.ScaleTransform(k, k);
        g.TranslateTransform(0, 8);

        // soft shadow
        using (var sh = new SolidBrush(Color.FromArgb(45, 0, 0, 0))) g.FillEllipse(sh, 7, 10, 50, 50);
        using (var p = new Pen(Color.FromArgb(0x8a, 0x6d, 0x00), 2)) g.DrawLine(p, 32, 6, 32, -2);
        var glow = talking ? 0.5 + 0.5 * Math.Sin(t / 450.0 * 2 * Math.PI) : 0.5 + 0.5 * Math.Sin(t / 1600.0 * 2 * Math.PI);
        var bulb = talking ? Color.FromArgb(0x5d, 0xff, 0x9c) : Color.FromArgb(0xff, 0x5d, 0x6c);
        using (var b = new SolidBrush(Color.FromArgb((int)(90 + 165 * glow), bulb))) g.FillEllipse(b, 32 - 3.4f, -3 - 3.4f, 6.8f, 6.8f);
        using (var ear = new SolidBrush(Color.FromArgb(0xc9, 0x8f, 0x00)))
        {
            g.FillRectangle(ear, 2, 26, 5, 11);
            g.FillRectangle(ear, 57, 26, 5, 11);
        }
        using (var head = new GraphicsPath())
        {
            head.AddEllipse(6, 6, 52, 52);
            using var grad = new PathGradientBrush(head)
            {
                CenterPoint = new PointF(6 + 52 * 0.4f, 6 + 52 * 0.35f),
                CenterColor = Color.FromArgb(0xff, 0xf3, 0xa8),
                SurroundColors = [Color.FromArgb(0xe8, 0xa3, 0x00)],
            };
            grad.InterpolationColors = new ColorBlend
            {
                Colors = [Color.FromArgb(0xe8, 0xa3, 0x00), Color.FromArgb(0xff, 0xd4, 0x3b), Color.FromArgb(0xff, 0xf3, 0xa8)],
                Positions = [0f, 0.45f, 1f],
            };
            g.FillPath(grad, head);
            using var edge = new Pen(Color.FromArgb(0xb0, 0x7d, 0x00), 1.5f);
            g.DrawPath(edge, head);
        }
        using (var cheek = new SolidBrush(Color.FromArgb(115, 0xff, 0x8a, 0x65)))
        {
            g.FillEllipse(cheek, 14, 35, 8, 8);
            g.FillEllipse(cheek, 42, 35, 8, 8);
        }
        // eyes: a blink every 4.6 s
        var blink = (t % 4600) > 4370 && (t % 4600) < 4510;
        var ry = (mood == "surprised" ? 7f : 6f) * (blink ? 0.12f : 1f);
        if (mood == "idle")
        {
            using var lid = new Pen(Color.FromArgb(0xb0, 0x7d, 0x00), 5) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(lid, 17, 26, 29, 26);
            g.DrawLine(lid, 35, 26, 47, 26);
        }
        else
        {
            using var white = new SolidBrush(Color.White);
            g.FillEllipse(white, 23 - 5.5f, 27 - ry, 11, ry * 2);
            g.FillEllipse(white, 41 - 5.5f, 27 - ry, 11, ry * 2);
            if (!blink)
            {
                var (px, py) = mood == "thinking" ? (2.5f, -2.5f) : (0f, -2f);
                using var pupil = new SolidBrush(Color.FromArgb(0x22, 0x22, 0x22));
                g.FillEllipse(pupil, 23 + px - 2.8f, 27 + py - 2.8f, 5.6f, 5.6f);
                g.FillEllipse(pupil, 41 + px - 2.8f, 27 + py - 2.8f, 5.6f, 5.6f);
                g.FillEllipse(white, 24 + px - 0.9f, 26 + py - 0.9f, 1.8f, 1.8f);
                g.FillEllipse(white, 42 + px - 0.9f, 26 + py - 0.9f, 1.8f, 1.8f);
            }
        }
        using (var brow = new Pen(Color.FromArgb(0x6b, 0x4f, 0x00), 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            if (mood == "sad")
            {
                g.DrawLine(brow, 17, 19, 28, 21);
                g.DrawLine(brow, 47, 19, 36, 21);
            }
            if (mood == "confused")
            {
                g.DrawLine(brow, 17, 18, 28, 20);
                g.DrawLine(brow, 36, 17, 47, 15);
            }
        }
        DrawMouth(g, mood, talking, t);
        if (_bot.Offline)
        {
            using var red = new SolidBrush(Color.FromArgb(0xe5, 0x48, 0x4d));
            using var rim = new Pen(Color.White, 2);
            g.FillEllipse(red, 50, -2, 10, 10);
            g.DrawEllipse(rim, 50, -2, 10, 10);
        }
        g.Restore(state);
    }

    private static void DrawMouth(Graphics g, string mood, bool talking, long t)
    {
        var color = Color.FromArgb(0x6b, 0x2b, 0x1a);
        using var fill = new SolidBrush(color);
        using var line = new Pen(color, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        // while talking the mouth opens and closes (0.3 - 1.25 of its height, 0.2 s each way)
        var chat = talking ? 0.3f + 0.95f * (float)(0.5 + 0.5 * Math.Sin(t / 200.0 * Math.PI)) : 1f;
        switch (mood)
        {
            case "happy":
            {
                using var p = new GraphicsPath();
                p.AddBeziers(Q(22, 40, 32, 51, 42, 40));
                p.AddBeziers(Q(42, 40, 32, 45, 22, 40));
                p.CloseFigure();
                var st = g.Save();
                g.TranslateTransform(32, 43);
                g.ScaleTransform(1, talking ? chat : 1);
                g.TranslateTransform(-32, -43);
                g.FillPath(fill, p);
                g.Restore(st);
                break;
            }
            case "sad":
                g.DrawBeziers(line, Q(23, 46, 32, 38, 41, 46));
                break;
            case "surprised":
                g.FillEllipse(fill, 32 - 4.5f, 43 - 5.5f * chat, 9, 11 * chat);
                break;
            case "confused":
            {
                using var p = new GraphicsPath();
                p.AddBeziers(Q(22, 44, 27, 40, 32, 44));
                p.AddBeziers(Q(32, 44, 37, 48, 42, 43));
                g.DrawPath(line, p);
                break;
            }
            case "thinking":
                g.DrawLine(line, 26, 44, 39, 42);
                break;
            case "idle":
                g.DrawBeziers(line, Q(25, 43, 32, 47, 39, 43));
                break;
            default:
                g.FillEllipse(fill, 32 - 7, 43 - 3.5f * chat, 14, 7 * chat);
                break;
        }
    }

    /// <summary>A quadratic Bézier (SVG Q) as the cubic GDI+ draws.</summary>
    private static PointF[] Q(float x0, float y0, float cx, float cy, float x1, float y1) =>
    [
        new(x0, y0),
        new(x0 + 2f / 3 * (cx - x0), y0 + 2f / 3 * (cy - y0)),
        new(x1 + 2f / 3 * (cx - x1), y1 + 2f / 3 * (cy - y1)),
        new(x1, y1),
    ];

    /// <summary>Puts a 32-bit picture with its transparency on the screen as the layered window <paramref name="handle"/>.</summary>
    internal static void Push(IntPtr handle, Bitmap bmp, Point at, byte alpha = 255)
    {
        var screen = GetDC(IntPtr.Zero);
        var mem = CreateCompatibleDC(screen);
        var hbmp = bmp.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(mem, hbmp);
        try
        {
            var size = new SIZE(bmp.Width, bmp.Height);
            var src = new POINT(0, 0);
            var dst = new POINT(at.X, at.Y);
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 };
            UpdateLayeredWindow(handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, ULW_ALPHA);
        }
        finally
        {
            SelectObject(mem, old);
            DeleteObject(hbmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_fgHook != IntPtr.Zero) UnhookWinEvent(_fgHook);
            if (_moveHook != IntPtr.Zero) UnhookWinEvent(_moveHook);
            _frame.Dispose();
            _track.Dispose();
            _poll.Dispose();
            _hint.Dispose();
            _cards.Dispose();
            _http.Dispose();
        }
        base.Dispose(disposing);
    }

    // ---- Win32

    private const int WS_EX_TOPMOST = 0x8,
        WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4, ULW_ALPHA = 2;
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;
    private static readonly IntPtr HWND_TOPMOST = new(-1), HWND_NOTOPMOST = new(-2);
    private const int GWL_EXSTYLE = -20;
    private const uint GW_HWNDPREV = 3;
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
    [DllImport("user32.dll")] private static extern IntPtr BeginDeferWindowPos(int count);
    [DllImport("user32.dll")] private static extern IntPtr DeferWindowPos(IntPtr batch, IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool EndDeferWindowPos(IntPtr batch);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [StructLayout(LayoutKind.Sequential)] private struct POINT(int x, int y) { public int X = x, Y = y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE(int cx, int cy) { public int Cx = cx, Cy = cy; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    private const uint EVENT_SYSTEM_FOREGROUND = 0x3, EVENT_OBJECT_LOCATIONCHANGE = 0x800B, WINEVENT_OUTOFCONTEXT = 0;
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmod, WinEventProc proc, uint idProcess, uint idThread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
}
