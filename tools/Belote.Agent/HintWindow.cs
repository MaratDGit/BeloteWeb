using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace Belote.Agent;

/// <summary>
/// The hint's bubble in a window of its own: only when the person gave it a place away from the bot (or is choosing one). Else the
/// bubble is a part of the bot's picture (<see cref="DesktopBotWindow"/>), drawn by the same <see cref="DrawBubble"/>.
/// </summary>
public sealed class HintWindow : SideWindow
{
    private readonly Form _botWindow;
    private Bitmap? _picture;
    private (string Text, float Scale, int Alpha, bool Movable) _drawn;
    private Point _pushed;
    private bool _visible;

    public HintWindow(Form botWindow)
    {
        _botWindow = botWindow;
        Text = "Belote bot hint";
    }

    /// <summary>Shows the hint (null: hides it) at <paramref name="place"/>, or with its bubble at <paramref name="beside"/>. Returns where it is.</summary>
    public Rectangle Follow(string? text, WindowOffset? place, Point beside, Rectangle body, Rectangle chrome, float scale, int alpha, bool movable)
    {
        if (text is null)
        {
            HideNow();
            return Rectangle.Empty;
        }
        Movable = movable;
        var margin = Edge(scale);
        var next = (text, scale, alpha, movable);
        var redraw = _picture is null || _drawn != next;
        if (redraw)
        {
            _drawn = next;
            _picture?.Dispose();
            var size = Measure(text, scale);
            _picture = new Bitmap(size.Width + 2 * margin, size.Height + 2 * margin, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(_picture);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            var bubble = new Rectangle(new Point(margin, margin), size);
            DrawBubble(g, bubble, text, scale, alpha, null);
            if (movable) Frame(g, bubble, scale);
        }
        Chrome = chrome;
        var at = place?.At(body, Rectangle.Empty, chrome, _picture!.Size, scale) ?? new Point(beside.X - margin, beside.Y - margin);
        Area = new Rectangle(at, _picture!.Size);
        if (redraw || !_visible || at != _pushed) DesktopBotWindow.Push(Handle, _picture, at);
        _pushed = at;
        if (!_visible)
        {
            _visible = true;
            ComeUp(_botWindow.Handle);
        }
        return Area;
    }

    public void HideNow()
    {
        if (!_visible) return;
        _visible = false;
        DesktopBotWindow.ShowWindow(Handle, 0);
    }

    private static int Edge(float s) => (int)(4 * s);

    /// <summary>The size of the whole window (the bubble and its margin).</summary>
    internal static Size WindowSize(string text, float s) => Measure(text, s) + new Size(2 * Edge(s), 2 * Edge(s));

    private static Font TextFont() => new("Segoe UI", 10.5f, GraphicsUnit.Point);
    private static Size Pad(float s) => new((int)(12 * s), (int)(8 * s));

    internal static Size Measure(string text, float s)
    {
        using var font = TextFont();
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        var pad = Pad(s);
        var m = g.MeasureString(text, font, (int)(260 * s) - pad.Width * 2);
        return new Size((int)Math.Ceiling(m.Width) + pad.Width * 2, (int)Math.Ceiling(m.Height) + pad.Height * 2);
    }

    /// <summary>The bubble; <paramref name="tailRight"/>: its tail on the right (true), on the left (false) or none (null).</summary>
    internal static void DrawBubble(Graphics g, Rectangle rect, string text, float s, int alpha, bool? tailRight)
    {
        using var font = TextFont();
        var pad = Pad(s);
        using var shadow = new SolidBrush(Color.FromArgb(alpha / 4, 0, 0, 0));
        using var back = new SolidBrush(Color.FromArgb(alpha, 0xff, 0xfd, 0xf3));
        using (var path = DesktopBotWindow.Round(new Rectangle(rect.X, rect.Y + (int)(2 * s), rect.Width, rect.Height), (int)(12 * s))) g.FillPath(shadow, path);
        using (var path = DesktopBotWindow.Round(rect, (int)(12 * s))) g.FillPath(back, path);
        var ay = rect.Top + Math.Min(rect.Height / 2, (int)(22 * s));
        var a = (int)(7 * s);
        if (tailRight is { } right)
            g.FillPolygon(back, right
                ? new Point[] { new Point(rect.Right - 1, ay - a), new Point(rect.Right + a, ay), new Point(rect.Right - 1, ay + a) }
                : new Point[] { new Point(rect.Left + 1, ay - a), new Point(rect.Left - a, ay), new Point(rect.Left + 1, ay + a) });
        using var ink = new SolidBrush(Color.FromArgb(alpha, 0x2b, 0x24, 0x10));
        g.DrawString(text, font, ink, new RectangleF(rect.X + pad.Width, rect.Y + pad.Height, rect.Width - pad.Width * 2, rect.Height - pad.Height * 2));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _picture?.Dispose();
        base.Dispose(disposing);
    }
}
