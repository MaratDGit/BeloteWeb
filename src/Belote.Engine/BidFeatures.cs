namespace Belote.Engine;

/// <summary>
/// Numbers that describe a bidding option for a learned evaluator: what the bidder holds (6 cards, plus the offered card
/// when it is taken) and how the contract is named. Pure: only what the bidder legally knows.
/// </summary>
public static class BidFeatures
{
    public static readonly string[] Names =
    [
        "nTrump", "hasJ", "has9", "hasA", "has10", "hasK", "hasQ", "belote", "trumpPoints",
        "sideAces", "sideTens", "sideKings", "totalPoints", "voidSuits", "longestSide", "combos",
        "noTrump", "takeUpcard", "round1", "isElder", "upcardJack", "upcardPoints", "cards",
    ];

    /// <param name="hand">The bidder's 6 cards.</param>
    /// <param name="upcard">The offered card.</param>
    /// <param name="trump">The named trump suit, null = "бой".</param>
    /// <param name="takeUpcard">The offered card joins the bidder's hand.</param>
    public static double[] Extract(IReadOnlyList<Card> hand, Card upcard, Suit? trump, bool takeUpcard, bool isElder, RuleSet rules)
    {
        var cards = takeUpcard ? [.. hand, upcard] : hand.ToList();
        var inTrump = trump is { } t ? cards.Where(c => c.Suit == t).ToList() : [];
        bool Has(Rank r) => inTrump.Any(c => c.Rank == r);
        var side = cards.Where(c => c.Suit != trump).ToList();
        var bySuit = Deck.Suits.Select(s => side.Count(c => c.Suit == s)).ToList();
        var noTrump = trump is null;
        var combos = Combinations.Best(cards, rules, noTrump, trump).Sum(c => c.Value);
        return
        [
            inTrump.Count, Has(Rank.Jack) ? 1 : 0, Has(Rank.Nine) ? 1 : 0, Has(Rank.Ace) ? 1 : 0, Has(Rank.Ten) ? 1 : 0,
            Has(Rank.King) ? 1 : 0, Has(Rank.Queen) ? 1 : 0, Has(Rank.King) && Has(Rank.Queen) ? 1 : 0,
            inTrump.Sum(c => CardValues.Points(c, trump, rules)),
            side.Count(c => c.Rank == Rank.Ace), side.Count(c => c.Rank == Rank.Ten), side.Count(c => c.Rank == Rank.King),
            cards.Sum(c => CardValues.Points(c, trump, rules)),
            Deck.Suits.Where((s, i) => s != trump && bySuit[i] == 0).Count(),
            bySuit.Max(), combos,
            noTrump ? 1 : 0, takeUpcard ? 1 : 0, takeUpcard && trump == upcard.Suit ? 1 : 0, isElder ? 1 : 0,
            upcard.Rank == Rank.Jack ? 1 : 0, CardValues.Points(upcard, trump, rules), cards.Count,
        ];
    }
}
