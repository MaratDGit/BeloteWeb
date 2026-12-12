using System.Diagnostics;
using Belote.Engine;
using Xunit.Abstractions;

namespace Belote.Engine.Tests;

public class ExpertBotTests(ITestOutputHelper output)
{
    /// <summary>Plain minimax over the engine's own LegalCards — the reference the fast solver must match.</summary>
    private static int BruteForce(List<Card> me, List<Card> opp, bool meLeads, Suit? trump, RuleSet rules)
    {
        if (me.Count == 0) return 0;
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
                var nextMe = me.Where(c => c != l && c != r).ToList();
                var nextOpp = opp.Where(c => c != l && c != r).ToList();
                var v = (meWins ? pts : 0) + BruteForce(nextMe, nextOpp, meWins, trump, rules);
                inner = meLeads ? Math.Min(inner, v) : Math.Max(inner, v);
            }
            best = meLeads ? Math.Max(best, inner) : Math.Min(best, inner);
        }
        return best;
    }

    [Fact]
    public void Solver_matches_brute_force_minimax()
    {
        var rules = RuleSet.Default;
        var solver = new DoubleDummySolver();
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var deck = Deck.Shuffled(seed);
            var size = 2 + (int)(seed % 3); // 2..4 cards each
            var me = deck.Take(size).ToList();
            var opp = deck.Skip(size).Take(size).ToList();
            Suit? trump = seed % 5 == 0 ? null : (Suit)(seed % 4);
            var meLeads = seed % 2 == 0;
            solver.Setup(me, opp, trump, rules);
            Assert.Equal(BruteForce(me, opp, meLeads, trump, rules), solver.Solve(solver.Mine, solver.Theirs, meLeads));
        }
    }

    [Fact]
    public void Full_hand_solve_is_fast()
    {
        var solver = new DoubleDummySolver();
        var deck = Deck.Shuffled(99);
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 20; i++)
        {
            solver.Setup(deck.Take(9), deck.Skip(9).Take(9), Suit.Hearts, RuleSet.Default);
            solver.Solve(solver.Mine, solver.Theirs, true);
        }
        output.WriteLine($"20 full 9+9 solves: {sw.ElapsedMilliseconds} ms, last {solver.Nodes} positions");
        Assert.True(sw.ElapsedMilliseconds < 20_000);
    }

    private static MatchState PlayMatch(ulong seed, IBot bot0, IBot bot1, RuleSet? rules = null)
    {
        IBot[] bots = [bot0, bot1];
        var m = BeloteGame.NewMatch(seed, rules);
        while (m.Phase != MatchPhase.MatchOver)
        {
            var seat = m.ToAct!.Value;
            m = BeloteGame.Apply(m, seat, bots[seat].ChooseAction(PlayerView.For(m, seat)));
        }
        return m;
    }

    /// <summary>
    /// Sanity check only: 16 matches at reduced samples cannot measure strength (one match decides 6%, and any tiny bot
    /// change reshuffles which ones are won). Real strength is measured in the arena (AGENTS.md): expert − greedy ≈ +4.2
    /// units per hand. Here the expert must just win most matches.
    /// </summary>
    [Fact]
    public void Expert_beats_greedy_clearly()
    {
        var sw = Stopwatch.StartNew();
        int wins = 0, games = 16, moves = 0;
        for (ulong seed = 1; seed <= (ulong)games; seed++)
        {
            // Alternate seats so neither side profits from the seat.
            var expertSeat = (int)(seed % 2);
            var expert = new ExpertBot(seed, playSamples: 40, bidSamples: 12); // full strength (defaults) won 26/30 at ~0.1 s per move
            var greedy = new GreedyBot();
            var m = expertSeat == 0 ? PlayMatch(seed, expert, greedy) : PlayMatch(seed, greedy, expert);
            if (m.Winner == expertSeat) wins++;
            moves += m.Version;
        }
        output.WriteLine($"expert won {wins}/{games}, {moves} moves, {sw.ElapsedMilliseconds} ms");
        Assert.True(wins > games / 2, $"expert won only {wins} of {games}");
    }

    [Fact]
    public void Expert_never_plays_illegal_and_is_deterministic()
    {
        var a = PlayMatch(7, new ExpertBot(1, 20, 8), new RandomBot(2));
        var b = PlayMatch(7, new ExpertBot(1, 20, 8), new RandomBot(2));
        Assert.Equal(a.Scores.ToArray(), b.Scores.ToArray());
        Assert.Equal(a.Version, b.Version);
    }

    [Fact]
    public void Endgame_information_set_search_plays_whole_matches()
    {
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var a = PlayMatch(seed, new ExpertBot(seed, 20, 8) { InfoSetTricks = 4 }, new ExpertBot(seed + 50, 20, 8));
            var b = PlayMatch(seed, new ExpertBot(seed, 20, 8) { InfoSetTricks = 4 }, new ExpertBot(seed + 50, 20, 8));
            Assert.Equal(MatchPhase.MatchOver, a.Phase);
            Assert.Equal(a.Scores.ToArray(), b.Scores.ToArray()); // deterministic
        }
    }

    [Fact]
    public void Inference_keeps_samples_consistent_with_voids()
    {
        // Find a hand where the opponent failed to follow suit, then check the bot never imagines that suit in its hand:
        // indirectly — the expert must still produce legal moves for many positions (sampling cannot crash on evidence).
        for (ulong seed = 1; seed <= 5; seed++)
        {
            var m = PlayMatch(seed, new ExpertBot(seed, 10, 6), new ExpertBot(seed + 100, 10, 6));
            Assert.Equal(MatchPhase.MatchOver, m.Phase);
        }
    }

    [Fact]
    public void Plays_to_101_without_combinations_and_without_fours()
    {
        foreach (var rules in new[]
        {
            RuleSet.Default with { TargetScore = 101, CombinationsEnabled = false },
            RuleSet.Default with { FourOfAKindEnabled = false },
        })
        {
            var m = PlayMatch(3, new ExpertBot(1, 20, 8), new ExpertBot(2, 20, 8), rules);
            Assert.True(m.Scores.Max() >= rules.TargetScore);
            Assert.All(m.History, h => Assert.DoesNotContain(h.ScoredCombinations, c => c.Kind == CombinationKind.FourOfAKind));
            if (!rules.CombinationsEnabled) Assert.All(m.History, h => Assert.Empty(h.ScoredCombinations));
        }
    }

    private static CombinationInfo[] Declared(string hand) =>
        [.. Combinations.Find(T.Cs(hand), RuleSet.Default).Select(c => CombinationInfo.From(c, false))];

    [Fact]
    public void Nothing_declared_rules_out_a_hidden_tierce()
    {
        // Played 10H and JH, declared nothing: holding QH or 9H as well makes a tierce it should have declared.
        var none = Array.Empty<CombinationInfo>();
        Assert.Equal(0, ExpertBot.DeclarationMismatch(T.Cs("10H JH AS 9C KD 10S 9D AD KC"), none, RuleSet.Default, false));
        Assert.Equal(1, ExpertBot.DeclarationMismatch(T.Cs("10H JH QH 9C KD 10S 9D AD KC"), none, RuleSet.Default, false));
        Assert.Equal(1, ExpertBot.DeclarationMismatch(T.Cs("9H 10H JH 9C KD 10S 9D AD KC"), none, RuleSet.Default, false));
        Assert.Equal(1, ExpertBot.DeclarationMismatch(T.Cs("AS AH AD AC 9C KD 10S 9D QC"), none, RuleSet.Default, false));
    }

    [Fact]
    public void Declared_tierce_rules_out_the_neighbours()
    {
        // Declared and showed 10-J-Q of hearts: with 9H or KH it would have been a fifty.
        var tierce = Declared("10H JH QH");
        Assert.Equal(0, ExpertBot.DeclarationMismatch(T.Cs("10H JH QH AH 9C KD 10S 9D AS"), tierce, RuleSet.Default, false));
        Assert.Equal(2, ExpertBot.DeclarationMismatch(T.Cs("10H JH QH KH 9C KD 10S 9D AS"), tierce, RuleSet.Default, false));
        Assert.Equal(2, ExpertBot.DeclarationMismatch(T.Cs("9H 10H JH QH 9C KD 10S 9D AS"), tierce, RuleSet.Default, false));
        // A second, undeclared tierce in another suit is unlikely too.
        Assert.Equal(1, ExpertBot.DeclarationMismatch(T.Cs("10H JH QH 9S 10S JS 9C KD AD"), tierce, RuleSet.Default, false));
    }
}
