namespace Belote.Engine;

/// <summary>
/// What one seat may see — the observation sent to browsers, bots and AI agents. Contains no hidden information:
/// the opponent's hand and the stock are only counted. Serialized as camelCase JSON (see docs/agent-protocol.md).
/// </summary>
public sealed record PlayerView
{
    public required int Seat { get; init; }
    public required int Version { get; init; }
    public required string Phase { get; init; }
    public string? BiddingRound { get; init; }
    public int? ToAct { get; init; }
    public bool YourTurn { get; init; }
    public required int HandNumber { get; init; }
    public required int Dealer { get; init; }
    public required int Elder { get; init; }

    public required IReadOnlyList<string> Hand { get; init; }
    public required int OpponentCardCount { get; init; }
    public required int StockCount { get; init; }
    /// <summary>The offered card while it is still on the table (bidding, or not taken).</summary>
    public string? Upcard { get; init; }
    public bool UpcardTaken { get; init; }
    /// <summary>Trump suit code, "NT" = "бой" (no trump), null = not chosen yet.</summary>
    public string? Trump { get; init; }
    public int? Contractor { get; init; }

    public int Leader { get; init; }
    public required IReadOnlyList<string> CurrentTrick { get; init; }
    public TrickView? LastTrick { get; init; }
    public required IReadOnlyList<int> TricksWon { get; init; }
    /// <summary>Card points taken so far (public: every played card is seen by both).</summary>
    public required IReadOnlyList<int> CardPointsTaken { get; init; }

    /// <summary>Declarations per seat. The opponent's cards are hidden until they are shown (action "show" in the second trick).</summary>
    public required IReadOnlyList<IReadOnlyList<CombinationInfo>> Declarations { get; init; }
    /// <summary>Who has shown their declarations.</summary>
    public required IReadOnlyList<bool> Shown { get; init; }
    public int? DeclarationWinner { get; init; }
    public bool DeclarationsResolved { get; init; }
    public int? BeloteSeat { get; init; }

    public required IReadOnlyList<int> Scores { get; init; }
    public required int TargetScore { get; init; }
    /// <summary>The rules of this match (card values, scoring) — public, agents need them to evaluate moves.</summary>
    public required RuleSet Rules { get; init; }
    public required IReadOnlyList<HandResultView> History { get; init; }
    public int? Winner { get; init; }
    public string? EndReason { get; init; }

    /// <summary>All completed tricks of the current hand, in order (public: both players saw every card).</summary>
    public required IReadOnlyList<TrickView> Tricks { get; init; }

    /// <summary>What was said at the table during this hand, in order (bidding, declarations, showing, Belote / Rebelote).</summary>
    public required IReadOnlyList<EventView> Events { get; init; }

    /// <summary>Actions this seat may take now (empty when it is not its turn). Send back one <c>id</c>.</summary>
    public required IReadOnlyList<LegalAction> LegalActions { get; init; }

    public static PlayerView For(MatchState state, int seat)
    {
        var h = state.Hand;
        var tricksWon = new int[2];
        var points = new int[2];
        foreach (var t in h.Tricks)
        {
            tricksWon[t.Winner]++;
            points[t.Winner] += t.Points;
        }
        var last = h.Tricks.Length > 0 ? h.Tricks[^1] : null;

        IReadOnlyList<CombinationInfo> Decl(int s) => h.Declared[s]
            .Select(c => EventView.Visible(h, s, seat, c) ? CombinationInfo.From(c, showCards: s == seat || h.Shown[s]) : CombinationInfo.Mask(c))
            .ToArray();

        return new PlayerView
        {
            Seat = seat,
            Version = state.Version,
            Phase = state.Phase.ToString(),
            BiddingRound = state.Phase == MatchPhase.Bidding ? h.Round.ToString() : null,
            ToAct = state.ToAct,
            YourTurn = state.ToAct == seat,
            HandNumber = h.Number,
            Dealer = h.Dealer,
            Elder = h.Elder,
            Hand = h.Hands[seat].Select(c => c.Code).ToArray(),
            OpponentCardCount = h.Hands[1 - seat].Length,
            StockCount = h.Stock.Length,
            Upcard = h.UpcardTaken ? null : h.Upcard.Code,
            UpcardTaken = h.UpcardTaken,
            Trump = h.NoTrump ? LegalAction.NoTrumpCode : h.Trump is { } tr ? Card.SuitCode(tr) : null,
            Contractor = h.Contractor,
            Leader = h.Leader,
            CurrentTrick = h.CurrentTrick.Select(c => c.Code).ToArray(),
            LastTrick = last is null ? null : TrickView.From(last),
            TricksWon = tricksWon,
            CardPointsTaken = points,
            Declarations = [Decl(0), Decl(1)],
            Shown = h.Shown,
            DeclarationWinner = h.DeclarationWinner,
            DeclarationsResolved = h.DeclarationsResolved,
            BeloteSeat = h.BeloteSeat,
            Scores = state.Scores,
            TargetScore = state.Rules.TargetScore,
            Rules = state.Rules,
            History = state.History.Select(HandResultView.From).ToArray(),
            Winner = state.Winner,
            EndReason = state.EndReason,
            Tricks = h.Tricks.Select(TrickView.From).ToArray(),
            Events = h.Events.Select(e => EventView.From(e, seat, h)).ToArray(),
            LegalActions = BeloteGame.LegalActions(state, seat),
        };
    }
}

