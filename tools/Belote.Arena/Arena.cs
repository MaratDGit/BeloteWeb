using System.Diagnostics;
using Belote.Engine;

namespace Belote.Arena;

public enum ArenaMode { Hands, Match }

/// <summary>One hand from the point of view of bot A (side 0) against bot B (side 1).</summary>
public sealed record HandRecord(
    ulong Seed, int ASeat, int Number, int DealerSide, int ContractorSide, string Trump, bool ContractorWon,
    int[] Score, int[] Tricks, int[] CardPoints)
{
    /// <summary>A's result units minus B's.</summary>
    public int Diff => Score[0] - Score[1];
    /// <summary>Side that took every trick (capot), or null.</summary>
    public int? CapotSide => Tricks[1] == 0 ? 0 : Tricks[0] == 0 ? 1 : null;
}

/// <summary>One game (a single hand or a whole match) with A sitting at <see cref="ASeat"/>.</summary>
public sealed record GameRecord(ulong Seed, int ASeat, List<HandRecord> Hands, int? WinnerSide, int[] Decisions, long[] TicksSum, long[] TicksMax)
{
    public int Diff => Hands.Sum(h => h.Diff);
}

/// <summary>
/// Duplicate games: for every seed bot A plays seat 0 and then seat 1 against bot B with the same deals (the engine deals
/// hand N of a match from the match seed alone), so the luck of the cards cancels out within a pair.
/// </summary>
public static class Arena
{
    public static (GameRecord First, GameRecord Second) PlayPair(ulong seed, BotSpec a, BotSpec b, ArenaMode mode, RuleSet rules) =>
        (Play(seed, 0, a, b, mode, rules), Play(seed, 1, a, b, mode, rules));

    public static GameRecord Play(ulong seed, int aSeat, BotSpec a, BotSpec b, ArenaMode mode, RuleSet rules)
    {
        // Bot seeds depend on the side, not the seat: the same bot gets the same randomness in both games of a pair.
        var sideBots = new[] { a.Create(SplitMix64.Derive(seed, 1001)), b.Create(SplitMix64.Derive(seed, 2002)) };
        int SideOf(int seat) => seat == aSeat ? 0 : 1;

        var decisions = new int[2];
        var ticksSum = new long[2];
        var ticksMax = new long[2];
        var m = BeloteGame.NewMatch(seed, rules);
        var limit = mode == ArenaMode.Hands ? 1 : int.MaxValue;
        for (var step = 0; m.Phase != MatchPhase.MatchOver && m.History.Length < limit; step++)
        {
            if (step > 100_000) throw new InvalidOperationException($"Seed {seed}: the game does not end.");
            var seat = m.ToAct!.Value;
            var side = SideOf(seat);
            var view = PlayerView.For(m, seat);
            var start = Stopwatch.GetTimestamp();
            var id = sideBots[side].ChooseAction(view);
            var ticks = Stopwatch.GetTimestamp() - start;
            if (view.LegalActions.Count > 1)
            {
                decisions[side]++;
                ticksSum[side] += ticks;
                ticksMax[side] = Math.Max(ticksMax[side], ticks);
            }
            m = BeloteGame.Apply(m, seat, id);
        }

        var hands = m.History.Select(h => new HandRecord(
            seed, aSeat, h.Number, SideOf(h.Dealer), SideOf(h.Contractor),
            h.Trump?.ToString() ?? "NT", h.ContractorWon,
            BySide(h.HandScore, aSeat), BySide(h.TricksWon, aSeat), BySide(h.CardPoints, aSeat))).ToList();
        int? winner = m.Winner is { } w ? SideOf(w) : null;
        return new GameRecord(seed, aSeat, hands, winner, decisions, ticksSum, ticksMax);
    }

    private static int[] BySide(IReadOnlyList<int> bySeat, int aSeat) => [bySeat[aSeat], bySeat[1 - aSeat]];
}
