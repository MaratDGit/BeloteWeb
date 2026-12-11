namespace Belote.Engine;

/// <summary>
/// All tunable rules. Defaults follow docs/rules-ru.md; where that text is ambiguous the choice is marked
/// "OPEN QUESTION" (see AGENTS.md → Open questions). The rules are part of the match state, so a saved / replayed
/// match always uses the rules it was started with.
/// </summary>
public sealed record RuleSet
{
    /// <summary>The match ends when a player reaches this score after a hand (501 / 1001; 51 / 101 with ScoreUnit 10).</summary>
    public int TargetScore { get; init; } = 501;

    /// <summary>
    /// 1 = full points (162 per hand). 10 = "small" points: every hand result is divided by 10 and rounded half up
    /// (162 → 16). OPEN QUESTION: the text shows both ("162 (16)", "501 (51)").
    /// </summary>
    public int ScoreUnit { get; init; } = 1;

    /// <summary>Cards dealt to each player before the trump is offered.</summary>
    public int InitialHandSize { get; init; } = 6;

    /// <summary>Extra cards for the player who takes the offered card (besides the card itself).</summary>
    public int TakerExtraCards { get; init; } = 2;

    /// <summary>Extra cards for the other player.</summary>
    public int OtherExtraCards { get; init; } = 3;

    /// <summary>
    /// OPEN QUESTION: when a player names another trump WITHOUT taking the offered card — extra cards for that player
    /// (the offered card stays out of play; the other player gets <see cref="OtherExtraCards"/>).
    /// </summary>
    public int ChooserWithoutUpcardExtraCards { get; init; } = 3;

    /// <summary>Value of a non-trump ace. The text says 11 in the table and "A - 19" in a note (OPEN QUESTION).</summary>
    public int NonTrumpAceValue { get; init; } = 11;

    /// <summary>Bonus for the last trick.</summary>
    public int LastTrickBonus { get; init; } = 10;

    /// <summary>Bonus to the opponent of a player who took no tricks ("Капут", two players).</summary>
    public int CapotBonus { get; init; } = 21;

    /// <summary>
    /// "From 162 the opponent's card points are subtracted": the hand total used when the contractor wins.
    /// 162 = all 24 cards + last trick, although only the dealt cards are played (OPEN QUESTION).
    /// Null = use the points actually played in this hand.
    /// </summary>
    public int? HandTotal { get; init; } = 162;

    /// <summary>
    /// Four-of-a-kind values by rank. Default = the first list of the text (J 200, 9 140, A 110, 10/K/Q 100).
    /// The text also gives A 190, 10/K/Q/J 100, 9 0 (OPEN QUESTION).
    /// </summary>
    public IReadOnlyDictionary<Rank, int> FourOfAKindValues { get; init; } = new Dictionary<Rank, int>
    {
        [Rank.Jack] = 200,
        [Rank.Nine] = 140,
        [Rank.Ace] = 110,
        [Rank.Ten] = 100,
        [Rank.King] = 100,
        [Rank.Queen] = 100,
    };

    public int TierceValue { get; init; } = 20;
    public int FiftyValue { get; init; } = 50;
    public int HundredValue { get; init; } = 100;
    public int BeloteValue { get; init; } = 20;

    /// <summary>The dealer changes every hand (the first dealer is chosen at random from the match seed).</summary>
    public bool RotateDealer { get; init; } = true;

    /// <summary>Capot = the player took no tricks (true) or no card points (false).</summary>
    public bool CapotMeansNoTricks { get; init; } = true;

    // ---- Clocks (used by the server, kept here so a match carries its own settings) ----

    /// <summary>Seconds per move before the reserve starts (the text allows 20–60).</summary>
    public int MoveSeconds { get; init; } = 30;

    /// <summary>Reserve seconds per player for the whole match.</summary>
    public int ReserveSeconds { get; init; } = 240;

    /// <summary>Seconds a disconnected player has to come back before losing.</summary>
    public int ReconnectSeconds { get; init; } = 240;

    public static RuleSet Default { get; } = new();
}
