using Belote.Engine;
using Belote.Live;

namespace Belote.Engine.Tests;

public class LiveResultTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A last hand taken by the bottom player (trump hearts) who won <paramref name="played"/> tricks; the bar stands at <paramref name="bar"/>.</summary>
    private static LiveGame Game((int, int) bar, int played = 9, int target = 51, Side? outOfTime = null, params LiveCall[] calls)
    {
        var lead = Deck.Standard24.Where(c => c.Suit is Suit.Hearts or Suit.Spades).Take(9).ToList();
        var answer = Deck.Standard24.Where(c => c.Suit is Suit.Clubs or Suit.Diamonds).Take(9).ToList();
        var tricks = Enumerable.Range(0, played).Select(i => new LiveTrick(i + 1, Side.Bottom, lead[i], answer[i], Side.Bottom, true)).ToList();
        var hand = new LiveHand(1, false, null, Side.Bottom, [], Side.Bottom, true, Suit.Hearts, "", calls, null, null, [], tricks,
            false, played < 9, null, null, bar, bar, T, T, []);
        return new LiveGame("1", false, 1, [hand]) { Target = target, OutOfTime = outOfTime };
    }

    [Fact]
    public void LastHandIsCountedBecauseThePageLeavesBeforeItsScore()
    {
        var r = LiveResults.Of(Game((40, 45)))!; // capot of the taker: +21
        Assert.Equal((61, 45, Side.Bottom, false), (r.Bottom, r.Top, r.Winner, r.Sure));
        Assert.Null(LiveResults.Of(Game((40, 45), target: 101))!.Winner); // the match goes on
    }

    [Fact]
    public void ThrownCardsGiveTheRestToTheOtherSide()
    {
        var r = LiveResults.Of(Game((34, 34), 4, 51, null, new LiveCall(Side.Top, LiveRecognizer.Concede, T)))!;
        Assert.Equal((55, 34, Side.Bottom), (r.Bottom, r.Top, r.Winner));
    }

    [Fact]
    public void SurrenderAndTimeDecideWhateverTheScore()
    {
        Assert.Equal(Side.Top, LiveResults.Of(Game((48, 12), 2, 51, null, new LiveCall(Side.Bottom, LiveRecognizer.Surrender, T)))!.Winner);
        Assert.Equal(Side.Bottom, LiveResults.Of(Game((12, 48), 2, 51, Side.Top))!.Winner);
    }

    [Fact]
    public void StoppedInTheMiddleHasNoWinner() => Assert.Null(LiveResults.Of(Game((48, 12), 2))!.Winner);

    [Fact]
    public void FinalScoreOnTheBarIsTaken()
    {
        var r = LiveResults.Of(Game((30, 55)))!;
        Assert.Equal((30, 55, Side.Top, true), (r.Bottom, r.Top, r.Winner, r.Sure));
    }
}
