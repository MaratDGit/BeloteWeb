namespace Belote.Engine;

public enum CombinationKind
{
    /// <summary>"Терц" — 3 in a row of one suit.</summary>
    Tierce,
    /// <summary>"50" — 4 in a row.</summary>
    Fifty,
    /// <summary>"100" — 5 in a row (a longer run counts as 5).</summary>
    Hundred,
    /// <summary>"4 карты" — four cards of one rank; outranks every sequence.</summary>
    FourOfAKind,
}

/// <summary>A declarable combination. Belote (K+Q of trump) is not one of these: it is announced while playing.</summary>
public sealed record Combination(CombinationKind Kind, Rank HighRank, Suit? Suit, IReadOnlyList<Card> Cards, int Value)
{
    /// <summary>Stable id used in action ids: "four-J", "tierce-H-K", "fifty-S-A", "hundred-D-A".</summary>
    public string Id => Kind == CombinationKind.FourOfAKind
        ? $"four-{Card.RankCode(HighRank)}"
        : $"{Kind.ToString().ToLowerInvariant()}-{Card.SuitCode(Suit!.Value)}-{Card.RankCode(HighRank)}";

    public int Length => Cards.Count;
}

public static class Combinations
{
    /// <summary>
    /// All combinations in a hand: every four-of-a-kind and every maximal run of 3+ cards (capped at 5, top cards kept).
    /// Four-of-a-kind values depend on the game: a trump suit or "бой" (<paramref name="noTrump"/>).
    /// Respects the game settings: nothing when <see cref="RuleSet.CombinationsEnabled"/> is off, no fours when
    /// <see cref="RuleSet.FourOfAKindEnabled"/> is off, runs capped at four cards (no "100") when
    /// <see cref="RuleSet.HundredEnabled"/> is off. Every declaration path (legal actions, bots, inference) goes
    /// through here.
    /// </summary>
    public static IReadOnlyList<Combination> Find(IEnumerable<Card> hand, RuleSet rules, bool noTrump = false)
    {
        if (!rules.CombinationsEnabled) return [];
        var cards = hand.ToHashSet();
        var result = new List<Combination>();
        var maxRun = rules.HundredEnabled ? 5 : 4;
        var fours = noTrump ? rules.FourOfAKindValuesNoTrump : rules.FourOfAKindValues;

        foreach (var rank in rules.FourOfAKindEnabled ? Deck.Ranks : Array.Empty<Rank>())
        {
            if (Deck.Suits.All(s => cards.Contains(new Card(rank, s))) && fours.TryGetValue(rank, out var v))
                result.Add(new Combination(CombinationKind.FourOfAKind, rank, null,
                    Deck.Suits.Select(s => new Card(rank, s)).ToArray(), v));
        }

        foreach (var suit in Deck.Suits)
        {
            var run = new List<Card>();
            foreach (var rank in Deck.Ranks.Append((Rank)(-1))) // sentinel flushes the last run
            {
                var card = new Card(rank, suit);
                if ((int)rank >= 0 && cards.Contains(card))
                {
                    run.Add(card);
                    continue;
                }
                if (run.Count >= 3)
                {
                    var top = run.Skip(Math.Max(0, run.Count - maxRun)).ToArray();
                    var (kind, value) = top.Length switch
                    {
                        3 => (CombinationKind.Tierce, rules.TierceValue),
                        4 => (CombinationKind.Fifty, rules.FiftyValue),
                        _ => (CombinationKind.Hundred, rules.HundredValue),
                    };
                    result.Add(new Combination(kind, top[^1].Rank, suit, top, value));
                }
                run.Clear();
            }
        }
        return result;
    }

