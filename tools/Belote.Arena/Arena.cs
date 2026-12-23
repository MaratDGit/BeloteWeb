using System.Diagnostics;
using Belote.Engine;

namespace Belote.Arena;

/// <summary><c>Nine</c>: only hands where the jack of trump took the opponent's 9 (see <see cref="Arena.PlayNinePair"/>).
/// <c>Split</c>: one hand per game like <c>Hands</c>, both bots with the same random numbers (see <see cref="Arena.PlaySplitPair"/>).</summary>
public enum ArenaMode { Hands, Match, Nine, Split }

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

/// <summary>One game (a single hand or a whole match) with A sitting at <see cref="ASeat"/>.
/// <see cref="SplitAt"/> (mode split): where the bots first decided differently, 0 = in the bidding, N = in trick N, null = nowhere.</summary>
public sealed record GameRecord(ulong Seed, int ASeat, List<HandRecord> Hands, int? WinnerSide, int[] Decisions, long[] TicksSum, long[] TicksMax, int? SplitAt = null)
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
        mode == ArenaMode.Nine ? PlayNinePair(seed, a, b, rules)
        : mode == ArenaMode.Split ? PlaySplitPair(seed, a, b, rules)
        : (Play(seed, 0, a, b, mode, rules), Play(seed, 1, a, b, mode, rules));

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

        return Record(seed, aSeat, m, decisions, ticksSum, ticksMax);
    }

    /// <summary>
    /// The same two games of one hand as in mode hands, but every decision gets random numbers of its own, equal for both
    /// bots, so they choose differently only where their settings matter. Until the first such decision the two games are
    /// the same game: it is played once, with both bots asked. No difference to the end = the pair is exactly 0 and adds no
    /// noise; else the rest is played twice, the player to move being A and then B. The mean is the same as in mode hands
    /// (each game is an ordinary game of A against B), only the interval is narrower.
    /// </summary>
    public static (GameRecord First, GameRecord Second) PlaySplitPair(ulong seed, BotSpec a, BotSpec b, RuleSet rules)
    {
        var bots = new[] { a.Create(seed), b.Create(seed) };
        var decisions = new int[2];
        var ticksSum = new long[2];
        var ticksMax = new long[2];
        string Ask(int side, PlayerView view, int step)
        {
            bots[side].Reseed(SplitMix64.Derive(seed, 5000 + step));
            var t = Stopwatch.GetTimestamp();
            var id = bots[side].ChooseAction(view);
            t = Stopwatch.GetTimestamp() - t;
            if (view.LegalActions.Count > 1)
            {
                decisions[side]++;
                ticksSum[side] += t;
                ticksMax[side] = Math.Max(ticksMax[side], t);
            }
            return id;
        }
        static bool Going(MatchState m) => m.Phase != MatchPhase.MatchOver && m.History.Length == 0;

        var m = BeloteGame.NewMatch(seed, rules);
        for (var step = 0; Going(m); step++)
        {
            var seat = m.ToAct!.Value;
            var view = PlayerView.For(m, seat);
            var ids = new[] { Ask(0, view, step), Ask(1, view, step) };
            if (ids[0] == ids[1])
            {
                m = BeloteGame.Apply(m, seat, ids[0]);
                continue;
            }
            int at = m.Phase == MatchPhase.Playing ? m.Hand.Tricks.Length + 1 : 0;
            GameRecord Finish(int aSeat, bool timing)
            {
                var g = BeloteGame.Apply(m, seat, ids[seat == aSeat ? 0 : 1]);
                for (var n = step + 1; Going(g); n++)
                {
                    var s = g.ToAct!.Value;
                    g = BeloteGame.Apply(g, s, Ask(s == aSeat ? 0 : 1, PlayerView.For(g, s), n));
                }
                // The counters run through both games: they go into the second record only.
                return Record(seed, aSeat, g, timing ? decisions : [0, 0], timing ? ticksSum : [0, 0], timing ? ticksMax : [0, 0]) with { SplitAt = at };
            }
            var first = Finish(seat, false);
            return (first, Finish(1 - seat, true));
        }
        return (Record(seed, 0, m, decisions, ticksSum, ticksMax), Record(seed, 1, m, [0, 0], [0, 0], [0, 0]));
    }

    /// <summary>
    /// The situation "I led the jack of trump, the opponent answered with the 9": a quick human-like bot plays both seats of deal after deal (the owner
    /// of the jack leads it as soon as it can, so it is frequent) until it comes up and the leader does not see all trumps yet; from there the rest of the hand is played twice, the leader
    /// being A and then B (the other seat is the other bot, the same randomness for each role). So every pair is about this
    /// situation only, and A − B in units per hand × 2 = what A's way is worth to the leader per situation.
    /// </summary>
    public static (GameRecord First, GameRecord Second) PlayNinePair(ulong seed, BotSpec a, BotSpec b, RuleSet rules)
    {
        var (start, leader) = FindNine(seed, rules);
        GameRecord Finish(int aSeat)
        {
            var bots = new IBot[2];
            for (var seat = 0; seat < 2; seat++)
                bots[seat] = (seat == aSeat ? a : b).Create(SplitMix64.Derive(seed, seat == leader ? 3001 : 3002));
            var m = start;
            var decisions = new int[2];
            var ticksSum = new long[2];
            var ticksMax = new long[2];
            while (m.Phase != MatchPhase.MatchOver && m.History.Length == 0)
            {
                var seat = m.ToAct!.Value;
                var side = seat == aSeat ? 0 : 1;
                var view = PlayerView.For(m, seat);
                var t = Stopwatch.GetTimestamp();
                var id = bots[seat].ChooseAction(view);
                t = Stopwatch.GetTimestamp() - t;
                if (view.LegalActions.Count > 1)
                {
                    decisions[side]++;
                    ticksSum[side] += t;
                    ticksMax[side] = Math.Max(ticksMax[side], t);
                }
                m = BeloteGame.Apply(m, seat, id);
            }
            return Record(seed, aSeat, m, decisions, ticksSum, ticksMax);
        }
        return (Finish(leader), Finish(1 - leader));
    }

    /// <summary>The first deal (derived from the seed) where it happens, right after that trick, and the seat that led the jack.</summary>
    public static (MatchState State, int Leader) FindNine(ulong seed, RuleSet rules)
    {
        // The position only has to be a realistic one: people's bidding (instant) and few samples are enough to get there.
        var quick = BotSpec.Parse("human:play=20");
        for (var k = 0; k < 100_000; k++)
        {
            var deal = SplitMix64.Derive(seed, 10_000 + k);
            var bots = new[] { quick.Create(SplitMix64.Derive(deal, 1)), quick.Create(SplitMix64.Derive(deal, 2)) };
            var m = BeloteGame.NewMatch(deal, rules);
            while (m.History.Length == 0 && m.Phase != MatchPhase.MatchOver)
            {
                var hand = m.Hand;
                if (m.Phase == MatchPhase.Playing)
                {
                    if (hand.Trump is not { } trump) break;
                    var (jack, nine) = (new Card(Rank.Jack, trump), new Card(Rank.Nine, trump));
                    if (hand.Tricks.Length > 0 && hand.Tricks[^1] is var last && last.Cards[0] == jack && last.Cards[1] == nine)
                    {
                        var seen = hand.Hands[last.Leader].Concat(hand.Tricks.SelectMany(t => t.Cards)).Count(c => c.Suit == trump);
                        if (seen == Deck.Ranks.Count || hand.Hands[last.Leader].Length < 2) break; // nothing to infer or to choose
                        return (m, last.Leader);
                    }
                    // Give up early: the two cards are no longer in opposite hands.
                    if (hand.CurrentTrick.Length == 0 && !Enumerable.Range(0, 2).Any(s => hand.Hands[s].Contains(jack) && hand.Hands[1 - s].Contains(nine))) break;
                }
                var seat = m.ToAct!.Value;
                var view = PlayerView.For(m, seat);
                var jackLead = m.Phase == MatchPhase.Playing && hand.CurrentTrick.Length == 0
                    ? view.LegalActions.FirstOrDefault(x => x.Type == ActionTypes.Play && x.Card == new Card(Rank.Jack, hand.Trump!.Value).Code)?.Id
                    : null;
                m = BeloteGame.Apply(m, seat, jackLead ?? bots[seat].ChooseAction(view));
            }
        }
        throw new InvalidOperationException($"Seed {seed}: the situation never came up.");
    }

    private static GameRecord Record(ulong seed, int aSeat, MatchState m, int[] decisions, long[] ticksSum, long[] ticksMax)
    {
        int SideOf(int seat) => seat == aSeat ? 0 : 1;
        var hands = m.History.Select(h => new HandRecord(
            seed, aSeat, h.Number, SideOf(h.Dealer), SideOf(h.Contractor),
            h.Trump?.ToString() ?? "NT", h.ContractorWon,
            BySide(h.HandScore, aSeat), BySide(h.TricksWon, aSeat), BySide(h.CardPoints, aSeat))).ToList();
        int? winner = m.Winner is { } w ? SideOf(w) : null;
        return new GameRecord(seed, aSeat, hands, winner, decisions, ticksSum, ticksMax);
    }

    private static int[] BySide(IReadOnlyList<int> bySeat, int aSeat) => [bySeat[aSeat], bySeat[1 - aSeat]];
}
