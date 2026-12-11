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
public static class MatchOdds
{
    /// <summary>
    /// (elder units, dealer units, how often) of one hand between two expert bots, default rules (scores in tens).
    /// Generated from the arena (first hands of 4000 games, the elder gets +1.05 units on average):
    /// <c>Belote.Arena "expert:play=100,bid=40" "expert:play=100,bid=40" --pairs 2000 --seed 100000 --csv hands.csv</c>,
    /// counting (units of the elder side, units of the dealer side) over the rows with hand = 1.
    /// </summary>
    public static readonly IReadOnlyList<(int Elder, int Dealer, int Count)> HandOutcomes =
    [
        // 4000 hands
        (0, 16, 91), (0, 18, 130), (0, 20, 48), (0, 21, 45), (0, 22, 8), (0, 23, 13), (0, 25, 5), (0, 26, 75),
        (0, 27, 16), (0, 28, 23), (0, 29, 5), (0, 30, 19), (0, 32, 4), (0, 36, 4), (0, 40, 1), (1, 15, 14),
        (1, 17, 8), (1, 19, 7), (1, 20, 6), (1, 22, 14), (1, 26, 5), (1, 27, 4), (2, 14, 26), (2, 16, 39),
        (2, 18, 46), (2, 19, 16), (2, 20, 2), (2, 21, 24), (2, 23, 5), (2, 24, 4), (2, 25, 4), (2, 26, 13),
        (2, 27, 9), (2, 28, 4), (2, 29, 2), (2, 30, 12), (2, 32, 1), (2, 33, 1), (2, 36, 1), (2, 38, 1),
        (3, 13, 51), (3, 15, 43), (3, 17, 27), (3, 18, 10), (3, 19, 2), (3, 20, 8), (3, 22, 2), (3, 23, 2),
        (3, 24, 4), (3, 25, 9), (3, 26, 3), (3, 27, 2), (3, 33, 3), (4, 12, 65), (4, 14, 59), (4, 16, 26),
        (4, 17, 3), (4, 18, 2), (4, 19, 12), (4, 21, 4), (4, 22, 3), (4, 23, 1), (4, 24, 11), (4, 25, 1),
        (4, 26, 1), (4, 28, 1), (4, 30, 1), (4, 32, 5), (5, 11, 57), (5, 13, 73), (5, 15, 32), (5, 16, 14),
        (5, 17, 5), (5, 18, 9), (5, 21, 12), (5, 22, 1), (5, 23, 2), (5, 25, 7), (5, 27, 2), (5, 31, 3),
        (6, 10, 31), (6, 12, 82), (6, 14, 37), (6, 15, 6), (6, 16, 5), (6, 17, 7), (6, 19, 1), (6, 20, 6),
        (6, 21, 1), (6, 22, 5), (6, 23, 1), (6, 24, 3), (6, 28, 1), (6, 30, 1), (7, 9, 6), (7, 11, 67),
        (7, 13, 28), (7, 14, 17), (7, 15, 4), (7, 16, 10), (7, 19, 7), (7, 21, 5), (7, 23, 3), (7, 29, 2),
        (8, 10, 11), (8, 12, 20), (8, 13, 14), (8, 14, 2), (8, 15, 5), (8, 17, 2), (8, 18, 5), (8, 20, 3),
        (8, 22, 3), (8, 28, 3), (9, 7, 3), (9, 11, 2), (9, 12, 11), (9, 13, 1), (9, 14, 4), (9, 16, 3),
        (9, 17, 3), (9, 19, 2), (10, 6, 51), (10, 8, 11), (10, 13, 10), (10, 15, 4), (10, 16, 2), (10, 18, 3),
        (10, 21, 6), (10, 23, 2), (11, 5, 82), (11, 7, 58), (11, 9, 10), (11, 10, 1), (11, 15, 9), (11, 17, 9),
        (11, 27, 2), (12, 4, 78), (12, 6, 123), (12, 8, 28), (12, 9, 12), (12, 14, 3), (12, 21, 1), (13, 3, 53),
        (13, 5, 124), (13, 7, 31), (13, 8, 30), (13, 9, 2), (13, 10, 3), (13, 13, 2), (14, 2, 30), (14, 4, 102),
        (14, 6, 43), (14, 7, 22), (14, 8, 4), (14, 9, 3), (15, 1, 21), (15, 3, 83), (15, 5, 43), (15, 6, 13),
        (15, 7, 4), (15, 8, 5), (15, 10, 2), (15, 11, 3), (16, 0, 75), (16, 2, 50), (16, 4, 44), (16, 5, 14),
        (16, 6, 3), (16, 7, 7), (16, 10, 6), (16, 12, 4), (17, 1, 16), (17, 3, 40), (17, 4, 24), (17, 5, 1),
        (17, 6, 6), (17, 8, 1), (17, 9, 4), (17, 11, 2), (18, 0, 78), (18, 2, 39), (18, 3, 23), (18, 4, 2),
        (18, 5, 7), (18, 7, 2), (18, 8, 8), (18, 10, 2), (19, 1, 6), (19, 2, 16), (19, 3, 2), (19, 4, 25),
        (19, 5, 1), (19, 7, 1), (19, 9, 3), (20, 0, 31), (20, 1, 13), (20, 2, 4), (20, 3, 16), (20, 6, 4),
        (20, 8, 2), (20, 9, 1), (20, 10, 4), (21, 0, 46), (21, 1, 5), (21, 2, 34), (21, 4, 2), (21, 5, 19),
        (21, 6, 1), (21, 7, 3), (21, 8, 1), (21, 9, 1), (21, 10, 3), (21, 12, 1), (22, 0, 2), (22, 1, 10),
        (22, 3, 3), (22, 4, 9), (22, 8, 3), (22, 10, 1), (23, 0, 25), (23, 2, 9), (23, 3, 6), (23, 4, 1),
        (23, 5, 3), (23, 10, 6), (24, 2, 3), (24, 3, 3), (24, 4, 16), (24, 5, 1), (24, 6, 5), (24, 8, 3),
        (25, 0, 2), (25, 2, 6), (25, 3, 13), (25, 4, 2), (25, 5, 7), (25, 7, 1), (26, 0, 66), (26, 2, 28),
        (27, 0, 11), (27, 1, 9), (27, 2, 15), (27, 3, 4), (27, 9, 1), (28, 0, 11), (28, 1, 2), (28, 2, 1),
        (28, 8, 3), (28, 10, 1), (29, 0, 3), (29, 1, 2), (29, 7, 5), (30, 0, 18), (30, 2, 6), (30, 3, 2),
        (30, 6, 4), (31, 0, 2), (31, 3, 1), (31, 5, 4), (32, 2, 3), (32, 3, 1), (32, 4, 3), (32, 6, 2),
        (33, 0, 6), (33, 2, 5), (33, 3, 6), (34, 1, 5), (34, 2, 1), (34, 4, 2), (34, 6, 1), (35, 0, 2),
        (35, 2, 2), (36, 0, 18), (36, 2, 6), (40, 0, 1),
    ];

