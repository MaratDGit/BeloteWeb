using Belote.Engine;

namespace Belote.Engine.Tests;

/// <summary>Exact reading of the bidding (every choice of the first 6 cards) and all possible hands instead of random ones.</summary>
public class PossibleHandsTests
{
    /// <summary>Play-phase views with a choice, from quick bot hands of many deals.</summary>
    private static IEnumerable<PlayerView> Views(Func<PlayerView, bool> wanted, int count)
    {
        for (var seed = 1UL; count > 0; seed++)
        {
            var m = BeloteGame.NewMatch(seed, RuleSet.Default);
            var bots = new[] { new GreedyBot(), new GreedyBot() };
            while (m.History.Length == 0)
            {
                var seat = m.ToAct!.Value;
                var v = PlayerView.For(m, seat);
                if (v.Phase == nameof(MatchPhase.Playing) && v.LegalActions.Count(a => a.Type == ActionTypes.Play) > 1
                    && v.LegalActions.All(a => a.Type is ActionTypes.Play or ActionTypes.Concede) && Bots.SafeConcedeAction(v) is null && wanted(v))
                {
                    yield return v;
                    if (--count == 0) yield break;
                    break; // one per deal
                }
                m = BeloteGame.Apply(m, seat, bots[seat].ChooseAction(v));
            }
        }
    }

    private static IEnumerable<List<Card>> Subsets(List<Card> cards, int size) =>
        Enumerable.Range(0, 1 << cards.Count).Where(b => System.Numerics.BitOperations.PopCount((uint)b) == size)
            .Select(b => cards.Where((_, i) => (b >> i & 1) != 0).ToList());

    private static bool OpponentTook(PlayerView v) => v.Events.Any(e => e.Seat != v.Seat && e.TakeUpcard == true);

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void The_bidding_is_read_as_the_average_over_the_first_six_cards(bool human, bool opponentTook)
    {
        var bot = new ExpertBot(1) { ExactBidReading = true, HumanOpponent = human };
        foreach (var v in Views(v => OpponentTook(v) == opponentTook && v.Events.Any(e => e.Seat != v.Seat && e.Type == GameEventTypes.Pass) != opponentTook, 5))
        {
            var taken = v.Events.FirstOrDefault(e => e.TakeUpcard == true)?.Card;
            var up = Card.Parse(v.Upcard ?? taken!);
            var mine = v.Hand.Concat(v.Tricks.SelectMany(t => t.Cards)).Concat(v.CurrentTrick).Select(Card.Parse).ToHashSet();
            var others = Deck.Standard24.Where(c => c != up && !mine.Contains(c)).Take(opponentTook ? 8 : 9).ToList();
            var choices = Subsets(others, 6).ToList();
            Assert.Equal(opponentTook ? 28 : 84, choices.Count);
            Assert.Equal(choices.Average(c => bot.BidLikelihood(v, c)), bot.BidLikelihood(v, opponentTook ? [.. others, up] : others), 10);
        }
    }

    [Fact]
    public void A_free_take_counts_the_offered_card_in_full()
    {
        // The elder took at its first word; 6 cards without the suit: its strength is the offered card alone.
        var v = Views(v => v.Dealer == v.Seat && v.Events.First(e => e.Type is GameEventTypes.Take or GameEventTypes.Pass) is { } e
            && e.Type == GameEventTypes.Take && e.Seat != v.Seat, 1).First();
        var up = Card.Parse(v.Events.First(e => e.TakeUpcard == true).Card!);
        var own = up.Rank switch { Rank.Jack => 4, Rank.Nine => 3, Rank.Ace => 2, _ => 1 };
        var plain = Deck.Standard24.Where(c => c.Suit != up.Suit).Take(8).ToList();
        var bot = new ExpertBot(1) { ExactBidReading = true };
        Assert.Equal(0.25 + 0.75 / (1 + Math.Exp(5.0 - own)), bot.BidLikelihood(v, [.. plain, up]), 10);
    }

    [Fact]
    public void All_hands_agree_with_very_many_random_ones()
    {
        // Leading with 4 cards left and no declarations of the opponent: at most C(10,4) = 210 hands.
        foreach (var v in Views(v => v.Hand.Count == 4 && v.CurrentTrick.Count == 0 && v.OpponentCardCount == 4, 6))
        {
            Explanation Ask(int samples, bool all, int workers = 1) =>
                new ExpertBot(5, samples, 20) { AllHands = all, Workers = workers }.Decide(v).Explanation!;
            var exact = Ask(400, true);
            var random = Ask(20_000, false);
            Assert.InRange(exact.Samples, 1, 400);
            Assert.Equal(0, exact.Rejected);
            foreach (var o in exact.Options!)
                Assert.True(Math.Abs(o.Value - random.Options!.First(x => x.ActionId == o.ActionId).Value) < 0.35, $"{o.ActionId}: {o.Value} / {random.Options!.First(x => x.ActionId == o.ActionId).Value}");
            // No randomness left: the split over threads changes nothing.
            foreach (var o in Ask(400, true, workers: 3).Options!)
                Assert.Equal(exact.Options!.First(x => x.ActionId == o.ActionId).Value, o.Value, 9);
        }
    }

    [Fact]
    public void Too_many_hands_are_sampled_as_before()
    {
        var v = Views(v => v.Hand.Count == 8 && v.CurrentTrick.Count == 0, 1).First();
        Assert.Equal(30, new ExpertBot(5, 30, 20) { AllHands = true }.Decide(v).Explanation!.Samples);
    }

    [Fact]
    public void The_same_seed_again_gives_the_same_answer()
    {
        var v = Views(v => v.Hand.Count == 8, 1).First();
        IBot bot = new ExpertBot(5, 30, 20);
        bot.Reseed(9);
        var first = bot.Decide(v).Explanation!.Options!;
        bot.Decide(v);
        bot.Reseed(9);
        Assert.Equal(first, bot.Decide(v).Explanation!.Options!);
    }
}
