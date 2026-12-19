using System.Collections.Immutable;
using Belote.Engine;
using static Belote.Engine.Tests.T;

namespace Belote.Engine.Tests;

public class ScoringTests
{
    private static readonly RuleSet Rules = RuleSet.FullPoints;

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
    public void Contractor_not_ahead_gets_nothing_and_opponent_gets_full_total_tie_included()
    {
        var h = FinishedHand(0, Suit.Hearts, (0, 40), (1, 30), (1, 20)); // 40 vs 60
        var r = BeloteGame.ScoreHand(h, Rules, [10, 20]);
        Assert.False(r.ContractorWon);
        Assert.Equal(new[] { 0, 162 }, r.HandScore.ToArray());
        Assert.Equal(new[] { 10, 182 }, r.TotalAfter.ToArray());

        var tie = FinishedHand(0, Suit.Hearts, (0, 40), (1, 30)); // 40 vs 40
        Assert.False(BeloteGame.ScoreHand(tie, Rules with { TieGoesToContractor = false }, Zero).ContractorWon);
    }

    [Fact]
    public void A_tie_wins_for_the_contractor()
    {
        // 72 : 72 in tens (owner's example): the opponent gets 7, the contractor 16 − 7 = 9.
        var h = FinishedHand(0, Suit.Hearts, (1, 72), (0, 62)); // + last trick 10 → 72 : 72, the rest stays in the stock
        var r = BeloteGame.ScoreHand(h, RuleSet.Default, Zero);
        Assert.True(r.ContractorWon);
        Assert.Equal(new[] { 9, 7 }, r.HandScore.ToArray());
        // With combinations: 52 + tierce 20 = 72 : 72.
        var tierce = Combinations.Find(Cs("JH QH KH"), RuleSet.Default).Single();
        var withCombo = FinishedHand(0, Suit.Hearts, (1, 72), (0, 42)) with { Declared = [[tierce], []], DeclarationWinner = 0 };
        var rc = BeloteGame.ScoreHand(withCombo, RuleSet.Default, Zero);
        Assert.True(rc.ContractorWon);
        Assert.Equal(new[] { 16 - 7 + 2, 7 }, rc.HandScore.ToArray());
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
        // 40 + 20 = 60 vs 60 → with the older tie rule the contractor loses, the combination goes to the opponent with the full total.
        var r = BeloteGame.ScoreHand(h, Rules with { TieGoesToContractor = false }, Zero);
        Assert.False(r.ContractorWon);
        Assert.Equal(new[] { 0, 162 + 20 }, r.HandScore.ToArray());
    }

    [Fact]
    public void A_losing_contractor_loses_its_belote_to_the_opponent()
    {
        var h = FinishedHand(0, Suit.Hearts, (0, 10), (1, 80)) with { BeloteSeat = 0 };
        var r = BeloteGame.ScoreHand(h, Rules, Zero);
        Assert.False(r.ContractorWon);
        Assert.Equal(new[] { 0, 182 }, r.HandScore.ToArray());
    }

    [Fact]
    public void Belote_stays_with_declarer_in_a_lost_hand_when_the_rule_is_off()
    {
        var h = FinishedHand(0, Suit.Hearts, (0, 10), (1, 80)) with { BeloteSeat = 0 };
        var r = BeloteGame.ScoreHand(h, Rules with { ContractorLosesBelote = false }, Zero);
        Assert.Equal(new[] { 20, 162 }, r.HandScore.ToArray());
    }

    [Fact]
    public void The_opponents_belote_stays_with_it_when_the_contractor_loses()
    {
        var h = FinishedHand(0, Suit.Hearts, (0, 10), (1, 80)) with { BeloteSeat = 1 };
        Assert.Equal(new[] { 0, 182 }, BeloteGame.ScoreHand(h, Rules, Zero).HandScore.ToArray());
    }

    [Fact]
    public void Capot_can_add_to_the_total()
    {
        var h = FinishedHand(0, Suit.Hearts, (0, 60), (0, 40));
        var r = BeloteGame.ScoreHand(h, Rules with { CapotAddsToTotal = true }, Zero);
        Assert.True(r.ContractorWon);
        Assert.Equal(new[] { 162 + 21, 0 }, r.HandScore.ToArray());
    }

