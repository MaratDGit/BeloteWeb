using Belote.Engine;

namespace Belote.Engine.Tests;

/// <summary>I led the jack of trump and the opponent gave the 9: it hardly has another trump.</summary>
public class NineInferenceTests
{
    /// <summary>The first deals (the elder leads the jack at once) where it happens, and the leader's view right after that trick.</summary>
    private static IEnumerable<PlayerView> Situations(int count)
    {
        for (var seed = 1UL; count > 0; seed++)
        {
            var m = BeloteGame.NewMatch(seed, RuleSet.Default);
            var bots = new[] { new GreedyBot(), new GreedyBot() };
            while (m.History.Length == 0)
            {
                var h = m.Hand;
                if (h.Trump is { } t && h.Tricks.Length > 0)
                {
                    var last = h.Tricks[^1];
                    if (last.Cards[0] == new Card(Rank.Jack, t) && last.Cards[1] == new Card(Rank.Nine, t) && h.Hands[last.Leader].Length > 2)
                    {
                        var v = PlayerView.For(m, last.Leader);
                        if (v.Hand.Concat(v.Tricks.SelectMany(x => x.Cards)).Count(c => Card.Parse(c).Suit == t) < 6 && v.LegalActions.Count > 1 && v.LegalActions.All(a => a.Type == ActionTypes.Play))
                        {
                            count--;
                            yield return v;
                        }
                        break;
                    }
                }
                m = BeloteGame.Apply(m, m.ToAct!.Value, bots[m.ToAct!.Value].ChooseAction(PlayerView.For(m, m.ToAct!.Value)));
            }
        }
    }

    [Fact]
    public void The_opponents_trumps_become_unlikely_but_not_impossible()
    {
        foreach (var v in Situations(5))
        {
            Assert.True(ExpertBot.GaveNineUnderJack(v));
            double Chance(bool on)
            {
                var bot = new ExpertBot(7, 400, 20) { NineInference = on };
                var e = bot.Decide(v).Explanation!;
                if (on) Assert.Contains(e.Facts!, f => f.Code == "hardly-trumps");
                Assert.Equal(0, e.Rejected);
                return e.Cards!.Where(c => c.Place == CardPlaces.Unknown && Card.Parse(c.Card).Suit == Card.ParseSuit(v.Trump!)).Select(c => c.OppChance ?? 0).DefaultIfEmpty().Max();
            }
            var (off, with) = (Chance(false), Chance(true));
            Assert.True(with < off / 2, $"chance of a trump {off} -> {with}");
        }
    }

    [Fact]
    public void Forgotten_when_a_trump_of_the_opponent_turns_up()
    {
        var v = Situations(1).First();
        var other = v.Tricks.Count;
        var trump = v.Trump!;
        var later = v with { Tricks = [.. v.Tricks, new TrickView(1 - v.Seat, ["10" + trump, "A" + (trump == "S" ? "C" : "S")], 1 - v.Seat, 21)] };
        Assert.Equal(other + 1, later.Tricks.Count);
        Assert.False(ExpertBot.GaveNineUnderJack(later));
    }

    [Fact]
    public void Nothing_follows_from_the_nine_under_another_card_or_without_trumps()
    {
        var v = Situations(1).First();
        Assert.False(ExpertBot.GaveNineUnderJack(v with { Trump = LegalAction.NoTrumpCode }));
        Assert.False(ExpertBot.GaveNineUnderJack(v with { Tricks = [] }));
    }
}
