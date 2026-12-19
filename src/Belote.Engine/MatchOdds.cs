using System.Collections.Concurrent;

namespace Belote.Engine;

/// <summary>
/// Chance to win the match from a given score, so a bot can play for the match and not only for the hand: near the
/// target a safe small result may be worth more than a risky big one, and far behind the other way round.
/// <para>
/// Model: hands are independent; each hand gives the elder and the dealer result units drawn from
/// <see cref="HandOutcomes"/> (measured between two strong bots); the dealer alternates; the match ends as in
/// <see cref="BeloteGame"/> (someone reached the target after a hand and the scores differ; equal → another hand).
/// The table is computed exactly by dynamic programming over all scores below the target (scores only grow), once per
/// target. Pure and deterministic.
/// </para>
/// </summary>
/// <summary>Which measured distribution of one hand's result applies: it depends on the combinations in play.</summary>
public enum OddsProfile
{
    /// <summary>All combinations (also used for the settings that were not measured separately).</summary>
    AllCombinations,
    /// <summary>Without four of a kind and without "100" (runs of three and four only).</summary>
    NoHundredNoFours,
}

public static class MatchOdds
{
    /// <summary>Largest target a table is built for: the table has target x target x 2 cells.</summary>
    public const int MaxTarget = 301;

    /// <summary>
    /// The odds fit these rules: the measured hand outcomes are in tens, and the table size grows with the square of the
    /// target. Otherwise a match-aware bot plays for the units of the hand.
    /// </summary>
    public static bool Supports(RuleSet rules) => rules.ScoreUnit == 10 && rules.TargetScore is > 0 and <= MaxTarget;

    /// <summary>The distribution that matches the game settings (<see cref="OddsProfile.AllCombinations"/> when not measured).</summary>
    public static OddsProfile ProfileOf(RuleSet rules) =>
        rules.CombinationsEnabled && !rules.FourOfAKindEnabled && !rules.HundredEnabled && HandOutcomesNoHundredNoFours.Count > 0
            ? OddsProfile.NoHundredNoFours
            : OddsProfile.AllCombinations;

