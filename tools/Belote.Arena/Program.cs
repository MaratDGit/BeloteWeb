using System.Diagnostics;
using System.Globalization;
using Belote.Arena;
using Belote.Engine;

const string usage = """
    Belote arena: duplicate games between two bots (each seed is played twice with the seats swapped).

    dotnet run -c Release --project tools/Belote.Arena -- <botA> <botB> [options]

      bot          expert | greedy | random, with settings: "expert:play=100,bid=60,margin=0.3"
      --mode       hands (one hand per game, default) | match (whole matches)
      --pairs N    number of seeds (default 200); every seed gives two games
      --seed S     first seed (default 1); seeds S .. S+N-1
      --threads T  parallel games (default: processor count)
      --target T   match target score (default from RuleSet)
      --csv PATH   write one line per hand
      --save PATH  progress file: every finished pair is saved at once; run the same command again after a crash or
                   power cut and it goes on where it stopped (a larger --pairs extends a finished run)
    """;

Console.OutputEncoding = System.Text.Encoding.UTF8; // "±", "−", "бой" in the report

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
