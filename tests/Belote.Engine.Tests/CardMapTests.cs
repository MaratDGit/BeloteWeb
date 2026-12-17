using Belote.Engine;

namespace Belote.Engine.Tests;

public class CardMapTests
{
    /// <summary>The first hand right after the elder took the offered card: play has started, nothing played yet.</summary>
    private static MatchState PlayStarted()
    {
        var m = T.MatchWhere(x => x.Hand.Upcard.Rank != Rank.Jack);
        return BeloteGame.Apply(m, m.Hand.Elder, "take");
    }

    [Fact]
    public void Cards_can_be_asked_from_many_threads_at_once()
    {
        // The sampler's worker threads share one map; the lazy per-place lists once raised IndexOutOfRangeException.
        var m = PlayStarted();
        var view = PlayerView.For(m, m.Hand.Dealer);
        string[] places = [CardPlaces.Mine, CardPlaces.Unknown, CardPlaces.Opponent, CardPlaces.Played, CardPlaces.Stock, CardPlaces.Out];
        for (var round = 0; round < 300; round++)
        {
            var map = new CardMap(view, [], _ => true);
            Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => _ = map.Cards(places[i % places.Length]).Count);
        }
    }

    [Fact]
    public void Places_every_card_and_counts_match_the_view()
    {
        var m = PlayStarted();
        var seat = m.Hand.Dealer;
        var view = PlayerView.For(m, seat);
        var map = new CardMap(view, [], _ => true);
        Assert.False(map.Contradiction);
        Assert.Equal(view.OpponentCardCount, map.OpponentCount);
        Assert.Equal(view.StockCount, map.StockCount);
        Assert.Equal(view.Hand.Count, map.Cards(CardPlaces.Mine).Count);
        Assert.Equal(view.OpponentCardCount + view.StockCount, map.Cards(CardPlaces.Unknown).Count);
        // Nothing passed as known here, so even the taken offered card is just unknown; every card has a place.
        Assert.All(Deck.Standard24, c => Assert.NotNull(map.PlaceOf(c)));
    }

    [Fact]
    public void Certain_cards_filling_the_hand_put_the_rest_in_the_stock()
    {
        var m = PlayStarted();
        var seat = m.Hand.Dealer;
        var opp = m.Hand.Hands[1 - seat];
        var map = new CardMap(PlayerView.For(m, seat), opp, _ => true);
        Assert.Equal(opp.OrderBy(c => c.Suit).ThenBy(c => c.Rank), map.Cards(CardPlaces.Opponent).OrderBy(c => c.Suit).ThenBy(c => c.Rank));
        Assert.Empty(map.Cards(CardPlaces.Unknown));
        Assert.Equal(m.Hand.Stock.Length, map.Cards(CardPlaces.Stock).Count);
        Assert.True(map.Consistent(opp));
        Assert.False(map.Consistent([.. opp.Skip(1), m.Hand.Stock[0]]));
    }

    [Fact]
    public void Exactly_enough_possible_cards_are_all_the_opponents()
    {
        var m = PlayStarted();
        var seat = m.Hand.Dealer;
        var opp = m.Hand.Hands[1 - seat].ToHashSet();
        // Evidence rules out every stock card: the remaining unknown cards are exactly the opponent's hand.
        var map = new CardMap(PlayerView.For(m, seat), [], opp.Contains);
        Assert.Equal(opp.Count, map.Cards(CardPlaces.Opponent).Count);
        Assert.All(map.Cards(CardPlaces.Opponent), c => Assert.Contains(c, opp));
        Assert.Empty(map.Cards(CardPlaces.Unknown));
    }

    [Fact]
    public void Impossible_evidence_is_dropped()
    {
        var m = PlayStarted();
        var seat = m.Hand.Dealer;
        // Nothing may be the opponent's: cannot be true.
        var map = new CardMap(PlayerView.For(m, seat), [], _ => false);
        Assert.True(map.Contradiction);
        Assert.Empty(map.Cards(CardPlaces.Opponent));
        Assert.Empty(map.Cards(CardPlaces.Stock));
        Assert.True(map.Consistent(m.Hand.Hands[1 - seat]));
    }

    [Fact]
    public void Expert_card_map_never_contradicts_the_real_cards_between_bots()
    {
        // Bots always announce Belote and declare what they hold, so every certain place must be true.
        for (ulong seed = 1; seed <= 2; seed++)
        {
            IBot[] bots = [new ExpertBot(seed, 24, 8), new ExpertBot(seed + 50, 24, 8)];
            var state = BeloteGame.NewMatch(seed);
            var checkedMoves = 0;
            while (state.Phase != MatchPhase.MatchOver)
            {
                var seat = state.ToAct!.Value;
                var view = PlayerView.For(state, seat);
                var d = bots[seat].Decide(view);
                if (state.Phase == MatchPhase.Playing && d.Explanation?.Cards is { } cards)
                {
                    var oppHand = state.Hand.Hands[1 - seat];
                    foreach (var c in cards)
                    {
                        var card = Card.Parse(c.Card);
                        if (c.Place == CardPlaces.Opponent) Assert.Contains(card, oppHand);
                        if (c.Place == CardPlaces.Stock) Assert.DoesNotContain(card, oppHand);
                        if (c.Place == CardPlaces.Out) Assert.Equal(state.Hand.Upcard, card);
                    }
                    if (d.Explanation.Rejected is { } r) Assert.Equal(0, r);
                    checkedMoves++;
                }
                state = BeloteGame.Apply(state, seat, d.ActionId);
            }
            Assert.True(checkedMoves > 20);
        }
    }
}

