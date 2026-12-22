using System.Text.Json;
using Jint;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace Belote.Agent;

/// <summary>One line of the site's bot commentators (src/Belote.Web/src/liveCommentary.ts, run here by Jint).</summary>
public sealed record Remark(string Key, string Side, string Text, string Speech, string Mood, string? Other, double? Rate,
    IReadOnlyList<HintLine>? Others = null);

/// <summary>Another card the person may change a hint to (hintRemark.ts <c>otherCards</c>).</summary>
public sealed record HintLine(string Text, string Speech);

/// <summary>The person's choices for the desktop bot, kept in <c>%APPDATA%\BeloteAgent\bot.json</c>.</summary>
public sealed class DesktopBotSettings
{
    /// <summary>the bot is shown (tray menu «Бот-комментатор»)</summary>
    public bool Enabled { get; set; } = true;
    public bool Text { get; set; } = true;
    public bool Voice { get; set; }
    public bool Collapsed { get; set; }
    /// <summary>the window with the opponent's and the stock's cards is open (it stays as the person left it)</summary>
    public bool Cards { get; set; }
    /// <summary>where the face stands in the Chrome window: fractions of the free room (0 = left / top, 1 = right / bottom)</summary>
    public double X { get; set; } = 0.97;
    public double Y { get; set; } = 0.9;

    /// <summary>where the person put the hint and the cards window, seen from the bot (tray menu «Расположение окон…»); null = beside it</summary>
    public WindowOffset? HintOffset { get; set; }
    public WindowOffset? CardsOffset { get; set; }

    /// <summary>the same as agent 0.6.1 saved it; turned into the offsets at the first drawing</summary>
    public WindowPlace? HintPlace { get; set; }
    public WindowPlace? CardsPlace { get; set; }

    private static string File => Path.Combine(AgentConfig.Folder, "bot.json");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static DesktopBotSettings Load()
    {
        try
        {
            if (System.IO.File.Exists(File)) return JsonSerializer.Deserialize<DesktopBotSettings>(System.IO.File.ReadAllText(File), Json) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // defaults
        }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AgentConfig.Folder);
            System.IO.File.WriteAllText(File, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("bot: settings not saved: " + e.Message);
        }
    }
}

/// <summary>
/// The desktop bot's brain: asks the site for the person's game on the air (<c>GET /api/agent/live/hands</c>, which also tells the
/// site that the desktop bot runs, so «Прямой эфир» keeps its own bots quiet), turns it into the site's lines with the site's own
/// code (liveCommentary.ts in Jint), keeps the bottom player's (the person's) and says them one at a time: shown as text, and
/// aloud with a Russian voice of Windows when the voice is on. The opponent's lines only change the face. All on the UI thread.
/// <see cref="DesktopBotWindow"/> draws it.
/// </summary>
public sealed class DesktopBot : IDisposable
{
    private const int Gap = 40;
    private const int IdleAfter = 9000;

    private readonly SiteClient _site;
    public SiteClient Site => _site;
    private readonly Engine? _js;
    private readonly Jint.Native.JsValue? _commentary;
    public DesktopBotSettings Settings { get; } = DesktopBotSettings.Load();

    // what the window draws
    public string? LineKey { get; private set; } = "hello";
    public string? LineText { get; private set; } = "Привет! Я подсказываю ваши ходы. Жду игру.";
    public string Mood { get; private set; } = "talk";
    public bool Speaking { get; private set; }
    public bool Sleepy => _idle || (!_live && !_playingHere);
    public bool Offline { get; private set; }
    /// <summary>the bot has the site's commentary (the build carries it)</summary>
    public bool HasCommentary => _commentary is not null;
    public event Action? Changed;

    private HashSet<string>? _seen;
    private string? _game;
    private bool _live;
    /// <summary>the person plays a game with hints on the site itself (not the other site on the air)</summary>
    private bool _playingHere;
    private readonly Jint.Native.JsValue? _hintJs;
    private bool _idle;
    private readonly List<Remark> _queue = [];
    private bool _busy;
    private int _token;
    private bool _polling;
    private bool _again;
    /// <summary>voice made in advance for lines waiting in the queue (by key), so the next line starts without a pause</summary>
    private readonly Dictionary<string, (double Rate, Task<SpeechSynthesisStream?> Stream)> _ready = [];
    private MediaPlayer? _player;
    private VoiceInformation? _voice;
    private readonly SynchronizationContext _ui;

