using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Text.Json;

namespace Belote.Agent;

/// <summary>What the site knows of the unseen cards (<c>GET /api/agent/cards</c>): certain ones of the opponent and of the stock, the rest.</summary>
public sealed record CardsInfo(string Game, string? Trump, int OpponentCount, IReadOnlyList<string> Opponent, IReadOnlyList<string> Stock, IReadOnlyList<string> Unknown)
{
    public int StockCount => Opponent.Count + Stock.Count + Unknown.Count - OpponentCount;

    /// <summary>The site's answer; no info: <paramref name="note"/> says why (null: the table cannot be read at this moment).</summary>
    public static CardsInfo? Parse(string json, out string? game, out string? note)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        note = null;
        game = r.TryGetProperty("game", out var g) ? g.GetString() : null;
        if (!r.GetProperty("playing").GetBoolean() || game is null)
        {
            note = "Жду игру.";
            return null;
        }
        if (!r.TryGetProperty("phase", out var phase)) return null;
        if (!r.TryGetProperty("cards", out var cards) || cards.ValueKind != JsonValueKind.Array)
        {
            note = phase.GetString() == "Bidding" ? "Покажу карты, когда выберут козырь." : "Раздача окончена.";
            return null;
        }
        var trump = r.TryGetProperty("trump", out var t) ? t.GetString() : null;
        var all = cards.EnumerateArray().Select(c => (Card: c.GetProperty("card").GetString()!, Place: c.GetProperty("place").GetString())).ToList();
        // the offered card nobody took is out of play: shown with the stock, as on the site
        List<string> Of(params string[] places) => all.Where(c => places.Contains(c.Place)).Select(c => c.Card).OrderBy(c => Order(c, trump)).ToList();
        return new CardsInfo(game, trump, r.GetProperty("opponentCount").GetInt32(), Of("opponent"), Of("stock", "out"), Of("unknown"));
    }

    /// <summary>Trump first, black and red suits in turn, high cards first.</summary>
    private static int Order(string card, string? trump) =>
        (card[^1..] == trump ? 0 : 10 * (1 + "SHCD".IndexOf(card[^1]))) + "AKQJ19".IndexOf(card[0]);
}

/// <summary>
/// The window of the desktop bot with the cards known to be the opponent's and in the stock: opened and closed with the bot's
/// cards button only (closed at first; the choice is kept), fading and sliding. It stands above or below the bot's own picture,
/// never over the hint, and follows it, or where the person put it; it lets every click through to Chrome. It asks the site by itself and only while open, so
/// the hints do not depend on it.
/// </summary>
public sealed class CardsWindow : SideWindow
{
    private const int OpenMs = 240;
    private const long KeepMs = 3000;

    private readonly SiteClient _site;
    private readonly Form _botWindow;
    private readonly System.Windows.Forms.Timer _anim = new() { Interval = 15 };
    private CardsInfo? _info;
    private string? _note = "Жду игру.";
    private long _infoAt;
    private bool _polling, _again;

    private bool _open, _visible, _dirty = true;
    /// <summary>0 = closed, 1 = open</summary>
    private double _shownPart;
    private long _animAt;
    private Rectangle _bot, _body, _avoid;
    private WindowOffset? _place;
    private float _scale = 1;
    private Bitmap? _picture;
    private (Point At, byte Alpha) _pushed;

    public CardsWindow(SiteClient site, Form botWindow)
    {
        _site = site;
        _botWindow = botWindow;
        Text = "Belote bot cards";
        _anim.Tick += (_, _) => Step();
    }

    // ---- what is known

    /// <summary>Asks the site for the cards, while the window is open.</summary>
    public async void Poll()
    {
        if (!_open) return;
        if (_polling)
        {
            _again = true;
            return;
        }
        _polling = true;
        try
        {
            do
            {
                _again = false;
                var json = await _site.CardsAsync();
                if (json is null) Take(null, null, "Сайт старой версии: перезапустите сервер.");
                else
                {
                    var info = CardsInfo.Parse(json, out var game, out var note);
                    Take(info, game, note);
                }
            } while (_again && _open);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            Take(null, _info?.Game, null, "Нет связи с сайтом.");
        }
        catch (Exception e)
        {
            Log.Write("bot: cards: " + e.Message);
        }
        finally
        {
            _polling = false;
        }
    }

    /// <summary>
    /// The new answer. Without cards and without a reason (a card in flight, a lost request) the old cards of the same hand stay
    /// for <see cref="KeepMs"/>, so the window does not flicker.
    /// </summary>
    internal void Take(CardsInfo? info, string? game, string? note, string later = "Стол пока не читается.")
    {
        var now = Environment.TickCount64;
        if (info is not null) _infoAt = now;
        else if (note is null)
        {
            if (_info is not null && _info.Game == game && now - _infoAt < KeepMs) return;
            note = later;
        }
        if (info is null ? _info is null && _note == note : _info is { } old && Same(old, info)) return;
        _info = info;
        _note = note;
        _dirty = true;
    }