    /// <summary>
    /// (elder units, dealer units, how often) of one hand between two expert bots, default rules (scores in tens, tens
    /// round up only from 6). Generated from the arena (first hands of 4000 games, the elder gets +0.99 units on average):
    /// <c>Belote.Arena "expert:play=100,bid=40" "expert:play=100,bid=40" --pairs 2000 --seed 100000 --csv hands.csv</c>,
    /// counting (units of the elder side, units of the dealer side) over the rows with hand = 1.
    /// </summary>
    public static readonly IReadOnlyList<(int Elder, int Dealer, int Count)> HandOutcomes =
    [
        // 4000 hands
        (0, 16, 94), (0, 18, 139), (0, 20, 50), (0, 21, 49), (0, 22, 8), (0, 23, 17), (0, 25, 5), (0, 26, 76),
        (0, 27, 17), (0, 28, 23), (0, 29, 5), (0, 30, 19), (0, 32, 4), (0, 36, 4), (0, 40, 1), (1, 15, 16),
        (1, 17, 13), (1, 19, 10), (1, 20, 16), (1, 22, 11), (1, 26, 6), (1, 27, 6), (1, 29, 1), (2, 14, 25),
        (2, 16, 40), (2, 18, 46), (2, 19, 7), (2, 20, 2), (2, 21, 24), (2, 23, 5), (2, 24, 4), (2, 25, 3), (2, 26, 17),
        (2, 27, 9), (2, 28, 3), (2, 29, 2), (2, 30, 13), (2, 32, 1), (2, 33, 1), (2, 36, 1), (3, 13, 39), (3, 15, 44),
        (3, 17, 19), (3, 18, 5), (3, 19, 2), (3, 20, 8), (3, 22, 2), (3, 23, 2), (3, 24, 5), (3, 25, 7), (3, 26, 2),
        (3, 27, 2), (3, 29, 1), (3, 33, 4), (4, 12, 75), (4, 14, 65), (4, 16, 30), (4, 17, 9), (4, 18, 3), (4, 19, 11),
        (4, 21, 4), (4, 22, 1), (4, 24, 11), (4, 25, 2), (4, 26, 2), (4, 30, 2), (4, 32, 7), (5, 11, 58), (5, 13, 66),
        (5, 15, 34), (5, 16, 10), (5, 17, 4), (5, 18, 11), (5, 21, 13), (5, 22, 1), (5, 24, 1), (5, 25, 5), (5, 27, 1),
        (5, 31, 2), (6, 10, 28), (6, 12, 80), (6, 14, 34), (6, 15, 4), (6, 16, 4), (6, 17, 4), (6, 19, 1), (6, 20, 4),
        (6, 21, 1), (6, 22, 5), (6, 24, 3), (7, 9, 5), (7, 11, 54), (7, 13, 25), (7, 14, 14), (7, 15, 6), (7, 16, 12),
        (7, 19, 10), (7, 21, 9), (7, 23, 7), (7, 29, 4), (8, 10, 9), (8, 12, 20), (8, 13, 19), (8, 15, 2), (8, 17, 2),
        (8, 18, 7), (8, 20, 2), (8, 22, 2), (8, 28, 2), (9, 7, 2), (9, 11, 1), (9, 12, 7), (9, 13, 2), (9, 14, 5),
        (9, 16, 3), (9, 17, 1), (9, 19, 1), (10, 6, 39), (10, 8, 7), (10, 13, 8), (10, 15, 4), (10, 16, 2),
        (10, 18, 2), (10, 21, 6), (10, 23, 2), (11, 5, 93), (11, 7, 56), (11, 9, 6), (11, 15, 11), (11, 17, 9),
        (11, 27, 2), (12, 4, 75), (12, 6, 117), (12, 8, 28), (12, 9, 12), (12, 21, 1), (13, 3, 51), (13, 5, 124),
        (13, 7, 36), (13, 8, 23), (13, 9, 2), (13, 10, 3), (14, 2, 34), (14, 4, 104), (14, 6, 40), (14, 7, 27),
        (14, 8, 4), (14, 9, 3), (14, 12, 2), (15, 1, 22), (15, 3, 96), (15, 5, 37), (15, 6, 17), (15, 7, 6),
        (15, 8, 4), (15, 10, 2), (15, 11, 2), (16, 0, 73), (16, 2, 49), (16, 4, 37), (16, 5, 16), (16, 6, 1),
        (16, 7, 8), (16, 10, 9), (16, 12, 2), (17, 1, 20), (17, 3, 45), (17, 4, 20), (17, 5, 1), (17, 6, 5),
        (17, 8, 1), (17, 9, 5), (17, 11, 3), (18, 0, 79), (18, 2, 39), (18, 3, 19), (18, 4, 1), (18, 5, 7), (18, 7, 2),
        (18, 8, 7), (18, 10, 1), (19, 1, 13), (19, 2, 16), (19, 3, 3), (19, 4, 25), (19, 5, 1), (19, 7, 4), (19, 9, 3),
        (20, 0, 34), (20, 1, 19), (20, 2, 4), (20, 3, 21), (20, 5, 1), (20, 6, 5), (20, 8, 2), (20, 10, 4),
        (21, 0, 44), (21, 1, 5), (21, 2, 34), (21, 4, 1), (21, 5, 17), (21, 6, 3), (21, 7, 5), (21, 8, 2), (21, 9, 2),
        (21, 10, 4), (21, 12, 1), (22, 0, 1), (22, 1, 11), (22, 3, 1), (22, 4, 8), (22, 8, 3), (22, 10, 1),
        (23, 0, 22), (23, 2, 10), (23, 3, 8), (23, 4, 1), (23, 5, 1), (23, 10, 6), (24, 2, 2), (24, 3, 4), (24, 4, 15),
        (24, 5, 1), (24, 6, 4), (24, 8, 4), (25, 0, 3), (25, 1, 1), (25, 2, 5), (25, 3, 16), (25, 4, 2), (25, 5, 5),
        (25, 7, 1), (26, 0, 60), (26, 2, 26), (26, 4, 1), (27, 0, 12), (27, 1, 11), (27, 2, 15), (27, 3, 4),
        (27, 9, 1), (28, 0, 12), (28, 1, 2), (28, 2, 3), (28, 8, 3), (28, 10, 1), (29, 0, 3), (29, 1, 2), (29, 7, 6),
        (30, 0, 16), (30, 2, 5), (30, 3, 2), (30, 6, 1), (31, 0, 2), (31, 3, 1), (31, 5, 7), (32, 2, 3), (32, 3, 1),
        (32, 4, 2), (32, 6, 2), (33, 0, 8), (33, 2, 4), (33, 3, 7), (34, 1, 4), (34, 2, 2), (34, 6, 1), (35, 0, 2),
        (35, 2, 2), (35, 3, 2), (36, 0, 16), (36, 2, 6),
    ];

