using Belote.Engine;

namespace Belote.Engine.Tests;

public class PlayInferenceTests
{
    /// <summary>Seat 0's view in a hearts game after the given completed tricks (only what PlayLikelihood reads).</summary>
    private static PlayerView View(params TrickView[] tricks) => new()
    {
        Seat = 0, Version = 0, Phase = nameof(MatchPhase.Playing), HandNumber = 1, Dealer = 1, Elder = 0,
        Hand = [], OpponentCardCount = 2, StockCount = 6, Trump = "H", Contractor = 0, Leader = 0,
        CurrentTrick = [], TricksWon = [0, 0], CardPointsTaken = [0, 0],
        Declarations = [[], []], Shown = [false, false], Scores = [0, 0], TargetScore = 51,
        Rules = RuleSet.Default, History = [], Tricks = tricks, Events = [], LegalActions = [],
    };

    [Fact]
    public void No_tricks_no_evidence()
    {
        Assert.Equal(1.0, ExpertBot.PlayLikelihood(View(), T.Cs("KD 9C"), Suit.Hearts, 4.0));
    }

    [Fact]
    public void Throwing_a_ten_when_a_nine_was_there_is_unlikely()
    {
        // I led AS, the opponent (no spades, no trumps) threw 10D and lost the trick.
        var view = View(new TrickView(0, ["AS", "10D"], 0, 21));
        var hadNine = ExpertBot.PlayLikelihood(view, T.Cs("KD 9C"), Suit.Hearts, 4.0);   // it held 9C (0 points)
        var onlyAces = ExpertBot.PlayLikelihood(view, T.Cs("AD AC"), Suit.Hearts, 4.0);  // 10D was its cheapest
        Assert.True(onlyAces > 2 * hadNine, $"aces {onlyAces}, nine {hadNine}");
    }

    [Fact]
    public void Winning_or_forced_plays_say_nothing()
    {
        // The opponent beat my lead: no "cheapest loser" evidence.
        var won = View(new TrickView(0, ["9S", "AS"], 1, 11));
        Assert.Equal(1.0, ExpertBot.PlayLikelihood(won, T.Cs("KD 9C"), Suit.Hearts, 4.0));
        // It had to follow with its only spade: one legal loser, no choice.
        var forced = View(new TrickView(0, ["AS", "QS"], 0, 14));
        Assert.Equal(1.0, ExpertBot.PlayLikelihood(forced, T.Cs("KD 9C"), Suit.Hearts, 4.0));
    }
}
