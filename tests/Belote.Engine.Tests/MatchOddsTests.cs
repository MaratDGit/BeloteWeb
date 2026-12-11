using Belote.Engine;

namespace Belote.Engine.Tests;

public class MatchOddsTests
{
    private const int Target = 51;

    [Fact]
    public void Hand_outcomes_are_present_and_every_hand_gives_units()
    {
        Assert.NotEmpty(MatchOdds.HandOutcomes);
        Assert.All(MatchOdds.HandOutcomes, o =>
        {
            Assert.True(o.Elder + o.Dealer >= 1);
            Assert.True(o.Count > 0);
        });
    }

    [Fact]
    public void Final_scores_are_certain()
    {
        Assert.Equal(1.0, MatchOdds.WinChance(52, 40, true, Target));
        Assert.Equal(0.0, MatchOdds.WinChance(40, 55, false, Target));
        Assert.Equal(1.0, MatchOdds.WinChance(60, 55, false, Target));
        var tie = MatchOdds.WinChance(55, 55, true, Target);
        Assert.InRange(tie, 0.2, 0.8);
    }

    [Fact]
    public void Chances_are_symmetric_between_the_players()
    {
        // My chance when I deal = 1 − the opponent's chance when it is the one who does not deal, with the scores swapped.
        for (var a = 0; a < Target; a += 5)
            for (var b = 0; b < Target; b += 5)
                Assert.Equal(1.0, MatchOdds.WinChance(a, b, true, Target) + MatchOdds.WinChance(b, a, false, Target), 9);
    }

    [Fact]
    public void More_points_never_hurt()
    {
        for (var d = 0; d < 2; d++)
            for (var a = 0; a <= Target + 5; a++)
                for (var b = 0; b <= Target + 5; b++)
                {
                    var w = MatchOdds.WinChance(a, b, d == 1, Target);
                    Assert.InRange(w, 0, 1);
                    Assert.True(MatchOdds.WinChance(a + 1, b, d == 1, Target) >= w - 1e-12, $"{a + 1}:{b} < {a}:{b}");
                    Assert.True(MatchOdds.WinChance(a, b + 1, d == 1, Target) <= w + 1e-12, $"{a}:{b + 1} > {a}:{b}");
                }
    }

    [Fact]
    public void Scale_is_about_units_at_the_start()
    {
        var k = MatchOdds.UnitsPerChance(Target);
        Assert.InRange(k, 30, 400);
        Assert.InRange(MatchOdds.UnitsPerChance(101), k, 1000); // a longer match: one hand matters less
    }
}