    private static bool Same(CardsInfo a, CardsInfo b) =>
        a.Game == b.Game && a.Trump == b.Trump && a.OpponentCount == b.OpponentCount
        && a.Opponent.SequenceEqual(b.Opponent) && a.Stock.SequenceEqual(b.Stock) && a.Unknown.SequenceEqual(b.Unknown);

    // ---- on the screen

    /// <summary>The bot was drawn (many times a second): <paramref name="bot"/> = its whole picture, <paramref name="body"/> = face and buttons,
    /// <paramref name="avoid"/> = the hint when it stands elsewhere, <paramref name="place"/> = the person's place for this window.</summary>
    public void Follow(bool open, Rectangle bot, Rectangle body, Rectangle avoid, Rectangle chrome, float scale, WindowOffset? place, bool movable)
    {
        if (scale != _scale || movable != Movable) _dirty = true;
        (_bot, _body, _avoid, Chrome, _scale, _place) = (bot, body, avoid, chrome, scale, place);
        Movable = movable;
        if (open != _open)
        {
            _open = open;
            _animAt = Environment.TickCount64;
            _anim.Start();
            if (open) Poll();
        }
        if (_open || _visible) Show2();
    }

    /// <summary>The bot is hidden (Chrome is closed or minimised): at once, open again with it.</summary>
    public void HideNow()
    {
        _anim.Stop();
        _open = false;
        _shownPart = 0;
        if (_visible) DesktopBotWindow.ShowWindow(Handle, 0);
        _visible = false;
    }

    private void Step()
    {
        var now = Environment.TickCount64;
        var step = (now - _animAt) / (double)OpenMs;
        _animAt = now;
        _shownPart = Math.Clamp(_shownPart + (_open ? step : -step), 0, 1);
        if (_shownPart == (_open ? 1 : 0)) _anim.Stop();
        Show2();
    }

    private void Show2()
    {
        if (_shownPart <= 0)
        {
            if (_visible && !_open)
            {
                DesktopBotWindow.ShowWindow(Handle, 0);
                _visible = false;
            }
            return;
        }
        var redraw = _dirty || _picture is null;
        if (redraw)
        {
            _picture?.Dispose();
            // something to look at while the window gets its place
            _picture = Movable && _info is null ? Draw(Example, null, _scale, true) : Draw(_info, _note, _scale, Movable);
            _dirty = false;
        }
        var eased = 1 - Math.Pow(1 - _shownPart, 3);
        var (at, from) = _place is { } p ? (p.At(_body, _avoid, Chrome, _picture!.Size, _scale), new Point(0, 1)) : Place(_bot, _body, _avoid, Chrome, _picture!.Size, (int)(6 * _scale));
        Area = new Rectangle(at, _picture.Size);
        // it comes out of the bot's side
        var slide = (int)((1 - eased) * 18 * _scale);
        at.Offset(from.X * slide, from.Y * slide);
        var next = (at, (byte)(255 * eased));
        if (!redraw && _visible && next == _pushed) return;
        _pushed = next;
        DesktopBotWindow.Push(Handle, _picture, next.at, next.Item2);
        if (_visible) return;
        _visible = true;
        ComeUp(_botWindow.Handle);
    }

    /// <summary>
    /// Where the window stands: above the bot, else below, else beside it (away from the bubble), whichever fits into Chrome's
    /// window and is clear of <paramref name="avoid"/>; when none does, on the roomier side of above and below. Never over the bot's
    /// picture. Also the way to the bot.
    /// </summary>
    internal static (Point At, Point ToBot) Place(Rectangle bot, Rectangle body, Rectangle avoid, Rectangle chrome, Size size, int gap)
    {
        var x = Math.Clamp(body.X + body.Width / 2 - size.Width / 2, chrome.Left, Math.Max(chrome.Left, chrome.Right - size.Width));
        var above = new Point(x, bot.Top - gap - size.Height);
        var below = new Point(x, bot.Bottom + gap);
        bool Clear(Point p) => !avoid.IntersectsWith(new Rectangle(p, size));
        if (above.Y >= chrome.Top && Clear(above)) return (above, new Point(0, 1));
        if (below.Y + size.Height <= chrome.Bottom && Clear(below)) return (below, new Point(0, -1));
        var y = Math.Clamp(bot.Top, chrome.Top, Math.Max(chrome.Top, chrome.Bottom - size.Height));
        var left = new Point(bot.Left - gap - size.Width, y);
        var right = new Point(bot.Right + gap, y);
        if (left.X >= chrome.Left && Clear(left)) return (left, new Point(1, 0));
        if (right.X + size.Width <= chrome.Right && Clear(right)) return (right, new Point(-1, 0));
        return bot.Top - chrome.Top >= chrome.Bottom - bot.Bottom ? (above, new Point(0, 1)) : (below, new Point(0, -1));
    }

    // ---- drawing

    private static readonly Dictionary<char, char> SuitSign = new() { ['S'] = '♠', ['H'] = '♥', ['C'] = '♣', ['D'] = '♦' };

    private static string Rank(string card) => card[..^1] switch { "J" => "В", "Q" => "Д", "K" => "К", "A" => "Т", var r => r };

