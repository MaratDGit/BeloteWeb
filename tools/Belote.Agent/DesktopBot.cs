using System.Text.Json;
using Jint;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace Belote.Agent;

/// <summary>One line of the site's bot commentators (src/Belote.Web/src/liveCommentary.ts, run here by Jint).</summary>
public sealed record Remark(string Key, string Side, string Text, string Speech, string Mood, string? Other, double? Rate);

/// <summary>The person's choices for the desktop bot, kept in <c>%APPDATA%\BeloteAgent\bot.json</c>.</summary>
public sealed class DesktopBotSettings
{
    /// <summary>the bot is shown (tray menu «Бот-комментатор»)</summary>
    public bool Enabled { get; set; } = true;
    public bool Text { get; set; } = true;
    public bool Voice { get; set; }
    public bool Collapsed { get; set; }
    /// <summary>where the face stands in the Chrome window: fractions of the free room (0 = left / top, 1 = right / bottom)</summary>
    public double X { get; set; } = 0.97;
    public double Y { get; set; } = 0.9;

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
    private const int MaxQueue = 3;
    private const int Gap = 80;
    private const int IdleAfter = 9000;

    private readonly SiteClient _site;
    private readonly Engine? _js;
    private readonly Jint.Native.JsValue? _commentary;
    public DesktopBotSettings Settings { get; } = DesktopBotSettings.Load();

    // what the window draws
    public string? LineKey { get; private set; } = "hello";
    public string? LineText { get; private set; } = "Привет! Я комментирую вашу игру — за нижнего игрока. Жду игру.";
    public string Mood { get; private set; } = "talk";
    public bool Speaking { get; private set; }
    public bool Sleepy => _idle || !_live;
    public bool Offline { get; private set; }
    /// <summary>the bot has the site's commentary (the build carries it)</summary>
    public bool HasCommentary => _commentary is not null;
    public event Action? Changed;

    private HashSet<string>? _seen;
    private string? _game;
    private bool _live;
    private bool _idle;
    private readonly List<Remark> _queue = [];
    private bool _busy;
    private int _token;
    private bool _polling;
    private SpeechSynthesizer? _synth;
    private MediaPlayer? _player;
    private VoiceInformation? _voice;
    private readonly SynchronizationContext _ui;

    public DesktopBot(SiteClient site)
    {
        _site = site;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        try
        {
            using var s = typeof(DesktopBot).Assembly.GetManifestResourceStream("bot-commentary.js");
            if (s is not null)
            {
                _js = new Engine(o => o.TimeoutInterval(TimeSpan.FromSeconds(5)));
                _js.Execute(new StreamReader(s).ReadToEnd());
                _commentary = _js.GetValue("beloteCommentary");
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
        if (_polling) return;
        _polling = true;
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
            if (Offline || wasLive != _live)
            {
                Offline = false;
                Raise();
            }
        }
        catch (Exception e)
        {
            if (!Offline) Log.Write("bot: site: " + e.Message);
            Offline = true;
            Raise();
        }
        finally
        {
            _polling = false;
        }
    }

    private readonly object _jsLock = new();

    private List<Remark> Lines(string handsJson)
    {
        lock (_jsLock)
        {
            var text = _js!.Invoke(_commentary!, handsJson).AsString();
            return JsonSerializer.Deserialize<List<Remark>>(text, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        }
    }

    /// <summary>New lines wait in the queue; the first look at a game only says where it is now.</summary>
    private void Take(string game, List<Remark> remarks)
    {
        var all = remarks.Where(r => r.Side == "bottom" || r.Other is not null).ToList();
        if (_seen is null || _game != game)
        {
            _seen = all.Select(r => r.Key).ToHashSet();
            _game = game;
            var last = all.LastOrDefault(r => r.Side == "bottom");
            _queue.Clear();
            _queue.Add(new Remark($"join-{game}", "bottom",
                last is not null ? "Подключился к игре. Вот где мы сейчас." : "Подключился к игре. Ждём раздачу.",
                last is not null ? "Подключился к игре." : "Подключился к игре. Ждём раздачу.", "happy", null, null));
            if (last is not null) _queue.Add(last);
        }
        else
        {
            var fresh = all.Where(r => !_seen.Contains(r.Key)).ToList();
            if (fresh.Count == 0) return;
            foreach (var r in fresh) _seen.Add(r.Key);
            _queue.AddRange(fresh);
            // skip the oldest of the person's own lines first; the opponent's reactions cost nothing
            while (_queue.Count(q => q.Side == "bottom") > MaxQueue) _queue.RemoveAt(_queue.FindIndex(q => q.Side == "bottom"));
        }
        Pump();
    }

    private async void After(int ms, int token, Action action)
    {
        await Task.Delay(Math.Max(0, ms));
        if (token == _token) action();
    }

    private static int ReadTime(Remark r, int behind) => (int)(Math.Min(3200, Math.Max(1100, r.Text.Length * 36)) / (1 + behind * 0.5));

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
            var rate = Math.Min(2.8, (r.Rate ?? 1.6) + behind * 0.4);
            _ = SayAsync(r.Speech, rate, my, Done, () => After(ReadTime(r, behind) - (int)(Environment.TickCount64 - shown), my, Done));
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

    private async Task SayAsync(string text, double rate, int my, Action done, Action notSpoken)
    {
        try
        {
            _synth ??= new SpeechSynthesizer();
            _synth.Voice = _voice;
            _synth.Options.SpeakingRate = Math.Clamp(rate, 0.5, 6.0);
            _synth.Options.AudioPitch = 0.95;
            var stream = await _synth.SynthesizeTextToStreamAsync(text);
            if (my != _token || !Settings.Voice) return;
            if (_player is null)
            {
                _player = new MediaPlayer { AutoPlay = false };
                _player.MediaEnded += (_, _) => _ui.Post(_ => _ended?.Invoke(), null);
                _player.MediaFailed += (_, _) => _ui.Post(_ => _failed?.Invoke(), null);
            }
            _ended = () => { if (my == _token) done(); };
            _failed = () => { if (my == _token) notSpoken(); };
            _player.Source = MediaSource.CreateFromStream(stream, stream.ContentType);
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
            _player.Pause();
            _player.Source = null;
            _ended?.Invoke();
        }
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
        _player?.Dispose();
        _synth?.Dispose();
        _js?.Dispose();
    }
}
