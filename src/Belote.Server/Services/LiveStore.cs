using System.Text.Json;
using Belote.Server.Auth;

namespace Belote.Server.Services;

/// <summary>What one agent sees right now at a card table of another site (the last snapshot of the game frame).</summary>
public sealed class LiveSession(string id, string user)
{
    public string Id { get; } = id;
    public string User { get; } = user;
    public long Rev { get; set; }
    public DateTimeOffset Updated { get; set; }
    public bool Live { get; set; }
    public JsonElement Snapshot { get; set; }
    public string Signature { get; set; } = "";
}

public sealed record LiveInfo(string Id, string User, long Rev, DateTimeOffset Updated, bool Live, int Cards);
public sealed record RecordingInfo(string Game, string User, DateTimeOffset First, DateTimeOffset Last, int Frames);

/// <summary>
/// The real-time mirror of a game played on another site. The agent reads the game frame in ITS Chrome and posts snapshots
/// (cards with a fingerprint of their drawing and position, visible texts). Here: the latest snapshot per user, a log of
/// every changed snapshot (<c>data/live/*.jsonl</c>, the raw material for recognising moves), and the card dictionary
/// (<c>data/live-cards.json</c>): drawings by fingerprint (sent once) and names given to fingerprints by the admin.
/// A face-down card carries no fingerprint: the agent never reports what the page might hide behind a card back.
/// </summary>
public sealed class LiveStore(DataPaths paths, ILogger<LiveStore> log)
{
    private readonly object _lock = new();
    private readonly Dictionary<string, LiveSession> _sessions = [];
    private readonly string _cardsPath = paths.File("live-cards.json");
    private readonly string _logDir = paths.File("live");
    private CardBook? _book;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static readonly TimeSpan LiveFor = TimeSpan.FromSeconds(12);

    private sealed class CardBook
    {
        public Dictionary<string, string> Sprites { get; set; } = [];
        public Dictionary<string, string> Labels { get; set; } = [];
    }

    private CardBook Book()
    {
        if (_book is not null) return _book;
        try { _book = File.Exists(_cardsPath) ? JsonSerializer.Deserialize<CardBook>(File.ReadAllText(_cardsPath), Json) ?? new() : new(); }
        catch (Exception ex)
        {
            log.LogError(ex, "Cannot read {Path}", _cardsPath);
            _book = new();
        }
        return _book;
    }

    private void SaveBook()
    {
        try { File.WriteAllText(_cardsPath, JsonSerializer.Serialize(_book, Json)); }
        catch (Exception ex) { log.LogError(ex, "Cannot write {Path}", _cardsPath); }
    }

    private static string Fingerprints(JsonElement snap) => snap.TryGetProperty("cards", out var c) && c.ValueKind == JsonValueKind.Array
        ? string.Join(",", c.EnumerateArray().Select(x => x.TryGetProperty("fp", out var f) ? f.GetString() : null).Where(f => !string.IsNullOrEmpty(f)).Distinct())
        : "";