    private static readonly CardsInfo Example = new("", "H", 6, ["JH", "AH", "10S"], ["KC", "9D"], ["QH", "AS", "KS", "QC", "AD", "10D", "JD"]);

    /// <summary>The size of the window with the example in it.</summary>
    internal static Size ExampleSize(float s)
    {
        using var b = Draw(Example, null, s, true);
        return b.Size;
    }

    internal static Bitmap Draw(CardsInfo? info, string? note, float s, bool movable = false)
    {
        var width = (int)(236 * s);
        int pad = (int)(11 * s), margin = (int)(4 * s);
        // measured and drawn by the same code: first on a picture of one point, then on the real one
        using var probe = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        int height;
        using (var g = Graphics.FromImage(probe)) height = Content(g, false);
        var bmp = new Bitmap(width + 2 * margin, height + 2 * margin, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            using var shadow = new SolidBrush(Color.FromArgb(60, 0, 0, 0));
            using var back = new SolidBrush(Color.FromArgb(240, 0xff, 0xfd, 0xf3));
            using (var p = DesktopBotWindow.Round(new Rectangle(margin, margin + (int)(2 * s), width, height), (int)(12 * s))) g.FillPath(shadow, p);
            using (var p = DesktopBotWindow.Round(new Rectangle(margin, margin, width, height), (int)(12 * s))) g.FillPath(back, p);
            if (movable) Frame(g, new Rectangle(margin, margin, width, height), s);
            g.TranslateTransform(margin, margin);
            Content(g, true);
        }
        return bmp;

        int Content(Graphics g, bool draw)
        {
            // sizes in points of the bot's scale (pixels), so the picture is the same on every screen
            using var title = new Font("Segoe UI", 12.5f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            using var plain = new Font("Segoe UI", 12.5f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            using var ink = new SolidBrush(Color.FromArgb(0x2b, 0x24, 0x10));
            using var pale = new SolidBrush(Color.FromArgb(0x7a, 0x70, 0x58));
            var y = pad;
            if (info is null)
            {
                Words(note ?? "", plain, pale);
                return y + pad;
            }
            Section("У соперника", info.Opponent, info.OpponentCount, false);
            y += (int)(9 * s);
            Section("В колоде", info.Stock, info.StockCount, false);
            if (info.Unknown.Count > 0)
            {
                y += (int)(9 * s);
                Section("Пока неизвестно", info.Unknown, null, true);
            }
            return y + pad;

            void Words(string text, Font font, Brush brush)
            {
                var room = width - 2 * pad;
                var h = (int)Math.Ceiling(g.MeasureString(text, font, room).Height);
                if (draw) g.DrawString(text, font, brush, new RectangleF(pad, y, room, h + 2));
                y += h;
            }

            void Section(string name, IReadOnlyList<string> cards, int? of, bool faint)
            {
                var head = y;
                Words(name, title, faint ? pale : ink);
                if (draw)
                {
                    using var right = new StringFormat { Alignment = StringAlignment.Far };
                    g.DrawString(of is { } n ? $"{cards.Count} из {n}" : cards.Count.ToString(), plain, pale, new RectangleF(pad, head, width - 2 * pad, y - head + 2), right);
                }
                y += (int)(3 * s);
                if (cards.Count == 0)
                {
                    Words("точно пока ничего", plain, pale);
                    return;
                }
                int gap = (int)(4 * s), perRow = 6, w = (width - 2 * pad - gap * (perRow - 1)) / perRow, h = (int)((faint ? 20 : 25) * s);
                for (var i = 0; i < cards.Count; i++)
                {
                    if (i > 0 && i % perRow == 0) y += h + gap;
                    if (draw) Card(g, cards[i], new Rectangle(pad + i % perRow * (w + gap), y, w, h), cards[i][^1..] == info.Trump, faint);
                }
                y += h;
            }
        }

        void Card(Graphics g, string card, Rectangle r, bool trump, bool faint)
        {
            using var path = DesktopBotWindow.Round(r, (int)(5 * s));
            using var face = new SolidBrush(Color.FromArgb(faint ? 120 : 255, Color.White));
            // the trump's cards have a gold edge
            using var edge = new Pen(trump ? Color.FromArgb(faint ? 170 : 255, 0xd9, 0xa4, 0x06) : Color.FromArgb(faint ? 45 : 90, 0, 0, 0), (trump ? 1.8f : 1f) * s);
            g.FillPath(face, path);
            g.DrawPath(edge, path);
            var red = card[^1] is 'H' or 'D';
            using var ink = new SolidBrush(Color.FromArgb(faint ? 150 : 255, red ? Color.FromArgb(0xc6, 0x28, 0x28) : Color.FromArgb(0x1e, 0x1e, 0x1e)));
            using var font = new Font("Segoe UI", (faint ? 12f : 14f) * s, FontStyle.Bold, GraphicsUnit.Pixel);
            using var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip };
            g.DrawString(Rank(card) + SuitSign[card[^1]], font, ink, r, fmt);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _anim.Dispose();
            _picture?.Dispose();
        }
        base.Dispose(disposing);
    }
}
