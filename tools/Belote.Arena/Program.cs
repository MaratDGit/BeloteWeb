using System.Diagnostics;
using System.Globalization;
using Belote.Arena;
using Belote.Engine;

const string usage = """
    Belote arena: duplicate games between two bots (each seed is played twice with the seats swapped).

    dotnet run -c Release --project tools/Belote.Arena -- <botA> <botB> [options]

      bot          expert | greedy | random, with settings: "expert:play=100,bid=60,margin=0.3"
      --mode       hands (one hand per game, default) | match (whole matches) |
                   nine (only hands where the jack of trump took the opponent's 9; the rest played by A and by B as the leader) |
                   split (one hand per game, the same random numbers for both bots: deals they play alike count exactly 0, so the
                   interval is narrower; the best mode for two settings of one bot)
      --pairs N    number of seeds (default 200); every seed gives two games
      --seed S     first seed (default 1); seeds S .. S+N-1
      --threads T  parallel games (default: processor count)
      --target T   match target score (default from RuleSet)
      --combos C   all (default) | no4 (without four of a kind) | no100 (without four of a kind and "100") | none (no
                   combinations; Belote still counts)
      --notrump B  1 (default) = "бой" (no trump) may be named in round 2, 0 = not offered
      --csv PATH   write one line per hand
      --save PATH  progress file: every finished pair is saved at once; run the same command again after a crash or
                   power cut and it goes on where it stopped (a larger --pairs extends a finished run)

    Merge the progress files of several runs (the same bots and mode, different seed ranges) into one report:

    dotnet run -c Release --project tools/Belote.Arena -- --merge a.arena.jsonl b.arena.jsonl [--csv PATH]

    A tournament: progress files of many matchups (grouped by bots and mode) -> one table per matchup and a rating per bot
    fitted to all of them (markdown):

    dotnet run -c Release --project tools/Belote.Arena -- --league shards/*/progress.arena.jsonl

    Knockout tournament of candidate settings (run by .github/workflows/arena.yml, input knockout, see docs/agents/tournament.md):

      --candidates N [--seed S]               print N candidate settings
      --knockout-init STATE [--candidates N --seed S --pairs 500 --max-pairs 4000 --z 2.36 --mode match --target 51
                      --combos all --notrump 1 --gauntlet 4000 --seed-base 10000000 --shard-pairs 250 --max-jobs 240 --samples play=N,bid=N]
      --knockout-plan STATE DIR               the games still to play (matrix JSON); DIR holds the progress files
      --knockout-step STATE DIR [--summary F] decide what the progress allows; prints "continue" or "finished"
      --knockout-summary STATE                the bracket as markdown
    """;

Console.OutputEncoding = System.Text.Encoding.UTF8; // "±", "−", "бой" in the report

if (args.Length >= 2 && args[0] == "--merge") return Merge(args);
if (args.Length >= 2 && args[0] == "--league")
{
    try
    {
        Console.WriteLine(League.Build(args.Skip(1)));
        return 0;
    }
    catch (Exception e) when (e is ArgumentException or IOException)
    {
        Console.Error.WriteLine(e.Message);
        return 1;
    }
}

if (args.Length >= 1 && (args[0] == "--candidates" || args[0].StartsWith("--knockout", StringComparison.Ordinal)))
{
    try
    {
        return KnockoutCommand(args);
    }
    catch (Exception e) when (e is ArgumentException or IOException or FormatException or System.Text.Json.JsonException)
    {
        Console.Error.WriteLine(e.Message);
        return 1;
    }
}

if (args.Length < 2 || args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine(usage);
    return args.Length < 2 ? 1 : 0;
}

