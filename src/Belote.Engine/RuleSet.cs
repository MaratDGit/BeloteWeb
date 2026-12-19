namespace Belote.Engine;

/// <summary>
/// All tunable rules. Defaults follow docs/rules-ru.md and the user's answers (docs/agents/rules-implemented.md);
/// what is still unclear is marked "OPEN QUESTION". The rules are part of the match state, so a saved / replayed
/// match always uses the rules it was started with.
/// Card / combination values are in full points (162 per hand); results are converted by <see cref="ScoreUnit"/>.
/// </summary>
public sealed record RuleSet
{
    /// <summary>The match ends when a player reaches this score after a hand, in result units (51 / 101 / 201 in tens).</summary>
    public int TargetScore { get; init; } = 51;

    /// <summary>
    /// 10 = the table is kept in tens: 162 → 16, a tierce 20 → 2 (a half rounds down: 65 → 6, 66 → 7). 1 = full points (then use 501 / 1001).
    /// </summary>
    public int ScoreUnit { get; init; } = 10;

    /// <summary>Cards dealt to each player before the trump is offered.</summary>
    public int InitialHandSize { get; init; } = 6;

    /// <summary>Extra cards for the player who takes the offered card (besides the card itself).</summary>
    public int TakerExtraCards { get; init; } = 2;

    /// <summary>Extra cards for the other player.</summary>
    public int OtherExtraCards { get; init; } = 3;

    /// <summary>
    /// When a player names another trump WITHOUT taking the offered card: extra cards for that player (the offered card
    /// stays out of play; the other player gets <see cref="OtherExtraCards"/>). 9 + 9 cards are played, 6 stay in the stock.
    /// </summary>
    public int ChooserWithoutUpcardExtraCards { get; init; } = 3;

    /// <summary>"Бой" (no trump) may be named in the second bidding round besides the three other suits.</summary>
    public bool AllowNoTrump { get; init; } = true;

    /// <summary>Value of a non-trump ace in a game with a trump suit.</summary>
    public int NonTrumpAceValue { get; init; } = 11;

    /// <summary>Value of an ace in "бой" (no trump). With 19 the deck still totals 152 (+10 last trick = 162).</summary>
    public int NoTrumpAceValue { get; init; } = 19;

    /// <summary>
    /// "Сброс карт": once the declarations are settled (nobody may show any more), the player on move may give up the
    /// rest of the hand (action "concede"). Its tricks stay its own; every card still in play (both hands and the trick
    /// on the table) and the last-trick bonus go to the opponent, then the hand is scored as usual (capot included).
    /// The opponent still holding K+Q of trump gets Belote; the conceder's unannounced Belote is lost.
    /// </summary>
    public bool ConcedeAllowed { get; init; } = true;

    /// <summary>Bonus for the last trick (full points).</summary>
    public int LastTrickBonus { get; init; } = 10;

    /// <summary>
    /// "Капут": the opponent of a player who took no tricks gets this many RESULT units for the cards — 21 instead of
    /// 16 (combinations and Belote still added). OPEN QUESTION (user: "пусть будет только 21", may change).
    /// </summary>
    public int CapotBonus { get; init; } = 21;

    /// <summary>True = Capot adds <see cref="CapotBonus"/> to the hand total (16 + 21) instead of replacing it.</summary>
    public bool CapotAddsToTotal { get; init; }

    /// <summary>
    /// The hand total (162 = 16 in tens) the winner of the hand counts from: a contractor who wins gets
    /// total − opponent's card points; a contractor who loses gets 0 and the opponent gets the whole total.
    /// Null = the card points actually played in this hand.
    /// </summary>
    public int? HandTotal { get; init; } = 162;

    /// <summary>Four-of-a-kind values in a game with a trump suit: J 200, 9 140, A 110, 10/K/Q 100.</summary>
    public IReadOnlyDictionary<Rank, int> FourOfAKindValues { get; init; } = new Dictionary<Rank, int>
    {
        [Rank.Jack] = 200,
        [Rank.Nine] = 140,
        [Rank.Ace] = 110,
        [Rank.Ten] = 100,
        [Rank.King] = 100,
        [Rank.Queen] = 100,
    };

