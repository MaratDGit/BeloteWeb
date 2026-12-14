using System.Globalization;
using System.Text.Json;
using Belote.Engine;

public sealed record BotRow(ulong Seed, bool Elder, string Id, double Value);

/// <summary>What the expert bot itself thinks every bidding option is worth, in the four states a bidder meets.</summary>
public static class BotValues
{
    public static int Run(string[] args)
    {
        ulong first = 5; var count = 2000; string? outPath = null; var bid = 120; var threads = Environment.ProcessorCount;
        for (var i = 1; i + 1 < args.Length; i += 2)
        {
            var v = args[i + 1];
            switch (args[i])
            {
                case "--first": first = ulong.Parse(v, CultureInfo.InvariantCulture); break;
                case "--count": count = int.Parse(v, CultureInfo.InvariantCulture); break;
                case "--out": outPath = v; break;
                case "--bid": bid = int.Parse(v, CultureInfo.InvariantCulture); break;
                case "--threads": threads = int.Parse(v, CultureInfo.InvariantCulture); break;
                default: Console.Error.WriteLine($"Unknown option {args[i]}."); return 1;
            }
        }
        if (outPath is null) { Console.Error.WriteLine("--out is required."); return 1; }
        var done = new HashSet<ulong>();
        if (File.Exists(outPath))
            foreach (var line in File.ReadLines(outPath))
                try { done.Add(JsonSerializer.Deserialize<BotRow>(line)!.Seed); } catch (JsonException) { }
        var todo = Enumerable.Range(0, count).Select(i => first + (ulong)i).Where(s => s % 5 == 0 && !done.Contains(s)).ToList();
        Console.Error.WriteLine($"{todo.Count} deals to value.");
        using var writer = new StreamWriter(outPath, append: true);
        var gate = new Lock();
        var finished = 0;
        Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = threads }, seed =>
        {
            var rows = ForDeal(seed, bid);
            lock (gate)
            {
                foreach (var r in rows) writer.WriteLine(JsonSerializer.Serialize(r));
                writer.Flush();
                if (++finished % Math.Max(1, todo.Count / 20) == 0) Console.Error.Write($"\r{finished}/{todo.Count} deals   ");
            }
        });
        Console.Error.WriteLine();
        return 0;
    }

    private static List<BotRow> ForDeal(ulong seed, int bid)
    {
        var start = BeloteGame.NewMatch(seed, RuleSet.Default);
        var elder = start.Hand.Elder;
        var dealer = start.Hand.Dealer;
        var bot = new ExpertBot(SplitMix64.Derive(seed, 41), 20, bid) { MatchAware = false };
        var pass = LegalAction.PassAction().Id;
        var rows = new List<BotRow>();

        void At(MatchState m, int seat)
        {
            if (m.Phase != MatchPhase.Bidding || m.ToAct != seat) return;
            var options = bot.Decide(PlayerView.For(m, seat)).Explanation?.Options;
            if (options is null) return;
            foreach (var o in options.Where(o => o.ActionId != pass))
                rows.Add(new BotRow(seed, seat == elder, o.ActionId, o.Value));
        }

        At(start, elder); // elder, round 1
        var m1 = BeloteGame.Apply(start, elder, pass);
        At(m1, dealer); // dealer, round 1 (a forced jack gives no options)
        if (m1.Phase == MatchPhase.Bidding && BeloteGame.LegalActions(m1, dealer).Any(a => a.Type == ActionTypes.Pass))
        {
            var m2 = BeloteGame.Apply(m1, dealer, pass);
            At(m2, elder); // elder, round 2
            At(BeloteGame.Apply(m2, elder, pass), dealer); // dealer, round 2
        }
        return rows;
    }
}