try
{
    var a = BotSpec.Parse(args[0]);
    var b = BotSpec.Parse(args[1]);
    var mode = ArenaMode.Hands;
    var pairs = 200;
    ulong firstSeed = 1;
    var threads = Environment.ProcessorCount;
    var rules = RuleSet.Default;
    string? csv = null;
    string? save = null;
    for (var i = 2; i < args.Length; i++)
    {
        var value = i + 1 < args.Length ? args[i + 1] : throw new ArgumentException($"{args[i]} needs a value.");
        switch (args[i])
        {
            case "--mode": mode = Enum.Parse<ArenaMode>(value, ignoreCase: true); break;
            case "--pairs": pairs = int.Parse(value, CultureInfo.InvariantCulture); break;
            case "--seed": firstSeed = ulong.Parse(value, CultureInfo.InvariantCulture); break;
            case "--threads": threads = int.Parse(value, CultureInfo.InvariantCulture); break;
            case "--target": rules = rules with { TargetScore = int.Parse(value, CultureInfo.InvariantCulture) }; break;
            case "--combos":
                rules = value switch
                {
                    "all" => rules with { CombinationsEnabled = true, FourOfAKindEnabled = true, HundredEnabled = true },
                    "no4" => rules with { CombinationsEnabled = true, FourOfAKindEnabled = false, HundredEnabled = true },
                    "no100" => rules with { CombinationsEnabled = true, FourOfAKindEnabled = false, HundredEnabled = false },
                    "none" => rules with { CombinationsEnabled = false },
                    _ => throw new ArgumentException("--combos is all, no4, no100 or none."),
                };
                break;
            case "--notrump": rules = rules with { AllowNoTrump = value != "0" }; break;
            case "--csv": csv = value; break;
            case "--save": save = value; break;
            default: throw new ArgumentException($"Unknown option {args[i]}.");
        }
        i++;
    }
    if (pairs < 1 || threads < 1) throw new ArgumentException("--pairs and --threads must be positive.");

    var results = new (GameRecord, GameRecord)[pairs];
    using var checkpoint = save is null ? null : Checkpoint.Open(save, a, b, mode, firstSeed, rules);
    var todo = new List<int>();
    for (var i = 0; i < pairs; i++)
        if (checkpoint?.Done.TryGetValue(i, out var saved) == true) results[i] = saved;
        else todo.Add(i);
    var done = pairs - todo.Count;
    if (done > 0) Console.Error.WriteLine($"{save}: {done} of {pairs} pairs already played, going on.");
    var sw = Stopwatch.StartNew();
    Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = threads }, i =>
    {
        results[i] = Arena.PlayPair(firstSeed + (ulong)i, a, b, mode, rules);
        checkpoint?.Add(i, results[i].Item1, results[i].Item2);
        var n = Interlocked.Increment(ref done);
        if (n % Math.Max(1, pairs / 20) == 0 || n == pairs)
            Console.Error.Write($"\r{n}/{pairs} pairs, {sw.Elapsed.TotalSeconds:F0} s   ");
    });
    Console.Error.WriteLine();

    Console.WriteLine(Report.Build(a, b, mode, results, sw.Elapsed));
    if (csv is not null)
    {
        Report.WriteCsv(csv, results.SelectMany(p => new[] { p.Item1, p.Item2 }));
        Console.WriteLine($"Hands written to {csv}");
    }
    return 0;
}
catch (Exception e) when (e is ArgumentException or FormatException)
{
    Console.Error.WriteLine(e.Message);
    Console.Error.WriteLine();
    Console.Error.WriteLine(usage);
    return 1;
}

static int Merge(string[] args)
{
    try
    {
        var files = new List<string>();
        string? csv = null;
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--csv") csv = i + 1 < args.Length ? args[++i] : throw new ArgumentException("--csv needs a value.");
            else files.Add(args[i]);
        }
        if (files.Count == 0) throw new ArgumentException("--merge needs at least one progress file.");
        string? a = null, b = null;
        var mode = ArenaMode.Hands;
        var results = new List<(GameRecord, GameRecord)>();
        var seeds = new HashSet<ulong>();
        foreach (var file in files)
        {
            var (fa, fb, fmode, pairs) = Checkpoint.Load(file);
            if (a is null) (a, b, mode) = (fa, fb, fmode);
            else if (a != fa || b != fb || mode != fmode)
                throw new ArgumentException($"{file} is another run ({fa} vs {fb}, {fmode}); expected {a} vs {b}, {mode}.");
            foreach (var p in pairs)
                if (!seeds.Add(p.First.Seed)) throw new ArgumentException($"Seed {p.First.Seed} is in two files (overlapping ranges).");
            results.AddRange(pairs);
        }
        Console.WriteLine(Report.Build(BotSpec.Parse(a!), BotSpec.Parse(b!), mode, results, TimeSpan.Zero));
        if (csv is not null)
        {
            Report.WriteCsv(csv, results.SelectMany(p => new[] { p.Item1, p.Item2 }));
            Console.WriteLine($"Hands written to {csv}");
        }
        return 0;
    }
    catch (Exception e) when (e is ArgumentException or FormatException or IOException)
    {
        Console.Error.WriteLine(e.Message);
        return 1;
    }
}

