using System.Collections.Immutable;

namespace Belote.Engine;

public enum MatchPhase
{
    /// <summary>Trump selection: take / pass the offered card, then name another trump.</summary>
    Bidding,
    /// <summary>Tricks are played (declarations during the first trick).</summary>
    Playing,
    MatchOver,
}

public enum BiddingRound
{
    /// <summary>Take or pass the offered card (its suit becomes trump).</summary>
    First,
    /// <summary>Both passed: name another trump (the elder may pass, the dealer must choose).</summary>
    Second,
}

public sealed record Trick(int Leader, ImmutableArray<Card> Cards, int Winner, int Points);

/// <summary>One completed hand — a row of the score table.</summary>
public sealed record HandResult(
    int Number,
    int Dealer,
    int Contractor,
    Suit? Trump,
    bool ContractorWon,
    ImmutableArray<int> CardPoints,
    ImmutableArray<int> CombinationPoints,
    ImmutableArray<int> BelotePoints,
    ImmutableArray<int> TricksWon,
    ImmutableArray<int> HandScore,
    ImmutableArray<int> TotalAfter,
    ImmutableArray<Combination> ScoredCombinations,
    Trick? LastTrick,
    int? ConcededBy = null);

/// <summary>State of the hand being played. Everything here is server-side truth; players see a <see cref="PlayerView"/>.</summary>
public sealed record HandState
{
    public required int Number { get; init; }
    public required int Dealer { get; init; }
    /// <summary>The dealer's opponent: acts first in bidding and leads the first trick.</summary>
    public int Elder => 1 - Dealer;

    public required ImmutableArray<ImmutableArray<Card>> Hands { get; init; }
    /// <summary>Undealt cards, next card first.</summary>
    public required ImmutableArray<Card> Stock { get; init; }
    /// <summary>The face-up card offered as trump.</summary>
    public required Card Upcard { get; init; }
    public bool UpcardTaken { get; init; }

    public BiddingRound Round { get; init; } = BiddingRound.First;
    /// <summary>Seat to act during bidding.</summary>
    public int BidTurn { get; init; }

    /// <summary>The trump suit; null before it is chosen and in "бой" (see <see cref="NoTrump"/>).</summary>
    public Suit? Trump { get; init; }
    /// <summary>"Бой" was named: no trump suit, ace 19, own four-of-a-kind values, no Belote.</summary>
    public bool NoTrump { get; init; }
    /// <summary>The player who took / named the trump ("взявший козырь").</summary>
    public int? Contractor { get; init; }

    public ImmutableArray<Trick> Tricks { get; init; } = [];
    public int Leader { get; init; }
    public ImmutableArray<Card> CurrentTrick { get; init; } = [];

    /// <summary>Combinations announced during the first trick, per seat (the opponent sees only their kind).</summary>
    public ImmutableArray<ImmutableArray<Combination>> Declared { get; init; } = [[], []];
    /// <summary>Who showed their declared combinations during the second trick (action "show").</summary>
    public ImmutableArray<bool> Shown { get; init; } = [false, false];
    /// <summary>Seat whose declarations count (set when the second trick is complete), null = nobody / not yet.</summary>
    public int? DeclarationWinner { get; init; }
    public bool DeclarationsResolved { get; init; }

    /// <summary>Seat that announced Belote (K+Q of trump).</summary>
    public int? BeloteSeat { get; init; }

    /// <summary>Seat that gave up the rest of the hand (action "concede"); the cards left in play go to the other seat.</summary>
    public int? ConcededBy { get; init; }

    /// <summary>Everything said at the table during this hand, in order (bidding, declarations, showing, Belote).</summary>
    public ImmutableArray<GameEvent> Events { get; init; } = [];
}

public static class GameEventTypes
{
    public const string Take = "take";
    public const string Pass = "pass";
    public const string Choose = "choose";
    public const string Declare = "declare";
    public const string Show = "show";
    public const string Belote = "belote";
    public const string Rebelote = "rebelote";
    public const string Concede = "concede";
}

/// <summary>A public announcement. Declared combinations are shown to the opponent by kind only until "show".</summary>
public sealed record GameEvent(
    int Seat,
    string Type,
    string? Suit = null,
    bool? TakeUpcard = null,
    ImmutableArray<Combination> Combinations = default,
    Card? Card = null);

public sealed record MatchState
{
    public required RuleSet Rules { get; init; }
    public required ulong Seed { get; init; }
    public required int FirstDealer { get; init; }
    public MatchPhase Phase { get; init; }
    public required HandState Hand { get; init; }
    public ImmutableArray<int> Scores { get; init; } = [0, 0];
    public ImmutableArray<HandResult> History { get; init; } = [];
    public int? Winner { get; init; }
    /// <summary>Why the match ended: "score", "timeout", "disconnect", "resign".</summary>
    public string? EndReason { get; init; }
    /// <summary>Increments on every applied action; clients use it to detect changes and stale actions.</summary>
    public int Version { get; init; }

    /// <summary>Seat that must act now, null when the match is over.</summary>
    public int? ToAct => Phase switch
    {
        MatchPhase.Bidding => Hand.BidTurn,
        MatchPhase.Playing => (Hand.Leader + Hand.CurrentTrick.Length) % 2,
        _ => null,
    };
}
