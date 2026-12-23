using System.Text.Json;
using Belote.Live;
using Belote.Server.Auth;

namespace Belote.Server.Services;

/// <summary>
/// The opponents' IDs of the recorded games (<c>data/live-opponents.json</c>: recording → ID, and what was learned about each
/// person's own ID). Finding them is <see cref="OpponentTracker"/>'s work, one per person.
/// </summary>
public sealed class OpponentStore(DataPaths paths, ILogger<OpponentStore> log)
{
    private sealed class Book
    {
        public Dictionary<string, FoundOpponent> Games { get; set; } = [];
        /// <summary>The players of the games watched as a guest, by recording (<see cref="WatchTracker"/>).</summary>
        public Dictionary<string, WatchedPlayers> Watched { get; set; } = [];
        public Dictionary<string, Dictionary<string, int>> Own { get; set; } = [];
        /// <summary>Own IDs the people typed in, by user.</summary>
        public Dictionary<string, string> OwnIds { get; set; } = [];
    }

    private readonly object _lock = new();
    private readonly string _path = paths.File("live-opponents.json");
    private readonly Dictionary<string, OpponentTracker> _trackers = [];
    private readonly Dictionary<string, WatchTracker> _watching = [];
    private Book? _book;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private Book Data()
    {
        if (_book is not null) return _book;
        try { _book = File.Exists(_path) ? JsonSerializer.Deserialize<Book>(File.ReadAllText(_path), Json) ?? new() : new(); }
        catch (Exception ex)
        {
            log.LogError(ex, "Cannot read {Path}", _path);
            _book = new();
        }
        return _book;
    }

    private void Save()
    {
        try { File.WriteAllText(_path, JsonSerializer.Serialize(_book, Json)); }
        catch (Exception ex) { log.LogError(ex, "Cannot write {Path}", _path); }
    }

    private OpponentTracker Tracker(string userId)
    {
        if (!_trackers.TryGetValue(userId, out var t)) _trackers[userId] = t = new OpponentTracker(Data().Own.GetValueOrDefault(userId)) { OwnId = Data().OwnIds.GetValueOrDefault(userId) };
        return t;
    }

    private WatchTracker Watching(string userId)
    {
        if (!_watching.TryGetValue(userId, out var t)) _watching[userId] = t = new WatchTracker();
        return t;
    }

    /// <summary>The players of a watched game, or null (not found, or not a watched one).</summary>
    public WatchedPlayers? PlayersOf(string recording)
    {
        lock (_lock) return Data().Watched.GetValueOrDefault(recording);
    }

    /// <summary>A recording of a game the person watches as a guest began; the score as its first frame shows it.</summary>
    public void WatchingStarted(string userId, string recording, int? bottom, int? top, DateTimeOffset now)
    {
        lock (_lock)
        {
            Tracker(userId).GameEnded();
            if (Watching(userId).TableOpened(recording, bottom, top, now) is { } found) SetWatched(recording, found);
        }
    }

    private void SetWatched(string recording, WatchedPlayers players)
    {
        // opened again: the same game has the same players
        if (!Data().Watched.TryAdd(recording, players)) return;
        Save();
        log.LogInformation("Players of the watched game {Recording} found", recording);
    }

    /// <summary>The person's own ID on the other site: typed in, else learned, else null.</summary>
    public string? OwnId(string userId)
    {
        lock (_lock) return Data().OwnIds.GetValueOrDefault(userId) ?? Tracker(userId).Me;
    }

    /// <summary>Sets the own ID (empty = learn it again); false when it is no ID.</summary>
    public bool SetOwnId(string userId, string? id)
    {
        id = id?.Trim();
        if (id is { Length: > 0 } && (id.Length > 20 || !OpponentTracker.IsId(id))) return false;
        lock (_lock)
        {
            if (string.IsNullOrEmpty(id)) Data().OwnIds.Remove(userId);
            else Data().OwnIds[userId] = OpponentTracker.Key(id);
            Tracker(userId).OwnId = Data().OwnIds.GetValueOrDefault(userId);
            Save();
            return true;
        }
    }

    public string? Of(string recording)
    {
        lock (_lock) return Data().Games.GetValueOrDefault(recording)?.Id;
    }

    /// <summary>Everything known about the opponent and the money of a recorded game.</summary>
    public FoundOpponent? Find(string recording)
    {
        lock (_lock) return Data().Games.GetValueOrDefault(recording);
    }

    /// <summary>Another recording began; <paramref name="own"/>: the person plays it (not watched, not a replay).</summary>
    public void RecordingStarted(string userId, string recording, bool own, DateTimeOffset now)
    {
        lock (_lock)
        {
            Watching(userId).OtherTable();
            var t = Tracker(userId);
            if (!own)
            {
                t.GameEnded();
                return;
            }
            var known = Data().Games.GetValueOrDefault(recording);
            if (t.GameStarted(recording, now, known) is { } found && found != known) Set(recording, found);
        }
    }

    public void Hall(string userId, HallTable hall, DateTimeOffset now)
    {
        lock (_lock)
        {
            var t = Tracker(userId);
            var votes = t.Votes.Values.Sum();
            var found = t.Hall(hall, now);
            if (t.Votes.Values.Sum() != votes)
            {
                Data().Own[userId] = new(t.Votes);
                Save();
            }
            if (found is { } f) Set(f.Game, f.Opponent);
            if (Watching(userId).Pressed(hall.Watched, now) is { } w) SetWatched(w.Game, w.Players);
            foreach (var (game, opponent) in OpponentTracker.FromHistory(hall, g => File.Exists(Path.Combine(paths.File("live"), g + ".jsonl")), Data().Games.GetValueOrDefault))
                Set(game, opponent);
        }
    }

    /// <summary>The recording is deleted.</summary>
    public void Forget(string recording)
    {
        lock (_lock)
            if (Data().Games.Remove(recording) | Data().Watched.Remove(recording)) Save();
    }

    private void Set(string recording, FoundOpponent found)
    {
        Data().Games[recording] = found;
        Save();
        log.LogInformation("Opponent of {Recording} found ({How})", recording, found.How);
    }
}
