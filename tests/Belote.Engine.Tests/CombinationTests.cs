using Belote.Engine;
using static Belote.Engine.Tests.T;

namespace Belote.Engine.Tests;

public class CombinationTests
{
    private static IReadOnlyList<Combination> Find(string hand) => Combinations.Find(Cs(hand), RuleSet.Default);

    [Fact]
    public void Finds_tierce_fifty_hundred()
    {
        Assert.Equal("tierce-H-J", Assert.Single(Find("9H 10H JH AS")).Id);
        Assert.Equal("fifty-S-K", Assert.Single(Find("10S JS QS KS 9D")).Id);
        var hundred = Assert.Single(Find("9C 10C JC QC KC"));
        Assert.Equal(CombinationKind.Hundred, hundred.Kind);
        Assert.Equal(100, hundred.Value);
    }

    [Fact]
    public void Run_longer_than_five_counts_as_five_with_top_cards()
    {
        var c = Assert.Single(Find("9D 10D JD QD KD AD"));
        Assert.Equal(CombinationKind.Hundred, c.Kind);
        Assert.Equal(Rank.Ace, c.HighRank);
        Assert.Equal(5, c.Length);
    }

    [Fact]
    public void Settings_turn_off_fours_or_all_combinations()
    {
        var hand = Cs("JC JD JH JS 9H 10H");
        Assert.Equal(["four-J", "tierce-H-J"], Combinations.Find(hand, RuleSet.Default).Select(c => c.Id).Order());
        var noFours = RuleSet.Default with { FourOfAKindEnabled = false };
        Assert.Equal("tierce-H-J", Assert.Single(Combinations.Find(hand, noFours)).Id);
        Assert.Empty(Combinations.Find(hand, RuleSet.Default with { CombinationsEnabled = false }));
        Assert.Equal([[]], Combinations.Choices(hand, RuleSet.Default with { CombinationsEnabled = false }));
    }

    [Fact]
    public void Without_hundred_a_run_counts_at_most_four_cards()
    {
        var noHundred = RuleSet.Default with { HundredEnabled = false };
        var five = Assert.Single(Combinations.Find(Cs("9C 10C JC QC KC"), noHundred));
        Assert.Equal(CombinationKind.Fifty, five.Kind);
        Assert.Equal(Rank.King, five.HighRank);
        Assert.Equal(4, five.Length);
        Assert.Equal(50, five.Value);
        var six = Assert.Single(Combinations.Find(Cs("9D 10D JD QD KD AD"), noHundred));
        Assert.Equal((CombinationKind.Fifty, Rank.Ace), (six.Kind, six.HighRank));
        // Shorter runs and fours are unchanged; the setting is independent of "without fours".
        Assert.Equal("tierce-H-J", Assert.Single(Combinations.Find(Cs("9H 10H JH AS"), noHundred)).Id);
        Assert.Equal("fifty-S-K", Assert.Single(Combinations.Find(Cs("10S JS QS KS 9D"), noHundred)).Id);
        Assert.Contains(Combinations.Find(Cs("JC JD JH JS"), noHundred), c => c.Kind == CombinationKind.FourOfAKind);
        Assert.DoesNotContain(Combinations.Choices(Cs("9C 10C JC QC KC AC"), noHundred).SelectMany(x => x), c => c.Kind == CombinationKind.Hundred);
    }

    [Fact]
    public void Finds_four_of_a_kind_with_configured_value()
    {
        var c = Find("JC JD JH JS 9H").Single(x => x.Kind == CombinationKind.FourOfAKind);
        Assert.Equal("four-J", c.Id);
        Assert.Equal(200, c.Value);
        var rules = RuleSet.Default with { FourOfAKindValues = new Dictionary<Rank, int> { [Rank.Ace] = 190 } };
        Assert.Equal(190, Combinations.Find(Cs("AC AD AH AS"), rules).Single().Value);
        Assert.Empty(Combinations.Find(Cs("JC JD JH JS"), rules)); // rank without a value is not a combination
    }

    [Fact]
    public void No_trump_four_of_a_kind_values()
    {
        Assert.Equal(190, Combinations.Find(Cs("AC AD AH AS"), RuleSet.Default, noTrump: true).Single().Value);
        Assert.Equal(100, Combinations.Find(Cs("JC JD JH JS"), RuleSet.Default, noTrump: true).Single().Value);
        Assert.Equal(0, Combinations.Find(Cs("9C 9D 9H 9S"), RuleSet.Default, noTrump: true).Single().Value);
        Assert.Equal(110, Combinations.Find(Cs("AC AD AH AS"), RuleSet.Default).Single().Value);
    }

