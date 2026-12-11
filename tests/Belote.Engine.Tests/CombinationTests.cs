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
}
