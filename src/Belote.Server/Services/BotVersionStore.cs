using System.Text.Json;
using Belote.Engine;
using Belote.Server.Auth;

namespace Belote.Server.Services;

/// <summary>One saved set of the expert bot's settings (admin, settings popup → «Бот»).</summary>
public sealed record BotVersion(string Id, string Name, string Description, DateTimeOffset CreatedAt, ExpertOptions Options);

public sealed record BotVersionsDto(string ActiveId, IReadOnlyList<BotVersion> Versions);

/// <summary>
/// Versions of the built-in bot's settings, kept in <c>data/bot-versions.json</c>. Exactly one is active: every new game
/// against the built-in bot (expert, and the expert that plays for the "human style" bot) uses its settings.
/// On first start two versions are made: the settings the admin had saved until then, and the knockout champion K022.
/// </summary>
public sealed class BotVersionStore
{
    private sealed class Data
    {
        public string ActiveId { get; set; } = "";
        public List<BotVersion> Versions { get; set; } = [];
    }

    private readonly string _path;
    private readonly object _lock = new();
    private readonly Data _data;
    private readonly TimeProvider _time;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>The champion of the knockout of 100 candidates (docs/agents/tournament.md), on top of the engine defaults.</summary>
    public static readonly ExpertOptions K022 = ExpertOptions.Default with
    {
        BidMargin = 0.96, OpponentTakeThreshold = 5.85, OpponentChooseThreshold = 4.57, PlayInference = true, DiscardTemperature = 3.68,
        KeepLastTrumpMargin = 1.83, SpareTrumpMargin = 0, SafeTrumpMargin = 0.47, DrawTrumpMargin = 0, InfoSetTricks = 4,
    };

    public BotVersionStore(DataPaths paths, UserStore users, TimeProvider time, ILogger<BotVersionStore> log)
    {
        _time = time;
        _path = paths.File("bot-versions.json");
        Data? d = null;
        try
        {
            if (File.Exists(_path)) d = JsonSerializer.Deserialize<Data>(File.ReadAllText(_path), Json);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Cannot read {Path}", _path);
        }
        if (d is null || d.Versions.Count == 0)
        {
            var now = time.GetUtcNow();
            var first = new BotVersion(NewId(), "Версия 1", "Настройки бота, которые действовали до появления версий.", now,
                users.GetSettings(UserStore.AdminId).Expert ?? ExpertOptions.Default);
            var second = new BotVersion(NewId(), "Версия 2 (K022)",
                "Чемпион турнира на выбывание из 100 ботов (декабрь 2026): против бота по умолчанию +0,086 ± 0,069 очка за раздачу на 8000 играх.",
                now.AddSeconds(1), K022);
            d = new Data { ActiveId = first.Id, Versions = [first, second] };
            _data = d;
            Save();
        }
        else
        {
            _data = d;
            if (_data.Versions.All(v => v.Id != _data.ActiveId)) _data.ActiveId = _data.Versions[0].Id;
        }
    }

    private static string NewId() => Guid.NewGuid().ToString("N")[..10];

    public BotVersionsDto List()
    {
        lock (_lock) return new(_data.ActiveId, _data.Versions.OrderBy(v => v.CreatedAt).ToList());
    }

    /// <summary>The settings of the active version (for a new built-in bot).</summary>
    public ExpertOptions Active
    {
        get
        {
            lock (_lock) return (_data.Versions.FirstOrDefault(v => v.Id == _data.ActiveId)?.Options ?? ExpertOptions.Default).Clamped();
        }
    }

    public (BotVersion? Version, string? Error) Create(string? name, string? description, ExpertOptions? options)
    {
        if (Check(name, description) is { } e) return (null, e);
        lock (_lock)
        {
            var v = new BotVersion(NewId(), name!.Trim(), (description ?? "").Trim(), _time.GetUtcNow(), (options ?? ExpertOptions.Default).Clamped());
            _data.Versions.Add(v);
            Save();
            return (v, null);
        }
    }

    public string? Update(string id, string? name, string? description, ExpertOptions? options)
    {
        if (Check(name, description) is { } e) return e;
        lock (_lock)
        {
            var i = _data.Versions.FindIndex(v => v.Id == id);
            if (i < 0) return "Версия не найдена.";
            var v = _data.Versions[i];
            _data.Versions[i] = v with { Name = name!.Trim(), Description = (description ?? "").Trim(), Options = (options ?? v.Options).Clamped() };
            Save();
            return null;
        }
    }

    public string? Activate(string id)
    {
        lock (_lock)
        {
            if (_data.Versions.All(v => v.Id != id)) return "Версия не найдена.";
            _data.ActiveId = id;
            Save();
            return null;
        }
    }

    public string? Delete(string id)
    {
        lock (_lock)
        {
            if (id == _data.ActiveId) return "Активную версию удалить нельзя: сначала сделайте активной другую.";
            if (_data.Versions.RemoveAll(v => v.Id == id) == 0) return "Версия не найдена.";
            Save();
            return null;
        }
    }

    private static string? Check(string? name, string? description) =>
        string.IsNullOrWhiteSpace(name) ? "Введите имя версии."
        : name.Trim().Length > 80 ? "Имя версии: не длиннее 80 символов."
        : description is { Length: > 1000 } ? "Описание: не длиннее 1000 символов."
        : null;

    private void Save() => File.WriteAllText(_path, JsonSerializer.Serialize(_data, Json));
}
