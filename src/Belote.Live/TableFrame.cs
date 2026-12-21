using System.Globalization;
using System.Text.Json;
using Belote.Engine;

namespace Belote.Live;

/// <summary>Bottom = the player the page shows at the bottom (the person, «Ես», or P1 in guest mode); Top = the other one.</summary>
public enum Side { Bottom, Top }

/// <summary>Where a card is drawn on the other site's table.</summary>
public enum Zone { BottomHand, TopHand, BoardFirst, BoardSecond, BeatBottom, BeatTop, Desk, OpenCard, Other }

/// <summary>
/// One card of a snapshot. <see cref="Card"/> is null for a face-down card or a drawing nobody has named yet;
/// <see cref="Unnamed"/> = the fingerprint of a face-up drawing that has no name (null otherwise).
/// </summary>
public sealed record FrameCard(Zone Zone, Card? Card, double X, double Y, string? Unnamed = null);

/// <summary>
/// A picture of a snapshot that is not a card (agent 0.5.4+: <c>marks</c>). <see cref="Side"/>: whose box it is in (the
/// page's <c>.player</c> / <c>.opponent</c>); <see cref="Trump"/>: the suit code (C / D / H / S, NT = «бой») when it is the
/// trump's sign and its drawing is known.
/// </summary>
public sealed record FrameMark(string Class, string? Fp, Side? Side, string? Trump);

/// <summary>One visible text of a snapshot (<see cref="Class"/> = the first class name of its element).</summary>
public sealed record FrameText(string Text, string Class, double X, double Y);

/// <summary>
/// One snapshot of the other site's table, as the desktop agent posts it (<c>/api/agent/live</c>), turned into zones and texts.
/// Pure: the card names come from the admin's dictionary (fingerprint → code), passed in.
/// </summary>
public sealed record TableFrame(DateTimeOffset Time, string? Game, bool Guest, double Height, IReadOnlyList<FrameCard> Cards, IReadOnlyList<FrameText> Texts)
{
    public IEnumerable<FrameCard> In(Zone zone) => Cards.Where(c => c.Zone == zone);

    /// <summary>The pictures that are not cards (empty for agents before 0.5.4).</summary>
    public IReadOnlyList<FrameMark> Marks { get; init; } = [];

    /// <summary>The page's class of the trump's sign: shown by the taker's side of the score bar, from the take to the end of the hand.</summary>
    public const string TrumpSignClass = "action_notifications-suits";

    /// <summary>The trump's sign of this frame, if one is shown (its suit may be unknown: a drawing never named).</summary>
    public FrameMark? TrumpSign => Marks.FirstOrDefault(m => m.Class.StartsWith(TrumpSignClass, StringComparison.Ordinal));

