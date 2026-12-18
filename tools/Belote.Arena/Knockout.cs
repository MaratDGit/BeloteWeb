using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Belote.Arena;

/// <summary>
/// Knockout tournament of candidate settings (docs/agents/tournament.md, "Knockout"): the whole bracket is one state file
/// (<c>knockout.json</c>), advanced in stages by the workflow <c>.github/workflows/arena.yml</c> (input <c>knockout</c>):
/// <c>--knockout-plan</c> lists the games still to play (shards of seed ranges), the runners play them with
/// <c>--save</c>, <c>--knockout-step</c> reads the progress files and decides.
///
/// A match is decided by numbers only: A beats B when the duplicate result is beyond <see cref="KnockoutConfig.Z"/>
/// standard errors (match wins first, in match mode, then units per hand). Otherwise it is a statistical tie and the
/// match goes on with twice the pairs (new seeds), up to <see cref="KnockoutConfig.MaxPairs"/>. The bound (2.36 by default)
/// is Pocock's for four looks at the data (500, 1000, 2000, 4000 pairs), so repeated looks still keep the chance of a wrong
/// "significant" call at 5%. A tie still open at the cap is decided by the larger estimate and marked as such: the two
/// are equal within the interval shown. Byes (odd number of winners) go to the winner of the most convincing match.
/// After the final the champion meets the reference bots (the current default <c>expert</c>, <c>human</c>, <c>greedy</c>).
/// </summary>
public static class Knockout
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public sealed record KnockoutConfig(
        int Pairs = 500, int MaxPairs = 4000, double Z = 2.36, string Mode = "match", int Target = 51, string Combos = "all",
        string NoTrump = "1", ulong SeedBase = 10_000_000, int GauntletPairs = 4000, int ShardPairs = 250, int MaxJobs = 240,
        ulong CandidateSeed = 0, string Samples = "");

    public sealed record Stats(int Pairs, double Units, double UnitsSe, double Wins, double WinsSe, double MsA, double MsB);

    public sealed class Match
    {
        public string A { get; set; } = "";
        public string? B { get; set; }
        public ulong SeedStart { get; set; }
        public int Target { get; set; }
        public string? Winner { get; set; }
        public string? Reason { get; set; }
        /// <summary>|z| of the deciding measure (bye order).</summary>
        public double Z { get; set; }
        public Stats? Stats { get; set; }
    }

    public sealed class State
    {
        public KnockoutConfig Config { get; set; } = new();
        public List<string> Candidates { get; set; } = [];
        public List<List<Match>> Rounds { get; set; } = [];
        public List<Match>? Gauntlet { get; set; }
        public string? Champion { get; set; }
        public bool Finished { get; set; }
    }

    public static readonly string[] Reference = ["expert", "human", "greedy"];

    private static string WithSamples(string spec, string samples) =>
        samples.Length == 0 || spec == "greedy" ? spec : spec + (spec.Contains(':') ? "," : ":") + samples;

    public static State Init(KnockoutConfig config, int count)
    {
        // Samples other than the defaults (e.g. "play=100,bid=40" for a cheap bracket) apply to every bot, references too.
        var candidates = Candidates.Generate(count, config.CandidateSeed).Select(c => WithSamples(c, config.Samples)).ToList();
        foreach (var c in candidates) BotSpec.Parse(c); // fail early on a bad spec
        // Draw: a seeded shuffle, then neighbours meet.
        var order = candidates.ToList();
        var rng = new Belote.Engine.SplitMix64(config.CandidateSeed ^ 0x5EED);
        for (var i = order.Count - 1; i > 0; i--)
        {
            var j = (int)rng.NextBelow((ulong)(i + 1));
            (order[i], order[j]) = (order[j], order[i]);
        }
        var state = new State { Config = config, Candidates = candidates };
        state.Rounds.Add(Pair(state, order, 1));
        return state;
    }

    private static List<Match> Pair(State s, List<string> bots, int round)
    {
        var seed = s.Config.SeedBase + (ulong)round * 1_000_000;
        var matches = new List<Match>();
        for (var i = 0; i + 1 < bots.Count; i += 2)
            matches.Add(new Match { A = bots[i], B = bots[i + 1], SeedStart = seed, Target = s.Config.Pairs });
        if (bots.Count % 2 == 1)
            matches.Add(new Match { A = bots[^1], Winner = bots[^1], Reason = "bye" });
        return matches;
    }

    /// <summary>The matches whose games are still to be played: the current round, or the gauntlet.</summary>
    private static IEnumerable<Match> Open(State s) =>
        s.Finished ? [] : s.Gauntlet is { } g ? g.Where(m => m.Stats is null) : s.Rounds[^1].Where(m => m.Winner is null);

    /// <summary>Progress files grouped by matchup: (A, B) → pairs by seed.</summary>
    private static Dictionary<(string, string), Dictionary<ulong, (GameRecord First, GameRecord Second)>> Load(string dir)
    {
        var d = new Dictionary<(string, string), Dictionary<ulong, (GameRecord, GameRecord)>>();
        if (!Directory.Exists(dir)) return d;
        foreach (var file in Directory.EnumerateFiles(dir, "*.arena.jsonl", SearchOption.AllDirectories))
        {
            var (a, b, _, pairs) = Checkpoint.Load(file);
            if (!d.TryGetValue((a, b), out var m)) d[(a, b)] = m = [];
            foreach (var p in pairs) m[p.First.Seed] = p;
        }
        return d;
    }

    /// <summary>The jobs of the next stage as the workflow's matrix: every missing seed range of an open match, in shards.</summary>
    public static string Plan(State s, string dir)
    {
        var done = Load(dir);
        var gaps = new List<(Match M, ulong From, int Count)>();
        foreach (var m in Open(s))
        {
            var have = done.TryGetValue((m.A, m.B!), out var x) ? x : [];
            ulong? start = null;
            for (var i = 0; i <= m.Target; i++)
            {
                var seed = m.SeedStart + (ulong)i;
                var missing = i < m.Target && !have.ContainsKey(seed);
                if (missing) start ??= seed;
                else if (start is { } st) { gaps.Add((m, st, (int)(seed - st))); start = null; }
            }
        }
        var chunk = s.Config.ShardPairs;
        int Jobs(int c) => gaps.Sum(g => (g.Count + c - 1) / c);
        while (Jobs(chunk) > s.Config.MaxJobs) chunk = chunk * 5 / 4 + 1;
        var include = new List<object>();
        foreach (var (m, from, count) in gaps)
            for (var k = 0; k < count; k += chunk)
            {
                var n = Math.Min(chunk, count - k);
                var seed = from + (ulong)k;
                include.Add(new { a = m.A, b = m.B, seed, pairs = n, name = $"{Candidates.Id(m.A)} vs {Candidates.Id(m.B!)} @{seed}" });
            }
        return JsonSerializer.Serialize(new { include });
    }

    /// <summary>Decides what the progress files allow; returns the files that are no longer needed (decided matches).</summary>
    public static List<string> Step(State s, string dir)
    {
        var done = Load(dir);
        Stats Of(Match m) => Compute(done.TryGetValue((m.A, m.B!), out var x)
            ? x.Where(p => p.Key >= m.SeedStart && p.Key < m.SeedStart + (ulong)m.Target).Select(p => p.Value).ToList() : []);

        if (s.Gauntlet is { } gauntlet)
        {
            foreach (var m in gauntlet.Where(m => m.Stats is null))
            {
                var st = Of(m);
                if (st.Pairs < m.Target) continue;
                m.Stats = st;
                var zu = st.UnitsSe > 0 ? st.Units / st.UnitsSe : 0;
                var zw = st.WinsSe > 0 ? (st.Wins - 0.5) / st.WinsSe : 0;
                m.Reason = s.Config.Mode == "match" ? $"z units {F(zu, "+0.0;-0.0")}, wins {F(zw, "+0.0;-0.0")}" : $"z units {F(zu, "+0.0;-0.0")}";
            }
            if (gauntlet.All(m => m.Stats is not null)) s.Finished = true;
            return [];
        }

        var round = s.Rounds[^1];
        foreach (var m in round.Where(m => m.Winner is null))
        {
            var st = Of(m);
            if (st.Pairs < m.Target) continue; // some games failed: the next plan plays them again
            m.Stats = st;
            var match = s.Config.Mode == "match";
            var zw = match && st.WinsSe > 0 ? (st.Wins - 0.5) / st.WinsSe : 0;
            var zu = st.UnitsSe > 0 ? st.Units / st.UnitsSe : 0;
            if (match && Math.Abs(zw) >= s.Config.Z) Decide(m, zw > 0, Math.Abs(zw), "match wins");
            else if (Math.Abs(zu) >= s.Config.Z) Decide(m, zu > 0, Math.Abs(zu), "units per hand");
            else if (m.Target >= s.Config.MaxPairs) Decide(m, zw + zu > 0, Math.Abs(zw + zu) / 2, "tie at the cap: larger estimate");
            else m.Target = Math.Min(m.Target * 2, s.Config.MaxPairs);
        }

        var obsolete = new List<string>();
        foreach (var file in Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.arena.jsonl", SearchOption.AllDirectories) : [])
        {
            var (a, b, _, _) = Checkpoint.Load(file);
            if (round.Any(m => m.Winner is not null && m.A == a && m.B == b)) obsolete.Add(file);
        }

        if (round.All(m => m.Winner is not null))
        {
            var winners = round.Select(m => m.Winner!).ToList();
            if (winners.Count == 1)
            {
                s.Champion = winners[0];
                var seed = s.Config.SeedBase + 99_000_000;
                s.Gauntlet = Reference.Select(r => new Match { A = s.Champion, B = WithSamples(r, s.Config.Samples), SeedStart = seed, Target = s.Config.GauntletPairs }).ToList();
            }
            else
            {
                if (winners.Count % 2 == 1)
                {
                    // The bye goes to the most convincing winner: it is moved to the end of the list.
                    var best = round.Where(m => m.B is not null).OrderByDescending(m => m.Z).First().Winner!;
                    winners.Remove(best);
                    winners.Add(best);
                }
                s.Rounds.Add(Pair(s, winners, s.Rounds.Count + 1));
            }
        }
        return obsolete;
    }

    private static void Decide(Match m, bool aWins, double z, string reason)
    {
        m.Winner = aWins ? m.A : m.B;
        m.Z = z;
        m.Reason = reason;
    }

    private static Stats Compute(List<(GameRecord First, GameRecord Second)> pairs)
    {
        var (u, use) = MeanSe(pairs.Select(p => (double)(p.First.Diff + p.Second.Diff) / Math.Max(1, p.First.Hands.Count + p.Second.Hands.Count)).ToList());
        var (w, wse) = MeanSe(pairs.Select(p => ((p.First.WinnerSide == 0 ? 1 : 0) + (p.Second.WinnerSide == 0 ? 1 : 0)) / 2.0).ToList());
        var games = pairs.SelectMany(p => new[] { p.First, p.Second }).ToList();
        double Ms(int side) => games.Sum(g => g.TicksSum[side]) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1.0, games.Sum(g => g.Decisions[side]));
        return new Stats(pairs.Count, u, use, w, wse, Ms(0), Ms(1));
    }

    private static (double Mean, double Se) MeanSe(IReadOnlyList<double> xs)
    {
        if (xs.Count == 0) return (0, 0);
        var mean = xs.Average();
        if (xs.Count < 2) return (mean, 0);
        return (mean, Math.Sqrt(xs.Sum(x => (x - mean) * (x - mean)) / (xs.Count - 1) / xs.Count));
    }

    public static State Read(string path) => JsonSerializer.Deserialize<State>(File.ReadAllText(path), Json)
                                             ?? throw new ArgumentException($"{path} is not a knockout state.");

    public static void Write(State s, string path) => File.WriteAllText(path, JsonSerializer.Serialize(s, Json));

    /// <summary>The bracket so far as markdown (job summary, tournament log).</summary>
    public static string Summary(State s)
    {
        var c = s.Config;
        var sb = new StringBuilder();
        sb.AppendLine($"Knockout: {s.Candidates.Count} candidates (seed {c.CandidateSeed}), {c.Mode} mode, target {c.Target}, combinations {c.Combos}, " +
                      $"notrump {c.NoTrump}; {c.Pairs}..{c.MaxPairs} pairs per match (= {2 * c.Pairs}..{2 * c.MaxPairs} games), bound |z| ≥ {F(c.Z, "0.00")}.");
        sb.AppendLine();
        for (var r = 0; r < s.Rounds.Count; r++)
        {
            sb.AppendLine($"#### Round {r + 1} ({s.Rounds[r].Count(m => m.B is not null)} matches)");
            sb.AppendLine();
            Table(sb, s.Rounds[r], c.Mode == "match");
        }
        if (s.Gauntlet is { } g)
        {
            sb.AppendLine($"#### Champion {Candidates.Id(s.Champion!)} against the reference bots");
            sb.AppendLine();
            sb.AppendLine($"`{s.Champion}`");
            sb.AppendLine();
            Table(sb, g, c.Mode == "match");
        }
        sb.AppendLine(s.Finished ? "**Finished.**" : $"Still to play: {Open(s).Count()} matches.");
        return sb.ToString();
    }

    private static void Table(StringBuilder sb, List<Match> matches, bool match)
    {
        sb.AppendLine("| A | B | pairs | A − B units/hand (95%) | A match wins (95%) | winner | decided by | ms/move A / B |");
        sb.AppendLine("|---|---|---:|---:|---:|---|---|---:|");
        foreach (var m in matches)
        {
            var st = m.Stats;
            var units = st is null ? "" : $"{F(st.Units, "+0.000;-0.000")} ± {F(1.96 * st.UnitsSe, "0.000")}";
            var wins = st is null || !match ? "" : $"{F(100 * st.Wins, "0.0")}% ± {F(196 * st.WinsSe, "0.0")}%";
            var ms = st is null ? "" : $"{F(st.MsA, "0")} / {F(st.MsB, "0")}";
            sb.AppendLine($"| {Candidates.Id(m.A)} | {(m.B is null ? "—" : Candidates.Id(m.B))} | {st?.Pairs.ToString(Inv) ?? (m.B is null ? "" : $"(target {m.Target})")} | " +
                          $"{units} | {wins} | {(m.Winner is null ? "" : $"**{Candidates.Id(m.Winner)}**")} | {m.Reason} | {ms} |");
        }
        sb.AppendLine();
    }

    private static string F(double v, string format) => v.ToString(format, Inv);
}
