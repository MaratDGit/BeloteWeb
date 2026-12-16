using Belote.Engine;
using Xunit;

namespace Belote.Engine.Tests;

public class ExpertOptionsTests
{
    [Fact]
    public void Defaults_survive_clamping()
    {
        Assert.Equal(ExpertOptions.Default, ExpertOptions.Default.Clamped());
    }

    [Fact]
    public void Clamping_limits_wild_values()
    {
        var o = new ExpertOptions { PlaySamples = 1_000_000, BidSamples = -5, BidMargin = double.NaN, InfoSetTricks = 99, SafeTrumpMargin = -3 }.Clamped();
        Assert.Equal(2000, o.PlaySamples);
        Assert.Equal(10, o.BidSamples);
        Assert.True(double.IsFinite(o.BidMargin));
        Assert.Equal(9, o.InfoSetTricks);
        Assert.Equal(0, o.SafeTrumpMargin);
    }

    [Fact]
    public void Default_options_make_the_default_bot()
    {
        var bot = ExpertOptions.Default.ToBot(1);
        var plain = new ExpertBot(1);
        Assert.Equal(plain.BidMargin, bot.BidMargin);
        Assert.Equal(plain.ModelPass, bot.ModelPass);
        Assert.Equal(plain.KeepLastTrumpMargin, bot.KeepLastTrumpMargin);
        Assert.Equal(plain.SpareTrumpMargin, bot.SpareTrumpMargin);
        Assert.Equal(plain.SafeTrumpMargin, bot.SafeTrumpMargin);
        Assert.Equal(plain.DrawTrumpMargin, bot.DrawTrumpMargin);
        Assert.Equal(plain.OpponentTakeThreshold, bot.OpponentTakeThreshold);
        Assert.Equal(plain.InfoSetTricks, bot.InfoSetTricks);
        Assert.Equal(plain.RunInference, bot.RunInference);
    }
}

public class MatchOdds201Tests
{
    [Fact]
    public void Win_chance_works_for_target_201()
    {
        var even = MatchOdds.WinChance(0, 0, true, 201);
        Assert.InRange(even, 0.4, 0.6);
        Assert.True(MatchOdds.WinChance(150, 50, false, 201) > 0.95);
        Assert.True(MatchOdds.UnitsPerChance(201) > 0);
    }
}
