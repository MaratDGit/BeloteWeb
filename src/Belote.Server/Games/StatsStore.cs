using System.Text.Json;
using System.Text.Json.Serialization;
using Belote.Live;
using Belote.Server.Auth;

namespace Belote.Server.Games;

public sealed record GameRecordSeat(string? Name, string? Kind, string? UserId, string? Bot);

/// <summary>
/// One finished match as the dashboards need it (kept in <c>data/games.jsonl</c>, independent of the database).
/// <see cref="Hints"/>: played with the strong bot's hints (counted apart against the bots: «Сильный бот (с подсказками)»).
/// </summary>
public sealed record GameRecord(string Code, DateTimeOffset FinishedAt, int TargetScore, string Combos, int Hands, int? Winner,
    int[] Scores, string? EndReason, GameRecordSeat[] Seats, bool Hints = false)
{
    // Money of a match on the other site (never stored here): stake, win (0 = lost).
    [JsonIgnore] public decimal? Stake { get; init; }
    [JsonIgnore] public decimal? Win { get; init; }
    /// <summary>Combinations that counted in it: the person's (seat 0) and the opponent's.</summary>
    [JsonIgnore] public (ComboCount Mine, ComboCount Theirs)? Announced { get; init; }
}

public sealed record Tally(int Games, int Wins)
{
    public int Losses => Games - Wins;
}

public sealed record BotStat(string Bot, int Games, int Wins, double AvgScoreDiff);
/// <summary>The matches of one stake (null = not recorded). <see cref="Net"/>: wins minus stakes; null = a win is not known.</summary>
public sealed record StakeStat(decimal? Stake, int Games, int Wins, decimal? Net);
/// <summary>Combinations announced in the matches against one opponent.</summary>
public sealed record ComboStat(string Opponent, int Games, int Hands, ComboCount Mine, ComboCount Theirs);
public sealed record DayStat(string Day, int Games, int Wins);
public sealed record NamedTally(string Name, int Games, int Wins);
public sealed record RecentGame(DateTimeOffset FinishedAt, string Opponent, int[] Scores, bool? Won, int TargetScore, int Hands);

public sealed record Dashboard(
    Tally Total, double AvgHands, int WinStreak, int BestStreak,
    IReadOnlyList<BotStat> ByBot, IReadOnlyList<NamedTally> ByTarget, IReadOnlyList<NamedTally> ByCombos,
    IReadOnlyList<NamedTally> ByOpponent, IReadOnlyList<DayStat> Days, IReadOnlyList<RecentGame> Recent)
{
    /// <summary>Matches of the period left out of everything above: how they ended is not known (recordings of the other site).</summary>
    public int Undecided { get; init; }

    /// <summary>By stake, the smallest first (the other site only).</summary>
    public IReadOnlyList<StakeStat> ByStake { get; init; } = [];

    /// <summary>Combinations that counted, by opponent, the most played first (the other site only).</summary>
    public IReadOnlyList<ComboStat> Announced { get; init; } = [];
}

public sealed class StatsStore(DataPaths paths, ILogger<StatsStore> log)
{
    private readonly string _path = paths.File("games.jsonl");
    private readonly object _lock = new();
    private List<GameRecord>? _all;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private List<GameRecord> All()
    {
        if (_all is not null) return _all;
        _all = [];
        try
        {
            if (File.Exists(_path))
                foreach (var line in File.ReadLines(_path).Where(l => l.Length > 0))
                    if (JsonSerializer.Deserialize<GameRecord>(line, Json) is { } r) _all.Add(r);
        }
        catch (Exception ex) { log.LogError(ex, "Cannot read {Path}", _path); }
        return _all;
    }

    public void Add(GameRecord r)
    {
        lock (_lock)
        {
            All().Add(r);
            try { File.AppendAllText(_path, JsonSerializer.Serialize(r, Json) + "\n"); }
            catch (Exception ex) { log.LogError(ex, "Cannot write {Path}", _path); }
        }
    }

    /// <summary>Removes the record of a deleted match (by its code) from memory and from the file.</summary>
    public void Remove(string code)
    {
        lock (_lock)
        {
            if (All().RemoveAll(g => g.Code == code) == 0) return;
            try { File.WriteAllLines(_path, All().Select(r => JsonSerializer.Serialize(r, Json))); }
            catch (Exception ex) { log.LogError(ex, "Cannot write {Path}", _path); }
        }
    }

