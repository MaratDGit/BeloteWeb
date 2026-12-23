using Belote.Live;

namespace Belote.Engine.Tests;

public class GameRaterTests
{
    private static HandRating Hand(int n, double me, double opp, int result, params RatedMistake[] mistakes) => new(n, new(me, 0, 5), new(opp - 1, 1, 5), result, mistakes);

    [Fact]
    public void TheResultIsSplitIntoPlayAndCards()
    {
        // the opponent gave away 4 a hand, the person nothing, and still lost by 2: the cards took 6
        var r = GameRater.Combine([Hand(1, 0, 4, -2), Hand(2, 0, 5, -5), Hand(3, 0, 3, 1)], 5);
        Assert.Equal((3, 5), (r.Hands, r.Of));
        Assert.Equal(-2, r.Result);
        Assert.Equal(-6, r.Luck);
        Assert.Equal(("strong", "weak"), (r.Bottom!.Level, r.Top!.Level));
        Assert.Equal((4, 3, 1), (r.Top.Loss, r.Top.Play, r.Top.Bid));
    }

    [Fact]
    public void FewHandsHaveNoLevelAndNoneNoRating()
    {
        Assert.Null(GameRater.Combine([Hand(1, 0, 9, 3), Hand(2, 0, 9, 3)], 2).Top!.Level);
        var none = GameRater.Combine([], 4);
        Assert.Null(none.Top);
        Assert.Equal(0, none.Hands);
    }

    [Fact]
    public void TheBiggestMistakesOfEachSideAreKept()
    {
        RatedMistake M(Side s, double loss) => new(s, 1, 2, "play:9C", "play:AC", loss);
        var r = GameRater.Combine([Hand(1, 0, 0, 0, M(Side.Top, 2), M(Side.Top, 9), M(Side.Top, 3), M(Side.Top, 5), M(Side.Bottom, 1.6))], 1);
        Assert.Equal([9, 5, 3], r.Mistakes.Where(m => m.Side == Side.Top).Select(m => m.Loss));
        Assert.Single(r.Mistakes, m => m.Side == Side.Bottom);
    }

    [Fact]
    public void ARecognisedHandIsRatedTheSameEveryTime()
    {
        for (var seed = 1UL; seed <= 30; seed++)
        {
            var hand = LiveRecognizer.Recognize(LiveRecognizerTests.Simulate(seed, guest: false).Frames).Hands[0];
            if (GameRater.RateHand(hand, RuleSet.Default, 7, 20, 5) is not { } a) continue;
            var b = GameRater.RateHand(hand, RuleSet.Default, 7, 20, 5)!;
            Assert.Equal((a.Bottom, a.Top, a.Result), (b.Bottom, b.Top, b.Result));
            Assert.Equal(a.Mistakes, b.Mistakes);
            Assert.All(a.Mistakes, m => Assert.True(m.Loss >= GameRater.MistakeFrom));
            return;
        }
        Assert.Fail("no hand to rate");
    }
}
