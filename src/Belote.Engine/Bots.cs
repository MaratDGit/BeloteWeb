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
}

public static class Bots
{
    /// <summary>
    /// The next combination to declare so that, together, the declarations are worth the most (a card counts once:
    /// four kings or the tierce J-Q-K, whichever gives more). Null when nothing is left worth declaring.
    /// </summary>
    public static string? BestDeclareAction(PlayerView view)
    {
        var declares = view.LegalActions.Where(a => a.Type == ActionTypes.Declare).ToList();
        if (declares.Count == 0) return null;
        var used = view.Declarations[view.Seat].SelectMany(c => c.Cards ?? []).Select(Card.Parse).ToHashSet();
        var free = view.Hand.Select(Card.Parse).Where(c => !used.Contains(c));
        var trump = GreedyBot.ParseTrump(view.Trump);
        var best = Combinations.Best(free, view.Rules, view.Trump == LegalAction.NoTrumpCode, trump)
            .Where(c => c.Value > 0).Select(c => c.Id).ToHashSet();
        return declares.FirstOrDefault(a => best.Contains(a.Combination!.Id))?.Id;
    }

    public static IBot Create(string name, ulong seed) => name.ToLowerInvariant() switch
    {
        "random" => new RandomBot(seed),
        "greedy" => new GreedyBot(),
        "expert" => new ExpertBot(seed),
        _ => throw new ArgumentException($"Unknown bot '{name}'. Known: expert, greedy, random."),
    };

    public static readonly IReadOnlyList<string> Names = ["expert", "greedy", "random"];
}

/// <summary>Picks any legal action (seeded, so test runs repeat).</summary>
public sealed class RandomBot(ulong seed) : IBot
{
    private SplitMix64 _rng = new(seed);

    public string Name => "random";

    public string ChooseAction(PlayerView view)
    {
        if (view.LegalActions.Count == 0) throw new InvalidOperationException("No legal actions.");
        return view.LegalActions[(int)_rng.NextBelow((ulong)view.LegalActions.Count)].Id;
    }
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

        if (view.Phase == nameof(MatchPhase.Bidding)) return Bid(view, hand, actions);
        return Play(view, hand, actions);
    }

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
        var rules = RuleSet.Default;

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
