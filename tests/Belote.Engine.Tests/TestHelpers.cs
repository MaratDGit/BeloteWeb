using System.Collections.Immutable;
using Belote.Engine;

namespace Belote.Engine.Tests;

internal static class T
{
    public static Card C(string code) => Card.Parse(code);

    public static Card[] Cs(string codes) => codes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Card.Parse).ToArray();

    public static string Ids(IEnumerable<LegalAction> actions) => string.Join(" ", actions.Select(a => a.Id));

    /// <summary>Finds a match seed whose first hand satisfies a condition (keeps tests independent of the shuffle).</summary>
    public static MatchState MatchWhere(Func<MatchState, bool> condition, RuleSet? rules = null)
    {
        for (ulong seed = 1; seed < 100_000; seed++)
        {
            var m = BeloteGame.NewMatch(seed, rules);
            if (condition(m)) return m;
        }
        throw new InvalidOperationException("No seed found.");
    }

    public static HandState FinishedHand(int contractor, Suit trump, params (int winner, int points)[] tricks) => new()
    {
        Number = 1,
        Dealer = 1,
        Hands = [[], []],
        Stock = [],
        Upcard = new Card(Rank.Nine, trump),
        UpcardTaken = true,
        Trump = trump,
        Contractor = contractor,
        Tricks = [.. tricks.Select(t => new Trick(0, [], t.winner, t.points))],
        DeclarationsResolved = true,
    };

    public static ImmutableArray<int> Zero => [0, 0];
}