    public IReadOnlyList<GameRecord> OfUser(string userId)
    {
        lock (_lock) return [.. All().Where(g => g.Seats.Any(s => s.UserId == userId)).OrderByDescending(g => g.FinishedAt)];
    }

    /// <summary>
    /// Matches stored before accounts existed (the database) join the statistics: a human seat belongs to the account of
    /// the same name, any other human name to the admin (the owner played under free names). Matches already recorded
    /// here (same code) are skipped. Memory only: the database stays the source.
    /// </summary>
    public async Task ImportLegacyAsync(IGameStore store, UserStore users)
    {
        try
        {
            var list = await store.ListAsync(5000);
            var added = 0;
            lock (_lock)
            {
                var known = All().Select(g => g.Code).ToHashSet();
                foreach (var g in list.OrderBy(x => x.FinishedAt))
                {
                    if (g.Seats.Count < 2 || known.Contains(g.Code)) continue;
                    GameRecordSeat Seat(FinishedSeat s)
                    {
                        if (s.Kind == SeatKinds.Bot)
                        {
                            var m = System.Text.RegularExpressions.Regex.Match(s.Name ?? "", @"\((.+)\)");
                            return new GameRecordSeat(s.Name, s.Kind, null, m.Success ? m.Groups[1].Value : null);
                        }
                        return new GameRecordSeat(s.Name, s.Kind, s.Kind == SeatKinds.Human ? users.IdByName(s.Name) ?? UserStore.AdminId : null, null);
                    }
                    All().Add(new GameRecord(g.Code, g.FinishedAt, g.TargetScore, "?", g.Hands, g.Winner, g.Scores, g.EndReason,
                        [Seat(g.Seats[0]), Seat(g.Seats[1])], g.Hints));
                    added++;
                }
                _all = [.. All().OrderBy(x => x.FinishedAt)];
            }
            log.LogInformation("Statistics: {Count} stored matches imported from the database", added);
        }
        catch (Exception ex) { log.LogError(ex, "Could not import stored matches"); }
    }

    public static string ComboLabel(string c) => c switch
    {
        "?" => "раньше (не записано)",
        "none" => "без комбинаций",
        "noHundred" => "без 100 и 4 карт",
        "noFours" => "без 4 карт",
        _ => "все комбинации",
    };

    /// <summary>The dashboard of one user, optionally only for matches finished in [from, to] (local dates, inclusive).</summary>
    public Dashboard Build(string userId, DateTime? from = null, DateTime? to = null, bool botsOnly = false) =>
        Build(OfUser(userId), userId, from, to, botsOnly);

    /// <summary>The dashboard over the person's matches on the other site: only those whose result is known count.</summary>
    public static Dashboard BuildOther(IReadOnlyList<GameRecord> matches, string userId, DateTime? from, DateTime? to) =>
        Build([.. matches.Where(g => g.Winner is not null).OrderByDescending(g => g.FinishedAt)], userId, from, to, false, maxOpponents: 100) with
        {
            Undecided = matches.Count(g => g.Winner is null && InPeriod(g, from, to)),
            Announced = [.. matches.Where(g => g.Winner is not null && InPeriod(g, from, to) && g.Announced is not null)
                .OrderByDescending(g => g.FinishedAt).GroupBy(g => g.Seats[1].Name ?? "?")
                .Select(o => new ComboStat(o.Key, o.Count(), o.Sum(g => g.Hands),
                    o.Select(g => g.Announced!.Value.Mine).Aggregate((a, b) => a + b), o.Select(g => g.Announced!.Value.Theirs).Aggregate((a, b) => a + b)))
                .OrderByDescending(o => o.Games)],
            ByStake = [.. matches.Where(g => g.Winner is not null && InPeriod(g, from, to)).GroupBy(g => g.Stake)
                .OrderBy(s => s.Key ?? decimal.MaxValue)
                .Select(s =>
                {
                    var known = s.Key is not null && s.All(g => g.Win is not null);
                    return new StakeStat(s.Key, s.Count(), s.Count(g => g.Winner == 0),
                        known ? s.Sum(g => g.Win - g.Stake) : null);
                })],
        };

    private static bool InPeriod(GameRecord g, DateTime? from, DateTime? to)
    {
        var d = g.FinishedAt.ToLocalTime().Date;
        return (from is null || d >= from.Value.Date) && (to is null || d <= to.Value.Date);
    }