    /// <summary>
    /// Compares two combinations by seniority (positive = <paramref name="a"/> is older). Four-of-a-kind beats any run;
    /// fours by value, then by trump order of the rank; runs by length, then by the high card, then the trump run.
    /// 0 = equal (then the one declared earlier wins — decided by the caller). <c>trump == null</c> = "бой".
    /// </summary>
    public static int Compare(Combination a, Combination b, Suit? trump)
    {
        var aFour = a.Kind == CombinationKind.FourOfAKind;
        var bFour = b.Kind == CombinationKind.FourOfAKind;
        if (aFour != bFour) return aFour ? 1 : -1;
        if (aFour)
        {
            var c = a.Value.CompareTo(b.Value);
            return c != 0 ? c : RankOrder(a.HighRank, trump).CompareTo(RankOrder(b.HighRank, trump));
        }
        var len = a.Length.CompareTo(b.Length);
        if (len != 0) return len;
        var high = a.HighRank.CompareTo(b.HighRank);
        if (high != 0) return high;
        var aTrump = trump is not null && a.Suit == trump;
        var bTrump = trump is not null && b.Suit == trump;
        return aTrump == bTrump ? 0 : aTrump ? 1 : -1;
    }

    /// <summary>Order of ranks for fours: trump order J 9 A 10 K Q in a suit game, A 10 K Q J 9 in "бой".</summary>
    private static int RankOrder(Rank rank, Suit? trump) =>
        trump is { } t ? CardValues.Strength(new Card(rank, t), t) : CardValues.PlainStrength(rank);

    /// <summary>
    /// What can still be declared: a card counts in one combination only, so the cards of combinations already declared
    /// are left out (four kings declared → the tierce J-Q-K is gone; 10-J-Q may appear instead of 10-J-Q-K-A).
    /// The player decides which one to take by declaring it first.
    /// </summary>
    public static IReadOnlyList<Combination> Available(IEnumerable<Card> hand, IEnumerable<Combination> declared, RuleSet rules, bool noTrump = false)
    {
        var used = declared.SelectMany(c => c.Cards).ToHashSet();
        return Find(hand.Where(c => !used.Contains(c)), rules, noTrump);
    }

    /// <summary>Every complete way to declare a hand (no shared cards, nothing more can be added).</summary>
    public static IReadOnlyList<IReadOnlyList<Combination>> Choices(IEnumerable<Card> hand, RuleSet rules, bool noTrump = false)
    {
        var cards = hand.ToList();
        var result = new List<IReadOnlyList<Combination>>();
        var seen = new HashSet<string>();
        void Go(List<Combination> chosen)
        {
            var next = Available(cards, chosen, rules, noTrump);
            if (next.Count == 0)
            {
                if (seen.Add(string.Join(",", chosen.Select(c => c.Id).Order()))) result.Add([.. chosen]);
                return;
            }
            foreach (var c in next)
            {
                chosen.Add(c);
                Go(chosen);
                chosen.RemoveAt(chosen.Count - 1);
            }
        }
        Go([]);
        return result;
    }

    /// <summary>The most valuable complete declaration of a hand; on equal value the one with the oldest combination.</summary>
    public static IReadOnlyList<Combination> Best(IEnumerable<Card> hand, RuleSet rules, bool noTrump = false, Suit? trump = null)
    {
        IReadOnlyList<Combination>? best = null;
        foreach (var set in Choices(hand, rules, noTrump))
        {
            if (best is null) { best = set; continue; }
            int sv = set.Sum(c => c.Value), bv = best.Sum(c => c.Value);
            if (sv > bv || (sv == bv && Winner([set, best], 1, trump) == 0)) best = set;
        }
        return best ?? [];
    }

    /// <summary>
    /// Which seat scores its declarations: the one with the oldest single combination; on a full tie the seat that
    /// declared first. Null when nobody declared.
    /// </summary>
    public static int? Winner(IReadOnlyList<Combination>[] declared, int firstDeclarer, Suit? trump)
    {
        Combination? Best(IReadOnlyList<Combination> list) =>
            list.Count == 0 ? null : list.Aggregate((x, y) => Compare(x, y, trump) >= 0 ? x : y);

        var a = Best(declared[firstDeclarer]);
        var b = Best(declared[1 - firstDeclarer]);
        if (a is null && b is null) return null;
        if (b is null) return firstDeclarer;
        if (a is null) return 1 - firstDeclarer;
        return Compare(b, a, trump) > 0 ? 1 - firstDeclarer : firstDeclarer;
    }
}