    /// <summary>Four-of-a-kind values in "бой" (no trump): A 190, 10/K/Q/J 100, 9 0.</summary>
    public IReadOnlyDictionary<Rank, int> FourOfAKindValuesNoTrump { get; init; } = new Dictionary<Rank, int>
    {
        [Rank.Ace] = 190,
        [Rank.Ten] = 100,
        [Rank.King] = 100,
        [Rank.Queen] = 100,
        [Rank.Jack] = 100,
        [Rank.Nine] = 0,
    };

    /// <summary>
    /// Combinations (runs and four of a kind) are declared and scored. False = no declarations at all (Belote, which is
    /// announced while playing, still counts). A game setting chosen when the match is created.
    /// </summary>
    public bool CombinationsEnabled { get; init; } = true;

    /// <summary>Four of a kind ("4 карты") is a combination. False = only runs (tierce / 50 / 100) are declared.</summary>
    public bool FourOfAKindEnabled { get; init; } = true;

    /// <summary>
    /// "100" (a run of five or more) is a combination. False = a run counts at most four cards (the top four: a "50"),
    /// so no hundred is ever found, declared, compared or scored. Four of a kind is a separate setting.
    /// </summary>
    public bool HundredEnabled { get; init; } = true;

    public int TierceValue { get; init; } = 20;
    public int FiftyValue { get; init; } = 50;
    public int HundredValue { get; init; } = 100;
    public int BeloteValue { get; init; } = 20;

    /// <summary>
    /// A contractor who loses the hand gets nothing, Belote included: its Belote goes to the opponent together
    /// with the combinations. False = the Belote stays with the announcer even in a lost hand (the older rule).
    /// Belote still counts in the comparison of the sides either way.
    /// </summary>
    public bool ContractorLosesBelote { get; init; } = true;

    /// <summary>
    /// Equal totals (cards + combinations + Belote) win for the contractor (owner, 2026-12-19: "в игре не может быть ничья…
    /// выиграл взявший"): 72 : 72 → the opponent gets 7, the contractor 16 − 7 = 9. False = the older rule, the contractor
    /// must have MORE than the opponent, a tie loses.
    /// </summary>
    public bool TieGoesToContractor { get; init; } = true;

    /// <summary>
    /// Belote must be announced (owner, 2026-12-19: "блот-реблот всегда обязаны сказать"): holding K+Q of trump, the first
    /// of them is played only as <c>play:KH+belote</c> (no plain variant is offered), and in a conceded hand an unannounced
    /// K+Q of trump is announced automatically for whoever holds it, the conceder included. False = the older rule: Belote
    /// may be kept quiet, and the conceder's unannounced Belote is lost.
    /// </summary>
    public bool BeloteMandatory { get; init; } = true;

    /// <summary>The dealer changes every hand (the first dealer is chosen at random from the match seed).</summary>
    public bool RotateDealer { get; init; } = true;

    /// <summary>Capot = the player took no tricks (true) or no card points (false).</summary>
    public bool CapotMeansNoTricks { get; init; } = true;

    // ---- Clocks (used by the server, kept here so a match carries its own settings) ----

    /// <summary>Seconds per move before the reserve starts (10–60 allowed).</summary>
    public int MoveSeconds { get; init; } = 30;

    /// <summary>Reserve seconds per player for the whole match.</summary>
    public int ReserveSeconds { get; init; } = 240;

    /// <summary>Seconds a disconnected player has to come back before losing.</summary>
    public int ReconnectSeconds { get; init; } = 240;

    public static RuleSet Default { get; } = new();

    /// <summary>Full-point table (162 per hand, play to 501) — the same rules without the tens.</summary>
    public static RuleSet FullPoints { get; } = new() { ScoreUnit = 1, TargetScore = 501 };

    /// <summary>
    /// Converts full points (never negative) to result units, to the nearest unit with an exact half rounded DOWN:
    /// in tens 64 → 6, 65 → 6, 66 → 7 (user, 2026-12-13: "вверх только при цифре 6 и выше").
    /// </summary>
    public int ToUnits(int points) =>
        ScoreUnit <= 1 ? points : (2 * points + ScoreUnit - 1) / (2 * ScoreUnit);
}
