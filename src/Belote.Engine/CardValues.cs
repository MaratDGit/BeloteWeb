namespace Belote.Engine;

/// <summary>Card points and trick strength. <c>trump == null</c> means "бой" (no trump).</summary>
public static class CardValues
{
    public static int Points(Card card, Suit? trump, RuleSet rules)
    {
        if (card.Suit == trump)
            return card.Rank switch
            {
                Rank.Jack => 20,
                Rank.Nine => 14,
                Rank.Ace => 11,
                Rank.Ten => 10,
                Rank.King => 4,
                Rank.Queen => 3,
                _ => 0,
            };
        return card.Rank switch
        {
            Rank.Ace => trump is null ? rules.NoTrumpAceValue : rules.NonTrumpAceValue,
            Rank.Ten => 10,
            Rank.King => 4,
            Rank.Queen => 3,
            Rank.Jack => 2,
            _ => 0,
        };
    }

    /// <summary>Strength inside a suit for winning tricks. Trump: J 9 A 10 K Q; plain: A 10 K Q J 9.</summary>
    public static int Strength(Card card, Suit? trump) => card.Suit == trump
        ? card.Rank switch
        {
            Rank.Jack => 6,
            Rank.Nine => 5,
            Rank.Ace => 4,
            Rank.Ten => 3,
            Rank.King => 2,
            Rank.Queen => 1,
            _ => 0,
        }
        : PlainStrength(card.Rank);

    public static int PlainStrength(Rank rank) => rank switch
    {
        Rank.Ace => 6,
        Rank.Ten => 5,
        Rank.King => 4,
        Rank.Queen => 3,
        Rank.Jack => 2,
        Rank.Nine => 1,
        _ => 0,
    };

    /// <summary>True when <paramref name="challenger"/> beats <paramref name="current"/> (the card currently winning).</summary>
    public static bool Beats(Card challenger, Card current, Suit? trump)
    {
        if (challenger.Suit == current.Suit)
            return Strength(challenger, trump) > Strength(current, trump);
        return trump is not null && challenger.Suit == trump;
    }

    /// <summary>Index of the winning card in a trick (cards in play order; the first one leads).</summary>
    public static int TrickWinner(IReadOnlyList<Card> cards, Suit? trump)
    {
        var best = 0;
        for (var i = 1; i < cards.Count; i++)
            if (Beats(cards[i], cards[best], trump))
                best = i;
        return best;
    }
}
