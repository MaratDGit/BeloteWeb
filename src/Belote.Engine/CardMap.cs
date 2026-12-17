namespace Belote.Engine;

/// <summary>Places of a card in a <see cref="CardMap"/> (stable strings: they are stored in the bots' explanations).</summary>
public static class CardPlaces
{
    /// <summary>In my hand.</summary>
    public const string Mine = "mine";
    /// <summary>Played in this hand (in a trick or on the table now).</summary>
    public const string Played = "played";
    /// <summary>The offered card that nobody took (second round without the card): out of play.</summary>
    public const string Out = "out";
    /// <summary>Certainly in the opponent's hand.</summary>
    public const string Opponent = "opponent";
    /// <summary>Certainly NOT in the opponent's hand, so in the stock (the 5–6 cards that are not played).</summary>
    public const string Stock = "stock";
    /// <summary>In the opponent's hand or in the stock — cannot tell for sure.</summary>
    public const string Unknown = "unknown";
}

/// <summary>
/// One card of a bot's <see cref="CardMap"/> as shown in the review: where it is and, for an unknown card, the chance
/// that it is in the opponent's hand over the weighted sampled deals (null when no deals were sampled).
/// </summary>
public sealed record ExplainCard(string Card, string Place, double? OppChance = null, string? Why = null);

/// <summary>
/// Reason codes of a certain place (<see cref="ExplainCard.Why"/>): <c>took-upcard</c>, <c>declared</c>, <c>belote</c>
/// (opponent's cards); <c>void:S</c> (no cards of suit S), <c>no-trumps</c>, <c>no-higher-trump</c>, <c>not-belote</c>
/// (not the opponent's, so in the stock); <c>count-stock</c> / <c>count-opp</c> (closed by counting).
/// </summary>
public static class CardReasons
{
    public const string CountStock = "count-stock";
    public const string CountOpponent = "count-opp";
}

/// <summary>
/// The validation layer of a bot before every move: all 24 cards placed from what the seat saw (public information
/// only) — mine, played, out of play, certainly the opponent's, certainly in the stock, unknown — and closed by
/// counting: when the opponent's certain cards fill its hand, every unknown card is in the stock; when the certain
/// cards plus all unknown ones are just enough, every unknown card is the opponent's. Every imagined deal must agree
/// with the map (<see cref="Consistent"/>). Evidence that cannot be true (a person who did not announce Belote, …)
/// sets <see cref="Contradiction"/>: the map then only keeps what was seen and treats the rest as unknown.
/// </summary>
public sealed class CardMap
{
    private readonly Dictionary<Card, string> _place = new();
    private readonly Dictionary<Card, string> _why = new();

    /// <summary>Cards in the opponent's hand now.</summary>
    public int OpponentCount { get; }
    /// <summary>Cards in the stock (never played in this hand).</summary>
    public int StockCount { get; }
    /// <summary>The inferred evidence did not fit the card counts; it was dropped.</summary>
    public bool Contradiction { get; }

    public string PlaceOf(Card c) => _place[c];

    /// <summary>The cards of one place, in deck order (deterministic).</summary>
    public IReadOnlyList<Card> Cards(string place)
    {
        // The sampler's worker threads share one map: the lazy cache needs the lock (a plain Dictionary is not safe to fill concurrently).
        lock (_byPlace)
        {
            if (!_byPlace.TryGetValue(place, out var list))
                _byPlace[place] = list = Deck.Standard24.Where(c => _place[c] == place).ToList();
            return list;
        }
    }

    private readonly Dictionary<string, List<Card>> _byPlace = new();
    private int _possibleMask, _opponentMask, _opponentCount;