static int KnockoutCommand(string[] args)
{
    var opts = new Dictionary<string, string>();
    var positional = new List<string>();
    for (var i = 1; i < args.Length; i++)
    {
        if (args[i].StartsWith("--", StringComparison.Ordinal))
            opts[args[i][2..]] = i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
        else positional.Add(args[i]);
    }
    string Opt(string key, string fallback) => opts.GetValueOrDefault(key, fallback);
    int Int(string key, int fallback) => int.Parse(Opt(key, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
    string Pos(int i, string what) => i < positional.Count ? positional[i] : throw new ArgumentException($"{args[0]} needs {what}.");

    switch (args[0])
    {
        case "--candidates":
            // --candidates N [--seed S]: the candidate settings, one per line
            foreach (var c in Candidates.Generate(int.Parse(Pos(0, "a count"), CultureInfo.InvariantCulture), ulong.Parse(Opt("seed", "1"), CultureInfo.InvariantCulture)))
                Console.WriteLine(c);
            return 0;
        case "--knockout-init":
        {
            var d = new Knockout.KnockoutConfig();
            var config = d with
            {
                Pairs = Int("pairs", d.Pairs), MaxPairs = Int("max-pairs", d.MaxPairs),
                Z = double.Parse(Opt("z", d.Z.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture),
                Mode = Opt("mode", d.Mode), Target = Int("target", d.Target), Combos = Opt("combos", d.Combos), NoTrump = Opt("notrump", d.NoTrump),
                SeedBase = ulong.Parse(Opt("seed-base", d.SeedBase.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture),
                GauntletPairs = Int("gauntlet", d.GauntletPairs), ShardPairs = Int("shard-pairs", d.ShardPairs), MaxJobs = Int("max-jobs", d.MaxJobs),
                CandidateSeed = ulong.Parse(Opt("seed", "1"), CultureInfo.InvariantCulture), Samples = Opt("samples", ""),
            };
            if (config.Mode is not ("match" or "hands")) throw new ArgumentException("--mode is match or hands.");
            if (config.Pairs < 2 || config.MaxPairs < config.Pairs) throw new ArgumentException("--pairs must be at least 2 and at most --max-pairs.");
            var state = Knockout.Init(config, Int("candidates", 100));
            Knockout.Write(state, Pos(0, "the state file"));
            Console.WriteLine(Knockout.Summary(state));
            return 0;
        }
        case "--knockout-plan":
            // the next stage's jobs as a GitHub Actions matrix (JSON)
            Console.WriteLine(Knockout.Plan(Knockout.Read(Pos(0, "the state file")), Pos(1, "the progress folder")));
            return 0;
        case "--knockout-step":
        {
            var path = Pos(0, "the state file");
            var state = Knockout.Read(path);
            var obsolete = Knockout.Step(state, Pos(1, "the progress folder"));
            Knockout.Write(state, path);
            foreach (var f in obsolete) File.Delete(f);
            if (opts.TryGetValue("summary", out var summary)) File.WriteAllText(summary, Knockout.Summary(state));
            Console.WriteLine(state.Finished ? "finished" : "continue");
            return 0;
        }
        case "--knockout-summary":
            Console.WriteLine(Knockout.Summary(Knockout.Read(Pos(0, "the state file"))));
            return 0;
        default:
            throw new ArgumentException($"Unknown command {args[0]}.");
    }
}
