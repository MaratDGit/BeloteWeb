using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Belote.Arena;

/// <summary>Statistics of a run: the paired (duplicate) result with a confidence interval, plus per-bot diagnostics.</summary>
public static class Report
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Build(BotSpec a, BotSpec b, ArenaMode mode, IReadOnlyList<(GameRecord First, GameRecord Second)> pairs, TimeSpan elapsed)
    {
        var sb = new StringBuilder();
        var games = pairs.SelectMany(p => new[] { p.First, p.Second }).ToList();
        var hands = games.SelectMany(g => g.Hands).ToList();
        sb.AppendLine($"A = {a.Label}   B = {b.Label}");
        sb.AppendLine($"mode {mode.ToString().ToLowerInvariant()}, {pairs.Count} pairs = {games.Count} games, {hands.Count} hands, {elapsed.TotalSeconds:F1} s");
        sb.AppendLine();

        // Units per hand: per pair, A's total difference over both games divided by the hands played.
        var perPair = pairs.Select(p => (double)(p.First.Diff + p.Second.Diff) / Math.Max(1, p.First.Hands.Count + p.Second.Hands.Count)).ToList();
        var (mean, se) = MeanSe(perPair);
        var perGame = games.Select(g => (double)g.Diff / Math.Max(1, g.Hands.Count)).ToList();
        var (_, seUnpaired) = MeanSe(perGame);
        sb.AppendLine($"A − B, units per hand:  {mean:+0.000;-0.000} ± {1.96 * se:0.000} (95%)   z = {Z(mean, se)}");
        sb.AppendLine($"  standard error: paired {se:0.000}, as independent games {seUnpaired:0.000}");

        if (mode == ArenaMode.Nine)
        {
            var differ = pairs.Count(p => p.First.Diff + p.Second.Diff != 0);
            sb.AppendLine($"  per situation (jack of trump took the 9) for the leader: {2 * mean:+0.000;-0.000} ± {2 * 1.96 * se:0.000} units; the result differs in {Pct(differ, pairs.Count)} of them");
        }
        if (mode == ArenaMode.Split)
        {
            void Split(string name, Func<int, bool> at)
            {
                var part = pairs.Where(p => p.First.SplitAt is { } s && at(s)).Select(p => (p.First.Diff + p.Second.Diff) / 2.0).ToList();
                var (m, e) = MeanSe(part);
                sb.AppendLine($"  {name,-34}{part.Count,6} of {pairs.Count} ({Pct(part.Count, pairs.Count)}): {m:+0.000;-0.000} ± {1.96 * e:0.000} units per such deal");
            }
            Split("deals the bots played differently", _ => true);
            Split("  first in the bidding", s => s == 0);
            Split("  first in tricks 1-4", s => s is >= 1 and <= 4);
            Split("  first in tricks 5-9", s => s >= 5);
        }
        if (mode == ArenaMode.Match)
        {
            var winShare = pairs.Select(p => ((p.First.WinnerSide == 0 ? 1 : 0) + (p.Second.WinnerSide == 0 ? 1 : 0)) / 2.0).ToList();
            var (p, pse) = MeanSe(winShare);
            var both = pairs.Count(x => x.First.WinnerSide == 0 && x.Second.WinnerSide == 0);
            var none = pairs.Count(x => x.First.WinnerSide == 1 && x.Second.WinnerSide == 1);
            sb.AppendLine($"A match wins:  {100 * p:0.0}% ± {196 * pse:0.0}%   Elo {Elo(p)} [{Elo(p - 1.96 * pse)} .. {Elo(p + 1.96 * pse)}]");
            sb.AppendLine($"  pairs: A won both {both}, split {pairs.Count - both - none}, B won both {none}");
        }
        sb.AppendLine();

        sb.AppendLine("                         A          B");
        Row(sb, "contracts taken", s => Pct(hands.Count(h => h.ContractorSide == s), hands.Count));
        Row(sb, "  made", s => Pct(hands.Count(h => h.ContractorSide == s && h.ContractorWon), hands.Count(h => h.ContractorSide == s)));
        Row(sb, "  \"бой\" taken", s => hands.Count(h => h.ContractorSide == s && h.Trump == "NT").ToString(Inv));
        Row(sb, "units as contractor", s => Avg(hands.Where(h => h.ContractorSide == s).Select(h => Own(h, s))));
        Row(sb, "units as defender", s => Avg(hands.Where(h => h.ContractorSide != s).Select(h => Own(h, s))));
        Row(sb, "units as elder", s => Avg(hands.Where(h => h.DealerSide != s).Select(h => Own(h, s))));
        Row(sb, "capots made", s => hands.Count(h => h.CapotSide == s).ToString(Inv));
        Row(sb, "decisions", s => games.Sum(g => g.Decisions[s]).ToString(Inv));
        Row(sb, "ms per decision", s => Ms(games.Sum(g => g.TicksSum[s]) / Math.Max(1.0, games.Sum(g => g.Decisions[s]))));
        Row(sb, "ms max", s => Ms(games.Max(g => g.TicksMax[s])));
        return sb.ToString();
    }

    /// <summary>One line per hand, for analysis elsewhere.</summary>
    public static void WriteCsv(string path, IEnumerable<GameRecord> games)
    {
        using var w = new StreamWriter(path);
        w.WriteLine("seed,aSeat,hand,dealerSide,contractorSide,trump,contractorWon,aScore,bScore,aTricks,bTricks,aCards,bCards");
        foreach (var h in games.SelectMany(g => g.Hands))
            w.WriteLine(string.Join(',', h.Seed, h.ASeat, h.Number, h.DealerSide, h.ContractorSide, h.Trump, h.ContractorWon ? 1 : 0,
                h.Score[0], h.Score[1], h.Tricks[0], h.Tricks[1], h.CardPoints[0], h.CardPoints[1]));
    }

    private static int Own(HandRecord h, int side) => side == 0 ? h.Diff : -h.Diff;

    private static void Row(StringBuilder sb, string name, Func<int, string> value) =>
        sb.AppendLine($"{name,-22}{value(0),11}{value(1),11}");

    private static (double Mean, double Se) MeanSe(IReadOnlyList<double> xs)
    {
        if (xs.Count == 0) return (0, 0);
        var mean = xs.Average();
        if (xs.Count < 2) return (mean, 0);
        var variance = xs.Sum(x => (x - mean) * (x - mean)) / (xs.Count - 1);
        return (mean, Math.Sqrt(variance / xs.Count));
    }

    private static string Z(double mean, double se) => se > 0 ? (mean / se).ToString("+0.0;-0.0", Inv) : "n/a";

    private static string Elo(double p)
    {
        p = Math.Clamp(p, 0.001, 0.999);
        return (400 * Math.Log10(p / (1 - p))).ToString("+0;-0", Inv);
    }

    private static string Pct(int part, int whole) => whole == 0 ? "-" : (100.0 * part / whole).ToString("0.0", Inv) + "%";

    private static string Avg(IEnumerable<int> xs)
    {
        var list = xs.ToList();
        return list.Count == 0 ? "-" : list.Average().ToString("+0.00;-0.00", Inv);
    }

    private static string Ms(double ticks) => (ticks * 1000.0 / Stopwatch.Frequency).ToString("0.0", Inv);
}