    public DesktopBot(SiteClient site)
    {
        _site = site;
        _make = MakeSound;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        try
        {
            using var s = typeof(DesktopBot).Assembly.GetManifestResourceStream("bot-commentary.js");
            if (s is not null)
            {
                _js = new Engine(o => o.TimeoutInterval(TimeSpan.FromSeconds(5)));
                _js.Execute(new StreamReader(s).ReadToEnd());
                _commentary = _js.GetValue("beloteCommentary");
                _hintJs = _js.GetValue("beloteHint");
                if (_hintJs.IsUndefined()) _hintJs = null;
            }
            else Log.Write("bot: this build has no commentary");
        }
        catch (Exception e)
        {
            Log.Write("bot: commentary failed to load: " + e.Message);
            _commentary = null;
        }
        try
        {
            _voice = SpeechSynthesizer.AllVoices.Where(v => v.Language.StartsWith("ru", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(v => v.Gender == VoiceGender.Male).FirstOrDefault();
            Log.Write("bot: voice " + (_voice?.DisplayName ?? "none (no Russian voice in Windows)"));
        }
        catch (Exception e)
        {
            Log.Write("bot: no speech: " + e.Message);
        }
    }

    private void Raise() => Changed?.Invoke();

    /// <summary>Asks the site for the game (the window calls it every second while the bot is shown).</summary>
    public async Task PollAsync()
    {
        if (_polling)
        {
            _again = true;
            return;
        }
        _polling = true;
        _again = false;
        try
        {
            using var doc = JsonDocument.Parse(await _site.LiveHandsAsync());
            var wasLive = _live;
            _live = doc.RootElement.TryGetProperty("live", out var l) && l.GetBoolean();
            if (_commentary is not null && doc.RootElement.TryGetProperty("hands", out var hands) && hands.ValueKind == JsonValueKind.Object
                && hands.TryGetProperty("game", out var g) && g.ValueKind == JsonValueKind.String)
            {
                var json = hands.GetRawText();
                var remarks = await Task.Run(() => Lines(json));
                Take(g.GetString()!, remarks);
            }
            var wasHere = _playingHere;
            await PollHintAsync();
            if (Offline || wasLive != _live || wasHere != _playingHere)
            {
                Offline = false;
                Raise();
            }
        }
        catch (Exception e)
        {
            if (!Offline) Log.Write("bot: site: " + e.Message);
            Offline = true;
            NoHint();
            Raise();
        }
        finally
        {
            _polling = false;
        }
        // a changed table arrived while this answer was on its way: ask again at once
        if (_again) await PollAsync();
    }

    /// <summary>
    /// The strong bot's hint for the person's game with hints on the site: said as soon as it is there, ahead of the commentary;
    /// a hint of a position that is gone (the person moved) is taken back: from the queue, the bubble and the voice.
    /// </summary>
    private async Task PollHintAsync()
    {
        if (_hintJs is null) return;
        string json;
        try
        {
            json = await _site.HintAsync(wait: false);
            if (Thinking(json))
            {
                // another position already, its hint is being worked out: the old one goes now, not when the new one is ready
                _goneAt = null;
                TakeBack(null);
                json = await _site.HintAsync(wait: true);
            }
        }
        catch (HttpRequestException)
        {
            // a site without hints (older build): only the commentary
            _playingHere = false;
            NoHint();
            return;
        }
        using var doc = JsonDocument.Parse(json);
        _playingHere = doc.RootElement.TryGetProperty("playing", out var p) && p.GetBoolean();
        var line = await Task.Run(() =>
        {
            lock (_jsLock)
            {
                var text = _js!.Invoke(_hintJs, json).AsString();
                return text == "null" ? null : JsonSerializer.Deserialize<Remark>(text, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
        });
        if (line is null)
        {
            NoHint();
            return;
        }
        _goneAt = null;
        if (_hint?.Key != line.Key) _choice = 0;
        _hint = line;
        TakeBack(line.Key);
        if (_hintsSaid.Contains(line.Key))
        {
            // said already, but its bubble was taken back (the table was unreadable for a moment): shown again, not said again
            if (LineKey == line.Key || _busy || _queue.Any(q => q.Key == line.Key)) return;
            LineKey = line.Key;
            LineText = Chosen(line).Text;
            Mood = line.Mood;
            _idle = false;
            Raise();
            return;
        }
        _hintsSaid.Add(line.Key);
        // only the oldest is forgotten: the hint being shown must stay known, or it would be said again
        if (_hintsSaid.Count > 200) _hintsSaid.RemoveAt(0);
        _queue.Insert(0, Chosen(line));
        Pump();
        Prepare();
    }

    private readonly List<string> _hintsSaid = [];

    /// <summary>the latest hint and the card of it the person looks at: 0 = the advised one, then <see cref="Remark.Others"/></summary>
    private Remark? _hint;
    private int _choice;

    /// <summary>The hint on the screen has other cards to change to (the arrows beside the face).</summary>
    public bool CanChangeHint => _hint is { Others.Count: > 0 } h && h.Key == LineKey;

    private Remark Chosen(Remark hint) =>
        _choice > 0 && hint.Others is { } o && _choice <= o.Count ? hint with { Text = o[_choice - 1].Text, Speech = o[_choice - 1].Speech } : hint;

    /// <summary>The person changes the hint's card: the next one (1) or the one before (-1), round and round; said at once.</summary>
    public void ChangeHint(int step)
    {
        if (!CanChangeHint) return;
        var count = _hint!.Others!.Count + 1;
        _choice = ((_choice + step) % count + count) % count;
        _token++;
        _busy = false;
        StopVoice();
        _queue.Insert(0, Chosen(_hint));
        Pump();
    }

    private const int GoneAfter = 400;
    /// <summary>since when the site has had no hint while one is shown or waits</summary>
    private long? _goneAt;

    private static bool IsHint(string? key) => key?.StartsWith("hint-", StringComparison.Ordinal) == true;

    private static bool Thinking(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("thinking", out var t) && t.ValueKind == JsonValueKind.True;
    }

    /// <summary>
    /// The site has no hint now (the opponent's move, the game is over, the site is away). A card in flight can make the table
    /// unreadable for a moment, so the hint is taken back only when there is still none <see cref="GoneAfter"/> ms later.
    /// </summary>
    private void NoHint()
    {
        if (!IsHint(LineKey) && !_queue.Any(q => IsHint(q.Key))) return;
        var now = Environment.TickCount64;
        if (_goneAt is not { } since)
        {
            _goneAt = now;
            _ = AskAgain();
        }
        else if (now - since >= GoneAfter)
        {
            _goneAt = null;
            TakeBack(null);
        }

        async Task AskAgain()
        {
            await Task.Delay(GoneAfter + 30);
            await PollAsync();
        }
    }

    /// <summary>
    /// Takes back every hint but <paramref name="keep"/>: waiting ones, the bubble and the voice in the middle of a word. A hint
    /// not said to its end is forgotten, so it is said when its position turns out to be still there.
    /// </summary>
    private void TakeBack(string? keep)
    {
        foreach (var q in _queue.Where(q => IsHint(q.Key) && q.Key != keep).ToList())
        {
            _queue.Remove(q);
            _hintsSaid.Remove(q.Key);
        }
        if (!IsHint(LineKey) || LineKey == keep) return;
        if (_busy) _hintsSaid.Remove(LineKey!);
        _token++;
        _busy = false;
        LineKey = null;
        LineText = null;
        StopVoice();
        Pump();
    }

    private void StopVoice()
    {
        if (_player is null) return;
        _player.Pause();
        FreeSound();
    }

    /// <summary>the sound being played: Windows keeps its memory until it is closed</summary>
    private (MediaSource Source, SpeechSynthesisStream Stream)? _sound;

    private void FreeSound()
    {
        if (_player is not null) _player.Source = null;
        if (_sound is not { } s) return;
        _sound = null;
        s.Source.Dispose();
        s.Stream.Dispose();
    }

    /// <summary>Closes a voice made in advance that will not be said.</summary>
    private static async Task Drop(Task<SpeechSynthesisStream?> made) => (await made)?.Dispose();

    private readonly object _jsLock = new();
    private long _slowestJs;

    private List<Remark> Lines(string handsJson)
    {
        lock (_jsLock)
        {
            var started = Environment.TickCount64;
            var text = _js!.Invoke(_commentary!, handsJson).AsString();
            var took = Environment.TickCount64 - started;
            if (took > 150 && took > _slowestJs)
            {
                _slowestJs = took;
                Log.Write($"bot: commentary took {took} ms ({handsJson.Length / 1024} KB of hands)");
            }
            return JsonSerializer.Deserialize<List<Remark>>(text, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        }
    }

    /// <summary>
    /// The commentary of the game is not said any more (the person's wish, agent 0.5.5: nothing extra, only what to do: the
    /// strong bot's hints). The recognised game is still asked for: it tells the site that the desktop bot runs and keeps the
    /// face awake while the game goes on.
    /// </summary>
    private void Take(string game, List<Remark> remarks)
    {
        if (_game == game && _seen is not null && remarks.All(r => _seen.Contains(r.Key))) return;
        _game = game;
        _seen = remarks.Select(r => r.Key).ToHashSet();
        _idle = false;
    }

    private async void After(int ms, int token, Action action)
    {
        await Task.Delay(Math.Max(0, ms));
        if (token == _token) action();
    }

    private static int ReadTime(Remark r, int behind) => (int)(Math.Min(2600, Math.Max(700, r.Text.Length * 32)) / (1 + behind * 0.5));

    private static double RateFor(Remark r, int behind) => Math.Min(2.8, (r.Rate ?? 1.6) + behind * 0.4);

    /// <summary>
    /// Makes the voice of the waiting lines in advance (while the current one is said), at the rate each will have if no new line
    /// comes: the line after the current one then starts at once. A line dropped from the queue forgets its voice.
    /// </summary>
    private void Prepare()
    {
        foreach (var gone in _ready.Keys.Where(k => !_queue.Any(q => q.Key == k)).ToList())
            if (_ready.Remove(gone, out var dropped)) _ = Drop(dropped.Item2);
        if (!Settings.Voice || _voice is null) return;
        var bottom = _queue.Where(q => q.Side == "bottom" && q.Speech.Length > 0).ToList();
        for (var i = 0; i < bottom.Count; i++)
        {
            var r = bottom[i];
            if (_ready.ContainsKey(r.Key)) continue;
            var rate = RateFor(r, bottom.Count - 1 - i);
            _ready[r.Key] = (rate, Synthesize(r.Speech, rate));
        }
    }

    /// <summary>Makes the sound (a test puts a failing one here).</summary>
    private Func<string, double, Task<SpeechSynthesisStream>> _make;

    private async Task<SpeechSynthesisStream> MakeSound(string text, double rate)
    {
        // one synthesizer per line: lines are made side by side, each with its own rate
        using var synth = new SpeechSynthesizer();
        synth.Voice = _voice;
        synth.Options.SpeakingRate = Math.Clamp(rate, 0.5, 6.0);
        synth.Options.AudioPitch = 0.95;
        return await synth.SynthesizeTextToStreamAsync(text);
    }

    /// <summary>The line's voice as a sound stream; null when Windows could not make it.</summary>
    private async Task<SpeechSynthesisStream?> Synthesize(string text, double rate)
    {
        try
        {
            return await _make(text, rate);
        }
        catch (Exception e)
        {
            Log.Write("bot: speech failed: " + e.Message);
            return null;
        }
    }

    /// <summary>Say the next waiting line, if the bot is not talking.</summary>
    private void Pump()
    {
        if (_busy) return;
        if (_queue.Count == 0)
        {
            Speaking = false;
            Raise();
            var t = _token;
            After(IdleAfter, t, () =>
            {
                if (_busy || _queue.Count > 0) return;
                _idle = true;
                Mood = "idle";
                Raise();
            });
            return;
        }
        var r = _queue[0];
        _queue.RemoveAt(0);
        _idle = false;
        if (r.Side != "bottom")
        {
            if (r.Other is { } other) Mood = other;
            Raise();
            _ = PumpLater(Gap);
            return;
        }
        _busy = true;
        var my = ++_token;
        var behind = _queue.Count(q => q.Side == "bottom");
        LineKey = r.Key;
        LineText = r.Text;
        Mood = r.Mood;
        Speaking = true;
        Raise();
        var shown = Environment.TickCount64;
        void Done()
        {
            if (_token != my || !_busy) return;
            _busy = false;
            Speaking = false;
            Raise();
            _ = PumpLater(Gap);
        }
        if (Settings.Voice && r.Speech.Length > 0 && _voice is not null)
        {
            // the voice made in advance when there is one (its rate may be a step slower than now: not worth making it again)
            var (rate, stream) = _ready.Remove(r.Key, out var made) ? made : (RateFor(r, behind), Synthesize(r.Speech, RateFor(r, behind)));
            Prepare();
            _ = SayAsync(stream, r.Speech, rate, my, Done, () => After(ReadTime(r, behind) - (int)(Environment.TickCount64 - shown), my, Done));
            // the end may never come: go on after a generous estimate
            After((int)(r.Speech.Length * 110 / rate + 2500), my, Done);
        }
        else After(ReadTime(r, behind), my, Done);
    }

    private async Task PumpLater(int ms)
    {
        await Task.Delay(ms);
        Pump();
    }

    /// <summary>Pauses before another try when Windows could not make the sound (seen: «not enough memory», gone a moment later).</summary>
    private static readonly int[] TryAgainAfter = [100, 300, 700];

    private async Task SayAsync(Task<SpeechSynthesisStream?> made, string text, double rate, int my, Action done, Action notSpoken)
    {
        try
        {
            var stream = await made;
            for (var i = 0; stream is null && i < TryAgainAfter.Length; i++)
            {
                await Task.Delay(TryAgainAfter[i]);
                // the position is gone, or the voice was turned off meanwhile
                if (my != _token || !Settings.Voice) return;
                stream = await Synthesize(text, rate);
                if (stream is not null) Log.Write($"bot: speech made at try {i + 2}");
            }
            if (my != _token || !Settings.Voice)
            {
                stream?.Dispose();
                return;
            }
            if (stream is null)
            {
                notSpoken();
                return;
            }
            if (_player is null)
            {
                _player = new MediaPlayer { AutoPlay = false };
                _player.MediaEnded += (_, _) => _ui.Post(_ => _ended?.Invoke(), null);
                _player.MediaFailed += (_, _) => _ui.Post(_ => _failed?.Invoke(), null);
            }
            _ended = () => { if (my == _token) { FreeSound(); done(); } };
            _failed = () => { if (my == _token) notSpoken(); };
            FreeSound();
            _sound = (MediaSource.CreateFromStream(stream, stream.ContentType), stream);
            _player.Source = _sound.Value.Source;
            _player.Play();
        }
        catch (Exception e)
        {
            Log.Write("bot: speech failed: " + e.Message);
            notSpoken();
        }
    }

    private Action? _ended;
    private Action? _failed;

    /// <summary>The person turned the voice on or off; off stops the line being said (the next line comes).</summary>
    public void SetVoice(bool on)
    {
        Settings.Voice = on;
        Settings.Save();
        if (!on && _player is not null)
        {
            StopVoice();
            _ended?.Invoke();
        }
        Prepare();
        Raise();
    }

    public void Update(Action<DesktopBotSettings> change)
    {
        change(Settings);
        Settings.Save();
        Raise();
    }

    public void Dispose()
    {
        FreeSound();
        _player?.Dispose();
        _js?.Dispose();
    }
}
