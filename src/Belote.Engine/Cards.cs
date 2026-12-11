namespace Belote.Engine;

/// <summary>Card suit. The letter is used in card codes: C, D, H, S.</summary>
public enum Suit { Clubs, Diamonds, Hearts, Spades }

/// <summary>Card rank in natural (sequence) order: 9, 10, J, Q, K, A.</summary>
public enum Rank { Nine, Ten, Jack, Queen, King, Ace }

/// <summary>A playing card. Text code = rank + suit letter: "9H", "10S", "JD", "AC".</summary>
public readonly record struct Card(Rank Rank, Suit Suit) : IComparable<Card>
{
    public string Code => RankCode(Rank) + SuitCode(Suit);

    public override string ToString() => Code;

    public int CompareTo(Card other)
    {
        var s = Suit.CompareTo(other.Suit);
        return s != 0 ? s : Rank.CompareTo(other.Rank);
    }

    public static string RankCode(Rank rank) => rank switch
    {
        Rank.Nine => "9",
        Rank.Ten => "10",
        Rank.Jack => "J",
        Rank.Queen => "Q",
        Rank.King => "K",
        Rank.Ace => "A",
        _ => throw new ArgumentOutOfRangeException(nameof(rank)),
    };

    public static string SuitCode(Suit suit) => suit switch
    {
        Suit.Clubs => "C",
        Suit.Diamonds => "D",
        Suit.Hearts => "H",
        Suit.Spades => "S",
        _ => throw new ArgumentOutOfRangeException(nameof(suit)),
    };

    public static Suit ParseSuit(string code) => code.ToUpperInvariant() switch
    {
        "C" => Suit.Clubs,
        "D" => Suit.Diamonds,
        "H" => Suit.Hearts,
        "S" => Suit.Spades,
        _ => throw new FormatException($"Unknown suit '{code}'."),
    };

    public static Card Parse(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length < 2)
            throw new FormatException($"Bad card code '{code}'.");
        var suit = ParseSuit(code[^1..]);
        var rank = code[..^1].ToUpperInvariant() switch
        {
            "9" => Rank.Nine,
            "10" or "T" => Rank.Ten,
            "J" => Rank.Jack,
            "Q" => Rank.Queen,
            "K" => Rank.King,
            "A" => Rank.Ace,
            _ => throw new FormatException($"Unknown rank in '{code}'."),
        };
        return new Card(rank, suit);
    }
}

public static class Deck
{
    public static readonly IReadOnlyList<Suit> Suits = [Suit.Clubs, Suit.Diamonds, Suit.Hearts, Suit.Spades];
    public static readonly IReadOnlyList<Rank> Ranks = [Rank.Nine, Rank.Ten, Rank.Jack, Rank.Queen, Rank.King, Rank.Ace];

    /// <summary>The 24-card deck in a fixed order (by suit, then rank).</summary>
    public static IReadOnlyList<Card> Standard24 { get; } =
        Suits.SelectMany(s => Ranks.Select(r => new Card(r, s))).ToArray();

    /// <summary>Deterministic Fisher–Yates shuffle. Same seed → same order on every platform / .NET version.</summary>
    public static Card[] Shuffled(ulong seed)
    {
        var cards = Standard24.ToArray();
        var rng = new SplitMix64(seed);
        for (var i = cards.Length - 1; i > 0; i--)
        {
            var j = (int)rng.NextBelow((ulong)(i + 1));
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
        return cards;
    }
}

/// <summary>Small stable PRNG (System.Random's sequence is not guaranteed across .NET versions).</summary>
public struct SplitMix64(ulong seed)
{
    private ulong _state = seed;

    public ulong Next()
    {
        var z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public ulong NextBelow(ulong bound)
    {
        // Rejection sampling to avoid modulo bias.
        var limit = ulong.MaxValue - ulong.MaxValue % bound;
        ulong v;
        do v = Next(); while (v >= limit);
        return v % bound;
    }

    /// <summary>Derives a sub-seed (e.g. per hand) from a match seed.</summary>
    public static ulong Derive(ulong seed, int index) => new SplitMix64(seed ^ (0xD1B54A32D192ED03UL * (ulong)(index + 1))).Next();
}