    /// <summary>
    /// The same as <see cref="HandOutcomes"/> for the game without four of a kind and without "100" (GitHub arena, hands mode,
    /// first hands of 12000 games: <c>Belote.Arena "expert:play=100,bid=40" "expert:play=100,bid=40" --combos no100 --pairs 6000
    /// --seed 100000</c>, counted like <see cref="HandOutcomes"/>).
    /// </summary>
    public static readonly IReadOnlyList<(int Elder, int Dealer, int Count)> HandOutcomesNoHundredNoFours =
    [
        // 12000 hands
        (0, 16, 355), (0, 18, 469), (0, 20, 174), (0, 21, 200), (0, 22, 28), (0, 23, 69), (0, 25, 11), (0, 26, 7),
        (0, 28, 9), (1, 15, 51), (1, 17, 50), (1, 19, 36), (1, 20, 39), (1, 21, 1), (1, 22, 56), (1, 27, 2),
        (2, 14, 86), (2, 16, 152), (2, 18, 138), (2, 19, 27), (2, 20, 10), (2, 21, 128), (2, 23, 18), (2, 26, 6),
        (3, 13, 136), (3, 15, 165), (3, 17, 83), (3, 18, 28), (3, 19, 4), (3, 20, 79), (3, 22, 8), (4, 12, 208),
        (4, 14, 198), (4, 16, 111), (4, 17, 23), (4, 18, 5), (4, 19, 76), (4, 21, 8), (5, 11, 178), (5, 13, 209),
        (5, 15, 144), (5, 16, 30), (5, 17, 9), (5, 18, 40), (5, 21, 18), (5, 23, 5), (6, 10, 79), (6, 12, 234),
        (6, 14, 130), (6, 15, 59), (6, 16, 9), (6, 17, 38), (6, 19, 3), (7, 9, 19), (7, 11, 151), (7, 13, 89),
        (7, 14, 79), (7, 15, 10), (7, 16, 38), (7, 21, 6), (8, 10, 10), (8, 12, 64), (8, 13, 81), (8, 14, 7),
        (8, 15, 42), (8, 17, 6), (9, 7, 22), (9, 11, 3), (9, 12, 23), (9, 13, 7), (9, 14, 26), (9, 16, 3),
        (10, 6, 188), (10, 8, 32), (10, 12, 2), (10, 13, 16), (10, 15, 3), (10, 16, 1), (10, 23, 2), (11, 5, 305),
        (11, 7, 220), (11, 9, 16), (11, 10, 2), (12, 4, 304), (12, 6, 445), (12, 8, 88), (12, 9, 45), (12, 14, 2),
        (13, 3, 233), (13, 5, 460), (13, 7, 148), (13, 8, 114), (13, 9, 12), (13, 10, 9), (14, 2, 141), (14, 4, 342),
        (14, 6, 140), (14, 7, 128), (14, 8, 12), (14, 9, 41), (15, 1, 74), (15, 3, 315), (15, 5, 147), (15, 6, 123),
        (15, 7, 10), (15, 8, 40), (15, 10, 4), (16, 0, 190), (16, 2, 194), (16, 4, 151), (16, 5, 41), (16, 6, 5),
        (16, 7, 37), (17, 1, 72), (17, 3, 117), (17, 4, 75), (17, 5, 7), (17, 6, 35), (17, 8, 2), (18, 0, 313),
        (18, 2, 148), (18, 3, 79), (18, 4, 7), (18, 5, 56), (18, 7, 1), (19, 1, 36), (19, 2, 37), (19, 3, 9),
        (19, 4, 108), (19, 5, 2), (19, 6, 3), (20, 0, 103), (20, 1, 55), (20, 2, 18), (20, 3, 117), (20, 5, 5),
        (21, 0, 192), (21, 1, 10), (21, 2, 162), (21, 4, 20), (21, 5, 41), (21, 7, 3), (22, 0, 13), (22, 1, 78),
        (22, 3, 7), (23, 0, 60), (23, 2, 24), (23, 5, 5), (23, 10, 2), (24, 1, 4), (25, 0, 7), (25, 3, 4),
        (26, 0, 15), (26, 2, 2), (28, 0, 36), (30, 0, 2), (31, 0, 1),
    ];

