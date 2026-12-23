using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Belote.Engine;
using Belote.Live;

// Rates players by the quality of their decisions (DecisionJudge), not by results.
//   control --hands 60 [--players expert,human,...] [--threads 3] [--seed 1]   bots of known strength: does the measure tell them apart?
//   games <data folder> [--threads 3]                                           the person's recorded games on the other site
Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string Opt(string name, string otherwise) => Array.IndexOf(args, "--" + name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : otherwise;
var threads = int.Parse(Opt("threads", "3"));
var (playSamples, bidSamples) = (int.Parse(Opt("play", "60")), int.Parse(Opt("bid", "30")));
var withGuess = args.Contains("--guess"); // also judge the bids without knowing the first 6 cards
var parallel = new ParallelOptions { MaxDegreeOfParallelism = threads };
// The other site's games: to 51, no «100», no four of a kind, no «бой».
var rules = new RuleSet { FourOfAKindEnabled = false, HundredEnabled = false, AllowNoTrump = false };
if (args is ["control", ..]) Control();
else if (args is ["games", var folder, ..]) Games(folder);
else if (args is ["show", var dir, var game, var hand, var trick, ..]) Show(dir, game, int.Parse(hand), int.Parse(trick));
else Console.WriteLine("control --hands N | games <data folder>");

void Control()
{
    var hands = int.Parse(Opt("hands", "60"));
    var seed0 = ulong.Parse(Opt("seed", "1"));
    foreach (var name in Opt("players", "expert,human,mix10,mix25,greedy,random").Split(','))
    {
        var rows = new ConcurrentBag<(Tally Me, Tally Opp, double Result, double BidGuess, int Bids)>();
        Parallel.For(0, hands * 2, parallel, n =>
        {
            var seed = SplitMix64.Derive(seed0, n / 2); // each deal twice, seats swapped
            var seat = n % 2;
            var judge = new DecisionJudge(SplitMix64.Derive(seed, 77), playSamples, bidSamples);
            IBot[] bots = new IBot[2];
            bots[seat] = Player(name, SplitMix64.Derive(seed, 5));
            bots[1 - seat] = Player("expert", SplitMix64.Derive(seed, 6));
            var tally = new[] { new Tally(), new Tally() };
            double guess = 0;
            var bids = 0;
            var s = BeloteGame.NewMatch(seed, rules);
            var first = s.Hand;
            var nine = new HashSet<Card>[2];
            var myBids = new List<(PlayerView View, string Id)>();
            while (s.History.Length == 0)
            {
                var who = s.ToAct!.Value;
                var view = PlayerView.For(s, who);
                var id = bots[who].ChooseAction(view);
                if (s.Phase == MatchPhase.Playing && nine[0] is null) nine = [[.. s.Hand.Hands[0]], [.. s.Hand.Hands[1]]];
                tally[who].Add(judge.Judge(view, id));
                if (who == seat && s.Phase == MatchPhase.Bidding) myBids.Add((view, id));
                s = BeloteGame.Apply(s, who, id);
            }
            // the same bids judged as on the other site, where only the final 9 cards of the opponent are known
            var cards = nine[seat].Where(c => c != first.Upcard).ToList();
            if (withGuess) foreach (var (view, id) in myBids)
            {
                guess += GameRater.JudgeHiddenBid(judge, view, id, Sixes(cards), SplitMix64.Derive(seed, 9)) ?? 0;
                bids++;
            }
            var h = s.History[0].HandScore;
            rows.Add((tally[seat], tally[1 - seat], h[seat] - h[1 - seat], guess, bids));
        });
        var all = rows.ToList();
        var (loss, sd) = Mean(all.Select(r => r.Me.Loss));
        var (result, rsd) = Mean(all.Select(r => r.Result));
        var (predicted, _) = Mean(all.Select(r => r.Opp.Loss - r.Me.Loss));
        var root = Math.Sqrt(all.Count);
        Console.WriteLine($"{name,-8} loss/hand {loss,6:0.00} ±{2 * sd / root:0.00} (one hand sd {sd:0.0})  play {all.Average(r => r.Me.Play):0.00} bid {all.Average(r => r.Me.Bid):0.00} (guessed cards {all.Average(r => r.BidGuess):0.00})" +
            $"  choices/hand {all.Average(r => r.Me.Choices):0.0} mistakes>1: {all.Average(r => r.Me.Mistakes):0.00}  | predicted vs expert {predicted,6:0.00}  real {result,6:0.00} ±{2 * rsd / root:0.00}");
    }
}

// One trick of a recorded hand as each player saw it, with the value of every option.
void Show(string data, string game, int number, int trick)
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "live-cards.json")));
    var labels = doc.RootElement.GetProperty("labels").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
    var g = LiveRecording.Recognize(File.ReadLines(Path.Combine(data, "live", game + ".jsonl")), labels);
    var h = g.Hands.First(x => x.Number == number);
    Console.WriteLine($"{game} hand {number}: up {h.OpenCard} trump {h.Trump} elder {h.Elder} taker {h.Taker} score {h.ScoreBefore} calls {string.Join(" | ", h.Calls.Select(c => c.Side + ":" + LiveIssues.Meaning(c.Text)))}");
    Console.WriteLine("   " + string.Join("  ", h.Tricks.Select(t => $"{t.Number}{(t.OrderSure ? "" : "?")}:{(t.Leader == Side.Bottom ? "b" : "t")} {t.Lead}-{t.Answer}")));
    foreach (var s in LivePosition.Steps(h, rules)!.Where(s => s.Before.Phase == MatchPhase.Playing && s.Before.Hand.Tricks.Length + 1 == trick))
    {
        var v = PlayerView.For(s.Before, s.Seat);
        var e = new ExpertBot(1, 1000).Decide(v with { LegalActions = [.. v.LegalActions.Where(a => a.Type == ActionTypes.Play)] }).Explanation;
        Console.WriteLine($"   {(s.Seat == 0 ? "bottom" : "top")} has {string.Join(" ", v.Hand)}, on the table {string.Join(" ", v.CurrentTrick)}, points {string.Join(":", v.CardPointsTaken)}, declared {string.Join(" / ", v.Declarations.Select(d => string.Join("+", d.Select(c => c.Kind))))} -> {s.ActionId}   {string.Join("  ", e?.Options?.Select(o => $"{o.ActionId[5..]} {o.Value:0.0}") ?? [])}");
    }
}

