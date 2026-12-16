using Belote.Engine;
using Xunit;

namespace Belote.Engine.Tests;

/// <summary>The opponent announced only the kind ("Терц", "Каре"): which card sets can it stand for?</summary>
public class KindInferenceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly RuleSet Rules = RuleSet.Default;
    private static readonly HashSet<Card> None = [];

    [Fact]
    public void One_possible_four_of_a_kind_tells_all_four_cards()
    {
        // I hold a card of every rank but the aces: only four aces can be its "Каре".
        var sets = ExpertBot.KindAssignments(Rules, false, [CombinationKind.FourOfAKind], None, c => c.Rank == Rank.Ace, None, true);
        var set = Assert.Single(sets);
        Assert.Equal(4, set.Count);
        Assert.All(set, c => Assert.Equal(Rank.Ace, c.Rank));
    }

    [Fact]
    public void One_possible_tierce_tells_its_three_cards()
    {
        var sets = ExpertBot.KindAssignments(Rules, false, [CombinationKind.Tierce], None, c => c.Suit == Suit.Hearts && c.Rank <= Rank.Jack, None, true);
        var set = Assert.Single(sets);
        Assert.Equal(new[] { "10H", "9H", "JH" }.Order(), set.Select(c => c.Code).Order());
    }

    [Fact]
    public void Several_possibilities_share_only_the_common_cards()
    {
        // Hearts only, no 9 (a card of mine): tierces 10-J-Q, J-Q-K, Q-K-A remain — only the queen is in all of them.
        var sets = ExpertBot.KindAssignments(Rules, false, [CombinationKind.Tierce], None, c => c.Suit == Suit.Hearts && c.Rank != Rank.Nine, None, true);
        Assert.Equal(3, sets.Count);
        var common = sets[0].Where(c => sets.All(s => s.Contains(c))).ToList();
        Assert.Equal([new Card(Rank.Queen, Suit.Hearts)], common);
    }

    [Fact]
    public void A_known_neighbour_rules_a_window_out_for_a_lone_tierce_but_not_for_two_combinations()
    {
        // It is known to hold Q♥: 9-10-J ends right under it, so that would be a longer run, not a tierce.
        var held = new HashSet<Card> { new(Rank.Queen, Suit.Hearts) };
        bool Hearts(Card c) => c.Suit == Suit.Hearts;
        var lone = ExpertBot.KindAssignments(Rules, false, [CombinationKind.Tierce], None, Hearts, held, true);
        var free = ExpertBot.KindAssignments(Rules, false, [CombinationKind.Tierce], None, Hearts, held, false);
        Assert.Equal(3, lone.Count);
        Assert.Equal(4, free.Count);
        Assert.DoesNotContain(lone, s => s.Any(c => c.Rank == Rank.Nine));
    }

    [Fact]
    public void Two_declared_tierces_need_disjoint_combinations()
    {
        var sets = ExpertBot.KindAssignments(Rules, false, [CombinationKind.Tierce, CombinationKind.Tierce], None, c => true, None, false);
        Assert.NotEmpty(sets);
        Assert.All(sets, s => Assert.Equal(6, s.Count));
    }

    [Fact]
    public void Nothing_fits_gives_no_possibilities()
    {
        Assert.Empty(ExpertBot.KindAssignments(Rules, false, [CombinationKind.FourOfAKind], None, c => false, None, true));
    }

    [Fact]
    public void Cards_deduced_from_a_kind_only_declaration_are_really_held()
    {
        var deduced = 0;
        for (ulong seed = 1; seed <= 25; seed++)
        {
            IBot[] bots = [new ExpertBot(seed, 8, 6), new ExpertBot(seed + 90, 8, 6)];
            var state = BeloteGame.NewMatch(seed);
            while (state.Phase != MatchPhase.MatchOver)
            {
                var seat = state.ToAct!.Value;
                var view = PlayerView.For(state, seat);
                if (state.Phase == MatchPhase.Playing)
                {
                    var oppHand = state.Hand.Hands[1 - seat];
                    foreach (var c in ExpertBot.LiveCardMap(view)!.Where(x => x.Why == "declared-kind"))
                    {
                        Assert.Equal(CardPlaces.Opponent, c.Place);
                        Assert.Contains(Card.Parse(c.Card), oppHand);
                        deduced++;
                    }
                }
                state = BeloteGame.Apply(state, seat, bots[seat].ChooseAction(view));
            }
        }
        output.WriteLine($"cards deduced from kind-only declarations: {deduced}");
    }
}
