using Belote.Engine;

namespace Belote.Engine.Tests;

/// <summary>
/// The bot solves the rest of a hand on (points, then tricks) and turns that into the real hand score. This must pick
/// the same value as a plain minimax over the real score itself (thresholds, rounding, capot with true trick counts).
/// </summary>
public class SolverObjectiveTests
{
    private static int Diff(int[] cards, int[] tricks, int[] combos, int[] belote, int contractor, RuleSet rules)
    {
        var (s, _) = BeloteGame.ComputeScore(cards, tricks, combos, belote, contractor, rules);
        return s[0] - s[1];
    }

    /// <summary>Plain minimax of the real score difference (seat 0 = me) over the engine's LegalCards.</summary>
    private static int Exact(List<Card> me, List<Card> opp, bool meLeads, Suit? trump, RuleSet rules,
        int[] cards, int[] tricks, int[] combos, int[] belote, int contractor)
    {
        if (me.Count == 0) return Diff(cards, tricks, combos, belote, contractor, rules);
        var last = me.Count == 1;
        var leader = meLeads ? me : opp;
        var other = meLeads ? opp : me;
        var best = meLeads ? int.MinValue : int.MaxValue;
        foreach (var l in leader.ToList())
        {
            var inner = meLeads ? int.MaxValue : int.MinValue;
            foreach (var r in BeloteGame.LegalCards(other, [l], trump).ToList())
            {
                var pts = CardValues.Points(l, trump, rules) + CardValues.Points(r, trump, rules) + (last ? rules.LastTrickBonus : 0);
                var responderWins = CardValues.TrickWinner([l, r], trump) == 1;
                var meWins = meLeads ? !responderWins : responderWins;
                var w = meWins ? 0 : 1;
                var c2 = (int[])cards.Clone();
                c2[w] += pts;
                var t2 = (int[])tricks.Clone();
                t2[w]++;
                var v = Exact(me.Where(c => c != l && c != r).ToList(), opp.Where(c => c != l && c != r).ToList(), meWins,
                    trump, rules, c2, t2, combos, belote, contractor);
                inner = meLeads ? Math.Min(inner, v) : Math.Max(inner, v);
            }
            best = meLeads ? Math.Max(best, inner) : Math.Min(best, inner);
        }
        return best;
    }

    // 1..2000 at random, plus positions found by a 30 000-seed search where solving on points alone was wrong
    // (a capot avoided with a trick worth 0 points, 9 on 9).
    public static IEnumerable<object[]> Seeds() =>
        new[] { 1UL, 2001UL }.Select(start => new object[] { start, 2000 })
            .Concat(new ulong[] { 5520, 8368, 16392, 23510, 29284, 29490 }.Select(s => new object[] { s, 1 }));

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Solver_outcome_gives_the_same_score_as_minimax_on_the_score(ulong start, int count)
    {
        var rules = RuleSet.Default;
        var solver = new DoubleDummySolver();
        for (var seed = start; seed < start + (ulong)count; seed++)
        {
            var rng = new SplitMix64(seed * 7919);
            int Next(int bound) => (int)rng.NextBelow((ulong)bound);
            var deck = Deck.Shuffled(seed);
            var size = 2 + (int)(seed % 4); // 2..5 cards each
            var me = deck.Take(size).ToList();
            var opp = deck.Skip(size).Take(size).ToList();
            Suit? trump = seed % 5 == 0 ? null : (Suit)(seed % 4);
            var meLeads = Next(2) == 0;
            var tricks = new int[2];
            tricks[0] = Next(9 - size + 1);
            tricks[1] = 9 - size - tricks[0];
            var cards = new int[2];
            cards[0] = tricks[0] == 0 ? 0 : Next(76);
            cards[1] = tricks[1] == 0 ? 0 : Next(76);
            var combos = new int[2];
            combos[Next(2)] = Next(3) * 20;
            var belote = new int[2];
            var contractor = Next(2);

            solver.Setup(me, opp, trump, rules);
            var inPlay = solver.PointsInPlay();
            var outcome = solver.SolveOutcome(solver.Mine, solver.Theirs, meLeads);
            var mine = DoubleDummySolver.PointsOf(outcome);
            var myTricks = DoubleDummySolver.TricksOf(outcome);
            var finalCards = new[] { cards[0] + mine, cards[1] + inPlay - mine };
            var finalTricks = new[] { tricks[0] + myTricks, tricks[1] + size - myTricks };

            Assert.True(Exact(me, opp, meLeads, trump, rules, cards, tricks, combos, belote, contractor)
                == Diff(finalCards, finalTricks, combos, belote, contractor, rules), $"seed {seed}");
        }
    }
}
