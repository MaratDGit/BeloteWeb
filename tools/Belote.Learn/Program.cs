using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Belote.Engine;

// Self-play data for a learned bidding evaluator (AGENTS.md, "Bot improvements"). For every seed the first hand is dealt;
// for each way a player could name the contract (round 1: take the offered card; round 2: every other suit or "бой",
// with or without the card) the bidding is forced, the hand is played out by two expert bots, and the real result for the
// contractor is written next to the features of the option. Heavy: run it on GitHub (Actions → Bidding data), not here.

const string usage = """
    Belote.Learn botvalue --first S --count N --out PATH [--bid B] [--threads T]
      what the expert bot thinks every bidding option is worth (average result, no match awareness), for the deals
      with seed % 5 == 0 in S .. S+N-1 (the test deals of `train`); heavy, run on GitHub
    Belote.Learn compare --data a.jsonl ... --bot x.jsonl ...
      real result vs the bot's value vs the linear model, on the same options


    Belote.Learn train --data a.jsonl b.jsonl ... [--lambda L] [--out model.json]
      ridge regression of the contractor's result on the option's features; reports the fit on held-out deals


    Belote.Learn gen --first S --count N --out PATH [--play P] [--threads T]

      --first S    first seed (seeds S .. S+N-1)
      --count N    number of deals
      --out PATH   one JSON line per (deal, contractor, option); a seed already in the file is skipped (resume)
      --play P     samples per move of the playing bots (default 20; the label is the result of that play)
      --threads T  parallel deals (default: processor count)
    """;

if (args.Length >= 1 && args[0] == "train") return Trainer.Run(args);
if (args.Length >= 1 && args[0] == "botvalue") return BotValues.Run(args);
if (args.Length >= 1 && args[0] == "compare") return Trainer.Compare(args);
if (args.Length < 1 || args[0] != "gen") { Console.WriteLine(usage); return 1; }

try
{
    ulong first = 1; var count = 100; string? outPath = null; var play = 20; var threads = Environment.ProcessorCount;
    for (var i = 1; i < args.Length; i += 2)
    {
        var v = i + 1 < args.Length ? args[i + 1] : throw new ArgumentException($"{args[i]} needs a value.");
        switch (args[i])
        {
            case "--first": first = ulong.Parse(v, CultureInfo.InvariantCulture); break;
            case "--count": count = int.Parse(v, CultureInfo.InvariantCulture); break;
            case "--out": outPath = v; break;
            case "--play": play = int.Parse(v, CultureInfo.InvariantCulture); break;
            case "--threads": threads = int.Parse(v, CultureInfo.InvariantCulture); break;
            default: throw new ArgumentException($"Unknown option {args[i]}.");
        }
    }
    if (outPath is null) throw new ArgumentException("--out is required.");

    var done = new HashSet<ulong>();
    if (File.Exists(outPath))
        foreach (var line in File.ReadLines(outPath))
        {
            try { done.Add(JsonSerializer.Deserialize<Row>(line)!.Seed); } catch (JsonException) { /* cut line */ }
        }
    var todo = Enumerable.Range(0, count).Select(i => first + (ulong)i).Where(s => !done.Contains(s)).ToList();
    Console.Error.WriteLine($"{done.Count} seeds already in {outPath}, {todo.Count} to play.");

    using var writer = new StreamWriter(outPath, append: true);
    var gate = new Lock();
    var finished = 0;
    Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = threads }, seed =>
    {
        var rows = Deal(seed, play);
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
catch (Exception e) when (e is ArgumentException or FormatException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

static List<Row> Deal(ulong seed, int play)
{
    var rules = RuleSet.Default;
    var start = BeloteGame.NewMatch(seed, rules);
    var h = start.Hand;
    var rows = new List<Row>();
    foreach (var contractor in new[] { h.Elder, h.Dealer })
    {
        var options = new List<(Suit? Trump, bool Take)> { (h.Upcard.Suit, true) };
        foreach (var s in Deck.Suits.Where(s => s != h.Upcard.Suit).Select(s => (Suit?)s).Append(null))
            options.Add((s, true));
        foreach (var s in Deck.Suits.Where(s => s != h.Upcard.Suit).Select(s => (Suit?)s).Append(null))
            options.Add((s, false));
        foreach (var (trump, take) in options)
        {
            var result = PlayOut(start, contractor, trump, take, seed, play);
            if (result is null) continue;
            var x = BidFeatures.Extract([.. h.Hands[contractor]], h.Upcard, trump, take, contractor == h.Elder, rules);
            rows.Add(new Row(seed, contractor == h.Elder, trump?.ToString() ?? "NT", take, x, result.Value.Units, result.Value.Won));
        }
    }
    return rows;
}

// Forces the bidding so that `contractor` ends up with this contract, plays the hand with two expert bots.
// Null when the bidding cannot go that way (a dealer forced to take the offered jack).
static (int Units, bool Won)? PlayOut(MatchState start, int contractor, Suit? trump, bool take, ulong seed, int play)
{
    var m = start;
    var upcard = m.Hand.Upcard;
    var wanted = trump == upcard.Suit && take ? LegalAction.TakeAction().Id : LegalAction.ChooseAction(trump, take).Id;
    while (m.Phase == MatchPhase.Bidding)
    {
        var seat = m.ToAct!.Value;
        var legal = BeloteGame.LegalActions(m, seat);
        string? id = null;
        if (seat == contractor && legal.Any(a => a.Id == wanted)) id = wanted;
        else if (legal.Any(a => a.Type == ActionTypes.Pass)) id = LegalAction.PassAction().Id;
        if (id is null) return null;
        m = BeloteGame.Apply(m, seat, id);
    }
    if (m.Phase != MatchPhase.Playing || m.Hand.Contractor != contractor) return null;
    var bots = new[] { new ExpertBot(SplitMix64.Derive(seed, 31), play, 20), new ExpertBot(SplitMix64.Derive(seed, 32), play, 20) };
    for (var step = 0; m.History.Length < 1; step++)
    {
        if (step > 10_000) throw new InvalidOperationException($"Seed {seed}: the hand does not end.");
        var seat = m.ToAct!.Value;
        m = BeloteGame.Apply(m, seat, bots[seat].ChooseAction(PlayerView.For(m, seat)));
    }
    var r = m.History[0];
    return (r.HandScore[contractor] - r.HandScore[1 - contractor], r.ContractorWon);
}

public sealed record Row(ulong Seed, bool Elder, string Trump, bool Take, double[] X, int Y, bool Won);
