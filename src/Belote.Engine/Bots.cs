namespace Belote.Engine;

/// <summary>
/// A player that decides from its observation only — exactly what an external AI agent gets. Built-in bots
/// prove the seat interface; external agents use the HTTP / WebSocket API (docs/agent-protocol.md).
/// </summary>
public interface IBot
{
    string Name { get; }

    /// <summary>Returns the id of one of <see cref="PlayerView.LegalActions"/>.</summary>
    string ChooseAction(PlayerView view);

    /// <summary>The chosen action with the reason for it (shown in the review after the match). Default: no reason.</summary>
    BotDecision Decide(PlayerView view) => new(ChooseAction(view));

    /// <summary>
    /// Starts the bot's random numbers anew (arena: two bots that get the same seed for the same decision differ only where
    /// their settings matter). Default: nothing, for bots without random numbers.
    /// </summary>
    void Reseed(ulong seed) { }
}

public static class Bots
{
    /// <summary>
    /// The next combination to declare so that, together, the declarations are worth the most (a card counts once:
    /// four kings or the tierce J-Q-K, whichever gives more). Null when nothing is left worth declaring.
    /// </summary>
    public static string? BestDeclareAction(PlayerView view)
    {
        var set = BestDeclareSet(view);
        // the first of them in the legal order (the bots always declared so)
        return view.LegalActions.FirstOrDefault(a => set.Contains(a))?.Id;
    }

    /// <summary>
    /// Every declaration the bots would still make now (the best non-overlapping set, strongest first; empty when there is
    /// nothing worth declaring): the hint says them all at once, «объявите пятьдесят и терц».
    /// </summary>
    public static IReadOnlyList<LegalAction> BestDeclareSet(PlayerView view)
    {
        var declares = view.LegalActions.Where(a => a.Type == ActionTypes.Declare).ToList();
        if (declares.Count == 0) return [];
        var used = view.Declarations[view.Seat].SelectMany(c => c.Cards ?? []).Select(Card.Parse).ToHashSet();
        var free = view.Hand.Select(Card.Parse).Where(c => !used.Contains(c));
        var trump = GreedyBot.ParseTrump(view.Trump);
        var bestSet = Combinations.Best(free, view.Rules, view.Trump == LegalAction.NoTrumpCode, trump).Where(c => c.Value > 0).ToList();
        // The opponent already announced a stronger kind (four > hundred > fifty > tierce): mine could never count, so
        // do not tell it what I hold. Only the kind is known to me, which is enough: a higher kind always wins.
        if (bestSet.Count > 0 && view.Declarations[1 - view.Seat].Count > 0
            && view.Declarations[1 - view.Seat].Max(c => KindRank(Enum.Parse<CombinationKind>(c.Kind))) > bestSet.Max(c => KindRank(c.Kind)))
            return [];
        var best = bestSet.Select(c => c.Id).ToHashSet();
        return declares.Where(a => best.Contains(a.Combination!.Id)).OrderByDescending(a => a.Combination!.Value).ToList();
    }

    /// <summary>Strength of a kind when two players' best combinations are compared: four of a kind, then the longer run.</summary>
    private static int KindRank(CombinationKind k) => k switch
    {
        CombinationKind.FourOfAKind => 4,
        CombinationKind.Hundred => 3,
        CombinationKind.Fifty => 2,
        _ => 1,
    };

    /// <summary>
    /// "concede" when it is offered and changes nothing but the time: I took the trump, I lose the hand for certain
    /// (even taking every card left in play cannot beat the opponent: <see cref="ContractCertainlyLost"/>), I already
    /// have a trick (no capot given away) and I cannot announce Belote any more. A lost contract then scores the same
    /// (0 for me, the whole hand + counted combinations for the opponent) however the rest is played. Null otherwise.
    /// </summary>
    public static string? SafeConcedeAction(PlayerView view)
    {
        var concede = view.LegalActions.FirstOrDefault(a => a.Type == ActionTypes.Concede);
        if (concede is null || view.Contractor != view.Seat || view.TricksWon[view.Seat] == 0) return null;
        var trump = GreedyBot.ParseTrump(view.Trump);
        // Without a mandatory Belote an unannounced K+Q would be lost by conceding; a mandatory one is said automatically.
        if (!view.Rules.BeloteMandatory && trump is { } t && view.BeloteSeat is null)
        {
            var hand = view.Hand.Select(Card.Parse).ToHashSet();
            if (hand.Contains(new Card(Rank.King, t)) && hand.Contains(new Card(Rank.Queen, t))) return null;
        }
        return ContractCertainlyLost(view) ? concede.Id : null;
    }

