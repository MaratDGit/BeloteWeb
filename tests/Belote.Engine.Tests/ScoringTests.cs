using System.Collections.Immutable;
using Belote.Engine;
using static Belote.Engine.Tests.T;

namespace Belote.Engine.Tests;

public class ScoringTests
{
    private static readonly RuleSet Rules = RuleSet.Default;

    [Fact]
    public void Contractor_wins_gets_162_minus_opponent_cards()
    {
        // Seat 0: 50 + 40 = 90; seat 1: 30 + 32 + 10 (last trick) = 72.
        var h = FinishedHand(0, Suit.Hearts, (0, 50), (1, 30), (0, 40), (1, 32));
        var r = BeloteGame.ScoreHand(h, Rules, Zero);
        Assert.True(r.ContractorWon);
        Assert.Equal(new[] { 90, 72 }, r.CardPoints.ToArray());
        Assert.Equal([162 - 72, 72], r.HandScore.ToArray());
    }

    [Fact]
    public void Contractor_not_ahead_loses_everything_to_opponent_tie_included()
    {
        var h = FinishedHand(0, Suit.Hearts, (0, 40), (1, 30), (1, 20)); // 40 vs 60
        var r = BeloteGame.ScoreHand(h, Rules, [10, 20]);
        Assert.False(r.ContractorWon);
        Assert.Equal(new[] { 0, 100 }, r.HandScore.ToArray());
        Assert.Equal(new[] { 10, 120 }, r.TotalAfter.ToArray());

        var tie = FinishedHand(0, Suit.Hearts, (0, 40), (1, 30)); // 40 vs 40
        Assert.False(BeloteGame.ScoreHand(tie, Rules, Zero).ContractorWon);
    }

    [Fact]
    public void Combinations_count_for_declaration_winner_and_move_with_a_lost_hand()
    {
        var tierce = Combinations.Find(Cs("JH QH KH"), Rules).Single();
        var h = FinishedHand(0, Suit.Hearts, (0, 40), (1, 50)) with
        {
            Declared = [[tierce], []],
            DeclarationWinner = 0,
        };
        // 40 + 20 = 60 vs 60 → contractor loses, combination goes to the opponent.
        var r = BeloteGame.ScoreHand(h, Rules, Zero);
        Assert.False(r.ContractorWon);
        Assert.Equal(new[] { 0, 120 }, r.HandScore.ToArray());
    }

    [Fact]
    public void Belote_stays_with_declarer_even_when_the_hand_is_lost()
    {
        var h = FinishedHand(0, Suit.Hearts, (0, 10), (1, 80)) with { BeloteSeat = 0 };
        var r = BeloteGame.ScoreHand(h, Rules, Zero);
        Assert.False(r.ContractorWon);
        Assert.Equal(new[] { 20, 100 }, r.HandScore.ToArray());
    }

    [Fact]
    public void Capot_gives_21_to_the_opponent()
    {
        var h = FinishedHand(0, Suit.Hearts, (0, 60), (0, 40));
        var r = BeloteGame.ScoreHand(h, Rules, Zero);
        Assert.True(r.ContractorWon);
        Assert.Equal(new[] { 162 + 21, 0 }, r.HandScore.ToArray());
    }

    [Fact]
    public void Score_unit_10_divides_and_rounds_half_up()
    {
        var h = FinishedHand(0, Suit.Hearts, (0, 50), (1, 30), (0, 40), (1, 25)); // 90 vs 65 → 97 / 65
        var r = BeloteGame.ScoreHand(h, Rules with { ScoreUnit = 10 }, Zero);
        Assert.Equal(new[] { 10, 7 }, r.HandScore.ToArray());
    }

    [Fact]
    public void HandTotal_null_uses_points_actually_played()
    {
        var h = FinishedHand(0, Suit.Hearts, (0, 50), (1, 30), (0, 40), (1, 32));
        var r = BeloteGame.ScoreHand(h, Rules with { HandTotal = null }, Zero);
        Assert.Equal(new[] { 90, 72 }, r.HandScore.ToArray());
    }
}
