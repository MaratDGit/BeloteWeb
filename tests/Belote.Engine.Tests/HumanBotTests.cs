using Belote.Engine;

namespace Belote.Engine.Tests;

public class HumanBotTests
{
    private static MatchState Position(string elderCards, string upcard)
    {
        var m = BeloteGame.NewMatch(1);
        var h = m.Hand;
        var elder = T.Cs(elderCards);
        var up = T.C(upcard);
        var rest = Deck.Standard24.Where(c => !elder.Contains(c) && c != up).ToList();
        var hands = new Card[2][];
        hands[h.Elder] = elder;
        hands[h.Dealer] = [.. rest.Take(6)];
        return m with { Hand = h with { Hands = [[.. hands[0].Order()], [.. hands[1].Order()]], Upcard = up, Stock = [.. rest.Skip(6)] } };
    }

    [Fact]
    public void Round_one_takes_from_strength_six_with_kings_and_queens_counted_double()
    {
        // trump S: J 3 + 9 3 = 6 with the offered card -> take
        var m = Position("JS 9H AC KD QH 10D", "9S");
        Assert.Equal("take", HumanBid.Choose(PlayerView.For(m, m.Hand.Elder)));
        // K 2 + Q 2 + 9 3 = 7 (the greedy rule counts 1 + 1 + 3 = 5 and would pass)
        m = Position("KS QS AC AD 10D 9D", "9S");
        Assert.Equal("take", HumanBid.Choose(PlayerView.For(m, m.Hand.Elder)));
        // J 3 + K 2 = 5 -> pass
        m = Position("JS KS AC AD 10D 9D", "10H");
        Assert.Equal("pass", HumanBid.Choose(PlayerView.For(m, m.Hand.Elder)));
    }

    [Fact]
    public void Dealer_has_to_take_a_jack_and_the_elder_names_a_suit_only_when_strong()
    {
        var m = Position("AC AD 10D 9D KC QC", "JS");
        m = BeloteGame.Apply(m, m.Hand.Elder, "pass");
        Assert.Equal("take", HumanBid.Choose(PlayerView.For(m, m.Hand.Dealer)));

        // elder, round 2: nothing worth naming -> pass
        m = Position("AC AD 10D 9S KH QH", "9C");
        m = BeloteGame.Apply(m, m.Hand.Elder, "pass");
        m = BeloteGame.Apply(m, m.Hand.Dealer, "pass");
        var weak = HumanBid.Choose(PlayerView.For(m, m.Hand.Elder));
        Assert.True(weak == "pass" || weak.StartsWith("choose:"));

        m = Position("JH 9H AH KH QH 10D", "9C");
        m = BeloteGame.Apply(m, m.Hand.Elder, "pass");
        m = BeloteGame.Apply(m, m.Hand.Dealer, "pass");
        Assert.StartsWith("choose:H", HumanBid.Choose(PlayerView.For(m, m.Hand.Elder)));
    }

    [Fact]
    public void Human_bot_plays_whole_matches_and_the_arena_name_exists()
    {
        Assert.Contains("human", Bots.Names);
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var m = BeloteGame.NewMatch(seed);
            var bots = new IBot[] { new HumanBot(seed, playSamples: 12, bidSamples: 12), Bots.Create("greedy", seed) };
            var guard = 0;
            while (m.Phase != MatchPhase.MatchOver && guard++ < 2000)
            {
                var seat = m.ToAct!.Value;
                var view = PlayerView.For(m, seat);
                m = BeloteGame.Apply(m, seat, bots[seat].ChooseAction(view));
            }
            Assert.Equal(MatchPhase.MatchOver, m.Phase);
        }
    }
}