    /// <summary>
    /// The contractor <paramref name="view"/>'s seat cannot win the comparison whatever the hidden cards are: even if it
    /// took all its own cards, the best cards the opponent could hold, the trick on the table and the last-trick bonus,
    /// its cards + combinations + Belote would not exceed what the opponent already has.
    /// </summary>
    public static bool ContractCertainlyLost(PlayerView view)
    {
        if (!view.DeclarationsResolved) return false;
        var me = view.Seat;
        var opp = 1 - me;
        var rules = view.Rules;
        var trump = GreedyBot.ParseTrump(view.Trump);
        int Pts(Card c) => CardValues.Points(c, trump, rules);

        var mine = view.Hand.Select(Card.Parse).ToHashSet();
        var played = view.Tricks.SelectMany(t => t.Cards).Concat(view.CurrentTrick).Select(Card.Parse).ToHashSet();
        Card? outOfPlay = view.Upcard is not null ? Card.Parse(view.Upcard) : null;
        var bestOpp = Deck.Standard24
            .Where(c => !mine.Contains(c) && !played.Contains(c) && c != outOfPlay)
            .Select(Pts).OrderDescending().Take(view.OpponentCardCount).Sum();

        var combos = new int[2];
        if (view.DeclarationWinner is { } w) combos[w] = view.Declarations[w].Sum(c => c.Value);
        var belote = new int[2];
        if (view.BeloteSeat is { } b) belote[b] = rules.BeloteValue;
        else if (trump is { } tr && mine.Contains(new Card(Rank.King, tr)) && mine.Contains(new Card(Rank.Queen, tr)))
            belote[me] = rules.BeloteValue; // still to be announced (or said automatically on conceding)

        var myMax = view.CardPointsTaken[me] + mine.Sum(Pts) + bestOpp + view.CurrentTrick.Select(Card.Parse).Sum(Pts)
            + rules.LastTrickBonus + combos[me] + belote[me];
        var oppMin = view.CardPointsTaken[opp] + combos[opp] + belote[opp];
        // A tie wins for the contractor (RuleSet.TieGoesToContractor): lost only when it cannot even reach the opponent.
        return rules.TieGoesToContractor ? myMax < oppMin : myMax <= oppMin;
    }

    public static IBot Create(string name, ulong seed, ExpertOptions? expert = null, int workers = 1) => name.ToLowerInvariant() switch
    {
        "random" => new RandomBot(seed),
        "greedy" => new GreedyBot(),
        "human" => (expert ?? ExpertOptions.Default).ToHumanBot(seed, workers),
        "expert" => (expert ?? ExpertOptions.Default).ToBot(seed, workers),
        _ => throw new ArgumentException($"Unknown bot '{name}'. Known: expert, greedy, random, human."),
    };

    public static readonly IReadOnlyList<string> Names = ["expert", "greedy", "random", "human"];
}

/// <summary>Picks any legal action except giving up the hand (seeded, so test runs repeat).</summary>
public sealed class RandomBot(ulong seed) : IBot
{
    private SplitMix64 _rng = new(seed);

    public string Name => "random";

    public string ChooseAction(PlayerView view)
    {
        var actions = view.LegalActions.Where(a => a.Type != ActionTypes.Concede).ToList();
        if (actions.Count == 0) throw new InvalidOperationException("No legal actions.");
        return actions[(int)_rng.NextBelow((ulong)actions.Count)].Id;
    }

    public BotDecision Decide(PlayerView view) => new(ChooseAction(view), new Explanation(ExplanationKinds.Random));
}

/// <summary>
/// Simple heuristics: takes a trump with 3+ cards of the suit or the jack / nine, declares everything, announces
/// Belote, wins a trick as cheaply as possible, otherwise discards its cheapest card.
/// </summary>
public sealed class GreedyBot : IBot
{
    public string Name => "greedy";

