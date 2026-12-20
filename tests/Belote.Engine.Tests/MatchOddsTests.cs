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

    [Fact]
    public void Profile_follows_the_combination_settings()
    {
        Assert.Equal(OddsProfile.AllCombinations, MatchOdds.ProfileOf(RuleSet.Default));
        Assert.Equal(OddsProfile.AllCombinations, MatchOdds.ProfileOf(RuleSet.Default with { FourOfAKindEnabled = false }));
        Assert.Equal(OddsProfile.AllCombinations, MatchOdds.ProfileOf(RuleSet.Default with { CombinationsEnabled = false }));
        Assert.Equal(OddsProfile.NoHundredNoFours,
            MatchOdds.ProfileOf(RuleSet.Default with { FourOfAKindEnabled = false, HundredEnabled = false }));
    }

    [Fact]
    public void Profile_without_the_no_trump_game()
    {
        Assert.Equal(OddsProfile.WithoutNoTrumpGame, MatchOdds.ProfileOf(RuleSet.Default with { AllowNoTrump = false }));
        // Not measured together: the combinations decide, else the default table.
        Assert.Equal(OddsProfile.NoHundredNoFours,
            MatchOdds.ProfileOf(RuleSet.Default with { AllowNoTrump = false, FourOfAKindEnabled = false, HundredEnabled = false }));
        Assert.Equal(OddsProfile.AllCombinations,
            MatchOdds.ProfileOf(RuleSet.Default with { AllowNoTrump = false, CombinationsEnabled = false }));
    }

    [Theory]
    [InlineData(OddsProfile.NoHundredNoFours)]
    [InlineData(OddsProfile.WithoutNoTrumpGame)]
    public void Measured_profile_is_a_valid_distribution(OddsProfile p)
    {
        var source = p == OddsProfile.NoHundredNoFours ? MatchOdds.HandOutcomesNoHundredNoFours : MatchOdds.HandOutcomesWithoutNoTrumpGame;
        Assert.True(source.Sum(o => o.Count) >= 4000);
        Assert.All(source, o =>
        {
            Assert.True(o.Elder + o.Dealer >= 1);
            Assert.True(o.Count > 0);
        });
        foreach (var target in new[] { 51, 101 })
        {
            Assert.InRange(MatchOdds.UnitsPerChance(target, p), 30, 1000);
            Assert.Equal(1.0, MatchOdds.WinChance(target + 1, target - 10, true, target, p));
            for (var a = 0; a < target; a += 7)
                for (var b = 0; b < target; b += 7)
                {
                    var w = MatchOdds.WinChance(a, b, true, target, p);
                    Assert.InRange(w, 0, 1);
                    Assert.Equal(1.0, w + MatchOdds.WinChance(b, a, false, target, p), 9);
                    Assert.True(MatchOdds.WinChance(a + 1, b, true, target, p) >= w - 1e-12);
                    Assert.True(MatchOdds.WinChance(a, b + 1, true, target, p) <= w + 1e-12);
                }
        }
        // It is a different measurement, so the table differs from the one with all combinations.
        Assert.NotEqual(MatchOdds.UnitsPerChance(Target), MatchOdds.UnitsPerChance(Target, p));
    }
}