    /// <returns>The fingerprints whose drawing the site does not have yet (the agent then sends them).</returns>
    public IReadOnlyList<string> Update(string userId, string userName, JsonElement snapshot, DateTimeOffset now)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(userId, out var s)) _sessions[userId] = s = new LiveSession(userId, userName);
            var sig = snapshot.GetProperty("sig").GetString() ?? "";
            s.Updated = now;
            s.Live = true;
            if (sig != s.Signature)
            {
                s.Signature = sig;
                s.Snapshot = snapshot.Clone();
                s.Rev++;
                Append(userName, now, snapshot);
            }
            var book = Book();
            return Fingerprints(snapshot).Split(',', StringSplitOptions.RemoveEmptyEntries).Where(f => !book.Sprites.ContainsKey(f)).ToList();
        }
    }

    public const int MaxFramesPerGame = 30_000;
    private readonly Dictionary<string, int> _frames = [];

    /// <summary>Every changed snapshot goes to the recording of its game (<c>data/live/&lt;game id&gt;.jsonl</c>, one line per frame).</summary>
    private void Append(string user, DateTimeOffset now, JsonElement snapshot)
    {
        try
        {
            Directory.CreateDirectory(_logDir);
            var game = snapshot.TryGetProperty("game", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString() : null;
            var name = game is { Length: > 0 and <= 14 } && game.All(char.IsAsciiDigit)
                ? game
                : $"nogame-{now:yyyyMMdd}-{new string(user.Where(char.IsAsciiLetterOrDigit).ToArray())}";
            var path = Path.Combine(_logDir, name + ".jsonl");
            if (!_frames.TryGetValue(name, out var n)) n = File.Exists(path) ? File.ReadLines(path).Count() : 0;
            if (n >= MaxFramesPerGame) return;
            _frames[name] = n + 1;
            File.AppendAllText(path, JsonSerializer.Serialize(new { t = now, user, snapshot }, Json) + "\n");
        }
        catch (Exception ex) { log.LogError(ex, "Cannot write the live recording"); }
    }

    private readonly Dictionary<string, (long Length, DateTime Stamp, RecordingInfo Info)> _recCache = [];

    /// <summary>Recordings the person may see (admin: all; others: their own), newest first.</summary>
    public IReadOnlyList<RecordingInfo> Recordings(AuthUser who)
    {
        var list = new List<RecordingInfo>();
        if (!Directory.Exists(_logDir)) return list;
        lock (_lock)
            foreach (var f in new DirectoryInfo(_logDir).GetFiles("*.jsonl"))
            {
                try
                {
                    var key = f.Name;
                    if (!_recCache.TryGetValue(key, out var c) || c.Length != f.Length || c.Stamp != f.LastWriteTimeUtc)
                    {
                        string? first = null, last = null;
                        var count = 0;
                        foreach (var line in File.ReadLines(f.FullName))
                        {
                            if (line.Length == 0) continue;
                            first ??= line;
                            last = line;
                            count++;
                        }
                        if (first is null) continue;
                        using var a = JsonDocument.Parse(first);
                        using var b = JsonDocument.Parse(last!);
                        c = (f.Length, f.LastWriteTimeUtc, new RecordingInfo(Path.GetFileNameWithoutExtension(f.Name),
                            a.RootElement.TryGetProperty("user", out var u) ? u.GetString() ?? "" : "",
                            a.RootElement.GetProperty("t").GetDateTimeOffset(), b.RootElement.GetProperty("t").GetDateTimeOffset(), count));
                        _recCache[key] = c;
                    }
                    if (who.Role == Roles.Admin || c.Info.User == who.Username) list.Add(c.Info);
                }
                catch (Exception ex) { log.LogWarning(ex, "Unreadable recording {File}", f.Name); }
            }
        return list.OrderByDescending(r => r.Last).ToList();
    }

    /// <summary>The recording as <c>{"labels":{...},"frames":[{t,user,snapshot},...]}</c> (raw JSON), or null.</summary>
    public string? RecordingJson(AuthUser who, string game)
    {
        if (game.Length is 0 or > 60 || !game.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-')) return null;
        if (Recordings(who).All(r => r.Game != game)) return null;
        var path = Path.Combine(_logDir, game + ".jsonl");
        lock (_lock)
            return "{\"labels\":" + JsonSerializer.Serialize(Book().Labels, Json) + ",\"frames\":[" +
                   string.Join(",", File.ReadLines(path).Where(l => l.Length > 0)) + "]}";
    }

    /// <summary>The recording turned into hands (deal, bids, tricks; <see cref="Belote.Live.LiveRecognizer"/>), or null when there is none for this person.</summary>
    public Belote.Live.LiveGame? Recognize(AuthUser who, string game)
    {
        if (game.Length is 0 or > 60 || !game.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-')) return null;
        if (Recordings(who).All(r => r.Game != game)) return null;
        var path = Path.Combine(_logDir, game + ".jsonl");
        string[] lines;
        Dictionary<string, string> labels;
        lock (_lock)
        {
            lines = File.ReadAllLines(path);
            labels = new Dictionary<string, string>(Book().Labels);
        }
        return Belote.Live.LiveRecording.Recognize(lines, labels);
    }

    public void End(string userId)
    {
        lock (_lock)
            if (_sessions.TryGetValue(userId, out var s) && s.Live)
            {
                s.Live = false;
                s.Rev++;
            }
    }

    public void AddSprites(Dictionary<string, string> sprites)
    {
        lock (_lock)
        {
            var book = Book();
            foreach (var (fp, svg) in sprites)
                if (fp.Length is > 0 and <= 16 && fp.All(Uri.IsHexDigit) && svg.Length <= 400_000 && svg.StartsWith("<svg") && !book.Sprites.ContainsKey(fp))
                    book.Sprites[fp] = svg;
            SaveBook();
        }
    }

    public string? Sprite(string fp)
    {
        lock (_lock) return Book().Sprites.GetValueOrDefault(fp);
    }

    public IReadOnlyDictionary<string, string> Labels()
    {
        lock (_lock) return new Dictionary<string, string>(Book().Labels);
    }

    public void SetLabel(string fp, string? code)
    {
        lock (_lock)
        {
            var book = Book();
            if (string.IsNullOrEmpty(code)) book.Labels.Remove(fp);
            else book.Labels[fp] = code;
            SaveBook();
        }
    }

    public IReadOnlyList<LiveInfo> List(AuthUser who, DateTimeOffset now)
    {
        lock (_lock)
            return _sessions.Values.Where(s => who.Role == Roles.Admin || s.Id == who.Id)
                .Select(s => new LiveInfo(s.Id, s.User, s.Rev, s.Updated, s.Live && now - s.Updated < LiveFor,
                    s.Snapshot.ValueKind == JsonValueKind.Object && s.Snapshot.TryGetProperty("cards", out var c) ? c.GetArrayLength() : 0))
                .OrderByDescending(i => i.Updated).ToList();
    }

    public (LiveInfo Info, JsonElement Snapshot)? Get(AuthUser who, string id, DateTimeOffset now)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(id, out var s) || (who.Role != Roles.Admin && s.Id != who.Id)) return null;
            return (new LiveInfo(s.Id, s.User, s.Rev, s.Updated, s.Live && now - s.Updated < LiveFor, 0), s.Snapshot);
        }
    }
}
