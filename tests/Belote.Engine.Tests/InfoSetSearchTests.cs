using Belote.Engine;
using Xunit.Abstractions;

namespace Belote.Engine.Tests;

public class InfoSetSearchTests(ITestOutputHelper output)
{
    private static IEnumerable<List<Card>> Subsets(List<Card> pool, int size, int from = 0)
    {
        if (size == 0)
        {
            yield return [];
            yield break;
        }
        for (var i = from; i <= pool.Count - size; i++)
            foreach (var rest in Subsets(pool, size - 1, i + 1))
                yield return [pool[i], .. rest];
    }

    /// <summary>Random endgames: my hand, the possible opponent hands, maybe a card it led, the trump (or "бой").</summary>
    private static IEnumerable<(List<Card> Mine, List<List<Card>> Worlds, Card? Led, Suit? Trump)> Positions(int count, int extra)
    {
        for (ulong seed = 1; seed <= (ulong)count; seed++)
        {
            var deck = Deck.Shuffled(seed);
            var size = 2 + (int)(seed % 2); // 2..3 cards each
            Suit? trump = seed % 5 == 0 ? null : (Suit)(seed % 4);
            var oppLeads = seed % 3 == 0;
            var mine = deck.Take(size).ToList();
            Card? led = oppLeads ? deck[size] : null;
            var oppCount = oppLeads ? size - 1 : size;
            var pool = deck.Skip(size + 1).Take(oppCount + extra).ToList();
            yield return (mine, Subsets(pool, oppCount).ToList(), led, trump);
        }
    }

    private static List<Card> Candidates(List<Card> mine, Card? led, Suit? trump) =>
        [.. BeloteGame.LegalCards(mine, led is { } l ? [l] : [], trump)];

    private static int Clairvoyant(DoubleDummySolver dd, List<Card> mine, List<Card> opp, Card? led, Card card, Suit? trump)
    {
        dd.Setup(mine, opp, trump, RuleSet.Default);
        return led is { } l ? dd.ValueOfResponse(l, card) : dd.ValueOfLead(card);
    }

    [Fact]
    public void One_world_is_the_exact_solver()
    {
        var search = new InfoSetSearch();
        var dd = new DoubleDummySolver();
        foreach (var (mine, worlds, led, trump) in Positions(300, extra: 0))
        {
            var candidates = Candidates(mine, led, trump);
            var values = search.Evaluate(mine, worlds, [1.0], led, candidates, trump, RuleSet.Default,
                (_, myPoints, _, _, _) => myPoints);
            for (var i = 0; i < candidates.Count; i++)
                Assert.Equal(Clairvoyant(dd, mine, worlds[0], led, candidates[i], trump), values[i], 9);
        }
    }

    [Fact]
    public void Not_knowing_the_cards_is_never_worth_more_than_seeing_them()
    {
        var search = new InfoSetSearch();
        var dd = new DoubleDummySolver();
        int positions = 0, fused = 0;
        foreach (var (mine, worlds, led, trump) in Positions(300, extra: 2))
        {
            var candidates = Candidates(mine, led, trump);
            var weights = Enumerable.Repeat(1.0, worlds.Count).ToList();
            var values = search.Evaluate(mine, worlds, weights, led, candidates, trump, RuleSet.Default,
                (_, myPoints, _, _, _) => myPoints);
            for (var i = 0; i < candidates.Count; i++)
            {
                var seeing = worlds.Average(w => Clairvoyant(dd, mine, w, led, candidates[i], trump));
                Assert.True(values[i] <= seeing + 1e-9, $"{values[i]} > {seeing}");
                positions++;
                if (values[i] < seeing - 1e-9) fused++;
            }
        }
        // Sampling deals one by one over-values these moves: the gap the information-set search removes.
        output.WriteLine($"{fused} of {positions} moves are worth less without seeing the cards");
        Assert.True(fused > 0);
    }
}
