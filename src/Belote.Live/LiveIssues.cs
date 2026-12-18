namespace Belote.Live;

/// <summary>What the recognition could not handle.</summary>
public enum IssueKind
{
    /// <summary>The recognised hand breaks the rules (a <see cref="LiveHand.Problems"/> line).</summary>
    Problem,
    /// <summary>A bubble text the recognition does not know the meaning of.</summary>
    UnknownText,
    /// <summary>A face-up card whose drawing has no name yet (the admin names it once).</summary>
    UnnamedCard,
    /// <summary>A finished hand whose trump could not be found.</summary>
    TrumpUnknown,
}

/// <summary>
/// One place of a recording the recognition could not handle. <see cref="Hand"/> = the number of the recognised hand (null before
/// the first one), <see cref="Time"/> = the moment in the recording (the page jumps there), <see cref="Text"/> = what was seen
/// (Russian), <see cref="Key"/> = the raw value (the bubble text, the card's fingerprint) to group the same thing over many games.
/// </summary>
public sealed record LiveIssue(IssueKind Kind, int? Hand, string Text, string Key, DateTimeOffset Time);

/// <summary>Finds what a recognised recording could not explain. Pure. Fixed in the recognizer = gone at the next check.</summary>
public static class LiveIssues
{
    /// <summary>
    /// What a bubble says in Russian, or null when it is not known: the words of the page (<see cref="Words"/>), the high card of a
    /// declared sequence when two are compared («A», «K Ղոզով» = to the king, in trump) and joined declarations («Չորս թուղթ և թերզ»).
    /// </summary>
    public static string? Meaning(string text)
    {
        text = text.Trim();
        if (Words.TryGetValue(text, out var w)) return w;
        var parts = text.Split(" և ", StringSplitOptions.TrimEntries);
        if (parts.Length > 1 && parts.All(p => Words.ContainsKey(p))) return string.Join(" и ", parts.Select(p => Words[p]).Select((p, i) => i == 0 ? p : p.ToLowerInvariant()));
        var trump = text.EndsWith(" Ղոզով", StringComparison.Ordinal);
        var rank = trump ? text[..^" Ղոզով".Length].Trim() : text;
        if (Ranks.TryGetValue(rank, out var r)) return $"старшая карта комбинации: {r}{(trump ? ", в козыре" : "")}";
        return null;
    }

    public static bool IsKnown(string text) => Meaning(text) is not null;

    private static readonly Dictionary<string, string> Ranks = new(StringComparer.Ordinal)
    {
        ["9"] = "9", ["10"] = "10", ["J"] = "валет", ["Q"] = "дама", ["K"] = "король", ["A"] = "туз",
    };

    /// <summary>The bubble texts whose meaning is known (bids are taken apart by <see cref="LiveRecognizer"/> before).</summary>
    public static readonly IReadOnlyDictionary<string, string> Words = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // declarations: tierce, two tierces, 50, 100, four of a kind
        ["Թերզ"] = "Терц", ["Երկու թերզ"] = "Два терца", ["50"] = "Пятьдесят", ["100"] = "Сто", ["Չորս թուղթ"] = "Четыре карты",
        ["թերզ"] = "Терц", // the second word of a joined declaration is written in lower case
        [LiveRecognizer.Belote] = "Блот", [LiveRecognizer.Rebelote] = "Ребелот",
        [LiveRecognizer.Concede] = "Сбросил карты", [LiveRecognizer.Surrender] = "Сдался", [LiveRecognizer.TimeOver] = "Время вышло",
        ["Կրկնապատկել"] = "Удвоить", ["Ընդունել"] = "Принимаю", // the site has doubling, our rules do not
        ["Իմը ցածր է"] = "У меня ниже", // the answer to a declaration
        // a bid; after a take «I don't want» answers the offer to double
        [LiveRecognizer.Pass] = "Не хочу", [LiveRecognizer.Take] = "Беру", [LiveRecognizer.TakeWithCard] = "Беру с картой",
        [LiveRecognizer.TakeWithoutCard] = "Беру без карты", [LiveRecognizer.PlayOpen] = "Играю в открытую",
    };

    public static IReadOnlyList<LiveIssue> Find(LiveGame game, IReadOnlyList<TableFrame> frames)
    {
        var issues = new List<LiveIssue>();
        foreach (var h in game.Hands)
        {
            foreach (var p in h.Problems) issues.Add(new LiveIssue(IssueKind.Problem, h.Number, p, p, h.Start));
            foreach (var c in h.Calls.Where(c => !IsKnown(c.Text)).DistinctBy(c => c.Text))
                issues.Add(new LiveIssue(IssueKind.UnknownText, h.Number, $"незнакомая надпись «{c.Text}» ({(c.Side == Side.Bottom ? "снизу" : "сверху")})", c.Text, c.Time));
            if (!h.TrumpKnown && !h.Cut && !h.Partial && !h.Conceded && h.Tricks.Count > 0)
                issues.Add(new LiveIssue(IssueKind.TrumpUnknown, h.Number, $"козырь не найден: {h.TrumpHow}", h.TrumpHow, h.Start));
        }

        // A drawing without a name: once per fingerprint, at its first appearance.
        var seen = new HashSet<string>();
        foreach (var f in frames)
            foreach (var c in f.Cards)
                if (c.Unnamed is { } fp && seen.Add(fp))
                    issues.Add(new LiveIssue(IssueKind.UnnamedCard, HandAt(game, f.Time), "карта без подписи", fp, f.Time));

        return [.. issues.OrderBy(i => i.Time)];
    }

    private static int? HandAt(LiveGame game, DateTimeOffset time) => game.Hands.LastOrDefault(h => h.Start <= time)?.Number;
}
