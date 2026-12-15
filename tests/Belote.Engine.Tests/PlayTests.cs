using Belote.Engine;
using static Belote.Engine.Tests.T;

namespace Belote.Engine.Tests;

public class PlayTests
{
    private const Suit H = Suit.Hearts;

    private static string Legal(string hand, string trick) =>
        string.Join(" ", BeloteGame.LegalCards(Cs(hand), Cs(trick), H).Select(c => c.Code));

    [Fact]
    public void Lead_any_card() => Assert.Equal("9S AD JH", Legal("9S AD JH", ""));

    [Fact]
    public void Must_follow_plain_suit_without_beating() => Assert.Equal("9S QS", Legal("9S QS AH AD", "AS"));

    [Fact]
    public void No_suit_must_trump() => Assert.Equal("QH 9H", Legal("QH 9H AD", "AS"));

    [Fact]
    public void No_suit_no_trump_any_card() => Assert.Equal("9C AD", Legal("9C AD", "AS"));

    [Fact]
    public void Trump_led_must_overtrump_when_possible() => Assert.Equal("9H", Legal("QH 9H AS", "AH"));

    [Fact]
    public void Trump_led_any_trump_when_cannot_overtrump() => Assert.Equal("QH KH", Legal("QH KH AS", "JH"));

    [Fact]
    public void Trump_led_no_trump_any_card() => Assert.Equal("AS 9C", Legal("AS 9C", "JH"));

    [Fact]
    public void Belote_is_offered_with_king_or_queen_of_trump_when_holding_both()
    {
        var m = MatchWhere(x =>
        {
            if (x.Hand.Upcard.Rank == Rank.Jack) return false;
            var after = BeloteGame.Apply(x, x.Hand.Elder, "take");
            var trump = after.Hand.Trump!.Value;
            return after.Hand.Hands[after.Hand.Elder].Contains(new Card(Rank.King, trump))
                && after.Hand.Hands[after.Hand.Elder].Contains(new Card(Rank.Queen, trump));
        });
        m = BeloteGame.Apply(m, m.Hand.Elder, "take");
        var trumpCode = Card.SuitCode(m.Hand.Trump!.Value);
        var ids = BeloteGame.LegalActions(m, m.Hand.Elder).Select(a => a.Id).ToList();
        Assert.Contains($"play:K{trumpCode}+belote", ids);
        Assert.Contains($"play:Q{trumpCode}+belote", ids);

        var after = BeloteGame.Apply(m, m.Hand.Elder, $"play:K{trumpCode}+belote");
        Assert.Equal(m.Hand.Elder, after.Hand.BeloteSeat);
    }

    [Fact]
    public void Declarations_in_first_trick_shown_in_second_and_resolved_after_it()
    {
        var m = MatchWhere(x => x.Hand.Upcard.Rank != Rank.Jack
            && Combinations.Find(BeloteGame.Apply(x, x.Hand.Elder, "take").Hand.Hands[x.Hand.Elder], x.Rules).Count > 0);
        m = BeloteGame.Apply(m, m.Hand.Elder, "take");
        var elder = m.Hand.Elder;
        var declare = BeloteGame.LegalActions(m, elder).First(a => a.Type == ActionTypes.Declare);
        m = BeloteGame.Apply(m, elder, declare.Id);
        Assert.DoesNotContain(BeloteGame.LegalActions(m, elder), a => a.Id == declare.Id);

        // The opponent sees the kind but not the cards before the first trick is over.
        var oppView = PlayerView.For(m, 1 - elder);
        Assert.Null(oppView.Declarations[elder][0].Cards);
        Assert.NotNull(PlayerView.For(m, elder).Declarations[elder][0].Cards);

        m = BeloteGame.Apply(m, elder, BeloteGame.LegalActions(m, elder).First(a => a.Type == ActionTypes.Play).Id);
        var dealer = 1 - elder;
        m = BeloteGame.Apply(m, dealer, BeloteGame.LegalActions(m, dealer).Last(a => a.Type == ActionTypes.Play && a.Belote != true).Id);

        // Second trick: not resolved yet, the declarer shows before playing.
        Assert.False(m.Hand.DeclarationsResolved);
        Assert.DoesNotContain(BeloteGame.LegalActions(m, m.ToAct!.Value), a => a.Type == ActionTypes.Declare);
        m = PlayUntil(m, s => s.ToAct == elder);
        Assert.Contains(BeloteGame.LegalActions(m, elder), a => a.Id == "show");
        m = BeloteGame.Apply(m, elder, "show");
        Assert.NotNull(PlayerView.For(m, dealer).Declarations[elder][0].Cards);
        m = PlayUntil(m, s => s.Hand.Tricks.Length == 2);

        Assert.True(m.Hand.DeclarationsResolved);
        Assert.Equal(elder, m.Hand.DeclarationWinner);
    }

    [Fact]
    public void Declaration_not_shown_does_not_count()
    {
        // Nobody shows: nothing counts. (The elder's tierce is declared; the dealer's is set directly.)
        var m = MatchWhere(x => x.Hand.Upcard.Rank != Rank.Jack
            && Combinations.Find(BeloteGame.Apply(x, x.Hand.Elder, "take").Hand.Hands[x.Hand.Elder], x.Rules).Count > 0);
        m = BeloteGame.Apply(m, m.Hand.Elder, "take");
        var elder = m.Hand.Elder;
        m = BeloteGame.Apply(m, elder, BeloteGame.LegalActions(m, elder).First(a => a.Type == ActionTypes.Declare).Id);
        var dealer = 1 - elder;
        m = m with { Hand = m.Hand with { Declared = m.Hand.Declared.SetItem(dealer, m.Hand.Declared[elder]) } };
        m = PlayUntil(m, s => s.Hand.Tricks.Length == 3); // plays cards only, never "show"
        Assert.True(m.Hand.DeclarationsResolved);
        Assert.Null(m.Hand.DeclarationWinner);
    }

    /// <summary>Plays the first legal card (no declarations / showing / Belote) until the condition holds.</summary>
    private static MatchState PlayUntil(MatchState m, Func<MatchState, bool> done)
    {
        while (!done(m))
        {
            var seat = m.ToAct!.Value;
            m = BeloteGame.Apply(m, seat, BeloteGame.LegalActions(m, seat).First(a => a.Type == ActionTypes.Play && a.Belote != true).Id);
        }
        return m;
    }

    [Fact]
    public void Player_view_hides_opponent_hand_and_stock()
    {
        var match = MatchWhere(x => x.Hand.Upcard.Rank != Rank.Jack);
        var view = PlayerView.For(match, 0);
        var json = System.Text.Json.JsonSerializer.Serialize(view);
        foreach (var hidden in match.Hand.Hands[1].Concat(match.Hand.Stock))
            Assert.DoesNotContain($"\"{hidden.Code}\"", json);
        Assert.Equal(6, view.OpponentCardCount);
    }

    [Fact]
    public void Forfeit_ends_the_match()
    {
        var m = BeloteGame.Forfeit(BeloteGame.NewMatch(1), loser: 0, "timeout");
        Assert.Equal(MatchPhase.MatchOver, m.Phase);
        Assert.Equal(1, m.Winner);
        Assert.Null(m.ToAct);
    }
}
