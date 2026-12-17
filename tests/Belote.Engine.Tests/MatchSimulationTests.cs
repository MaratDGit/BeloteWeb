using Belote.Engine;

namespace Belote.Engine.Tests;

/// <summary>Whole matches played by bots: invariants and determinism.</summary>
public class MatchSimulationTests
{
    private static (MatchState final, List<string> log) Play(ulong seed, string bot0, string bot1, RuleSet? rules = null)
    {
        var bots = new[] { Bots.Create(bot0, seed * 2 + 1), Bots.Create(bot1, seed * 2 + 2) };
        var m = BeloteGame.NewMatch(seed, rules);
        var log = new List<string>();
        for (var step = 0; step < 20_000 && m.Phase != MatchPhase.MatchOver; step++)
        {
            var seat = m.ToAct!.Value;
            var view = PlayerView.For(m, seat);
            var other = PlayerView.For(m, 1 - seat);
            Assert.NotEmpty(view.LegalActions);
            Assert.Empty(other.LegalActions);
            var id = bots[seat].ChooseAction(view);
            log.Add($"{seat}:{id}");
            var before = m;
            m = BeloteGame.Apply(m, seat, id);
            Assert.Equal(before.Version + 1, m.Version);
        }
        Assert.Equal(MatchPhase.MatchOver, m.Phase);
        return (m, log);
    }

    [Theory]
    [InlineData("random", "random")]
    [InlineData("greedy", "random")]
    [InlineData("greedy", "greedy")]
    public void Bots_finish_matches_and_invariants_hold(string a, string b)
    {
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var (m, _) = Play(seed, a, b);
            Assert.NotNull(m.Winner);
            Assert.True(m.Scores[m.Winner!.Value] >= m.Rules.TargetScore);
            Assert.True(m.Scores[m.Winner!.Value] > m.Scores[1 - m.Winner!.Value]);
            var running = new[] { 0, 0 };
            foreach (var h in m.History)
            {
                Assert.Equal(9, h.TricksWon.Sum());
                running[0] += h.HandScore[0];
                running[1] += h.HandScore[1];
                Assert.Equal(running, h.TotalAfter.ToArray());
                Assert.True(h.CardPoints.Sum() <= 162);
            }
            Assert.Equal(running, m.Scores.ToArray());
        }
    }

    [Fact]
    public void Same_seed_same_match()
    {
        var (a, logA) = Play(123, "random", "greedy");
        var (b, logB) = Play(123, "random", "greedy");
        Assert.Equal(logA, logB);
        Assert.Equal(a.Scores.ToArray(), b.Scores.ToArray());
    }

    [Fact]
    public void Greedy_beats_random_more_often_than_not()
    {
        var wins = 0;
        for (ulong seed = 1; seed <= 60; seed++)
            if (Play(seed, "greedy", "random").final.Winner == 0) wins++;
        Assert.True(wins > 30, $"greedy won {wins} of 60");
    }

    [Fact]
    public void Score_unit_10_match_ends_at_51()
    {
        var (m, _) = Play(5, "greedy", "greedy", RuleSet.Default with { ScoreUnit = 10, TargetScore = 51 });
        Assert.True(m.Scores.Max() >= 51);
    }

    [Theory]
    [InlineData(101, true, true, true)]
    [InlineData(51, true, false, true)]
    [InlineData(101, false, true, true)]
    [InlineData(101, true, false, false)]
    [InlineData(51, true, true, false)]
    public void Game_settings_hold_for_whole_matches(int target, bool combinations, bool fours, bool hundred)
    {
        var rules = RuleSet.Default with { TargetScore = target, CombinationsEnabled = combinations, FourOfAKindEnabled = fours, HundredEnabled = hundred };
        for (ulong seed = 1; seed <= 15; seed++)
        {
            var (m, log) = Play(seed, "greedy", "random", rules);
            Assert.True(m.Scores.Max() >= target);
            if (!combinations) Assert.DoesNotContain(log, id => id.Contains("declare:"));
            if (!fours) Assert.DoesNotContain(log, id => id.Contains("declare:four-"));
            if (!hundred) Assert.DoesNotContain(log, id => id.Contains("declare:hundred-"));
            foreach (var h in m.History)
            {
                if (!combinations) Assert.All(h.CombinationPoints, p => Assert.Equal(0, p));
                if (!fours) Assert.DoesNotContain(h.ScoredCombinations, c => c.Kind == CombinationKind.FourOfAKind);
                if (!hundred) Assert.DoesNotContain(h.ScoredCombinations, c => c.Kind == CombinationKind.Hundred);
            }
        }
    }

    [Theory]
    [InlineData("greedy", "random")]
    [InlineData("expert", "greedy")]
    public void Without_no_trump_nobody_ever_plays_a_boy_hand(string bot0, string bot1)
    {
        var rules = RuleSet.Default with { AllowNoTrump = false };
        for (ulong seed = 1; seed <= (bot0 == "expert" ? 1UL : 6UL); seed++)
        {
            var (m, log) = Play(seed, bot0, bot1, rules);
            Assert.True(m.Scores.Max() >= rules.TargetScore);
            Assert.DoesNotContain(log, id => id.Contains("choose:NT"));
            Assert.All(m.History, h => Assert.NotNull(h.Trump));
        }
    }
}