void Games(string data)
{
    using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "live-cards.json")));
    var labels = doc.RootElement.GetProperty("labels").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
    var found = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "live-opponents.json"))).RootElement.GetProperty("games");
    var all = new List<HandRating>();
    foreach (var f in Directory.GetFiles(Path.Combine(data, "live"), "*.jsonl").Order())
    {
        var name = Path.GetFileNameWithoutExtension(f);
        if (!found.TryGetProperty(name, out var opp)) continue; // the person's own games have an opponent
        var g = LiveRecording.Recognize(File.ReadLines(f), labels);
        var results = new HandRating?[g.Hands.Count];
        Parallel.For(0, g.Hands.Count, parallel, i => results[i] = GameRater.RateHand(g.Hands[i], GameRater.RulesOf(g), (ulong)g.Hands[i].Start.UtcTicks, playSamples, bidSamples));
        var hands = results.OfType<HandRating>().ToList();
        all.AddRange(hands);
        var r = GameRater.Combine(hands, g.Hands.Count);
        if (r is not { Bottom: { } me, Top: { } other }) continue;
        Console.WriteLine($"{name} vs {opp.GetProperty("id").GetString()}  winner {LiveResults.Of(g)?.Winner?.ToString() ?? "?"} hands {r.Hands}/{r.Of} | me {me.Loss:0.00} (play {me.Play:0.00}, bid {me.Bid:0.00}) {me.Level}" +
            $" | opponent {other.Loss:0.00} (play {other.Play:0.00}, bid~ {other.Bid:0.00}) {other.Level} | result/hand {r.Result:+0.0;-0.0}, cards {r.Luck:+0.0;-0.0}");
        foreach (var m in r.Mistakes) Console.WriteLine($"      {(m.Side == Side.Bottom ? "me" : "opponent")}: hand {m.Hand}, {(m.Trick is { } t ? "trick " + t : "bidding")}: {m.Action} instead of {m.Best}, -{m.Loss:0.0}");
    }
    foreach (var (who, side) in new (string, Func<HandRating, SideLoss>)[] { ("me", h => h.Bottom), ("opponents", h => h.Top) })
    {
        var (loss, sd) = Mean(all.Select(h => side(h).Play + side(h).Bid));
        Console.WriteLine($"{who,-9} hands {all.Count}  loss/hand {loss:0.00} ±{2 * sd / Math.Sqrt(all.Count):0.00}");
    }
}

static IReadOnlyList<IReadOnlyList<Card>> Sixes(List<Card> cards) =>
    [.. Enumerable.Range(0, 1 << cards.Count).Where(m => System.Numerics.BitOperations.PopCount((uint)m) == 6)
        .Select(m => (IReadOnlyList<Card>)[.. cards.Where((_, i) => (m >> i & 1) == 1)])];

static (double Mean, double Sd) Mean(IEnumerable<double> xs)
{
    var l = xs.ToList();
    var m = l.Average();
    return (m, Math.Sqrt(l.Sum(x => (x - m) * (x - m)) / Math.Max(1, l.Count - 1)));
}

static IBot Player(string name, ulong seed) => name switch
{
    "expert" => new ExpertBot(seed, 60, 30),
    "human" => new HumanBot(seed, 60, 30),
    _ when name.StartsWith("mix") => new Mixed(new ExpertBot(seed, 60, 30), new RandomBot(seed), int.Parse(name[3..]), seed),
    _ => Bots.Create(name, seed),
};

/// <summary>The strong bot that makes a random move N times in 100: a player of a known in-between strength.</summary>
sealed class Mixed(IBot good, IBot bad, int percent, ulong seed) : IBot
{
    private SplitMix64 _rng = new(SplitMix64.Derive(seed, 3));
    public string Name => "mix" + percent;
    public string ChooseAction(PlayerView view)
    {
        var id = good.ChooseAction(view);
        if (view.LegalActions.First(a => a.Id == id).Type is ActionTypes.Declare or ActionTypes.Show or ActionTypes.Concede) return id;
        if (_rng.NextBelow(100) >= (ulong)percent) return id;
        return bad.ChooseAction(view with { LegalActions = [.. view.LegalActions.Where(a => a.Type is not (ActionTypes.Declare or ActionTypes.Show or ActionTypes.Concede))] });
    }
    public BotDecision Decide(PlayerView view) => new(ChooseAction(view));
}

/// <summary>What one player gave away in one hand.</summary>
sealed class Tally
{
    public double Play, Bid;
    public int Choices, Mistakes;
    public double Loss => Play + Bid;
    public void Add(DecisionVerdict? v)
    {
        if (v is null) return;
        if (v.Kind == ExplanationKinds.Bid) Bid += v.Loss; else Play += v.Loss;
        if (v.Range > 0.5) Choices++;
        if (v.Loss > 1) Mistakes++;
    }
}
