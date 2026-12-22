using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Belote.Agent;

/// <summary>A place inside Chrome's window as agent 0.6.1 saved it (fractions of the free room); read once, to make a <see cref="WindowOffset"/>.</summary>
public sealed record WindowPlace(double X, double Y)
{
    public Point At(Rectangle chrome, Size size) => new(
        chrome.Left + (int)Math.Round(Math.Clamp(X, 0, 1) * Math.Max(0, chrome.Width - size.Width)),
        chrome.Top + (int)Math.Round(Math.Clamp(Y, 0, 1) * Math.Max(0, chrome.Height - size.Height)));
}

/// <summary>
/// Where the person put a window, seen from the bot, so that it goes with the bot at the same distance: from the bot's top-left to
/// the window's corner nearest to the bot (<paramref name="Right"/> / <paramref name="Bottom"/> = its right / bottom edge), which
/// keeps the distance when the window grows. In pixels of a 100% screen.
/// </summary>
public sealed record WindowOffset(double X, double Y, bool Right, bool Bottom)
{
    public static WindowOffset Of(Rectangle window, Rectangle bot, float s)
    {
        var right = window.Left + window.Width / 2 < bot.Left + bot.Width / 2;
        var bottom = window.Top + window.Height / 2 < bot.Top + bot.Height / 2;
        return new(((right ? window.Right : window.Left) - bot.Left) / (double)s, ((bottom ? window.Bottom : window.Top) - bot.Top) / (double)s, right, bottom);
    }

    /// <summary>
    /// The window's place now. Where it does not fit into Chrome's window, it stops at the edge; when it would so come over the
    /// bot or <paramref name="avoid"/>, it goes to the bot's other side. The offset itself stays: back from the edge, all is as set.
    /// </summary>
    public Point At(Rectangle bot, Rectangle avoid, Rectangle chrome, Size size, float s)
    {
        var x = bot.Left + (int)Math.Round(X * s) - (Right ? size.Width : 0);
        var y = bot.Top + (int)Math.Round(Y * s) - (Bottom ? size.Height : 0);
        var wanted = new Rectangle(new Point(x, y), size);
        var first = Inside(wanted, chrome);
        if (first == wanted) return first.Location;
        bool Clear(Rectangle r) => (wanted.IntersectsWith(bot) || !r.IntersectsWith(bot)) && (wanted.IntersectsWith(avoid) || !r.IntersectsWith(avoid));
        var otherX = bot.Left + bot.Right - x - size.Width;
        var otherY = bot.Top + bot.Bottom - y - size.Height;
        foreach (var p in new[] { new Point(x, y), new Point(otherX, y), new Point(x, otherY), new Point(otherX, otherY) })
        {
            var r = Inside(new Rectangle(p, size), chrome);
            if (Clear(r)) return r.Location;
        }
        return first.Location;
    }

    public static Rectangle Inside(Rectangle r, Rectangle chrome) => new(
        Math.Clamp(r.X, chrome.Left, Math.Max(chrome.Left, chrome.Right - r.Width)),
        Math.Clamp(r.Y, chrome.Top, Math.Max(chrome.Top, chrome.Bottom - r.Height)), r.Width, r.Height);
}

/// <summary>
/// A window of the desktop bot beside its face (the hint, the cards): layered, never takes the focus, lets every click through to
/// Chrome; only while the person arranges the windows (<see cref="Movable"/>) it is caught by the mouse and dragged.
/// </summary>
public abstract class SideWindow : Form
{
    private const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20;

    private bool _movable;
    private Point? _from;
    private Point _start;

    /// <summary>where the picture is and how big, and Chrome's window (set by the drawing)</summary>
    protected Rectangle Area;
    protected Rectangle Chrome;

    /// <summary>The window has just come to the screen: the bot puts its windows in order.</summary>
    public event Action? CameUp;

    /// <summary>Shows the window without taking the focus, in the layer of the bot's window.</summary>
    protected void ComeUp(IntPtr botWindow)
    {
        DesktopBotWindow.SameLayer(Handle, botWindow);
        DesktopBotWindow.ShowWindow(Handle, 4);
        CameUp?.Invoke();
    }

    /// <summary>The person dragged the window here.</summary>
    public event Action<Rectangle>? Dragged;

    protected SideWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int toolWindow = 0x80, layered = 0x80000, noActivate = 0x08000000;
            var cp = base.CreateParams;
            cp.ExStyle |= layered | toolWindow | noActivate | (_movable ? 0 : WS_EX_TRANSPARENT);
            return cp;
        }
    }

    protected bool Movable
    {
        get => _movable;
        set
        {
            if (_movable == value) return;
            _movable = value;
            _from = null;
            Capture = false;
            Cursor = value ? Cursors.SizeAll : Cursors.Default;
            var style = GetWindowLong(Handle, GWL_EXSTYLE);
            _ = SetWindowLong(Handle, GWL_EXSTYLE, value ? style & ~WS_EX_TRANSPARENT : style | WS_EX_TRANSPARENT);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (!_movable || e.Button != MouseButtons.Left) return;
        _from = PointToScreen(e.Location);
        _start = Area.Location;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_movable || _from is not { } from) return;
        var now = PointToScreen(e.Location);
        var to = new Point(_start.X + now.X - from.X, _start.Y + now.Y - from.Y);
        if (to != Area.Location) Dragged?.Invoke(WindowOffset.Inside(new Rectangle(to, Area.Size), Chrome));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _from = null;
        Capture = false;
    }

    /// <summary>The dashed gold frame of a window that can be dragged now.</summary>
    protected static void Frame(Graphics g, Rectangle r, float s)
    {
        using var pen = new Pen(Color.FromArgb(0xd9, 0xa4, 0x06), 2 * s) { DashStyle = DashStyle.Dash };
        using var path = DesktopBotWindow.Round(r, (int)(12 * s));
        g.DrawPath(pen, path);
    }

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int value);
}
