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
    /// <summary>When the latest snapshot was read by the agent (the recording's times never go back).</summary>
    public DateTimeOffset Seen { get; set; }
    /// <summary>The latest snapshot waited at the agent and newer ones follow: recorded, but not the table as it is now.</summary>
    public bool CatchingUp { get; set; }
    /// <summary>The recording the latest snapshot went to (<c>data/live/&lt;name&gt;.jsonl</c>): the game being played now.</summary>
    public string? Recording { get; set; }
    /// <summary>
    /// The game on the air is finished: saved with the button, or the agent left the table. Until then it is not listed among the
    /// games («Партии»). More frames of the same game still go to the same recording (one game = one file: no duplicates).
    /// </summary>
    public bool Saved { get; set; }
    /// <summary>A game the person chose not to keep: its frames are not recorded until another game appears.</summary>
    public string? Discarded { get; set; }
    /// <summary>Why the game was saved: "button", "surrender" (a player surrendered / the time ran out), "left" (no frames for a while).</summary>
    public string? SavedHow { get; set; }

    /// <summary>"live" = the game on the air is being recorded, "saved" = it is among the games, null = no game.</summary>
    public string? RecordingState => Recording is null ? null : Saved ? "saved" : "live";
}

public sealed record LiveInfo(string Id, string User, long Rev, DateTimeOffset Updated, bool Live, int Cards, string? Recording, string? RecordingState, string? SavedHow, string? Opponent = null, Belote.Live.WatchedPlayers? Players = null);
/// <summary>One thing the recognition could not handle (see <see cref="Belote.Live.LiveIssue"/>); Kind = Problem | UnknownText | UnnamedCard | TrumpUnknown.</summary>
public sealed record IssueEntry(string Kind, int? Hand, string Text, string Key, DateTimeOffset Time);

/// <summary>What was not recognised in one recording, as of its last check.</summary>
public sealed record GameIssues(string Game, string User, DateTimeOffset Checked, int Hands, IReadOnlyList<IssueEntry> Issues);

/// <summary><see cref="Own"/>: begins as a game the person plays (<see cref="LiveStore.OwnGame"/>).</summary>
public sealed record RecordingInfo(string Game, string User, DateTimeOffset First, DateTimeOffset Last, int Frames, bool Own);

/// <summary>A row of the «Партии» list: the recording and what the recognition says about it (<see cref="Belote.Live.LiveGame.Complete"/>). <c>Own</c>: a game the asking person played.</summary>
public sealed record RecordingRow(string Game, string User, DateTimeOffset First, DateTimeOffset Last, int Frames, bool Complete, int Hands, bool Own, string? Opponent = null, Belote.Live.WatchedPlayers? Players = null, Belote.Live.GameRating? Rating = null);

