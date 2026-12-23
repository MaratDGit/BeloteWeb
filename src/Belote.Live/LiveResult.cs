using Belote.Engine;

namespace Belote.Live;

/// <summary>
/// How a recorded match ended. <see cref="Winner"/>: null = it cannot be told (the recording stops in the middle of the match).
/// <see cref="Sure"/>: the final score was seen on the page or the match was given up; otherwise the last hand was counted here.
/// </summary>
public sealed record LiveResult(int Bottom, int Top, Side? Winner, string How, bool Sure);

/// <summary>
/// The result of a recorded match. The other site leaves the table as soon as the last hand is over, so its score bar
/// usually never shows the final score: the last hand is counted here by the rules (<see cref="BeloteGame.ComputeScore"/>). Pure.
/// </summary>
public static class LiveResults
{
    private static int SeatOf(Side s) => s == Side.Bottom ? 0 : 1;

    public static LiveResult? Of(LiveGame game, RuleSet? rules = null)
    {
        var target = game.Target ?? 51;
        if (game.Hands.Count == 0 || game.Hands[^1].ScoreAfter is not { } bar) return null;
        var last = game.Hands[^1];

        // Given up or out of time: the side whose bubble it is has lost, whatever the score.
        if (last.Calls.LastOrDefault(c => c.Text is LiveRecognizer.Surrender or LiveRecognizer.TimeOver) is { } end)
            return new LiveResult(bar.Bottom, bar.Top, end.Side == Side.Bottom ? Side.Top : Side.Bottom, end.Text == LiveRecognizer.Surrender ? "surrender" : "time", true);

        var sure = Reached(bar, target);
        var final = bar;
        // The bar did not move since the last hand began: that hand is not in it yet.
        if (!sure && last.ScoreBefore is { } before && before == bar && HandScore(last, rules) is { } add)
            final = (bar.Bottom + add.Bottom, bar.Top + add.Top);
        // The match clock of one side stands at zero in the last frame: it lost on time.
        if (!Reached(final, target) && game.OutOfTime is { } late)
            return new LiveResult(final.Bottom, final.Top, late == Side.Bottom ? Side.Top : Side.Bottom, "time", true);
        return Reached(final, target)
            ? new LiveResult(final.Bottom, final.Top, final.Bottom > final.Top ? Side.Bottom : Side.Top, "score", sure)
            : new LiveResult(final.Bottom, final.Top, null, "unknown", false);
    }

    private static bool Reached((int Bottom, int Top) s, int target) => (s.Bottom >= target || s.Top >= target) && s.Bottom != s.Top;

    /// <summary>What the hand gives each side in result units, counted from the recognised cards; null = not enough was seen.</summary>
    public static (int Bottom, int Top)? HandScore(LiveHand h, RuleSet? rules = null)
    {
        rules ??= RuleSet.Default;
        if (h.Partial || !h.TrumpKnown || h.Taker is not { } taker) return null;
        var cards = new int[2];
        var tricks = new int[2];
        foreach (var t in h.Tricks)
        {
            if (t.Answer is not { } answer) continue;
            if (t.Winner is not { } w) return null;
            cards[SeatOf(w)] += CardValues.Points(t.Lead, h.Trump, rules) + CardValues.Points(answer, h.Trump, rules);
            tricks[SeatOf(w)]++;
        }
        if (tricks[0] + tricks[1] == 9) cards[SeatOf(h.Tricks[^1].Winner!.Value)] += rules.LastTrickBonus;
        else
        {
            // Cards thrown: everything left goes to the other side.
            if (h.Calls.LastOrDefault(c => c.Text == LiveRecognizer.Concede) is not { } thrown) return null;
            var to = 1 - SeatOf(thrown.Side);
            cards[to] = (rules.HandTotal ?? 162) - cards[1 - to];
            tricks[to] += 9 - tricks[0] - tricks[1];
        }

        var combos = new int[2];
        if (DeclarationWinner(h, rules) is { } d) combos[d.Seat] = d.Value;
        var belote = new int[2];
        if (h.Calls.FirstOrDefault(c => c.Text is LiveRecognizer.Belote or LiveRecognizer.Rebelote) is { } b) belote[SeatOf(b.Side)] = rules.BeloteValue;
        var (score, _) = BeloteGame.ComputeScore(cards, tricks, combos, belote, SeatOf(taker), rules);
        return (score[0], score[1]);
    }

    /// <summary>The side whose declarations count, and their points.</summary>
    private static (int Seat, int Value)? DeclarationWinner(LiveHand h, RuleSet rules)
    {
        if (CountingSeat(h) is not { } seat) return null;
        var kinds = LivePosition.Declared(h.Calls).Kinds;
        return (seat, Value(seat));

        int Value(int s)
        {
            // The cards say the exact value (fours differ by rank); the words are enough for the rest.
            var fours = (s == 0 ? h.BottomCards : h.TopCards ?? h.TopShown) is { } known
                ? Combinations.Find(known, rules, h.Trump is null).Where(c => c.Kind == CombinationKind.FourOfAKind).Select(c => c.Value).ToList() : [];
            var i = 0;
            return kinds[s].Sum(k => k switch
            {
                CombinationKind.Tierce => rules.TierceValue,
                CombinationKind.Fifty => rules.FiftyValue,
                CombinationKind.Hundred => rules.HundredValue,
                _ => i < fours.Count ? fours[i++] : 100,
            });
        }
    }

    /// <summary>The seat (0 = bottom) whose declarations count in the hand: only one side's do; null = nobody declared. Belote is apart.</summary>
    internal static int? CountingSeat(LiveHand h)
    {
        var (kinds, high, shown) = LivePosition.Declared(h.Calls);
        if (kinds[0].Count + kinds[1].Count == 0) return null;
        int seat;
        if (kinds[0].Count == 0 || kinds[1].Count == 0) seat = kinds[0].Count > 0 ? 0 : 1;
        else if (shown[0] != shown[1]) seat = shown[0] ? 0 : 1; // only the winner shows its cards
        else
        {
            var by = kinds[0].Max().CompareTo(kinds[1].Max());
            if (by == 0 && high[0] is { } a && high[1] is { } b) by = a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank) : a.InTrump.CompareTo(b.InTrump);
            seat = by > 0 || (by == 0 && h.Elder == Side.Bottom) ? 0 : 1;
        }
        return seat;
    }
}