    public string ChooseAction(PlayerView view)
    {
        var actions = view.LegalActions;
        if (actions.Count == 0) throw new InvalidOperationException("No legal actions.");
        var hand = view.Hand.Select(Card.Parse).ToList();

        if (Bots.BestDeclareAction(view) is { } declare) return declare;
        if (actions.Any(a => a.Type == ActionTypes.Show)) return ActionTypes.Show;
        if (Bots.SafeConcedeAction(view) is { } concede) return concede;

        if (view.Phase == nameof(MatchPhase.Bidding)) return Bid(view, hand, actions);
        return Play(view, hand, actions);
    }

    public BotDecision Decide(PlayerView view) => new(ChooseAction(view), new Explanation(ExplanationKinds.Heuristic));

    private static int TrumpStrength(List<Card> hand, Suit suit) =>
        hand.Where(c => c.Suit == suit).Sum(c => c.Rank switch { Rank.Jack => 4, Rank.Nine => 3, Rank.Ace => 2, _ => 1 });

    /// <summary>Strength for a "choose" option: the trump suit, or aces / tens for "бой" ("NT").</summary>
    private static int OptionStrength(List<Card> hand, string code) => code == LegalAction.NoTrumpCode
        ? hand.Sum(c => c.Rank switch { Rank.Ace => 3, Rank.Ten => 1, _ => 0 })
        : TrumpStrength(hand, Card.ParseSuit(code));

    public static Suit? ParseTrump(string? code) =>
        code is null || code == LegalAction.NoTrumpCode ? null : Card.ParseSuit(code);

    private static string Bid(PlayerView view, List<Card> hand, IReadOnlyList<LegalAction> actions)
    {
        var take = actions.FirstOrDefault(a => a.Type == ActionTypes.Take);
        if (take is not null)
        {
            var up = Card.Parse(view.Upcard!);
            var strength = TrumpStrength([.. hand, up], up.Suit);
            var pass = actions.FirstOrDefault(a => a.Type == ActionTypes.Pass);
            return pass is null || strength >= 6 ? take.Id : pass.Id;
        }
        var choices = actions.Where(a => a.Type == ActionTypes.Choose).ToList();
        var best = choices
            .OrderByDescending(a => OptionStrength(a.TakeUpcard == true ? [.. hand, Card.Parse(view.Upcard!)] : hand, a.Suit!))
            .FirstOrDefault();
        var passAction = actions.FirstOrDefault(a => a.Type == ActionTypes.Pass);
        if (best is null) return passAction!.Id;
        var score = OptionStrength(best.TakeUpcard == true ? [.. hand, Card.Parse(view.Upcard!)] : hand, best.Suit!);
        return passAction is not null && score < 6 ? passAction.Id : best.Id;
    }

    private static string Play(PlayerView view, List<Card> hand, IReadOnlyList<LegalAction> actions)
    {
        var trump = ParseTrump(view.Trump);
        var plays = actions.Where(a => a.Type == ActionTypes.Play).ToList();
        // Prefer the Belote variant of the same card.
        LegalAction Pick(Card c) => plays.FirstOrDefault(a => a.Card == c.Code && a.Belote == true) ?? plays.First(a => a.Card == c.Code);
        var cards = plays.Select(a => Card.Parse(a.Card!)).Distinct().ToList();
        var rules = view.Rules;

        if (view.CurrentTrick.Count == 0)
        {
            // Lead the strongest card when it is a plain ace or the trump jack, else the cheapest one.
            var strong = cards.FirstOrDefault(c => (c.Suit != trump && c.Rank == Rank.Ace) || (c.Suit == trump && c.Rank == Rank.Jack));
            return Pick(strong != default ? strong : cards.OrderBy(c => CardValues.Points(c, trump, rules)).ThenBy(c => CardValues.Strength(c, trump)).First()).Id;
        }

        var lead = Card.Parse(view.CurrentTrick[0]);
        var winners = cards.Where(c => CardValues.Beats(c, lead, trump)).ToList();
        if (winners.Count > 0)
            return Pick(winners.OrderBy(c => c.Suit == trump ? 1 : 0).ThenBy(c => CardValues.Strength(c, trump)).First()).Id;
        return Pick(cards.OrderBy(c => CardValues.Points(c, trump, rules)).ThenBy(c => CardValues.Strength(c, trump)).First()).Id;
    }
}
