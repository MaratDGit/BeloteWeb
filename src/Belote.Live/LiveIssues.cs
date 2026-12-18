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
    /// <summary>Bubble texts whose meaning is known (bids are taken apart by <see cref="LiveRecognizer"/> before).</summary>
    public static readonly IReadOnlySet<string> KnownTexts = new HashSet<string>(StringComparer.Ordinal)
    {
        "Թերզ", "Երկու թերզ", "50", "100", "Չորս թուղթ", // declarations: tierce, two tierces, 50, 100, four of a kind
        LiveRecognizer.Belote, LiveRecognizer.Rebelote,
        LiveRecognizer.Concede, LiveRecognizer.Surrender, LiveRecognizer.TimeOver,
        "Կրկնապատկել", "Ընդունել", // double / accept (the site has doubling, our rules do not)
        "Իմը ցածր է", // «mine is lower»: the answer to a declaration
    };

    public static IReadOnlyList<LiveIssue> Find(LiveGame game, IReadOnlyList<TableFrame> frames)
    {
        var issues = new List<LiveIssue>();
        foreach (var h in game.Hands)
        {
            foreach (var p in h.Problems) issues.Add(new LiveIssue(IssueKind.Problem, h.Number, p, p, h.Start));
            foreach (var c in h.Calls.Where(c => !KnownTexts.Contains(c.Text)).DistinctBy(c => c.Text))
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