public class RunInferenceTests
{
    [Fact]
    public void A_visible_tierce_without_the_next_card_means_that_card_is_not_held()
    {
        // The elder takes the offered card and holds Q-K-A of a suit but not its jack; the dealer does not hold the jack
        // either, so for the dealer the jack is unseen. The elder declared and showed "tierce Q-K-A".
        Suit? s = null;
        var m = T.MatchWhere(x =>
        {
            if (x.Hand.Upcard.Rank == Rank.Jack) return false;
            var after = BeloteGame.Apply(x, x.Hand.Elder, "take");
            var elder = after.Hand.Hands[after.Hand.Elder];
            var dealer = after.Hand.Hands[after.Hand.Dealer];
            foreach (var suit in Deck.Suits)
            {
                var jack = new Card(Rank.Jack, suit);
                if (new[] { Rank.Queen, Rank.King, Rank.Ace }.All(r => elder.Contains(new Card(r, suit))) && !elder.Contains(jack) && !dealer.Contains(jack)
                    && after.Hand.Upcard != jack)
                {
                    s = suit;
                    return true;
                }
            }
            return false;
        });
        var played = BeloteGame.Apply(m, m.Hand.Elder, "take");
        var sc = Card.SuitCode(s!.Value);
        var view = PlayerView.For(played, played.Hand.Dealer);
        var tierce = new CombinationInfo($"tierce-{sc}-A", "Tierce", sc, "A", 3, 20, null);
        var declared = new IReadOnlyList<CombinationInfo>[2];
        declared[played.Hand.Elder] = [tierce];
        declared[played.Hand.Dealer] = [];
        view = view with { Declarations = declared };

        var map = ExpertBot.LiveCardMap(view)!;
        var jackCard = map.Single(c => c.Card == $"J{sc}");
        Assert.Equal(CardPlaces.Stock, jackCard.Place);
        Assert.Equal("run-end", jackCard.Why);
        Assert.Contains(map, c => c.Card == $"Q{sc}" && c.Place == CardPlaces.Opponent && c.Why == "declared");

        // Switched off: nothing is known about the jack.
        Assert.NotEqual("run-end", ExpertBot.LiveCardMap(view, true, false)!.Single(c => c.Card == $"J{sc}").Why);
    }
}
