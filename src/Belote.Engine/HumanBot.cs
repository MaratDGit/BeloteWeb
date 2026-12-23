namespace Belote.Engine;

/// <summary>
/// How people bid, fitted to real decisions (2026-12-17): 295 round-1 bids of the site owner against the expert bot and 50 of a
/// Totogaming player. Card strength J 3, 9 3, A 2, 10 1, K 2, Q 2 (K and Q count double: they make the Belote), summed over the
/// trump suit including the offered card; take it from 6. The rule agrees with the owner in 96% of round-1 bids (cross-validated
/// 92.5% on all data; the plain greedy rule J4/9:3/A2 is 86%). Round 2 (50 bids only): the best named suit by the same
/// strength (the offered card in the hand costs 1: people mostly name a suit without it), "бой" counts 2 per ace and 1 per
/// ten; the elder passes below 7, the dealer has to name one.
/// </summary>
public static class HumanBid
{
    public const int TakeThreshold = 6;
    public const int ChooseThreshold = 7;

    public static int Strength(IEnumerable<Card> cards, Suit? suit) => suit is { } s
        ? cards.Where(c => c.Suit == s).Sum(c => c.Rank switch { Rank.Jack => 3, Rank.Nine => 3, Rank.Ace => 2, Rank.Ten => 1, Rank.King => 2, Rank.Queen => 2, _ => 0 })
        : cards.Sum(c => c.Rank switch { Rank.Ace => 2, Rank.Ten => 1, _ => 0 });

    /// <summary>The strength of a round-2 option for a hand (the offered card joins it when the option takes it).</summary>
    public static double OptionStrength(IReadOnlyList<Card> hand, Card upcard, Suit? trump, bool takeUpcard) =>
        Strength(takeUpcard ? [.. hand, upcard] : hand, trump) - (takeUpcard ? 1 : 0);

    /// <summary>The best round-2 choice of a hand: trump (null = "бой") and whether it takes the offered card.</summary>
    public static (Suit? Trump, bool Take, double Strength)? BestChoice(IReadOnlyList<Card> hand, Card upcard, bool allowNoTrump)
    {
        (Suit? Trump, bool Take, double Strength)? best = null;
        IEnumerable<Suit?> options = Deck.Suits.Where(s => s != upcard.Suit).Select(s => (Suit?)s);
        if (allowNoTrump) options = options.Append(null);
        foreach (var t in options)
            foreach (var take in new[] { false, true })
            {
                var str = OptionStrength(hand, upcard, t, take);
                if (best is null || str > best.Value.Strength) best = (t, take, str);
            }
        return best;
    }

    /// <summary>The bidding action a person would take, from the seat's own view.</summary>
    public static string Choose(PlayerView view)
    {
        var actions = view.LegalActions;
        var hand = view.Hand.Select(Card.Parse).ToList();
        var up = Card.Parse(view.Upcard!);
        var pass = actions.FirstOrDefault(a => a.Type == ActionTypes.Pass);
        var take = actions.FirstOrDefault(a => a.Type == ActionTypes.Take);
        if (take is not null)
            return pass is null || Strength([.. hand, up], up.Suit) >= TakeThreshold ? take.Id : pass.Id;

        var choices = actions.Where(a => a.Type == ActionTypes.Choose).ToList();
        var best = choices
            .OrderByDescending(a => OptionStrength(hand, up, GreedyBot.ParseTrump(a.Suit), a.TakeUpcard == true))
            .FirstOrDefault();
        if (best is null) return pass!.Id;
        var score = OptionStrength(hand, up, GreedyBot.ParseTrump(best.Suit), best.TakeUpcard == true);
        return pass is not null && score < ChooseThreshold ? pass.Id : best.Id;
    }
}

/// <summary>
/// A bot that plays like the people in the data: it bids by <see cref="HumanBid"/> (a sharp strength threshold, no sampling),
/// and plays, declares and shows like the expert. Meant as a stand-in for a human opponent in the arena and as the
/// "human style" of the lobby; its bidding is the measured human one, its card play stays strong.
/// </summary>
public sealed class HumanBot(ExpertBot expert) : IBot
{
    public HumanBot(ulong seed, int playSamples = 400, int bidSamples = 120) : this(new ExpertBot(seed, playSamples, bidSamples)) { }

    private readonly ExpertBot _expert = expert;

    /// <summary>The expert that plays the cards (its settings; the server reads its inference switches for live notes).</summary>
    public ExpertBot Expert => _expert;

    public string Name => "human";

    public void Reseed(ulong seed) => _expert.Reseed(seed);

    public string ChooseAction(PlayerView view) => Decide(view).ActionId;

    public BotDecision Decide(PlayerView view)
    {
        var actions = view.LegalActions;
        if (view.Phase == "Bidding" && actions.Count > 1 && view.Upcard is not null)
            return new BotDecision(HumanBid.Choose(view), new Explanation(ExplanationKinds.HumanBid));
        return _expert.Decide(view);
    }
}
