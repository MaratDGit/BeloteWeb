namespace Belote.Engine;

/// <summary>One applied action of a match with the reason the bot gave (null for people and agents).</summary>
public sealed record JournalStep(int Seat, string ActionId, Explanation? Explanation = null, DateTimeOffset? At = null);

/// <summary>One step of the review: who did what, and the full table (both hands) just before it.</summary>
public sealed record ReviewStep(
    int Seat,
    string ActionId,
    string Type,
    string? Card,
    string? Suit,
    bool? TakeUpcard,
    bool? Belote,
    CombinationInfo? Combination,
    string Phase,
    IReadOnlyList<IReadOnlyList<string>> Hands,
    IReadOnlyList<string> Trick,
    int TrickLeader,
    string? Trump,
    int? Contractor,
    IReadOnlyList<int> TricksWon,
    IReadOnlyList<int> CardPoints,
    TrickView? CompletedTrick,
    Explanation? Explanation,
    DateTimeOffset? At);

public sealed record ReviewHand(
    int Number,
    int Dealer,
    string Upcard,
    IReadOnlyList<IReadOnlyList<string>> StartingHands,
    IReadOnlyList<int> ScoresBefore,
    IReadOnlyList<ReviewStep> Steps,
    HandResultView? Result);

/// <summary>The whole match for the review window: every hand, every action, the bots' reasons. Contains hidden cards, so it is given out only after the match.</summary>
public sealed record MatchReview(
    int TargetScore,
    IReadOnlyList<int> Scores,
    int? Winner,
    string? EndReason,
    IReadOnlyList<ReviewHand> Hands);

/// <summary>One decision of a match: what the seat saw (its own observation only) and the action it took.</summary>
public sealed record Decision(int Step, int HandNumber, int Seat, PlayerView View, string ActionId, bool Forced);

public static class MatchReplay
{
    /// <summary>
    /// Every decision of a stored match as a training example: the observation the seat had (no hidden cards of the
    /// opponent) and the action it chose. <c>Forced</c> = the only legal action (no choice was made).
    /// </summary>
    public static IEnumerable<Decision> Decisions(ulong seed, RuleSet rules, IReadOnlyList<JournalStep> journal)
    {
        var state = BeloteGame.NewMatch(seed, rules);
        for (var i = 0; i < journal.Count; i++)
        {
            var j = journal[i];
            var view = PlayerView.For(state, j.Seat);
            yield return new Decision(i, state.Hand.Number, j.Seat, view, j.ActionId, view.LegalActions.Count <= 1);
            state = BeloteGame.Apply(state, j.Seat, j.ActionId);
        }
    }

    /// <summary>
    /// Replays the journal over the engine (same seed, same actions → same match) and describes every step with the full
    /// table. <paramref name="final"/> is the live end state (it carries who won and why, also after a timeout or resign).
    /// </summary>
    public static MatchReview Build(ulong seed, RuleSet rules, IReadOnlyList<JournalStep> journal, MatchState final)
    {
        var state = BeloteGame.NewMatch(seed, rules);
        var hands = new List<ReviewHand>();
        var steps = new List<ReviewStep>();
        var handStart = state;

        void Close(HandResultView? result) =>
            hands.Add(new ReviewHand(handStart.Hand.Number, handStart.Hand.Dealer, handStart.Hand.Upcard.Code,
                handStart.Hand.Hands.Select(h => (IReadOnlyList<string>)h.Select(c => c.Code).ToArray()).ToArray(),
                handStart.Scores, steps.ToArray(), result));

        foreach (var j in journal)
        {
            var before = state;
            var h = before.Hand;
            var legal = BeloteGame.LegalActions(before, j.Seat)
                .FirstOrDefault(a => string.Equals(a.Id, j.ActionId, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Journal action '{j.ActionId}' is not legal on replay.");
            var after = BeloteGame.Apply(before, j.Seat, j.ActionId);

            var tricksWon = new int[2];
            var points = new int[2];
            foreach (var t in h.Tricks)
            {
                tricksWon[t.Winner]++;
                points[t.Winner] += t.Points;
            }
            var handEnded = after.History.Length > before.History.Length;
            TrickView? completed = handEnded
                ? after.History[^1].LastTrick is { } lt ? TrickView.From(lt) : null
                : after.Hand.Tricks.Length > h.Tricks.Length ? TrickView.From(after.Hand.Tricks[^1]) : null;

            steps.Add(new ReviewStep(j.Seat, legal.Id, legal.Type, legal.Card, legal.Suit, legal.TakeUpcard, legal.Belote,
                legal.Combination, before.Phase.ToString(),
                h.Hands.Select(x => (IReadOnlyList<string>)x.Select(c => c.Code).ToArray()).ToArray(),
                h.CurrentTrick.Select(c => c.Code).ToArray(), h.Leader,
                h.NoTrump ? LegalAction.NoTrumpCode : h.Trump is { } tr ? Card.SuitCode(tr) : null,
                h.Contractor, tricksWon, points, completed, j.Explanation, j.At));

            state = after;
            if (handEnded)
            {
                Close(HandResultView.From(after.History[^1]));
                steps.Clear();
                handStart = after;
            }
        }
        // A hand cut short (timeout, resign) or the very first hand without any action yet.
        if (steps.Count > 0 || final.Phase != MatchPhase.MatchOver || hands.Count == 0) Close(null);

        return new MatchReview(final.Rules.TargetScore, final.Scores, final.Winner, final.EndReason, hands);
    }
}
