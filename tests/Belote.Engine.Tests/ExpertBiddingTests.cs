using Belote.Engine;

namespace Belote.Engine.Tests;

/// <summary>Bidding of the expert bot: "pass" is valued by what follows it (opponent's answer, my round-2 choice).</summary>
public class ExpertBiddingTests
{
    /// <summary>A first-round position with given elder cards and offered card; the dealer gets the next six unused cards.</summary>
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
        return m with
        {
            Hand = h with
            {
                Hands = [[.. hands[0].Order()], [.. hands[1].Order()]],
                Upcard = up,
                Stock = [.. rest.Skip(6)],
            },
        };
    }

    private static string Decide(MatchState m, int seat) => new ExpertBot(7, playSamples: 40, bidSamples: 60).ChooseAction(PlayerView.For(m, seat));

    [Fact]
    public void Takes_a_strong_offered_suit()
    {
        var m = Position("JS 9S AS 10S AH AD", "KS");
        Assert.Equal("take", Decide(m, m.Hand.Elder));
    }

    [Fact]
    public void Passes_a_useless_card_and_names_its_own_trump_in_round_two()
    {
        var m = Position("JH 9H AH 10H KH AD", "QS");
        var elder = m.Hand.Elder;
        Assert.Equal("pass", Decide(m, elder));
        m = BeloteGame.Apply(m, elder, "pass");
        m = BeloteGame.Apply(m, m.Hand.Dealer, "pass");
        Assert.StartsWith("choose:H", Decide(m, elder));
    }

    [Fact]
    public void Old_and_new_pass_models_both_finish_matches()
    {
        foreach (var model in new[] { true, false })
        {
            IBot[] bots = [new ExpertBot(3, 10, 8) { ModelPass = model }, new GreedyBot()];
            var m = BeloteGame.NewMatch(11);
            while (m.Phase != MatchPhase.MatchOver)
            {
                var seat = m.ToAct!.Value;
                m = BeloteGame.Apply(m, seat, bots[seat].ChooseAction(PlayerView.For(m, seat)));
            }
            Assert.NotNull(m.Winner);
        }
    }
}
