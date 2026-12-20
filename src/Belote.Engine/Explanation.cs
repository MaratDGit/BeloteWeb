namespace Belote.Engine;

/// <summary>An action chosen by a bot together with the reason (shown in the review window after the match).</summary>
public sealed record BotDecision(string ActionId, Explanation? Explanation = null);

public static class ExplanationKinds
{
    /// <summary>Only one legal action.</summary>
    public const string Forced = "forced";
    /// <summary>Declaring a combination only adds points.</summary>
    public const string Declare = "declare";
    /// <summary>Showing always scores when it is offered.</summary>
    public const string Show = "show";
    /// <summary>The hand is lost for certain, giving it up changes no score.</summary>
    public const string Concede = "concede";
    /// <summary>Bidding: options compared over sampled deals.</summary>
    public const string Bid = "bid";
    /// <summary>Card play: candidates compared over sampled deals solved exactly.</summary>
    public const string Play = "play";
    /// <summary>A simple rule of thumb (greedy bot).</summary>
    public const string Heuristic = "heuristic";
    /// <summary>Bidding by the strength rule fitted to people (<see cref="HumanBid"/>).</summary>
    public const string HumanBid = "humanbid";
    /// <summary>A random move (random bot).</summary>
    public const string Random = "random";
}

/// <summary>
/// One action the bot compared, with its average value. Higher is better for the bot. For bidding,
/// <see cref="MyCombos"/> / <see cref="OppCombos"/> are the expected counted combination points of each side over the
/// imagined deals (the opponent's possible combinations follow from my 6 cards and the offered card).
/// </summary>
public sealed record ExplainOption(string ActionId, double Value, bool Chosen, double? MyCombos = null, double? OppCombos = null);

/// <summary>
/// A fact the bot used about the opponent, from public information only. Codes: <c>void</c> (Arg = suit: no cards of it),
/// <c>no-trumps</c>, <c>no-higher-trump</c>, <c>holds</c> (Arg = card it certainly holds), <c>not-holds</c> (Arg = card it certainly lacks: it played the other one of K+Q of trump without Belote).
/// </summary>
public sealed record ExplainFact(string Code, string? Arg = null);

/// <summary>
/// Why a bot chose its action — structured, the UI turns it into Russian text. Values are average results of the hand
/// (match chance on the unit scale when match awareness is on) over <see cref="Samples"/> sampled deals; for bidding
/// <see cref="PassValue"/> is what passing is worth and <see cref="Margin"/> is the extra a contract must beat it by.
/// <see cref="Cards"/>: the bot's card map before the move (<see cref="CardMap"/>, the unseen cards only);
/// <see cref="Rejected"/>: imagined deals that disagreed with the map and were not used.
/// <see cref="TrumpRule"/>: a trump rule changed the card the search preferred — "last" (the opponent has no trumps:
/// my last trump kept for the last trick), "spare" (no trumps there: a trump not spent for nothing), "safe" (no 9 / ace
/// of trump led while the jack may be with the opponent), "draw" (my contract: a trump led to pull the opponent's).
/// <see cref="Worlds"/>: the endgame was searched exactly over this many possible opponent hands (no sampled deals,
/// <see cref="Samples"/> is 0).
/// </summary>
public sealed record Explanation(
    string Kind,
    int Samples = 0,
    IReadOnlyList<ExplainOption>? Options = null,
    double? PassValue = null,
    double? Margin = null,
    IReadOnlyList<ExplainFact>? Facts = null,
    double? PointsWeight = null,
    double? TieMargin = null,
    IReadOnlyList<ExplainCard>? Cards = null,
    int? Rejected = null,
    string? TrumpRule = null,
    int? Worlds = null);