    private static Dashboard Build(IReadOnlyList<GameRecord> all, string userId, DateTime? from, DateTime? to, bool botsOnly, int maxOpponents = 8)
    {
        IReadOnlyList<GameRecord> games = [.. all.Where(g =>
        {
            if (botsOnly && !g.Seats.Any(s => s.Kind == SeatKinds.Bot)) return false;
            return InPeriod(g, from, to);
        })]; // newest first
        int Me(GameRecord g) => g.Seats[0].UserId == userId ? 0 : 1;
        bool? Won(GameRecord g) => g.Winner is { } w ? w == Me(g) : null;

        var total = new Tally(games.Count, games.Count(g => Won(g) == true));
        // Streaks over finished games, oldest to newest.
        int run = 0, best = 0;
        foreach (var g in games.AsEnumerable().Reverse())
        {
            run = Won(g) == true ? run + 1 : 0;
            best = Math.Max(best, run);
        }
        var current = 0;
        foreach (var g in games)
        {
            if (Won(g) != true) break;
            current++;
        }

        // Every bot of the site is listed (empty when not played), the most played first.
        var botGames = games.Where(g => g.Seats[1 - Me(g)].Kind == SeatKinds.Bot).ToLookup(g => (g.Seats[1 - Me(g)].Bot ?? "bot") + (g.Hints ? "+hints" : ""));
        var byBot = Belote.Engine.Bots.Names.Union(botGames.Select(grp => grp.Key))
            .Select(bot =>
            {
                var list = botGames[bot].ToList();
                return new BotStat(bot, list.Count, list.Count(g => Won(g) == true),
                    list.Count == 0 ? 0 : Math.Round(list.Average(g => g.Scores[Me(g)] - g.Scores[1 - Me(g)]), 1));
            })
            .OrderByDescending(b => b.Games).ToList(); // stable: unplayed bots keep the site's order

        NamedTally[] Group(Func<GameRecord, string> key) => [.. games.GroupBy(key)
            .Select(grp => new NamedTally(grp.Key, grp.Count(), grp.Count(g => Won(g) == true))).OrderByDescending(t => t.Games)];

        var humans = games.Where(g => g.Seats[1 - Me(g)].Kind != SeatKinds.Bot)
            .GroupBy(g => g.Seats[1 - Me(g)].Name ?? "игрок")
            .Select(grp => new NamedTally(grp.Key, grp.Count(), grp.Count(g => Won(g) == true))).OrderByDescending(t => t.Games).Take(maxOpponents).ToList();

        // Chart days: the chosen period, without a start from the first game (at least the last 14 days); at most the last
        // 31 days of it (the client says so when games fall outside the chart).
        var last = (to ?? DateTime.Now).Date;
        var first = from is { } f ? f.Date : last.AddDays(-13);
        if (from is null && games.Count > 0 && games[^1].FinishedAt.ToLocalTime().Date < first) first = games[^1].FinishedAt.ToLocalTime().Date;
        if (first > last) first = last;
        if ((last - first).TotalDays > 30) first = last.AddDays(-30);
        var days = Enumerable.Range(0, (int)(last - first).TotalDays + 1).Select(i => first.AddDays(i)).Select(d =>
        {
            var day = games.Where(g => g.FinishedAt.ToLocalTime().Date == d).ToList();
            return new DayStat(d.ToString("yyyy-MM-dd"), day.Count, day.Count(g => Won(g) == true));
        }).ToList();

        var recent = games.Take(30).Select(g =>
        {
            var opp = g.Seats[1 - Me(g)];
            var name = opp.Kind == SeatKinds.Bot ? $"Бот ({opp.Bot})" : opp.Name ?? "игрок";
            return new RecentGame(g.FinishedAt, name, [g.Scores[Me(g)], g.Scores[1 - Me(g)]], Won(g), g.TargetScore, g.Hands);
        }).ToList();

        return new Dashboard(total, games.Count == 0 ? 0 : Math.Round(games.Average(g => (double)g.Hands), 1), current, best, byBot,
            ByTarget(), Group(g => ComboLabel(g.Combos)), humans, days, recent);

        // The targets the site offers are always listed (empty when not played), smallest first; any other after them.
        NamedTally[] ByTarget() => [.. new[] { 51, 101, 201 }.Union(games.Select(g => g.TargetScore)).Order()
            .Select(t => new NamedTally($"до {t}", games.Count(g => g.TargetScore == t), games.Count(g => g.TargetScore == t && Won(g) == true)))];
    }
}
