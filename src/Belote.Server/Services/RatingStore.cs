using System.Text.Json;
using System.Text.Json.Serialization;
using Belote.Live;
using Belote.Server.Auth;

namespace Belote.Server.Services;

/// <summary>The ratings of the recorded games (<c>data/live-ratings.json</c>: recording → its judged hands); worked out by <see cref="RatingService"/>.</summary>
public sealed class RatingStore(DataPaths paths, ILogger<RatingStore> log)
{
    /// <param name="Frames">the length of the recording when it was rated: a grown one is rated again</param>
    private sealed record Entry(int Version, int Frames, int Of, IReadOnlyList<HandRating> Hands);

    private readonly object _lock = new();
    private readonly string _path = paths.File("live-ratings.json");
    private Dictionary<string, Entry>? _games;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    private Dictionary<string, Entry> Games()
    {
        if (_games is not null) return _games;
        try { _games = File.Exists(_path) ? JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(_path), Json) ?? [] : []; }
        catch (Exception ex)
        {
            log.LogError(ex, "Cannot read {Path}", _path);
            _games = [];
        }
        return _games;
    }

    private void Save()
    {
        try { File.WriteAllText(_path, JsonSerializer.Serialize(_games, Json)); }
        catch (Exception ex) { log.LogError(ex, "Cannot write {Path}", _path); }
    }

    /// <summary>The rating, also an outdated one while the new one is being worked out; null = not rated yet.</summary>
    public GameRating? Of(string recording)
    {
        lock (_lock) return Games().GetValueOrDefault(recording) is { } e ? GameRater.Combine(e.Hands, e.Of) : null;
    }

    /// <summary>The judged hands of a rated game, or null.</summary>
    public IReadOnlyList<HandRating>? HandsOf(string recording)
    {
        lock (_lock) return Games().GetValueOrDefault(recording)?.Hands;
    }

    public bool UpToDate(string recording, int frames)
    {
        lock (_lock) return Games().GetValueOrDefault(recording) is { Version: GameRater.Version } e && e.Frames == frames;
    }

    public void Set(string recording, int frames, int of, IReadOnlyList<HandRating> hands)
    {
        lock (_lock)
        {
            Games()[recording] = new Entry(GameRater.Version, frames, of, hands);
            Save();
        }
    }

    /// <summary>The recording is deleted.</summary>
    public void Forget(string recording)
    {
        lock (_lock)
            if (Games().Remove(recording)) Save();
    }
}

/// <summary>
/// Rates the people's own saved games in the background: one at a time on one low-priority thread (the owner's computer overheats under long
/// load), never while a table is on the air (the hints need the processor then). Old games are rated too, the newest first.
/// </summary>
public sealed class RatingService(LiveStore live, RatingStore ratings, ILogger<RatingService> log) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(5);
    private readonly HashSet<string> _failed = [];

    protected override Task ExecuteAsync(CancellationToken stop)
    {
        var done = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            while (!stop.WaitHandle.WaitOne(Every))
            {
                try
                {
                    if (!live.AnyoneOnAir(DateTimeOffset.UtcNow)) RateNext(stop);
                }
                catch (Exception ex) { log.LogError(ex, "Rating of the recorded games failed"); }
            }
            done.SetResult();
        }) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "game rating" };
        thread.Start();
        return done.Task;
    }

    private void RateNext(CancellationToken stop)
    {
        if (live.OwnSaved().FirstOrDefault(r => !_failed.Contains(r.Game) && !ratings.UpToDate(r.Game, r.Frames)) is not { } next) return;
        try
        {
            if (live.Analyzed(next.Game) is not { } game) { _failed.Add(next.Game); return; }
            var rules = GameRater.RulesOf(game);
            var hands = new List<HandRating>();
            foreach (var hand in game.Hands)
            {
                while (live.AnyoneOnAir(DateTimeOffset.UtcNow))
                    if (stop.WaitHandle.WaitOne(Every)) return;
                if (stop.IsCancellationRequested) return;
                if (GameRater.RateHand(hand, rules, (ulong)hand.Start.UtcTicks) is { } r) hands.Add(r);
            }
            // deleted or grown meanwhile: not this one
            if (live.OwnSaved().All(r => r.Game != next.Game || r.Frames != next.Frames)) return;
            ratings.Set(next.Game, next.Frames, game.Hands.Count, hands);
            log.LogInformation("Rated {Game}: {Hands} of {Of} hands", next.Game, hands.Count, game.Hands.Count);
        }
        catch (Exception ex)
        {
            _failed.Add(next.Game); // not again and again
            log.LogError(ex, "Cannot rate {Game}", next.Game);
        }
    }
}