    [Fact]
    public void Tens_by_default_winner_gets_16_minus_opponent_tens()
    {
        var h = FinishedHand(0, Suit.Hearts, (0, 50), (1, 30), (0, 40), (1, 25)); // 90 vs 65 → 6 tens for the opponent
        var r = BeloteGame.ScoreHand(h, RuleSet.Default, Zero);
        Assert.Equal(new[] { 10, 6 }, r.HandScore.ToArray());
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 0)]
    [InlineData(5, 0)]
    [InlineData(6, 1)]
    [InlineData(64, 6)]
    [InlineData(65, 6)]
    [InlineData(66, 7)]
    [InlineData(20, 2)]
    [InlineData(162, 16)]
    [InlineData(155, 15)]
    [InlineData(156, 16)]
    public void Tens_round_up_only_from_six(int points, int tens) =>
        Assert.Equal(tens, RuleSet.Default.ToUnits(points));

    [Fact]
    public void Tens_opponent_66_rounds_up()
    {
        var h = FinishedHand(0, Suit.Hearts, (0, 50), (1, 30), (0, 40), (1, 26)); // 90 vs 66 → 7 tens for the opponent
        var r = BeloteGame.ScoreHand(h, RuleSet.Default, Zero);
        Assert.Equal(new[] { 9, 7 }, r.HandScore.ToArray());
    }

    [Fact]
    public void Tens_lost_hand_gives_16_plus_combinations_of_both_and_the_contractors_belote()
    {
        var hundred = Combinations.Find(Cs("9S 10S JS QS KS"), Rules).Single();
        var h = FinishedHand(0, Suit.Hearts, (0, 10), (1, 80)) with
        {
            Declared = [[hundred], []],
            DeclarationWinner = 0,
            BeloteSeat = 0,
        };
        // 10 + 100 + 20 = 130 vs 80 + 10 = 90 → the contractor WINS here; make the opponent stronger:
        h = h with { Tricks = [.. h.Tricks, new Trick(0, [], 1, 60)] }; // 130 vs 150
        var r = BeloteGame.ScoreHand(h, RuleSet.Default, Zero);
        Assert.False(r.ContractorWon);
        Assert.Equal(new[] { 0, 16 + 10 + 2 }, r.HandScore.ToArray());
    }

    [Fact]
    public void Tens_capot_gives_21_instead_of_16_plus_combinations()
    {
        var tierce = Combinations.Find(Cs("JH QH KH"), Rules).Single();
        var h = FinishedHand(0, Suit.Hearts, (0, 60), (0, 40)) with { Declared = [[tierce], []], DeclarationWinner = 0 };
        var r = BeloteGame.ScoreHand(h, RuleSet.Default, Zero);
        Assert.Equal(new[] { 21 + 2, 0 }, r.HandScore.ToArray());
    }

    [Fact]
    public void Tens_contractor_capotted_opponent_gets_21()
    {
        var h = FinishedHand(0, Suit.Hearts, (1, 60), (1, 40));
        var r = BeloteGame.ScoreHand(h, RuleSet.Default, Zero);
        Assert.False(r.ContractorWon);
        Assert.Equal(new[] { 0, 21 }, r.HandScore.ToArray());
    }

    [Fact]
    public void HandTotal_null_uses_points_actually_played()
    {
        var h = FinishedHand(0, Suit.Hearts, (0, 50), (1, 30), (0, 40), (1, 32));
        var r = BeloteGame.ScoreHand(h, Rules with { HandTotal = null }, Zero);
        Assert.Equal(new[] { 90, 72 }, r.HandScore.ToArray());

        var lost = FinishedHand(0, Suit.Hearts, (0, 20), (1, 30)); // 20 vs 40
        Assert.Equal(new[] { 0, 60 }, BeloteGame.ScoreHand(lost, Rules with { HandTotal = null }, Zero).HandScore.ToArray());
    }
}