    /// <summary>
    /// The drawings of the trump's sign whose suit is known: learned from a recording of the person's own games (2026-12-21,
    /// every hand's sign = its trump). New ones are learned by the server (<c>LiveStore</c>: label «trump:X») from hands whose
    /// trump was found otherwise.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> KnownTrumpSigns = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["58fcff4"] = "S", ["7392e73d"] = "H", ["398f371c"] = "C", ["69d4bf16"] = "D",
    };

    /// <summary>The suit of a sign's drawing: a label «trump:X» or a known drawing; null = not known.</summary>
    public static string? TrumpOf(string? fp, IReadOnlyDictionary<string, string> labels) =>
        fp is null ? null
        : labels.TryGetValue(fp, out var l) && l.StartsWith("trump:", StringComparison.Ordinal) ? l[6..]
        : KnownTrumpSigns.TryGetValue(fp, out var k) ? k : null;

    public int Count(Zone zone) => Cards.Count(c => c.Zone == zone);

    /// <summary>Codes of the named cards in a zone, left to right.</summary>
    public IReadOnlyList<Card> Known(Zone zone) => [.. In(zone).Where(c => c.Card is not null).OrderBy(c => c.X).Select(c => c.Card!.Value)];

    public string? TextOf(string cls) => Texts.FirstOrDefault(t => t.Class == cls)?.Text;

    /// <summary>
    /// The notification bubble (a bid, a declaration, «Բլոտ» …) and whose it is (by its height on the page). Two bubbles may be shown
    /// at once (a status «… ընտրություն...» over the other side while this one bids): a player's own words come first.
    /// </summary>
    public (string Text, Side Side)? Notification =>
        Notifications.OrderBy(n => IsStatus(n.Text) ? 1 : 0).Cast<(string, Side)?>().FirstOrDefault();

    /// <summary>Every notification bubble of the frame, in page order.</summary>
    public IEnumerable<(string Text, Side Side)> Notifications =>
        Texts.Where(t => t.Class == "notification-text").Select(n => (n.Text, n.Y < Height / 2 ? Side.Top : Side.Bottom));

    /// <summary>Status bubbles («choosing the trump …», «choosing the suit …»): not an action of anybody.</summary>
    public static bool IsStatus(string text) => text.EndsWith("...", StringComparison.Ordinal) || text.EndsWith('…');

    public int? Number(string cls) => int.TryParse(TextOf(cls), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>The match score of each side as the score bar shows it.</summary>
    public (int Bottom, int Top)? Score => Number("scoreBar_player-score") is { } b && Number("scoreBar_opponent-score") is { } t ? (b, t) : null;

    /// <summary>In a history replay: the number of the hand shown («2 / 5» under the table), else null.</summary>
    public int? ReplayHand
    {
        get
        {
            for (var i = 1; i < Texts.Count; i++)
                if (Texts[i].Text == "/" && Texts[i].Class.Length == 0 && Texts[i - 1].Class.Length == 0
                    && int.TryParse(Texts[i - 1].Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                    return n;
            return null;
        }
    }

    public static TableFrame Parse(JsonElement snapshot, DateTimeOffset time, IReadOnlyDictionary<string, string> labels)
    {
        var cards = new List<FrameCard>();
        if (snapshot.TryGetProperty("cards", out var cs) && cs.ValueKind == JsonValueKind.Array)
            foreach (var c in cs.EnumerateArray())
            {
                var cls = Str(c, "cls") ?? "";
                var back = c.TryGetProperty("back", out var b) && b.ValueKind == JsonValueKind.True;
                Card? card = null;
                string? unnamed = null;
                if (!back && Str(c, "fp") is { Length: > 0 } fp)
                {
                    if (labels.TryGetValue(fp, out var code) && TryCard(code, out var parsed)) card = parsed;
                    else unnamed = fp;
                }
                cards.Add(new FrameCard(ZoneOf(cls), card, Num(c, "x"), Num(c, "y"), unnamed));
            }
        var texts = new List<FrameText>();
        if (snapshot.TryGetProperty("texts", out var ts) && ts.ValueKind == JsonValueKind.Array)
            foreach (var t in ts.EnumerateArray())
                texts.Add(new FrameText((Str(t, "s") ?? "").Trim(), (Str(t, "cls") ?? "").Split(' ')[0], Num(t, "x"), Num(t, "y")));
        var marks = new List<FrameMark>();
        if (snapshot.TryGetProperty("marks", out var ms) && ms.ValueKind == JsonValueKind.Array)
            foreach (var m in ms.EnumerateArray())
            {
                var cls = Str(m, "cls") ?? "";
                var parent = cls.Split('<').ElementAtOrDefault(1) ?? "";
                Side? side = parent.Contains(".player", StringComparison.Ordinal) ? Side.Bottom
                    : parent.Contains(".opponent", StringComparison.Ordinal) ? Side.Top : null;
                var fp = Str(m, "fp") is { Length: > 0 } f ? f : null;
                marks.Add(new FrameMark(cls, fp, side, TrumpOf(fp, labels)));
            }
        var guest = snapshot.TryGetProperty("guest", out var g) && g.ValueKind == JsonValueKind.True;
        var height = snapshot.TryGetProperty("vh", out var vh) && vh.TryGetDouble(out var h) && h > 0 ? h : 600;
        return new TableFrame(time, Str(snapshot, "game"), guest, height, cards, texts) { Marks = marks };
    }

    /// <summary>The zone from the card's class chain ("own classes &lt; parent &lt; grandparent …", as the agent sends it).</summary>
    public static Zone ZoneOf(string cls)
    {
        var parts = cls.Split('<');
        foreach (var p in parts)
        {
            if (p.StartsWith("last-beat", StringComparison.Ordinal)) return p.Contains(".player", StringComparison.Ordinal) ? Zone.BeatBottom : Zone.BeatTop;
            if (p.StartsWith("board_first_card", StringComparison.Ordinal)) return Zone.BoardFirst;
            if (p.StartsWith("board_second_card", StringComparison.Ordinal)) return Zone.BoardSecond;
            if (p.StartsWith("trumpcard", StringComparison.Ordinal)) return Zone.OpenCard;
            if (p.StartsWith("desk_cards", StringComparison.Ordinal)) return Zone.Desk;
            if (p.StartsWith("cardsContainer", StringComparison.Ordinal)) return p.Contains(".player", StringComparison.Ordinal) ? Zone.BottomHand : Zone.TopHand;
        }
        return Zone.Other;
    }

    private static bool TryCard(string code, out Card card)
    {
        try
        {
            card = Card.Parse(code);
            return true;
        }
        catch (Exception)
        {
            card = default;
            return false;
        }
    }

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double Num(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.TryGetDouble(out var d) ? d : 0;
}