    private sealed record Table(double[,,] Win, double[] Tie, double UnitsPerChance);

    private static readonly ConcurrentDictionary<(OddsProfile, int), Table> Tables = new();

    /// <summary>
    /// My chance to win the match when the scores are <paramref name="mine"/> : <paramref name="theirs"/> before a hand
    /// that I deal (<paramref name="iDeal"/>) or the opponent deals. Scores at or over the target are final unless equal.
    /// </summary>
    public static double WinChance(int mine, int theirs, bool iDeal, int target, OddsProfile profile = OddsProfile.AllCombinations) =>
        Value(Get(profile, target), mine, theirs, iDeal ? 1 : 0, target);

    /// <summary>
    /// How many result units one unit of win chance is worth at the start of a match (about 100 for target 51): lets a
    /// win chance be used where result units were used before (margins, tie-breaks) on the same scale.
    /// </summary>
    public static double UnitsPerChance(int target, OddsProfile profile = OddsProfile.AllCombinations) => Get(profile, target).UnitsPerChance;

    private static double Value(Table t, int a, int b, int d, int target)
    {
        if (a >= target || b >= target)
            return a == b ? t.Tie[d] : a > b ? 1 : 0;
        return t.Win[a, b, d];
    }

    private static Table Get(OddsProfile profile, int target) => Tables.GetOrAdd((profile, target), k => Build(k.Item1, k.Item2));

    private static Table Build(OddsProfile profile, int target)
    {
        if (target is < 1 or > MaxTarget) throw new ArgumentOutOfRangeException(nameof(target), $"Match odds are built for targets 1..{MaxTarget}.");
        var source = profile == OddsProfile.NoHundredNoFours && HandOutcomesNoHundredNoFours.Count > 0 ? HandOutcomesNoHundredNoFours : HandOutcomes;
        var total = source.Sum(o => (double)o.Count);
        var outcomes = source.Select(o => (o.Elder, o.Dealer, P: o.Count / total)).ToArray();

        // Equal scores at or over the target: another hand; it decides if the units differ, else yet another.
        // d = 1: I deal the next hand.
        double Better(int d) => outcomes.Where(o => d == 1 ? o.Dealer > o.Elder : o.Elder > o.Dealer).Sum(o => o.P);
        var equal = outcomes.Where(o => o.Elder == o.Dealer).Sum(o => o.P);
        var tie = new double[2];
        tie[0] = (Better(0) + equal * Better(1)) / (1 - equal * equal);
        tie[1] = (Better(1) + equal * Better(0)) / (1 - equal * equal);

        var win = new double[target, target, 2];
        var t = new Table(win, tie, 0);
        // Every hand gives at least one unit in all, so a later score is never smaller in both: fill from the top.
        for (var a = target - 1; a >= 0; a--)
            for (var b = target - 1; b >= 0; b--)
                for (var d = 0; d < 2; d++)
                {
                    var sum = 0.0;
                    foreach (var (elder, dealer, p) in outcomes)
                    {
                        var (me, them) = d == 1 ? (dealer, elder) : (elder, dealer);
                        sum += p * Value(t, a + me, b + them, 1 - d, target);
                    }
                    win[a, b, d] = sum;
                }

        // Slope at the start: a typical hand (16 units) for me rather than for the opponent.
        const int hand = 16;
        var swing = 0.0;
        for (var d = 0; d < 2; d++)
            swing += Value(t, hand, 0, d, target) - Value(t, 0, hand, d, target);
        var unitsPerChance = swing > 1e-9 ? 2 * hand / (swing / 2) : 1;
        return t with { UnitsPerChance = unitsPerChance };
    }
}
