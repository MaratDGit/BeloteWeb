namespace Belote.Engine;

public static class ActionTypes
{
    /// <summary>Take the offered card (its suit becomes trump). Id "take".</summary>
    public const string Take = "take";
    /// <summary>Do not take / do not name a trump. Id "pass".</summary>
    public const string Pass = "pass";
    /// <summary>Name another trump; id "choose:H" or "choose:H+take" (also take the offered card); "choose:NT" = "бой" (no trump).</summary>
    public const string Choose = "choose";
    /// <summary>Announce a combination during the first trick; id "declare:tierce-H-K".</summary>
    public const string Declare = "declare";
    /// <summary>Show the declared combinations during the second trick; id "show". Not shown = does not count.</summary>
    public const string Show = "show";
    /// <summary>Play a card; id "play:QH" or "play:QH+belote" (announce Belote with the first of K+Q of trump).</summary>
    public const string Play = "play";
    /// <summary>
    /// Give up the rest of the hand ("сбросить карты"); id "concede". Offered on your move once the declarations are
    /// settled (<see cref="RuleSet.ConcedeAllowed"/>): your tricks stay yours, all cards still in play go to the opponent.
    /// </summary>
    public const string Concede = "concede";
}

/// <summary>
/// A legal action offered to the seat that must act. <see cref="Id"/> is the only thing a client sends back;
/// the other fields describe it for UIs and agents.
/// </summary>
public sealed record LegalAction(
    string Id,
    string Type,
    string? Card = null,
    string? Suit = null,
    bool? TakeUpcard = null,
    bool? Belote = null,
    CombinationInfo? Combination = null)
{
    public static LegalAction TakeAction() => new(ActionTypes.Take, ActionTypes.Take);
    public static LegalAction PassAction() => new(ActionTypes.Pass, ActionTypes.Pass);

    /// <summary>Code of the no-trump game ("бой") where a suit code is expected.</summary>
    public const string NoTrumpCode = "NT";

    /// <summary>Name a trump suit, or "бой" when <paramref name="suit"/> is null.</summary>
    public static LegalAction ChooseAction(Suit? suit, bool take)
    {
        var code = suit is { } s ? Engine.Card.SuitCode(s) : NoTrumpCode;
        return new($"choose:{code}{(take ? "+take" : "")}", ActionTypes.Choose, Suit: code, TakeUpcard: take);
    }

    public static LegalAction ShowAction() => new(ActionTypes.Show, ActionTypes.Show);
    public static LegalAction ConcedeAction() => new(ActionTypes.Concede, ActionTypes.Concede);

    public static LegalAction DeclareAction(Combination c) =>
        new($"declare:{c.Id}", ActionTypes.Declare, Combination: CombinationInfo.From(c, showCards: true));

    public static LegalAction PlayAction(Card card, bool belote) =>
        new($"play:{card.Code}{(belote ? "+belote" : "")}", ActionTypes.Play, Card: card.Code, Belote: belote);
}

/// <summary>JSON-friendly description of a combination. Cards are null when the observer may not see them yet.</summary>
public sealed record CombinationInfo(string Id, string Kind, string? Suit, string HighRank, int Length, int Value, IReadOnlyList<string>? Cards, bool Hidden = false)
{
    /// <summary>
    /// What the opponent knows of a combination that was only announced by its kind ("Терц", "Пятьдесят"): no suit, no
    /// high card (the id is just the kind), the length / value of the kind's minimum.
    /// </summary>
    public static CombinationInfo Mask(Combination c) => Mask(c.Kind);

    public static CombinationInfo Mask(CombinationKind kind) => new(
        kind.ToString().ToLowerInvariant(),
        kind.ToString(),
        null,
        "",
        kind switch { CombinationKind.Tierce => 3, CombinationKind.Fifty => 4, CombinationKind.Hundred => 5, _ => 4 },
        kind switch { CombinationKind.Tierce => 20, CombinationKind.Fifty => 50, _ => 100 },
        null,
        Hidden: true);

    public static CombinationInfo From(Combination c, bool showCards) => new(
        c.Id,
        c.Kind.ToString(),
        c.Suit is { } s ? Engine.Card.SuitCode(s) : null,
        Engine.Card.RankCode(c.HighRank),
        c.Length,
        c.Value,
        showCards ? c.Cards.Select(x => x.Code).ToArray() : null);
}

public sealed class RuleViolationException(string message) : Exception(message);
