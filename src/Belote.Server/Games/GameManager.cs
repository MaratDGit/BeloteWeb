using System.Collections.Concurrent;
using System.Security.Cryptography;
using Belote.Engine;

namespace Belote.Server.Games;

/// <summary>In-memory registry of sessions (lost on restart; persistence is on the roadmap, see AGENTS.md).</summary>
public sealed class GameManager(TimeProvider time, ILogger<GameManager> log)
{
    private readonly ConcurrentDictionary<string, GameSession> _sessions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Delay before a built-in bot moves, so a human can follow the game.</summary>
    public TimeSpan BotDelay { get; set; } = TimeSpan.FromMilliseconds(700);

    public IEnumerable<GameSession> All => _sessions.Values;

    public GameSession? Get(string id) => _sessions.TryGetValue(id, out var s) ? s : null;

    public GameSession Create(RuleSet? rules, ulong? seed)
    {
        var id = NewId();
        var actualSeed = seed ?? BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));
        var session = new GameSession(id, BeloteGame.NewMatch(actualSeed, rules), time);
        session.Changed += DriveBots;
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
            var done = s.FinishedAt is { } f && now - f > TimeSpan.FromHours(1);
            if (idle || done) _sessions.TryRemove(s.Id, out _);
        }
    }

    /// <summary>When a bot seat must act, it answers after <see cref="BotDelay"/> from its own observation.</summary>
    private void DriveBots(GameSession session)
    {
        if (session.Status != SessionStatus.Playing) return;
        var toAct = session.State.ToAct;
        if (toAct is null) return;
        var seat = session.Seats[toAct.Value];
        if (seat.Bot is null) return;
        var version = session.State.Version;
        _ = Task.Run(async () =>
        {
            await Task.Delay(BotDelay, time);
            if (session.State.Version != version) return;
            try
            {
                var obs = session.Observe(seat);
                if (obs.View.LegalActions.Count == 0) return;
                var id = seat.Bot.ChooseAction(obs.View);
                var r = session.Submit(seat, id, version);
                if (!r.Ok) log.LogWarning("Bot {Bot} in {Game}: {Error}", seat.Bot.Name, session.Id, r.Error);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Bot failed in game {Game}", session.Id);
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