/// <summary>
/// The real-time mirror of a game played on another site. The agent reads the game frame in ITS Chrome and posts snapshots
/// (cards with a fingerprint of their drawing and position, visible texts). Here: the latest snapshot per user, a log of
/// every changed snapshot (<c>data/live/*.jsonl</c>, the raw material for recognising moves), and the card dictionary
/// (<c>data/live-cards.json</c>): drawings by fingerprint (sent once) and names given to fingerprints by the admin.
/// A face-down card carries no fingerprint: the agent never reports what the page might hide behind a card back.
/// </summary>
public sealed class LiveStore(DataPaths paths, OpponentStore opponents, RatingStore ratings, ILogger<LiveStore> log)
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

    /// <summary>The drawings of the snapshot: the cards' and the pictures' that are not cards (<c>marks</c>, agent 0.5.4+: to learn the trump's sign).</summary>
    private static string Fingerprints(JsonElement snap) =>
        string.Join(",", new[] { "cards", "marks" }
            .Where(k => snap.TryGetProperty(k, out var c) && c.ValueKind == JsonValueKind.Array)
            .SelectMany(k => snap.GetProperty(k).EnumerateArray())
            .Select(x => x.TryGetProperty("fp", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null)
            .Where(f => !string.IsNullOrEmpty(f)).Distinct());

    /// <param name="age">how long ago the agent read the table</param>
    /// <param name="late">the table has changed since (it waited at the agent while the site was away): only for the recording</param>
    /// <returns>The fingerprints whose drawing the site does not have yet (the agent then sends them).</returns>
    public IReadOnlyList<string> Update(string userId, string userName, JsonElement snapshot, DateTimeOffset now, TimeSpan age = default, bool late = false)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(userId, out var s)) _sessions[userId] = s = new LiveSession(userId, userName);
            var sig = snapshot.GetProperty("sig").GetString() ?? "";
            s.Updated = now;
            s.Live = true;
            s.CatchingUp = late;
            var seen = now - age;
            if (seen < s.Seen) seen = s.Seen;
            s.Seen = seen;
            string? finished = null;
            if (sig != s.Signature)
            {
                s.Signature = sig;
                s.Snapshot = snapshot.Clone();
                s.Rev++;
                var name = RecordingName(userName, seen, snapshot);
                if (s.Discarded is not null && s.Discarded != name) s.Discarded = null;
                if (Replay(snapshot) && RecordedAsPlayed(name))
                {
                    // The person watches the replay of a game recorded while it was played: shown, but its recording stays as it is.
                    finished = s.Saved ? null : s.Recording;
                    s.Recording = null;
                    s.Saved = false;
                    s.SavedHow = null;
                    opponents.RecordingStarted(userId, name, own: false, seen);
                }
                else if (s.Discarded != name)
                {
                    if (name != s.Recording)
                    {
                        // another game: the previous one is finished by itself
                        finished = s.Saved ? null : s.Recording;
                        s.Recording = name;
                        s.Saved = false;
                        s.SavedHow = null;
                        // by the time it came, as the hall page's news (seen is the time it was read)
                        if (Guest(snapshot)) opponents.WatchingStarted(userId, name, Score(snapshot, "bottom"), Score(snapshot, "top"), now);
                        else opponents.RecordingStarted(userId, name, OwnGame(snapshot), seen);
                    }
                    Append(name, userName, seen, snapshot);
                    // a player surrendered (or the time ran out): the match is over, so it is saved at once
                    if (!s.Saved && MatchOver(snapshot))
                    {
                        s.Saved = true;
                        s.SavedHow = "surrender";
                        finished ??= name;
                    }
                }
            }
            var book = Book();
            var need = Fingerprints(snapshot).Split(',', StringSplitOptions.RemoveEmptyEntries).Where(f => !book.Sprites.ContainsKey(f)).ToList();
            if (finished is not null) _ = Task.Run(() => Analyze(finished));
            ExpireLocked(now);
            return need;
        }
    }

    /// <summary>The person plays this game now: not watched as a guest, not a history replay (which has a step counter).</summary>
    public static bool OwnGame(JsonElement snapshot) =>
        !Guest(snapshot) &&
        snapshot.TryGetProperty("texts", out var texts) && texts.ValueKind == JsonValueKind.Array && !Replay(snapshot);

    /// <summary>The person only watches this table.</summary>
    private static bool Guest(JsonElement snapshot) => snapshot.TryGetProperty("guest", out var g) && g.ValueKind == JsonValueKind.True;

    /// <summary>The match score of a side («bottom» / «top») on the score bar; null = not shown.</summary>
    private static int? Score(JsonElement snapshot, string side) =>
        snapshot.TryGetProperty("score", out var s) && s.ValueKind == JsonValueKind.Object && s.TryGetProperty(side, out var x) && x.ValueKind == JsonValueKind.Object &&
        x.TryGetProperty("n", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var v) ? v : null;

    /// <summary>A replay from the site's history: it has a step counter.</summary>
    private static bool Replay(JsonElement snapshot) =>
        snapshot.TryGetProperty("texts", out var texts) && texts.ValueKind == JsonValueKind.Array &&
        texts.EnumerateArray().Any(t => t.TryGetProperty("cls", out var c) && c.GetString() == "step-count");

    /// <summary>There is a recording of this game that begins as a game the person plays.</summary>
    private bool RecordedAsPlayed(string name)
    {
        var path = Path.Combine(_logDir, name + ".jsonl");
        try
        {
            if (!File.Exists(path) || File.ReadLines(path).FirstOrDefault(l => l.Length > 0) is not { } first) return false;
            using var doc = JsonDocument.Parse(first);
            return doc.RootElement.TryGetProperty("snapshot", out var snap) && snap.ValueKind == JsonValueKind.Object && OwnGame(snap);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            log.LogWarning(ex, "Unreadable recording {Name}", name);
            return false;
        }
    }

    /// <summary>The page shows the bubble of a surrender or of the match time running out: the match is over.</summary>
    public static bool MatchOver(JsonElement snapshot) =>
        snapshot.TryGetProperty("texts", out var texts) && texts.ValueKind == JsonValueKind.Array &&
        texts.EnumerateArray().Any(t => t.TryGetProperty("s", out var s) && s.GetString()?.Trim() is { } x &&
                                        (x == Belote.Live.LiveRecognizer.Surrender || x == Belote.Live.LiveRecognizer.TimeOver));

    /// <summary>How long a game stays on the air without frames before it is saved by itself (the agent left the table or stopped).</summary>
    public static readonly TimeSpan FinishAfter = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Under <see cref="_lock"/>: games whose agent sent nothing for <see cref="FinishAfter"/> are saved by themselves. Not at once
    /// when the agent reports the table closed: it also does so for a moment when the page redraws, and the game then goes on.
    /// </summary>
    private void ExpireLocked(DateTimeOffset now)
    {
        foreach (var s in _sessions.Values)
            if (s.Recording is { } name && !s.Saved && now - s.Updated > FinishAfter)
            {
                s.Saved = true;
                s.SavedHow = "left";
                s.Live = false;
                s.Rev++;
                _ = Task.Run(() => Analyze(name));
            }
    }

    /// <summary>
    /// Finishes the game on the air of this session: <paramref name="save"/> = it goes to the games («Партии», once: the same file
    /// whatever happens later); otherwise its recording is moved to <c>data/live/discarded</c> (kept, not listed) and the rest of
    /// that game is not recorded. Returns the session's new state, or an error text (Russian).
    /// </summary>
    public (LiveInfo? Info, string? Error) Finish(AuthUser who, string id, bool save, DateTimeOffset now)
    {
        string? check = null;
        LiveInfo info;
        lock (_lock)
        {
            if (!_sessions.TryGetValue(id, out var s) || (who.Role != Roles.Admin && s.Id != who.Id)) return (null, "Нет такого эфира.");
            if (s.Recording is not { } name) return (null, "Сейчас нет партии в эфире.");
            if (save)
            {
                if (!s.Saved)
                {
                    s.Saved = true;
                    s.SavedHow = "button";
                    s.Rev++;
                    check = name;
                }
            }
            else
            {
                if (s.Saved) return (null, "Эта партия уже сохранена в «Партиях».");
                if (!TryDropRecording(name)) return (null, "Не удалось убрать запись.");
                s.Discarded = name;
                s.Recording = null;
                s.Saved = false;
                s.Rev++;
            }
            info = Info(s, now);
        }
        if (check is not null) Analyze(check);
        return (info, null);
    }

    /// <summary>
    /// Takes a recording out of the games: the file is moved to <c>discarded/</c> (not erased), the caches forget it and its
    /// entry in the journal of what was not recognised goes with it. Under <see cref="_lock"/>.
    /// </summary>
    private bool TryDropRecording(string name)
    {
        try
        {
            var from = Path.Combine(_logDir, name + ".jsonl");
            if (File.Exists(from))
            {
                var dir = Path.Combine(_logDir, "discarded");
                Directory.CreateDirectory(dir);
                var to = Path.Combine(dir, name + ".jsonl");
                for (var k = 2; File.Exists(to); k++) to = Path.Combine(dir, $"{name}-{k}.jsonl");
                File.Move(from, to);
            }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Cannot move the recording {Name} away", name);
            return false;
        }
        opponents.Forget(name);
        ratings.Forget(name);
        _frames.Remove(name);
        _recognized.Remove(name);
        _recCache.Remove(name + ".jsonl");
        if (IssueBook().Remove(name)) SaveIssues();
        return true;
    }

    /// <summary>
    /// Deletes a recording from «Партии» together with the unrecognised items filed for it. The person's own recordings only
    /// (admin: any); a game still on the air is not deleted here (it is finished with <see cref="Finish"/>).
    /// Returns an error text (Russian) or null.
    /// </summary>
    public string? DeleteRecording(AuthUser who, string game)
    {
        if (!ValidName(game)) return "Записи нет.";
        lock (_lock)
        {
            if (OnAir().Contains(game)) return "Эта партия сейчас в эфире: сначала завершите её.";
            if (!MayRead(who, game)) return "Записи нет.";
            return TryDropRecording(game) ? null : "Не удалось удалить запись.";
        }
    }

    private LiveInfo Info(LiveSession s, DateTimeOffset now) =>
        new(s.Id, s.User, s.Rev, s.Updated, s.Live && now - s.Updated < LiveFor,
            s.Snapshot.ValueKind == JsonValueKind.Object && s.Snapshot.TryGetProperty("cards", out var c) ? c.GetArrayLength() : 0,
            s.Recording, s.RecordingState, s.Saved ? s.SavedHow : null, s.Recording is null ? null : opponents.Of(s.Recording),
            s.Recording is null ? null : opponents.PlayersOf(s.Recording));

    /// <summary>Recordings being written now and not finished: not listed among the games yet.</summary>
    private HashSet<string> OnAir() => _sessions.Values.Where(s => s.Recording is not null && !s.Saved).Select(s => s.Recording!).ToHashSet();

    public const int MaxFramesPerGame = 30_000;
    private readonly Dictionary<string, int> _frames = [];

    /// <summary>Every changed snapshot goes to the recording of its game (<c>data/live/&lt;game id&gt;.jsonl</c>, one line per frame).</summary>
    private void Append(string name, string user, DateTimeOffset now, JsonElement snapshot)
    {
        try
        {
            Directory.CreateDirectory(_logDir);
            var path = Path.Combine(_logDir, name + ".jsonl");
            if (!_frames.TryGetValue(name, out var n)) n = File.Exists(path) ? File.ReadLines(path).Count() : 0;
            if (n >= MaxFramesPerGame) return;
            _frames[name] = n + 1;
            File.AppendAllText(path, JsonSerializer.Serialize(new { t = now, user, snapshot }, Json) + "\n");
        }
        catch (Exception ex) { log.LogError(ex, "Cannot write the live recording"); }
    }

    /// <summary>The recording of a snapshot: the site's game id, or one per day and person when the frame has none.</summary>
    private static string RecordingName(string user, DateTimeOffset now, JsonElement snapshot)
    {
        var game = snapshot.TryGetProperty("game", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString() : null;
        return game is { Length: > 0 and <= 14 } && game.All(char.IsAsciiDigit)
            ? game
            : $"nogame-{now:yyyyMMdd}-{new string(user.Where(char.IsAsciiLetterOrDigit).ToArray())}";
    }

    private readonly Dictionary<string, (long Length, DateTime Stamp, RecordingInfo Info)> _recCache = [];

    /// <summary>The lines of a recording, read without keeping anybody from writing, moving or deleting the file.</summary>
    private static IEnumerable<string> Lines(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan));
        while (reader.ReadLine() is { } line) yield return line;
    }

    /// <summary>
    /// The finished recordings the person may see (admin: all; others: their own), newest first: the games of «Партии». The files are
    /// read outside <see cref="_lock"/>: after a server start this goes through the whole archive, a minute and more on a slow disk,
    /// and the table on the air must go on meanwhile. A game being played is asked for with <see cref="MayRead"/>.
    /// </summary>
    public IReadOnlyList<RecordingInfo> Recordings(AuthUser who)
    {
        var list = new List<RecordingInfo>();
        if (!Directory.Exists(_logDir)) return list;
        HashSet<string> onAir;
        Dictionary<string, (long Length, DateTime Stamp, RecordingInfo Info)> known;
        lock (_lock)
        {
            ExpireLocked(DateTimeOffset.UtcNow);
            onAir = OnAir();
            known = new(_recCache);
        }
        foreach (var f in new DirectoryInfo(_logDir).GetFiles("*.jsonl"))
        {
            if (onAir.Contains(Path.GetFileNameWithoutExtension(f.Name))) continue;
            try
            {
                if (!known.TryGetValue(f.Name, out var c) || c.Length != f.Length || c.Stamp != f.LastWriteTimeUtc)
                {
                    string? first = null, last = null;
                    var count = 0;
                    foreach (var line in Lines(f.FullName))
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
                        a.RootElement.GetProperty("t").GetDateTimeOffset(), b.RootElement.GetProperty("t").GetDateTimeOffset(), count,
                        a.RootElement.TryGetProperty("snapshot", out var snap) && snap.ValueKind == JsonValueKind.Object && OwnGame(snap)));
                    lock (_lock) _recCache[f.Name] = c;
                }
                if (who.Role == Roles.Admin || c.Info.User == who.Username) list.Add(c.Info);
            }
            catch (FileNotFoundException) { /* deleted meanwhile */ }
            catch (Exception ex) { log.LogWarning(ex, "Unreadable recording {File}", f.Name); }
        }
        return list.OrderByDescending(r => r.Last).ToList();
    }

    /// <summary>
    /// The person may see this recording, also one on the air (admin: any; others: their own). Reads the first line of this one file
    /// only: the desktop bot asks every second, and its first question after a server start must not wait for the whole archive.
    /// </summary>
    private bool MayRead(AuthUser who, string game)
    {
        if (!ValidName(game)) return false;
        var path = Path.Combine(_logDir, game + ".jsonl");
        try
        {
            if (!File.Exists(path) || Lines(path).FirstOrDefault(l => l.Length > 0) is not { } first) return false;
            using var doc = JsonDocument.Parse(first);
            return who.Role == Roles.Admin || (doc.RootElement.TryGetProperty("user", out var u) ? u.GetString() ?? "" : "") == who.Username;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            log.LogWarning(ex, "Unreadable recording {Name}", game);
            return false;
        }
    }

    /// <summary>The list of games with the complete-game mark (the recognition is cached, so only a new or grown recording costs time).</summary>
    public IReadOnlyList<RecordingRow> RecordingRows(AuthUser who) =>
        Recordings(who).Select(r =>
        {
            var g = Analyze(r.Game);
            return new RecordingRow(r.Game, r.User, r.First, r.Last, r.Frames, g?.Complete ?? false, g?.Hands.Count ?? 0,
                r.Own && r.User == who.Username, opponents.Of(r.Game), opponents.PlayersOf(r.Game),
                r.Own && r.User == who.Username ? ratings.Of(r.Game) : null);
        }).ToList();

    /// <summary>Everybody's saved games played by the person who recorded them, newest first (to be rated).</summary>
    public IReadOnlyList<RecordingInfo> OwnSaved() => [.. Recordings(new AuthUser("", "", Roles.Admin)).Where(r => r.Own)];

    /// <summary>A recording recognised, for the server's own work (nobody's rights are asked).</summary>
    public Belote.Live.LiveGame? Analyzed(string game) => ValidName(game) ? Analyze(game) : null;

    /// <summary>Some table is on the air now.</summary>
    public bool AnyoneOnAir(DateTimeOffset now)
    {
        lock (_lock) return _sessions.Values.Any(s => s.Live && now - s.Updated < LiveFor);
    }

    /// <summary>
    /// The matches the person played on the other site, as records for the dashboard (own recordings only, also for the admin;
    /// watched games, replays and the game on the air are left out). Winner null = the recording does not show how it ended.
    /// </summary>
    public IReadOnlyList<Games.GameRecord> OwnMatches(AuthUser who)
    {
        var list = new List<Games.GameRecord>();
        foreach (var r in Recordings(who).Where(r => r.Own && r.User == who.Username))
        {
            if (Analyze(r.Game) is not { } g) continue;
            var result = Belote.Live.LiveResults.Of(g);
            var found = opponents.Find(r.Game);
            var won = WonBy(found, result);
            list.Add(new Games.GameRecord(r.Game, r.Last, g.Target ?? 51, "?", g.Hands.Count,
                won is { } x ? (x ? 0 : 1) : null, [result?.Bottom ?? 0, result?.Top ?? 0], result?.How,
                [new(who.Username, Games.SeatKinds.Human, who.Id, null), new(found?.Id ?? "ID не записан", Games.SeatKinds.Human, null, null)])
            {
                Stake = found?.Stake,
                Win = found?.Win ?? (won is { } y ? (y ? g.Prize : 0) : null),
                Announced = Belote.Live.LiveCombos.Of(g),
            });
        }
        return list;
    }

    /// <summary>Whether the person won: the site's own history (a win or none) is surer than the hands counted here; null = not known.</summary>
    private static bool? WonBy(Belote.Live.FoundOpponent? found, Belote.Live.LiveResult? counted) =>
        found?.Win is { } paid ? paid > 0 : counted?.Winner is { } w ? w == Belote.Live.Side.Bottom : null;

    /// <summary>The opponents of the person's own saved games, each over all its games, the latest met first.</summary>
    public IReadOnlyList<Belote.Live.OpponentProfile> Opponents(AuthUser who) =>
        [.. Recordings(who).Where(r => r.Own && r.User == who.Username)
            .Select(r => (Rec: r, Found: opponents.Find(r.Game), Game: Analyze(r.Game)))
            .Where(x => x is { Found.Id: not null, Game: not null })
            .GroupBy(x => Belote.Live.OpponentTracker.Key(x.Found!.Id))
            .Select(g => Belote.Live.OpponentProfiles.Of(g.Key, g.Select(x => new Belote.Live.OpponentGame(x.Rec.Game, x.Rec.First,
                WonBy(x.Found, Belote.Live.LiveResults.Of(x.Game!)), x.Game!, ratings.HandsOf(x.Rec.Game)))))
            .OrderByDescending(p => p.History[0].At)];

    /// <summary>The recording as <c>{"labels":{...},"frames":[{t,user,snapshot},...]}</c> (raw JSON), or null.</summary>
    public string? RecordingJson(AuthUser who, string game)
    {
        if (!MayRead(who, game)) return null;
        var path = Path.Combine(_logDir, game + ".jsonl");
        lock (_lock)
            return "{\"labels\":" + JsonSerializer.Serialize(Book().Labels, Json) + ",\"frames\":[" +
                   string.Join(",", File.ReadLines(path).Where(l => l.Length > 0)) + "]}";
    }

    private readonly Dictionary<string, (long Length, int Labels, Belote.Live.LiveGame Game)> _recognized = [];
    private int _labelsVersion;

    /// <summary>
    /// The recording turned into hands (deal, bids, tricks; <see cref="Belote.Live.LiveRecognizer"/>), or null when there is none
    /// for this person. Also for the game being played right now: the page polls it while the table is on the air, so the result
    /// is kept until the recording grows (or a card gets a name).
    /// </summary>
    public Belote.Live.LiveGame? Recognize(AuthUser who, string game) => MayRead(who, game) ? Analyze(game) : null;

    private static bool ValidName(string game) => game.Length is > 0 and <= 60 && game.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-');

    /// <summary>Recognises a recording (cached until it grows or a card is named) and files what could not be recognised.</summary>
    private Belote.Live.LiveGame? Analyze(string game)
    {
        var path = Path.Combine(_logDir, game + ".jsonl");
        string[]? lines = null;
        Dictionary<string, string> labels;
        long length;
        int version;
        lock (_lock)
        {
            if (!File.Exists(path)) return null;
            length = new FileInfo(path).Length;
            version = _labelsVersion;
            if (_recognized.TryGetValue(game, out var c) && c.Length == length && c.Labels == version) return c.Game;
            // a game being written: here, so that no half-written line is read (it is short to read: Windows still has it in memory)
            if (OnAir().Contains(game)) lines = File.ReadAllLines(path);
            labels = new Dictionary<string, string>(Book().Labels);
        }
        // an old one may come from a slow disk: the table on the air does not wait for it
        try { lines ??= [.. Lines(path)]; }
        catch (FileNotFoundException) { return null; }
        var (result, issues) = Belote.Live.LiveRecording.Analyze(lines, labels);
        var user = "";
        if (lines.FirstOrDefault(l => l.Length > 0) is { } first)
            try
            {
                using var doc = JsonDocument.Parse(first);
                user = doc.RootElement.TryGetProperty("user", out var u) ? u.GetString() ?? "" : "";
            }
            catch (JsonException) { }
        lock (_lock)
        {
            if (_recognized.Count > 1000) _recognized.Clear();
            _recognized[game] = (length, version, result);
            FileIssues(game, user, result, issues);
            LearnTrumpSigns(game, result);
        }
        return result;
    }

    /// <summary>
    /// Under <see cref="_lock"/>. A drawing of the trump's sign that has no suit yet is learned from a clean hand whose trump was
    /// found otherwise (the offered card taken, the tricks): label «trump:X» (X = C / D / H / S, NT = «бой»). The next
    /// recognition then reads a trump chosen in round 2 from its sign at once.
    /// </summary>
    private void LearnTrumpSigns(string game, Belote.Live.LiveGame result)
    {
        var book = Book();
        var learned = false;
        foreach (var h in result.Hands)
        {
            if (h.TrumpSign is not { } fp || h.TrumpSignSuit is not null || !h.TrumpKnown || h.TrumpHow == "значок козыря" || h.Problems.Count > 0) continue;
            if (fp.Length is 0 or > 16 || !fp.All(Uri.IsHexDigit) || book.Labels.ContainsKey(fp)) continue;
            var code = h.Trump is { } t ? Belote.Engine.Card.SuitCode(t) : "NT";
            book.Labels[fp] = "trump:" + code;
            learned = true;
            log.LogInformation("Learned the trump sign {Fp} = {Suit} from {Game}, hand {Hand}", fp, code, game, h.Number);
        }
        if (!learned) return;
        _labelsVersion++;
        SaveBook();
    }

    // ---- the journal of what was not recognised (data/live-issues.json): one entry per recording, replaced at every check,
    // so a case the recognizer learned to handle disappears by itself.

    private readonly string _issuesPath = paths.File("live-issues.json");
    private Dictionary<string, GameIssues>? _issues;

    private Dictionary<string, GameIssues> IssueBook()
    {
        if (_issues is not null) return _issues;
        try { _issues = File.Exists(_issuesPath) ? JsonSerializer.Deserialize<Dictionary<string, GameIssues>>(File.ReadAllText(_issuesPath), Json) ?? [] : []; }
        catch (Exception ex)
        {
            log.LogError(ex, "Cannot read {Path}", _issuesPath);
            _issues = [];
        }
        return _issues;
    }

    /// <summary>Under <see cref="_lock"/>.</summary>
    private void FileIssues(string game, string user, Belote.Live.LiveGame result, IReadOnlyList<Belote.Live.LiveIssue> found)
    {
        var book = IssueBook();
        var list = found.Select(i => new IssueEntry(i.Kind.ToString(), i.Hand, i.Text, i.Key, i.Time)).ToList();
        if (book.TryGetValue(game, out var old) && old.Issues.SequenceEqual(list) && old.Hands == result.Hands.Count) return;
        if (list.Count == 0 && old is null) return;
        if (list.Count == 0) book.Remove(game);
        else book[game] = new GameIssues(game, user, DateTimeOffset.UtcNow, result.Hands.Count, list);
        SaveIssues();
    }

    private void SaveIssues()
    {
        try { File.WriteAllText(_issuesPath, JsonSerializer.Serialize(IssueBook(), Json)); }
        catch (Exception ex) { log.LogError(ex, "Cannot write {Path}", _issuesPath); }
    }

    /// <summary>What was not recognised, by recording (admin: all; others: their own), newest first.</summary>
    public IReadOnlyList<GameIssues> Issues(AuthUser who)
    {
        lock (_lock)
            return IssueBook().Values.Where(g => who.Role == Roles.Admin || g.User == who.Username)
                .OrderByDescending(g => g.Issues.Count > 0 ? g.Issues[^1].Time : g.Checked).ToList();
    }

    /// <summary>Checks every recording again (after the recognizer or the card names changed); returns how many were checked.</summary>
    public int CheckAll()
    {
        if (!Directory.Exists(_logDir)) return 0;
        var games = new DirectoryInfo(_logDir).GetFiles("*.jsonl").Select(f => Path.GetFileNameWithoutExtension(f.Name)).Where(ValidName).ToList();
        lock (_lock)
        {
            // recordings that are gone leave the journal
            var book = IssueBook();
            foreach (var g in book.Keys.Except(games).ToList()) book.Remove(g);
        }
        foreach (var g in games) Analyze(g);
        return games.Count;
    }

    public void End(string userId)
    {
        string? recording = null;
        lock (_lock)
            if (_sessions.TryGetValue(userId, out var s) && s.Live)
            {
                s.Live = false;
                s.Rev++;
                recording = s.Recording;
                // The agent reports the table closed, also for a moment while the page redraws (the same game then goes on):
                // the game is saved by itself only when no frame came for FinishAfter (ExpireLocked), the button stays till then.
            }
        // the table was left: check the whole game for the journal, also when nobody had the page open
        if (recording is not null) Analyze(recording);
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
            _labelsVersion++;
            SaveBook();
        }
    }

    public IReadOnlyList<LiveInfo> List(AuthUser who, DateTimeOffset now)
    {
        lock (_lock)
        {
            ExpireLocked(now);
            return _sessions.Values.Where(s => who.Role == Roles.Admin || s.Id == who.Id)
                .Select(s => Info(s, now))
                .OrderByDescending(i => i.Updated).ToList();
        }
    }

    // ---- the desktop bot (the agent's Chrome extension): while it runs, the site's own bot commentators keep quiet

    private readonly Dictionary<string, DateTimeOffset> _desktopBot = [];

    /// <summary>The desktop bot of a person polls at least this often while it runs; a longer silence = it is off.</summary>
    public static readonly TimeSpan DesktopBotFor = TimeSpan.FromSeconds(45);

    /// <summary>The desktop bot of this person asked for the game: it is on.</summary>
    public void DesktopBotSeen(string userId, DateTimeOffset now)
    {
        lock (_lock) _desktopBot[userId] = now;
    }

    /// <summary>True while this person's desktop bot runs (it polled within <see cref="DesktopBotFor"/>).</summary>
    public bool DesktopBotOn(string userId, DateTimeOffset now)
    {
        lock (_lock) return _desktopBot.TryGetValue(userId, out var t) && now - t < DesktopBotFor;
    }

    /// <summary>The person's own session: whether it is on the air (its table as it is now, not a late one) and the game it records now (null: none).</summary>
    public (bool Live, string? Recording) Own(string userId, DateTimeOffset now)
    {
        lock (_lock)
        {
            ExpireLocked(now);
            if (!_sessions.TryGetValue(userId, out var s)) return (false, null);
            var info = Info(s, now);
            return (info.Live && !s.CatchingUp, s.Recording);
        }
    }

    public (LiveInfo Info, JsonElement Snapshot)? Get(AuthUser who, string id, DateTimeOffset now)
    {
        lock (_lock)
        {
            ExpireLocked(now);
            if (!_sessions.TryGetValue(id, out var s) || (who.Role != Roles.Admin && s.Id != who.Id)) return null;
            return (Info(s, now) with { Cards = 0 }, s.Snapshot);
        }
    }
}
