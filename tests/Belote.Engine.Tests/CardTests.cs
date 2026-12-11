using Belote.Engine;
using static Belote.Engine.Tests.T;

namespace Belote.Engine.Tests;

public class CardTests
{
    [Fact]
    public void Deck_has_24_distinct_cards()
    {
        Assert.Equal(24, Deck.Standard24.Count);
        Assert.Equal(24, Deck.Standard24.Distinct().Count());
    }

    [Theory]
    [InlineData("9H")]
    [InlineData("10S")]
    [InlineData("JD")]
    [InlineData("AC")]
    public void Card_code_round_trips(string code) => Assert.Equal(code, Card.Parse(code).Code);

    [Fact]
    public void Shuffle_is_deterministic_per_seed()
    {
        Assert.Equal(Deck.Shuffled(42), Deck.Shuffled(42));
        Assert.NotEqual(Deck.Shuffled(42), Deck.Shuffled(43));
        Assert.Equal(24, Deck.Shuffled(7).Distinct().Count());
    }

    [Fact]
    public void Card_points_of_the_deck_are_152_plus_last_trick_162()
    {
        foreach (var trump in Deck.Suits)
            Assert.Equal(152, Deck.Standard24.Sum(c => CardValues.Points(c, trump, RuleSet.Default)));
        // "Бой": ace 19, the total stays 152.
        Assert.Equal(152, Deck.Standard24.Sum(c => CardValues.Points(c, null, RuleSet.Default)));
    }

    [Fact]
    public void Trump_order_is_J_9_A_10_K_Q_and_plain_order_is_A_10_K_Q_J_9()
    {
        var trumps = Cs("QH KH 10H AH 9H JH");
        var plain = Cs("9S JS QS KS 10S AS");
        for (var i = 1; i < 6; i++)
        {
            Assert.True(CardValues.Beats(trumps[i], trumps[i - 1], Suit.Hearts));
            Assert.True(CardValues.Beats(plain[i], plain[i - 1], Suit.Hearts));
        }
    }

    [Fact]
    public void Trick_winner_trump_beats_plain_and_off_suit_loses()
    {
        Assert.Equal(1, CardValues.TrickWinner(Cs("AS QH"), Suit.Hearts));
        Assert.Equal(0, CardValues.TrickWinner(Cs("9S AD"), Suit.Hearts));
        Assert.Equal(1, CardValues.TrickWinner(Cs("9S 10S"), Suit.Hearts));
    }

    [Fact]
    public void Ace_is_11_with_a_trump_suit_and_19_in_no_trump()
    {
        Assert.Equal(11, CardValues.Points(C("AS"), Suit.Hearts, RuleSet.Default));
        Assert.Equal(11, CardValues.Points(C("AH"), Suit.Hearts, RuleSet.Default));
        Assert.Equal(19, CardValues.Points(C("AS"), null, RuleSet.Default));
        Assert.Equal(2, CardValues.Points(C("JS"), null, RuleSet.Default));
    }

    [Fact]
    public void No_trump_trick_is_won_by_the_highest_card_of_the_led_suit()
    {
        Assert.Equal(0, CardValues.TrickWinner(Cs("9S JH"), null));
        Assert.Equal(1, CardValues.TrickWinner(Cs("10S AS"), null));
    }
}