/// <param name="Full">Declarations only: the announcement says the high card too ("50 до Т"): the answer to an opponent's
/// declaration of the same kind. The first announcement of a kind says the kind only ("50").</param>
public sealed record EventView(int Seat, string Type, string? Suit, bool? TakeUpcard, IReadOnlyList<CombinationInfo>? Combinations, string? Card, bool? Full = null)
{
    /// <summary>
    /// Whether <paramref name="observer"/> may know the suit and high card of a declared combination of <paramref name="owner"/>:
    /// its owner, after it was shown, once the declarations are settled, or when the answering player (the dealer, who
    /// moves second in the first trick) named it in reply to the same kind declared by the other ("50 до Т").
    /// </summary>
    public static bool Visible(HandState h, int owner, int observer, Combination c) =>
        owner == observer || h.Shown[owner] || h.DeclarationsResolved || Answers(h, owner, c);

    /// <summary>The combination is an answer to the opponent's declaration of the same kind: announced in full.</summary>
    public static bool Answers(HandState h, int owner, Combination c) =>
        owner == h.Dealer && h.Declared[1 - owner].Any(d => d.Kind == c.Kind);

    /// <summary>A declaration's cards are visible to the opponent only in the "show" event; suit / high card as <see cref="Visible"/>.</summary>
    public static EventView From(GameEvent e, int observer, HandState h) => new(
        e.Seat, e.Type, e.Suit, e.TakeUpcard,
        e.Combinations.IsDefaultOrEmpty
            ? null
            : e.Combinations.Select(c => e.Type == GameEventTypes.Show || Visible(h, e.Seat, observer, c)
                ? CombinationInfo.From(c, showCards: e.Seat == observer || e.Type == GameEventTypes.Show)
                : CombinationInfo.Mask(c)).ToArray(),
        e.Card?.Code,
        e.Type == GameEventTypes.Declare && !e.Combinations.IsDefaultOrEmpty ? e.Combinations.All(c => Answers(h, e.Seat, c)) : null);
}

public sealed record TrickView(int Leader, IReadOnlyList<string> Cards, int Winner, int Points)
{
    public static TrickView From(Trick t) => new(t.Leader, t.Cards.Select(c => c.Code).ToArray(), t.Winner, t.Points);
}

public sealed record HandResultView(
    int Number, int Dealer, int Contractor, string Trump, bool ContractorWon,
    IReadOnlyList<int> CardPoints, IReadOnlyList<int> CombinationPoints, IReadOnlyList<int> BelotePoints,
    IReadOnlyList<int> TricksWon, IReadOnlyList<int> HandScore, IReadOnlyList<int> TotalAfter,
    IReadOnlyList<CombinationInfo> ScoredCombinations, TrickView? LastTrick, int? ConcededBy)
{
    public static HandResultView From(HandResult r) => new(
        r.Number, r.Dealer, r.Contractor, r.Trump is { } t ? Card.SuitCode(t) : LegalAction.NoTrumpCode, r.ContractorWon,
        r.CardPoints, r.CombinationPoints, r.BelotePoints, r.TricksWon, r.HandScore, r.TotalAfter,
        r.ScoredCombinations.Select(c => CombinationInfo.From(c, showCards: true)).ToArray(),
        r.LastTrick is null ? null : TrickView.From(r.LastTrick), r.ConcededBy);
}
