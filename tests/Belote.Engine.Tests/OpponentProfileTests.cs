using Belote.Live;

namespace Belote.Engine.Tests;

public class OpponentProfileTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly LiveGame Recorded = LiveRecognizer.Recognize(LiveRecognizerTests.Simulate(3, guest: false).Frames);

    private static OpponentGame Game(string id, int day, bool? won, params double[] losses) => new(id, T.AddDays(day), won, Recorded,
        losses.Length == 0 ? null : [.. losses.Select((l, i) => new HandRating(i + 1, new(0, 0, 5), new(l, 0, 5), 0,
            l >= GameRater.MistakeFrom ? [new RatedMistake(Side.Top, i + 1, 1, "play:9C", "play:AC", l), new RatedMistake(Side.Bottom, i + 1, 1, "play:9C", "play:AC", 50)] : []))]);

    [Fact]
    public void EveryHandCountsTheSameAndTheResultsAreApart()
    {
        // it lost to the person twice, but its play is what is rated
        var p = OpponentProfiles.Of("100000001", [Game("1", 0, true, 6), Game("2", 1, true, 0, 0, 0, 0, 0), Game("3", 2, null)]);
        Assert.Equal((3, 2, 0, 6), (p.Games, p.Won, p.Lost, p.Hands));
        Assert.Equal(1.0, p.Loss);
        Assert.Equal(["3", "2", "1"], p.History.Select(h => h.Game));
        Assert.Null(p.History[0].Loss);
        Assert.Equal(("1", 6.0), (p.Mistakes.Single().Game, p.Mistakes.Single().Mistake.Loss));
    }

    [Fact]
    public void TheRatingGetsSurerWithEveryHand()
    {
        double[] Hands(int n) => [.. Enumerable.Range(0, n).Select(i => i % 2 == 0 ? 0.0 : 6)];
        var one = OpponentProfiles.Of("1", [Game("1", 0, true, Hands(5))]);
        var some = OpponentProfiles.Of("1", [Game("1", 0, true, Hands(25))]);
        var many = OpponentProfiles.Of("1", [Game("1", 0, true, Hands(80))]);
        Assert.Equal(("low", "medium", "high"), (one.Certainty, some.Certainty, many.Certainty));
        // equal hands do not make one game certain
        Assert.Equal("low", OpponentProfiles.Of("1", [Game("1", 0, true, 1, 1, 1, 1)]).Certainty);
    }

    [Fact]
    public void NothingRatedYetHasNoLevel()
    {
        var p = OpponentProfiles.Of("1", [Game("1", 0, false)]);
        Assert.Equal((1, 1, 0), (p.Games, p.Lost, p.Hands));
        Assert.Null(p.Level);
        Assert.Null(p.Margin);
        Assert.Null(p.Certainty);
    }

    [Fact]
    public void WhoTakesIsCountedForBothSides()
    {
        var p = OpponentProfiles.Of("1", [Game("1", 0, true), Game("2", 1, true)]);
        Assert.Equal(p.Me.Hands, p.Opponent.Hands);
        Assert.Equal(p.Me.Hands, p.Me.Took + p.Opponent.Took);
        Assert.True(p.Me.Hands >= 2);
    }
}
