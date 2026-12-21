using System.Collections.Concurrent;
using System.Security.Cryptography;
using Belote.Engine;

namespace Belote.Server.Games;

/// <summary>In-memory registry of sessions (lost on restart; persistence is on the roadmap, see AGENTS.md).</summary>
public sealed class GameManager(TimeProvider time, ILogger<GameManager> log, IConfiguration? config = null, IGameStore? store = null)
{
    /// <summary>
    /// Accept a seed chosen by the client (<c>Games:AllowClientSeed</c>, off by default). The deal follows from the seed
    /// alone and the engine is open, so a chosen seed means knowing every card: only for tests and debugging.
    /// </summary>
    public bool AllowClientSeed { get; init; } = config?.GetValue<bool>("Games:AllowClientSeed") ?? false;

    /// <summary>A fresh unpredictable seed (match deals, built-in bots).</summary>
    public static ulong NewSeed() => BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));

    private readonly ConcurrentDictionary<string, GameSession> _sessions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Delay before a built-in bot moves, so a human can follow the game.</summary>
    public TimeSpan BotDelay { get; set; } = TimeSpan.FromMilliseconds(900);

    public IEnumerable<GameSession> All => _sessions.Values;

    public GameSession? Get(string id) => _sessions.TryGetValue(id, out var s) ? s : null;

    public GameSession Create(RuleSet? rules, ulong? seed, IBot? hintBot = null)
    {
        var id = NewId();
        if (seed is not null && !AllowClientSeed)
        {
            log.LogInformation("Client seed ignored (Games:AllowClientSeed is off)");
            seed = null;
        }
        var actualSeed = seed ?? NewSeed();
        var session = new GameSession(id, BeloteGame.NewMatch(actualSeed, rules), time) { Hints = hintBot is not null, HintBot = hintBot };
        session.Changed += DriveBots;
        session.Changed += SaveWhenFinished;
        _sessions[id] = session;
        log.LogInformation("Game {Id} created (seed {Seed})", id, actualSeed);
        return session;
    }

    public void Tick()
    {
        var now = time.GetUtcNow();
        foreach (var s in _sessions.Values)
        {
            s.Tick();
            var idle = s.Status == SessionStatus.Waiting && now - s.CreatedAt > TimeSpan.FromHours(2);
            var done = s.FinishedAt is { } f && now - f > TimeSpan.FromHours(6); // the review window needs the finished match for a while
            if (idle || done)
            {
                _sessions.TryRemove(s.Id, out _);
                _saved.TryRemove(s.Id, out _);
            }
        }
    }

    private readonly ConcurrentDictionary<string, byte> _saved = new();

    /// <summary>Raised once when a match ends (statistics, Telegram).</summary>
    public event Action<GameRecord>? GameFinished;

    /// <summary>A finished match goes to the store once (a database, when one is configured).</summary>
    private void SaveWhenFinished(GameSession session)
    {
        if (session.Status != SessionStatus.Finished) return;
        if (!_saved.TryAdd(session.Id, 0)) return;
        if (session.Record() is { } record) GameFinished?.Invoke(record);
        if (store is null) return;
        log.LogInformation("Game {Id} finished, saving with {Store}", session.Id, store.GetType().Name);
        if (session.Snapshot() is { } game) _ = store.SaveAsync(game);
    }

    /// <summary>When a bot seat must act, it answers after <see cref="BotDelay"/> from its own observation.</summary>
    private void DriveBots(GameSession session)
    {
        if (session.Status != SessionStatus.Playing) return;
        DriveHint(session);
        var toAct = session.State.ToAct;
        if (toAct is null) return;
        var seat = session.Seats[toAct.Value];
        if (seat.Bot is null) return;
        var version = session.State.Version;
        // Changed fires for joins / connections too: think only once per position.
        if (!seat.TryScheduleBot(version)) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(BotDelay, time);
            if (session.State.Version != version) return;
            try
            {
                var obs = session.Observe(seat);
                if (obs.View.LegalActions.Count == 0) return;
                var decision = seat.Bot.Decide(obs.View);
                var r = session.Submit(seat, decision.ActionId, version, decision.Explanation);
                if (!r.Ok) log.LogWarning("Bot {Bot} in {Game}: {Error}", seat.Bot.Name, session.Id, r.Error);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Bot failed in game {Game}", session.Id);
            }
        });
    }

    /// <summary>A person to act in a match with hints: the strong bot works out its move for them from their own view, at once.</summary>
    private void DriveHint(GameSession session)
    {
        if (session.TryScheduleHint() is not { } seat) return;
        var version = session.State.Version;
        _ = Task.Run(() =>
        {
            try
            {
                var view = session.Observe(seat).View;
                if (view.LegalActions.Count == 0 || view.Version != version) return;
                var decision = session.HintBot!.Decide(view);
                var declares = decision.ActionId.StartsWith(ActionTypes.Declare + ":", StringComparison.Ordinal)
                    ? Bots.BestDeclareSet(view).Select(a => a.Combination!).ToList()
                    : null;
                session.SetHint(seat.Index, version, decision, declares is { Count: > 0 } ? declares : null);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Hint failed in game {Game}", session.Id);
            }
        });
    }

    private string NewId()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        while (true)
        {
            var id = string.Create(6, 0, (span, _) =>
            {
                for (var i = 0; i < span.Length; i++) span[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
            });
            if (!_sessions.ContainsKey(id)) return id;
        }
    }
}

/// <summary>Checks clocks and reconnect windows once a second.</summary>
public sealed class GameClockService(GameManager games) : BackgroundService 
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            games.Tick();
    }
}
