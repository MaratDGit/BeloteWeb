using System.Globalization;
using System.Text.Json;
using Belote.Engine;

/// <summary>
/// Ridge regression of the contractor's real result (units) on <see cref="BidFeatures"/>. Deals (seeds) are split into
/// training (4 of 5) and test (1 of 5) so one deal never sits on both sides. Reports R² and RMSE on the test deals, per
/// kind of option, and the calibration of the prediction (mean result per decile of predicted value).
/// </summary>
public static class Trainer
{
    public static int Run(string[] args)
    {
        var files = new List<string>();
        var lambda = 10.0;
        string? outPath = null;
        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--data": while (i + 1 < args.Length && !args[i + 1].StartsWith("--")) files.Add(args[++i]); break;
                case "--lambda": lambda = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--rich": _rich = true; break;
                case "--out": outPath = args[++i]; break;
                default: Console.Error.WriteLine($"Unknown option {args[i]}."); return 1;
            }
        }
        if (files.Count == 0) { Console.Error.WriteLine("--data needs files."); return 1; }
        var rows = files.SelectMany(File.ReadLines).Select(l => JsonSerializer.Deserialize<Row>(l)!).ToList();
        var train = rows.Where(r => r.Seed % 5 != 0).ToList();
        var test = rows.Where(r => r.Seed % 5 == 0).ToList();
        Console.WriteLine($"{rows.Count} rows, {train.Count} train / {test.Count} test (deals {rows.Select(r => r.Seed).Distinct().Count()})");

        var w = Fit(train, lambda);
        Report("linear", w, train, test);

        if (outPath is not null)
        {
            File.WriteAllText(outPath, JsonSerializer.Serialize(new { names = BidFeatures.Names, bias = w[0], weights = w.Skip(1).ToArray() }));
            Console.WriteLine($"Weights written to {outPath}");
        }
        return 0;
    }

    /// <summary>Set by <c>--rich</c>: also squares and products of the trump cards (J, 9, A, count) and the side-suit numbers.</summary>
    private static bool _rich;

    /// <summary>
    /// Real result vs the bot's own value vs the linear model, on the same options (the test deals): correlation and R²
    /// of each, and the real result of the option each one would pick in a group of options of one deal and bidder.
    /// </summary>
    public static int Compare(string[] args)
    {
        var data = new List<string>();
        var bot = new List<string>();
        var mode = "";
        foreach (var a in args.Skip(1))
        {
            if (a is "--data" or "--bot") mode = a;
            else if (mode == "--data") data.Add(a);
            else if (mode == "--bot") bot.Add(a);
        }
        var rows = data.SelectMany(File.ReadLines).Select(l => JsonSerializer.Deserialize<Row>(l)!).ToList();
        var w = Fit(rows.Where(r => r.Seed % 5 != 0).ToList(), 10);
        var values = bot.SelectMany(File.ReadLines).Select(l => JsonSerializer.Deserialize<BotRow>(l)!)
            .ToDictionary(b => (b.Seed, b.Elder, b.Id), b => b.Value);
        // The bot's id of a data row: round 1 = "take", else "choose:<suit or NT>[+take]".
        var upcardSuit = new Dictionary<ulong, Suit>();
        foreach (var seed in rows.Select(r => r.Seed).Distinct())
            upcardSuit[seed] = BeloteGame.NewMatch(seed, RuleSet.Default).Hand.Upcard.Suit;
        var joined = new List<(Row R, double Bot, double Model, string Group)>();
        foreach (var r in rows.Where(r => r.Seed % 5 == 0))
        {
            var suit = r.Trump == "NT" ? (Suit?)null : Enum.Parse<Suit>(r.Trump);
            var id = r.Take && suit == upcardSuit[r.Seed] ? LegalAction.TakeAction().Id : LegalAction.ChooseAction(suit, r.Take).Id;
            if (!values.TryGetValue((r.Seed, r.Elder, id), out var b)) continue;
            var round1 = id == LegalAction.TakeAction().Id;
            joined.Add((r, b, Predict(w, r), $"{r.Seed}/{r.Elder}/{round1}"));
        }
        Console.WriteLine($"{joined.Count} options with both values (deals {joined.Select(j => j.R.Seed).Distinct().Count()})");
        if (joined.Count < 10) return 1;

        double Corr(Func<(Row R, double Bot, double Model, string Group), double> f)
        {
            var xs = joined.Select(f).ToList(); var ys = joined.Select(j => (double)j.R.Y).ToList();
            var mx = xs.Average(); var my = ys.Average();
            var sxy = xs.Zip(ys, (x, y) => (x - mx) * (y - my)).Sum();
            return sxy / Math.Sqrt(xs.Sum(x => (x - mx) * (x - mx)) * ys.Sum(y => (y - my) * (y - my)));
        }
        var cb = Corr(j => j.Bot); var cm = Corr(j => j.Model);
        Console.WriteLine($"correlation with the real result: bot {cb:0.000} (R² {cb * cb:0.000}), linear model {cm:0.000} (R² {cm * cm:0.000})");
        var cx = Corr(j => (j.Bot + j.Model) / 2);
        Console.WriteLine($"average of bot and model: correlation {cx:0.000} (R² {cx * cx:0.000})");
        Console.WriteLine($"mean: real {joined.Average(j => j.R.Y):0.00}, bot {joined.Average(j => j.Bot):0.00}, model {joined.Average(j => j.Model):0.00}");

        // Pick the best option of every group with 2+ options: what the pick really scored (noisy, but on the same options).
        var groups = joined.GroupBy(j => j.Group).Where(g => g.Count() > 1).ToList();
        double Pick(Func<(Row R, double Bot, double Model, string Group), double> f) => groups.Average(g => g.MaxBy(f).R.Y);
        Console.WriteLine($"round 2 groups ({groups.Count}): real result of the option picked by: bot {Pick(j => j.Bot):0.00}, model {Pick(j => j.Model):0.00}, average {Pick(j => (j.Bot + j.Model) / 2):0.00}, " +
                          $"random {groups.Average(g => g.Average(j => j.R.Y)):0.00}, best in hindsight {groups.Average(g => g.Max(j => j.R.Y)):0.00}");
        return 0;
    }

    private static double[] Phi(Row r)
    {
        if (!_rich) return [1, .. r.X];
        var x = r.X; // see BidFeatures.Names: 0 nTrump 1 J 2 9 3 A 4 10 5 K 6 Q 7 belote 8 trumpPts 9 sideAces 10 sideTens
        double[] extra =
        [
            x[0] * x[0], x[0] * x[1], x[0] * x[2], x[0] * x[3], x[1] * x[2], x[1] * x[3], x[2] * x[3], x[1] * x[2] * x[3],
            x[0] * x[9], x[1] * x[9], x[0] * x[15], x[16] * x[9], x[16] * x[12], x[18] * x[0], x[19] * x[0], x[19] * x[1],
        ];
        return [1, .. r.X, .. extra];
    }

    /// <summary>Ridge (the bias is not penalised), standardised features.</summary>
    private static double[] Fit(List<Row> data, double lambda)
    {
        var d = Phi(data[0]).Length;
        var a = new double[d, d];
        var b = new double[d];
        foreach (var r in data)
        {
            var p = Phi(r);
            for (var i = 0; i < d; i++)
            {
                b[i] += p[i] * r.Y;
                for (var j = 0; j < d; j++) a[i, j] += p[i] * p[j];
            }
        }
        for (var i = 1; i < d; i++) a[i, i] += lambda;
        return Solve(a, b);
    }

    private static double[] Solve(double[,] a, double[] b)
    {
        var n = b.Length;
        for (var c = 0; c < n; c++)
        {
            var piv = Enumerable.Range(c, n - c).MaxBy(r => Math.Abs(a[r, c]));
            if (piv != c)
            {
                for (var k = 0; k < n; k++) (a[c, k], a[piv, k]) = (a[piv, k], a[c, k]);
                (b[c], b[piv]) = (b[piv], b[c]);
            }
            for (var r = c + 1; r < n; r++)
            {
                var f = a[r, c] / a[c, c];
                for (var k = c; k < n; k++) a[r, k] -= f * a[c, k];
                b[r] -= f * b[c];
            }
        }
        var x = new double[n];
        for (var r = n - 1; r >= 0; r--)
        {
            var sum = b[r];
            for (var k = r + 1; k < n; k++) sum -= a[r, k] * x[k];
            x[r] = sum / a[r, r];
        }
        return x;
    }

    private static double Predict(double[] w, Row r) => Phi(r).Zip(w, (x, c) => x * c).Sum();

    private static void Report(string name, double[] w, List<Row> train, List<Row> test)
    {
        (double R2, double Rmse) Fit(List<Row> d)
        {
            var mean = d.Average(r => r.Y);
            var sst = d.Sum(r => (r.Y - mean) * (r.Y - mean));
            var sse = d.Sum(r => Math.Pow(r.Y - Predict(w, r), 2));
            return (1 - sse / sst, Math.Sqrt(sse / d.Count));
        }
        var (r2t, rmset) = Fit(train);
        var (r2, rmse) = Fit(test);
        var sd = Math.Sqrt(test.Average(r => Math.Pow(r.Y - test.Average(x => x.Y), 2)));
        Console.WriteLine($"{name}: train R² {r2t:0.000} (RMSE {rmset:0.00}); TEST R² {r2:0.000}, RMSE {rmse:0.00} (spread of results {sd:0.00})");

        Console.WriteLine("test, by kind of option:  rows   mean result   mean prediction   RMSE");
        foreach (var (label, f) in new (string, Func<Row, bool>)[]
        {
            ("round 1 (offered card, its suit)", r => r.Take && r.X[18] == 1),
            ("round 2, with the card, a suit", r => r.Take && r.X[18] == 0 && r.Trump != "NT"),
            ("round 2, without the card, a suit", r => !r.Take && r.Trump != "NT"),
            ("\"бой\"", r => r.Trump == "NT"),
        })
        {
            var g = test.Where(f).ToList();
            if (g.Count == 0) continue;
            Console.WriteLine($"  {label,-36}{g.Count,6}{g.Average(r => r.Y),9:0.00}{g.Average(r => Predict(w, r)),12:0.00}{Math.Sqrt(g.Average(r => Math.Pow(r.Y - Predict(w, r), 2))),12:0.00}");
        }

        Console.WriteLine("test calibration (decile of prediction):  predicted   real");
        var sorted = test.OrderBy(r => Predict(w, r)).ToList();
        for (var q = 0; q < 10; q++)
        {
            var g = sorted.Skip(q * sorted.Count / 10).Take(sorted.Count / 10).ToList();
            Console.WriteLine($"  {q + 1,2}  {g.Average(r => Predict(w, r)),8:0.00} {g.Average(r => r.Y),8:0.00}");
        }
        if (!_rich) Console.WriteLine("weights: " + string.Join(", ", BidFeatures.Names.Select((n, i) => $"{n} {w[i + 1]:+0.00;-0.00}")));
    }
}
