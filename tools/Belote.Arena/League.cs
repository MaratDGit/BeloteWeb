using System.Globalization;
using System.Text;

namespace Belote.Arena;

/// <summary>
/// A tournament of many matchups (<c>--league</c>): the progress files of every matchup (any number of shards each) are
/// grouped by their two bots and mode, every matchup gets one line (units per hand, match wins, contracts, time per move),
/// and all bots get one rating each, fitted to every matchup at once (weighted least squares: rating(A) − rating(B) ≈
/// result of A against B, weight 1 / standard error²). The bot met most often is the anchor (rating 0). With a chain of
/// matchups (A beat B, B beat C) the ratings put bots on one scale that never played each other directly.
/// </summary>
public static class League
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed record Matchup(string A, string B, ArenaMode Mode, List<(GameRecord First, GameRecord Second)> Pairs)
    {
        public double Mean, Se, Win, WinSe;
    }

    public static string Build(IEnumerable<string> files)
    {
        var groups = new Dictionary<(string, string, ArenaMode), Matchup>();
        foreach (var file in files)
        {
            var (a, b, mode, pairs) = Checkpoint.Load(file);
            if (!groups.TryGetValue((a, b, mode), out var m)) groups[(a, b, mode)] = m = new Matchup(a, b, mode, []);
            var seeds = m.Pairs.Select(p => p.First.Seed).ToHashSet();
            foreach (var p in pairs)
                if (!seeds.Add(p.First.Seed)) throw new ArgumentException($"Seed {p.First.Seed} of {a} vs {b} is in two files.");
            m.Pairs.AddRange(pairs);
        }
        var list = groups.Values.Where(m => m.Pairs.Count > 0).ToList();
        if (list.Count == 0) throw new ArgumentException("No finished pairs in the files.");
        foreach (var m in list)
        {
            (m.Mean, m.Se) = MeanSe(m.Pairs.Select(p =>
                (double)(p.First.Diff + p.Second.Diff) / Math.Max(1, p.First.Hands.Count + p.Second.Hands.Count)).ToList());
            (m.Win, m.WinSe) = MeanSe(m.Pairs.Select(p =>
                ((p.First.WinnerSide == 0 ? 1 : 0) + (p.Second.WinnerSide == 0 ? 1 : 0)) / 2.0).ToList());
        }
        var match = list.All(m => m.Mode == ArenaMode.Match);

        var sb = new StringBuilder();
        sb.AppendLine("### Matchups");
        sb.AppendLine();
        sb.AppendLine(match
            ? "| A | B | pairs | A − B units/hand (95%) | z | A match wins (95%) | Elo | contracts A / B | ms per move A / B |"
            : "| A | B | pairs | A − B units/hand (95%) | z | contracts A / B | ms per move A / B |");
        sb.AppendLine(match ? "|---|---|---:|---:|---:|---:|---:|---:|---:|" : "|---|---|---:|---:|---:|---:|---:|");
        foreach (var m in list.OrderByDescending(m => m.Se > 0 ? m.Mean / m.Se : 0))
        {
            var hands = m.Pairs.SelectMany(p => p.First.Hands.Concat(p.Second.Hands)).ToList();
            var games = m.Pairs.SelectMany(p => new[] { p.First, p.Second }).ToList();
            string Contracts(int side) => hands.Count == 0 ? "-" : (100.0 * hands.Count(h => h.ContractorSide == side) / hands.Count).ToString("0", Inv) + "%";
            string Ms(int side) => (games.Sum(g => g.TicksSum[side]) * 1000.0 / System.Diagnostics.Stopwatch.Frequency
                                    / Math.Max(1.0, games.Sum(g => g.Decisions[side]))).ToString("0", Inv);
            var unitsText = $"{m.Mean.ToString("+0.000;-0.000", Inv)} ± {(1.96 * m.Se).ToString("0.000", Inv)}";
            var z = m.Se > 0 ? (m.Mean / m.Se).ToString("+0.0;-0.0", Inv) : "n/a";
            sb.Append($"| `{m.A}` | `{m.B}` | {m.Pairs.Count} | {unitsText} | {z} | ");
            if (match) sb.Append($"{(100 * m.Win).ToString("0.0", Inv)}% ± {(196 * m.WinSe).ToString("0.0", Inv)}% | {Elo(m.Win).ToString("+0;-0", Inv)} | ");
            sb.AppendLine($"{Contracts(0)} / {Contracts(1)} | {Ms(0)} / {Ms(1)} |");
        }

        sb.AppendLine();
        sb.AppendLine("### Ratings (all matchups together; anchor = the bot met most often)");
        sb.AppendLine();
        var units = Fit(list, m => (m.Mean, m.Se));
        var elo = match ? Fit(list, m =>
        {
            var p = Math.Clamp(m.Win, 0.001, 0.999);
            return (Elo(p), m.WinSe * 400 / (Math.Log(10) * p * (1 - p)));
        }) : null;
        sb.AppendLine(match ? "| bot | units/hand | Elo | matchups |" : "| bot | units/hand | matchups |");
        sb.AppendLine(match ? "|---|---:|---:|---:|" : "|---|---:|---:|");
        foreach (var (bot, r) in units.OrderByDescending(x => x.Value))
        {
            var n = list.Count(m => m.A == bot || m.B == bot);
            sb.AppendLine(match
                ? $"| `{bot}` | {r.ToString("+0.000;-0.000", Inv)} | {elo![bot].ToString("+0;-0", Inv)} | {n} |"
                : $"| `{bot}` | {r.ToString("+0.000;-0.000", Inv)} | {n} |");
        }

        // Paired: matchups against the same B on the same seeds share the luck of the cards; the difference per seed
        // between a line and the reference line (the shortest A of that B, normally the base settings) is far sharper.
        var paired = new StringBuilder();
        foreach (var group in list.GroupBy(m => (m.B, m.Mode)).Where(g => g.Count() > 1))
        {
            var reference = group.OrderBy(m => m.A.Length).First();
            var refUnits = PerSeed(reference, Units);
            var refWins = PerSeed(reference, Wins);
            foreach (var m in group.Where(m => m != reference))
            {
                var u = PerSeed(m, Units);
                var seeds = u.Keys.Where(refUnits.ContainsKey).ToList();
                if (seeds.Count < 2) continue;
                var (du, sdu) = MeanSe(seeds.Select(s => u[s] - refUnits[s]).ToList());
                paired.Append($"| `{m.A}` | `{reference.A}` | `{m.B}` | {seeds.Count} | {du.ToString("+0.000;-0.000", Inv)} ± {(1.96 * sdu).ToString("0.000", Inv)} | {(sdu > 0 ? (du / sdu).ToString("+0.0;-0.0", Inv) : "n/a")} |");
                if (match)
                {
                    var w = PerSeed(m, Wins);
                    var (dw, sdw) = MeanSe(seeds.Select(s => w[s] - refWins[s]).ToList());
                    paired.Append($" {(100 * dw).ToString("+0.0;-0.0", Inv)}% ± {(196 * sdw).ToString("0.0", Inv)}% |");
                }
                paired.AppendLine();
            }
        }
        if (paired.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### Paired against the reference line (same B, same seeds)");
            sb.AppendLine();
            sb.AppendLine(match ? "| A | reference A | B | seeds | A − reference, units/hand (95%) | z | match wins (95%) |"
                                : "| A | reference A | B | seeds | A − reference, units/hand (95%) | z |");
            sb.AppendLine(match ? "|---|---|---|---:|---:|---:|---:|" : "|---|---|---|---:|---:|---:|");
            sb.Append(paired);
        }
        return sb.ToString();
    }

    private static double Units((GameRecord First, GameRecord Second) p) =>
        (double)(p.First.Diff + p.Second.Diff) / Math.Max(1, p.First.Hands.Count + p.Second.Hands.Count);

    private static double Wins((GameRecord First, GameRecord Second) p) =>
        ((p.First.WinnerSide == 0 ? 1 : 0) + (p.Second.WinnerSide == 0 ? 1 : 0)) / 2.0;

    private static Dictionary<ulong, double> PerSeed(Matchup m, Func<(GameRecord, GameRecord), double> of)
    {
        var d = new Dictionary<ulong, double>();
        foreach (var p in m.Pairs) d[p.First.Seed] = of(p);
        return d;
    }

    /// <summary>rating(A) − rating(B) ≈ result, weighted by 1 / se²; the most frequent bot is fixed at 0 (Gauss-Seidel).</summary>
    private static Dictionary<string, double> Fit(List<Matchup> list, Func<Matchup, (double Value, double Se)> of)
    {
        var bots = list.SelectMany(m => new[] { m.A, m.B }).Distinct().ToList();
        var anchor = bots.OrderByDescending(b => list.Count(m => m.A == b || m.B == b)).First();
        var r = bots.ToDictionary(b => b, _ => 0.0);
        var eq = list.Select(m => { var (v, se) = of(m); return (m.A, m.B, v, w: 1 / Math.Max(se * se, 1e-6)); }).ToList();
        for (var it = 0; it < 5000; it++)
            foreach (var b in bots)
            {
                if (b == anchor) continue;
                double num = 0, den = 0;
                foreach (var (a, bb, v, w) in eq)
                {
                    if (a == b) { num += w * (r[bb] + v); den += w; }
                    else if (bb == b) { num += w * (r[a] - v); den += w; }
                }
                if (den > 0) r[b] = num / den;
            }
        return r;
    }

    private static double Elo(double p)
    {
        p = Math.Clamp(p, 0.001, 0.999);
        return 400 * Math.Log10(p / (1 - p));
    }

    private static (double Mean, double Se) MeanSe(IReadOnlyList<double> xs)
    {
        if (xs.Count == 0) return (0, 0);
        var mean = xs.Average();
        if (xs.Count < 2) return (mean, 0);
        var variance = xs.Sum(x => (x - mean) * (x - mean)) / (xs.Count - 1);
        return (mean, Math.Sqrt(variance / xs.Count));
    }
}