    private sealed record Table(double[,,] Win, double[] Tie, double UnitsPerChance);

    private static readonly ConcurrentDictionary<int, Table> Tables = new();

    /// <summary>
    /// My chance to win the match when the scores are <paramref name="mine"/> : <paramref name="theirs"/> before a hand
    /// that I deal (<paramref name="iDeal"/>) or the opponent deals. Scores at or over the target are final unless equal.
    /// </summary>
    public static double WinChance(int mine, int theirs, bool iDeal, int target) => Value(Get(target), mine, theirs, iDeal ? 1 : 0, target);

    /// <summary>
    /// How many result units one unit of win chance is worth at the start of a match (about 100 for target 51): lets a
    /// win chance be used where result units were used before (margins, tie-breaks) on the same scale.
    /// </summary>
    public static double UnitsPerChance(int target) => Get(target).UnitsPerChance;

    private static double Value(Table t, int a, int b, int d, int target)
    {
        if (a >= target || b >= target)
            return a == b ? t.Tie[d] : a > b ? 1 : 0;
        return t.Win[a, b, d];
    }

    private static Table Get(int target) => Tables.GetOrAdd(target, Build);

    private static Table Build(int target)
    {
        var total = HandOutcomes.Sum(o => (double)o.Count);
        var outcomes = HandOutcomes.Select(o => (o.Elder, o.Dealer, P: o.Count / total)).ToArray();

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
