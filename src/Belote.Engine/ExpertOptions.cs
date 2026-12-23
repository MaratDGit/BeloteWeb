namespace Belote.Engine;

/// <summary>
/// Every tunable of <see cref="ExpertBot"/> as plain data (stored per user, sent as JSON, written by the settings popup).
/// Defaults are the arena-accepted ones. Margins: 0 = that rule is off. See the properties of <see cref="ExpertBot"/> for what each does.
/// </summary>
public sealed record ExpertOptions
{
    public static readonly ExpertOptions Default = new();

    // Strength (time per move grows with the samples)
    public int PlaySamples { get; init; } = 400;
    public int BidSamples { get; init; } = 120;

    // Bidding
    public bool ModelPass { get; init; } = true;
    public double BidMargin { get; init; } = 0.5;
    public double OpponentTakeThreshold { get; init; } = 5.25;
    public double OpponentChooseThreshold { get; init; } = 5.0;
    public bool HumanOpponent { get; init; }
    public bool ForcedBidInference { get; init; } = true;
    public bool ThresholdsInInference { get; init; }
    public bool NoTrumpPassInference { get; init; } = true;
    public bool ExactBidReading { get; init; }

    // Match
    public bool MatchAware { get; init; } = true;
    public bool PointsWhenDecided { get; init; } = true;
    public double TieMargin { get; init; }

    // What it infers about the opponent's hand
    public bool BeloteInference { get; init; } = true;
    public bool RunInference { get; init; } = true;
    public bool DeclarationInference { get; init; } = true;
    public bool KindInference { get; init; } = true;
    public bool NineInference { get; init; } = true;
    public bool PlayInference { get; init; }
    public double DiscardTemperature { get; init; } = 4.0;
    public bool QuietDeclarations { get; init; } = true;

    // Play
    public bool AllHands { get; init; }
    public double KeepLastTrumpMargin { get; init; } = 1.0;
    public double SpareTrumpMargin { get; init; } = 0.3;
    public bool VoidTrumpControl { get; init; }
    public double NoTrumpFollowerMargin { get; init; }
    public double SafeTrumpMargin { get; init; } = 1.0;
    public double DrawTrumpMargin { get; init; } = 0.5;
    public double HideMargin { get; init; }
    public bool StrictMargins { get; init; }
    public bool ScaledMargins { get; init; }
    public bool SmartDeclare { get; init; }
    /// <summary>Arena only (a deliberately weaker, human-like discard): <see cref="Clamped"/> turns it off for the server.</summary>
    public bool CheapDiscard { get; init; }

    // Endgame information-set search
    public int InfoSetTricks { get; init; }
    public int InfoSetMaxWorlds { get; init; } = 400;

    /// <summary>The same options with every value forced into a sane range (a client may send anything).</summary>
    public ExpertOptions Clamped() => this with
    {
        PlaySamples = Math.Clamp(PlaySamples, 10, 2000),
        BidSamples = Math.Clamp(BidSamples, 10, 800),
        BidMargin = Num(BidMargin, -5, 5),
        OpponentTakeThreshold = Num(OpponentTakeThreshold, 0, 12),
        OpponentChooseThreshold = Num(OpponentChooseThreshold, 0, 12),
        TieMargin = Num(TieMargin, 0, 5),
        DiscardTemperature = Num(DiscardTemperature, 0.5, 20),
        KeepLastTrumpMargin = Num(KeepLastTrumpMargin, 0, 10),
        SpareTrumpMargin = Num(SpareTrumpMargin, 0, 10),
        SafeTrumpMargin = Num(SafeTrumpMargin, 0, 10),
        DrawTrumpMargin = Num(DrawTrumpMargin, 0, 10),
        NoTrumpFollowerMargin = Num(NoTrumpFollowerMargin, 0, 10),
        HideMargin = Num(HideMargin, 0, 5),
        InfoSetTricks = Math.Clamp(InfoSetTricks, 0, 9),
        InfoSetMaxWorlds = Math.Clamp(InfoSetMaxWorlds, 10, 2000),
        CheapDiscard = false,
    };

    private static double Num(double v, double min, double max) => double.IsFinite(v) ? Math.Clamp(v, min, max) : min;

    public ExpertBot ToBot(ulong seed, int workers = 1) => new(seed, PlaySamples, BidSamples)
    {
        Workers = workers,
        BidMargin = BidMargin, ModelPass = ModelPass, MatchAware = MatchAware, PointsWhenDecided = PointsWhenDecided, TieMargin = TieMargin,
        SmartDeclare = SmartDeclare, PlayInference = PlayInference, CheapDiscard = CheapDiscard, HideMargin = HideMargin, StrictMargins = StrictMargins,
        KeepLastTrumpMargin = KeepLastTrumpMargin, SpareTrumpMargin = SpareTrumpMargin, VoidTrumpControl = VoidTrumpControl, NoTrumpFollowerMargin = NoTrumpFollowerMargin, SafeTrumpMargin = SafeTrumpMargin,
        DrawTrumpMargin = DrawTrumpMargin, BeloteInference = BeloteInference, RunInference = RunInference, DeclarationInference = DeclarationInference, KindInference = KindInference, NineInference = NineInference,
        DiscardTemperature = DiscardTemperature, InfoSetTricks = InfoSetTricks, InfoSetMaxWorlds = InfoSetMaxWorlds,
        OpponentTakeThreshold = OpponentTakeThreshold, OpponentChooseThreshold = OpponentChooseThreshold, HumanOpponent = HumanOpponent,
        ForcedBidInference = ForcedBidInference, ThresholdsInInference = ThresholdsInInference, NoTrumpPassInference = NoTrumpPassInference,
        QuietDeclarations = QuietDeclarations, ScaledMargins = ScaledMargins,
        ExactBidReading = ExactBidReading, AllHands = AllHands,
    };

    /// <summary>The "human style" bot (<see cref="HumanBot"/>): bids like people, plays, declares and infers with these settings.</summary>
    public HumanBot ToHumanBot(ulong seed, int workers = 1) => new(ToBot(seed, workers));
}
