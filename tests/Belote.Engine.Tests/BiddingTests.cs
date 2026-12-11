using Belote.Engine;
using static Belote.Engine.Tests.T;

namespace Belote.Engine.Tests;

public class BiddingTests
{
    private static MatchState NonJack() => MatchWhere(m => m.Hand.Upcard.Rank != Rank.Jack);
    private static MatchState Jack() => MatchWhere(m => m.Hand.Upcard.Rank == Rank.Jack);

    [Fact]
    public void Deal_gives_six_cards_each_and_elder_acts_first()
    {
        var m = NonJack();
        Assert.Equal(6, m.Hand.Hands[0].Length);
        Assert.Equal(6, m.Hand.Hands[1].Length);
        Assert.Equal(11, m.Hand.Stock.Length);
        Assert.Equal(m.Hand.Elder, m.ToAct);
        Assert.Equal("take pass", Ids(BeloteGame.LegalActions(m, m.Hand.Elder)));
        Assert.Empty(BeloteGame.LegalActions(m, m.Hand.Dealer));
    }

    [Fact]
    public void Elder_takes_gets_upcard_plus_two_and_dealer_three()
    {
        var m = NonJack();
        var elder = m.Hand.Elder;
        var up = m.Hand.Upcard;
        var after = BeloteGame.Apply(m, elder, "take");

        Assert.Equal(MatchPhase.Playing, after.Phase);
        Assert.Equal(up.Suit, after.Hand.Trump);
        Assert.Equal(elder, after.Hand.Contractor);
        Assert.Contains(up, after.Hand.Hands[elder]);
        Assert.Equal(9, after.Hand.Hands[elder].Length);
        Assert.Equal(9, after.Hand.Hands[1 - elder].Length);
        Assert.Equal(6, after.Hand.Stock.Length);
        Assert.Equal(elder, after.ToAct); // the dealer's opponent leads
        Assert.Equal(1, after.Version);
    }

    [Fact]
    public void Dealer_may_take_after_elder_passes()
    {
        var m = NonJack();
        var after = BeloteGame.Apply(BeloteGame.Apply(m, m.Hand.Elder, "pass"), m.Hand.Dealer, "take");
        Assert.Equal(m.Hand.Dealer, after.Hand.Contractor);
        Assert.Contains(m.Hand.Upcard, after.Hand.Hands[m.Hand.Dealer]);
        Assert.Equal(9, after.Hand.Hands[m.Hand.Elder].Length);
        Assert.Equal(m.Hand.Elder, after.ToAct);
    }

    [Fact]
    public void Both_pass_then_elder_may_name_another_suit_with_or_without_upcard_or_pass()
    {
        var m = NonJack();
        m = BeloteGame.Apply(m, m.Hand.Elder, "pass");
        m = BeloteGame.Apply(m, m.Hand.Dealer, "pass");
        Assert.Equal(BiddingRound.Second, m.Hand.Round);

        var actions = BeloteGame.LegalActions(m, m.Hand.Elder);
        var upSuit = Card.SuitCode(m.Hand.Upcard.Suit);
        Assert.DoesNotContain(actions, a => a.Suit == upSuit);
        Assert.Equal(9, actions.Count); // (3 suits + "бой") × (take / not) + pass
        Assert.Contains(actions, a => a.Id == "pass");
        Assert.Contains(actions, a => a.Id == "choose:NT+take");
    }

    [Fact]
    public void Dealer_must_choose_when_elder_passes_twice()
    {
        var m = NonJack();
        m = BeloteGame.Apply(m, m.Hand.Elder, "pass");
        m = BeloteGame.Apply(m, m.Hand.Dealer, "pass");
        m = BeloteGame.Apply(m, m.Hand.Elder, "pass");
        var actions = BeloteGame.LegalActions(m, m.Hand.Dealer);
        Assert.Equal(8, actions.Count);
        Assert.DoesNotContain(actions, a => a.Id == "pass");
    }

    [Fact]
    public void Choosing_without_upcard_leaves_it_out_and_both_get_nine()
    {
        var m = NonJack();
        m = BeloteGame.Apply(m, m.Hand.Elder, "pass");
        m = BeloteGame.Apply(m, m.Hand.Dealer, "pass");
        var choose = BeloteGame.LegalActions(m, m.Hand.Elder).First(a => a.TakeUpcard == false);
        var after = BeloteGame.Apply(m, m.Hand.Elder, choose.Id);

        Assert.Equal(Card.ParseSuit(choose.Suit!), after.Hand.Trump);
        Assert.False(after.Hand.UpcardTaken);
        Assert.DoesNotContain(m.Hand.Upcard, after.Hand.Hands[0].Concat(after.Hand.Hands[1]));
        Assert.Equal(9, after.Hand.Hands[0].Length);
        Assert.Equal(9, after.Hand.Hands[1].Length);
    }

    [Fact]
    public void Choosing_with_upcard_gives_it_to_the_chooser()
    {
        var m = NonJack();
        m = BeloteGame.Apply(m, m.Hand.Elder, "pass");
        m = BeloteGame.Apply(m, m.Hand.Dealer, "pass");
        m = BeloteGame.Apply(m, m.Hand.Elder, "pass");
        var choose = BeloteGame.LegalActions(m, m.Hand.Dealer).First(a => a.TakeUpcard == true);
        var after = BeloteGame.Apply(m, m.Hand.Dealer, choose.Id);
        Assert.Contains(m.Hand.Upcard, after.Hand.Hands[m.Hand.Dealer]);
        Assert.Equal(m.Hand.Dealer, after.Hand.Contractor);
    }

    [Fact]
    public void No_trump_can_be_named_in_the_second_round()
    {
        var m = NonJack();
        m = BeloteGame.Apply(m, m.Hand.Elder, "pass");
        m = BeloteGame.Apply(m, m.Hand.Dealer, "pass");
        var after = BeloteGame.Apply(m, m.Hand.Elder, "choose:NT");
        Assert.True(after.Hand.NoTrump);
        Assert.Null(after.Hand.Trump);
        Assert.Equal("NT", PlayerView.For(after, 0).Trump);

        var noNt = BeloteGame.NewMatch(m.Seed, RuleSet.Default with { AllowNoTrump = false });
        noNt = BeloteGame.Apply(noNt, noNt.Hand.Elder, "pass");
        noNt = BeloteGame.Apply(noNt, noNt.Hand.Dealer, "pass");
        Assert.DoesNotContain(BeloteGame.LegalActions(noNt, noNt.Hand.Elder), a => a.Suit == "NT");
    }

    [Fact]
    public void Offered_jack_must_be_taken_by_dealer_after_elder_passes()
    {
        var m = Jack();
        m = BeloteGame.Apply(m, m.Hand.Elder, "pass");
        Assert.Equal("take", Ids(BeloteGame.LegalActions(m, m.Hand.Dealer)));
        Assert.Throws<RuleViolationException>(() => BeloteGame.Apply(m, m.Hand.Dealer, "pass"));
    }

    [Fact]
    public void Acting_out_of_turn_or_illegal_id_is_rejected()
    {
        var m = NonJack();
        Assert.Throws<RuleViolationException>(() => BeloteGame.Apply(m, m.Hand.Dealer, "take"));
        Assert.Throws<RuleViolationException>(() => BeloteGame.Apply(m, m.Hand.Elder, "play:9H"));
    }
}