    [Fact]
    public void No_combination_with_gaps() => Assert.Empty(Find("9H JH QH 9S AS"));

    [Fact]
    public void Four_beats_any_run_longer_beats_shorter_higher_beats_lower_trump_breaks_ties()
    {
        var four = Find("QC QD QH QS").Single();
        var hundred = Find("9S 10S JS QS KS").Single();
        var fiftyHigh = Find("JD QD KD AD").Single();
        var fiftyLow = Find("9S 10S JS QS").Single();
        var tierceH = Find("JH QH KH").Single();
        var tierceS = Find("JS QS KS").Single();

        Assert.True(Combinations.Compare(four, hundred, Suit.Hearts) > 0);
        Assert.True(Combinations.Compare(hundred, fiftyHigh, Suit.Hearts) > 0);
        Assert.True(Combinations.Compare(fiftyHigh, fiftyLow, Suit.Hearts) > 0);
        Assert.True(Combinations.Compare(tierceH, tierceS, Suit.Hearts) > 0);
        Assert.Equal(0, Combinations.Compare(tierceH, tierceS, Suit.Clubs));
    }

    [Fact]
    public void Fours_compare_by_value_then_trump_order()
    {
        var jacks = Find("JC JD JH JS").Single();
        var nines = Find("9C 9D 9H 9S").Single();
        var kings = Find("KC KD KH KS").Single();
        var queens = Find("QC QD QH QS").Single();
        Assert.True(Combinations.Compare(jacks, nines, Suit.Hearts) > 0);
        Assert.True(Combinations.Compare(kings, queens, Suit.Hearts) > 0); // equal value, K over Q in trump order
    }

    [Fact]
    public void Declaration_winner_on_full_tie_is_the_first_declarer()
    {
        var a = Find("JH QH KH").Single();
        var b = Find("JS QS KS").Single();
        Assert.Equal(1, Combinations.Winner([[b], [a]], firstDeclarer: 1, Suit.Clubs));
        Assert.Equal(0, Combinations.Winner([[b], [a]], firstDeclarer: 0, Suit.Clubs));
        Assert.Equal(1, Combinations.Winner([[b], [a]], firstDeclarer: 0, Suit.Hearts)); // trump run wins
        Assert.Null(Combinations.Winner([[], []], 0, Suit.Hearts));
        Assert.Equal(1, Combinations.Winner([[], [a]], 0, Suit.Hearts));
    }

    [Fact]
    public void A_card_counts_in_one_declared_combination_only()
    {
        var hand = Cs("KC KD KH KS JH QH 9S 10D AC");
        Assert.Equal(["four-K", "tierce-H-K"], Find("KC KD KH KS JH QH 9S 10D AC").Select(c => c.Id).Order().ToArray());

        var four = Combinations.Find(hand, RuleSet.Default).Single(c => c.Id == "four-K");
        Assert.Empty(Combinations.Available(hand, [four], RuleSet.Default)); // the tierce lost its king
        var tierce = Combinations.Find(hand, RuleSet.Default).Single(c => c.Id == "tierce-H-K");
        Assert.Empty(Combinations.Available(hand, [tierce], RuleSet.Default)); // the four lost a king
    }

    [Fact]
    public void Declaring_a_four_leaves_the_rest_of_a_run()
    {
        // 10-J-Q-K-A of hearts + four kings: the four takes KH, 10-J-Q is still a tierce.
        var hand = Cs("10H JH QH KH AH KC KD KS 9C");
        var four = Combinations.Find(hand, RuleSet.Default).Single(c => c.Id == "four-K");
        Assert.Equal("tierce-H-Q", Assert.Single(Combinations.Available(hand, [four], RuleSet.Default)).Id);
        Assert.Equal(2, Combinations.Choices(hand, RuleSet.Default).Count); // {hundred} or {four kings, tierce}
        // four kings (100) + tierce (20) beat the hundred (100).
        Assert.Equal(["four-K", "tierce-H-Q"], Combinations.Best(hand, RuleSet.Default).Select(c => c.Id).Order().ToArray());
    }

    [Fact]
    public void Best_prefers_the_four_of_jacks_over_a_tierce()
    {
        var hand = Cs("JC JD JH JS 9H 10H 9C AD AS");
        Assert.Equal(["four-J"], Combinations.Best(hand, RuleSet.Default).Select(c => c.Id).ToArray());
    }
}