    /// <param name="view">What the seat saw.</param>
    /// <param name="knownOpp">Cards the opponent certainly holds (took the offered card, showed a combination, Belote).</param>
    /// <param name="mayBeOpponents">False for an unseen card the opponent cannot hold (void suit, no trumps, no Belote, …).</param>
    /// <param name="whyOpp">Why a certain card of the opponent is certain (null = unknown reason).</param>
    /// <param name="whyNot">Why the opponent cannot hold an unseen card (null = unknown reason).</param>
    public CardMap(PlayerView view, IEnumerable<Card> knownOpp, Func<Card, bool> mayBeOpponents,
        Func<Card, string?>? whyOpp = null, Func<Card, string?>? whyNot = null)
    {
        foreach (var c in view.Hand.Select(Card.Parse)) _place[c] = CardPlaces.Mine;
        foreach (var t in view.Tricks)
            foreach (var c in t.Cards.Select(Card.Parse)) _place[c] = CardPlaces.Played;
        foreach (var c in view.CurrentTrick.Select(Card.Parse)) _place[c] = CardPlaces.Played;
        if (view.Upcard is not null && Card.Parse(view.Upcard) is var up && !_place.ContainsKey(up)) _place[up] = CardPlaces.Out;

        var known = knownOpp.ToHashSet();
        var unseen = Deck.Standard24.Where(c => !_place.ContainsKey(c)).ToList();
        OpponentCount = view.OpponentCardCount;
        StockCount = unseen.Count - OpponentCount;

        var sure = unseen.Where(known.Contains).ToList();
        var unknown = unseen.Where(c => !known.Contains(c) && mayBeOpponents(c)).ToList();
        var stock = unseen.Where(c => !known.Contains(c) && !mayBeOpponents(c)).ToList();
        if (sure.Count > OpponentCount || sure.Count + unknown.Count < OpponentCount || stock.Count > StockCount)
        {
            // The evidence cannot all be true: keep only what was seen.
            Contradiction = true;
            foreach (var c in unseen) _place[c] = CardPlaces.Unknown;
            FillMasks();
            return;
        }
        foreach (var c in sure)
        {
            _place[c] = CardPlaces.Opponent;
            if (whyOpp?.Invoke(c) is { } w) _why[c] = w;
        }
        foreach (var c in stock)
        {
            _place[c] = CardPlaces.Stock;
            if (whyNot?.Invoke(c) is { } w) _why[c] = w;
        }
        // Closing by counting.
        var rest = sure.Count == OpponentCount ? CardPlaces.Stock
            : sure.Count + unknown.Count == OpponentCount ? CardPlaces.Opponent
            : CardPlaces.Unknown;
        foreach (var c in unknown)
        {
            _place[c] = rest;
            if (rest == CardPlaces.Stock) _why[c] = CardReasons.CountStock;
            else if (rest == CardPlaces.Opponent) _why[c] = CardReasons.CountOpponent;
        }
        FillMasks();
    }

    private void FillMasks()
    {
        foreach (var (c, place) in _place)
        {
            if (place is CardPlaces.Opponent or CardPlaces.Unknown) _possibleMask |= 1 << Index(c);
            if (place is CardPlaces.Opponent)
            {
                _opponentMask |= 1 << Index(c);
                _opponentCount++;
            }
        }
    }

    /// <summary>
    /// Whether an imagined opponent hand agrees with the map: the right number of cards, every certain card of the
    /// opponent, nothing that is mine, played, out of play or certainly in the stock. Called for every sampled deal:
    /// no allocation.
    /// </summary>
    public bool Consistent(IReadOnlyList<Card> oppHand)
    {
        if (oppHand.Count != OpponentCount) return false;
        var seen = 0;
        var certain = 0;
        for (var i = 0; i < oppHand.Count; i++)
        {
            var bit = 1 << Index(oppHand[i]);
            if ((seen & bit) != 0 || (_possibleMask & bit) == 0) return false;
            seen |= bit;
            if ((_opponentMask & bit) != 0) certain++;
        }
        return certain == _opponentCount;
    }

    private static int Index(Card c) => (int)c.Suit * 6 + (int)c.Rank;

    /// <summary>The unseen cards with their place (and chance for unknown ones) for the review; mine and played are left out.</summary>
    public IReadOnlyList<ExplainCard> ForReview(IReadOnlyDictionary<Card, double>? oppChance = null) =>
        Deck.Standard24
            .Where(c => _place[c] is CardPlaces.Opponent or CardPlaces.Stock or CardPlaces.Unknown or CardPlaces.Out)
            .Select(c => new ExplainCard(c.Code, _place[c],
                _place[c] == CardPlaces.Unknown && oppChance is not null ? Math.Round(oppChance.GetValueOrDefault(c), 3) : null,
                _why.GetValueOrDefault(c)))
            .ToList();
}
