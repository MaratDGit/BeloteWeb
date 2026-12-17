using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Belote.Server.Auth;

public static class Roles
{
    public const string Admin = "admin";
    public const string User = "user";
}

/// <summary>Defaults of the game form of one user (the lobby starts from them). Mirrors the web client's GameSettings + bot.</summary>
public sealed record UserGameSettings(int TargetScore = 51, bool CombinationsEnabled = true, bool FourOfAKindEnabled = true,
    bool HundredEnabled = true, int MoveSeconds = 30, int ReserveSeconds = 240, string Bot = "expert", Belote.Engine.ExpertOptions? Expert = null,
    bool AllowNoTrump = true);

public sealed class UserRecord
{
    public string Id { get; set; } = "";
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Salt { get; set; } = "";
    public bool Disabled { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public UserGameSettings Settings { get; set; } = new();
}

/// <summary>The signed-in person: a stored user or the admin from configuration (Admin:Username / Admin:Password).</summary>
public sealed record AuthUser(string Id, string Username, string Role);

public sealed record AdminUserDto(string Id, string Username, bool Disabled, DateTimeOffset CreatedAt, bool IsAdmin);

/// <summary>
/// Users are kept in <c>data/users.json</c> (passwords as PBKDF2 hashes). The admin is not stored: its name and password
/// come from configuration, so the password lives in one place (<c>appsettings.json</c> → <c>Admin:Password</c>).
/// </summary>
public sealed class UserStore
{
    public const string AdminId = "admin";

    private readonly string _path;
    private readonly object _lock = new();
    private readonly List<UserRecord> _users;
    private readonly string _adminName;
    private readonly string _adminPassword;
    private readonly ILogger<UserStore> _log;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public UserStore(IConfiguration config, DataPaths paths, ILogger<UserStore> log)
    {
        _log = log;
        _path = paths.File("users.json");
        _adminName = (config["Admin:Username"] is { Length: > 0 } n ? n : "admin").Trim();
        _adminPassword = config["Admin:Password"] ?? "";
        _users = Load();
        if (_adminPassword.Length == 0)
            log.LogWarning("Admin password is not set: write it to appsettings.json → Admin:Password (or appsettings.Local.json, or the Admin__Password environment variable). Admin login is disabled until then.");
    }

    public string AdminName => _adminName;
    public bool AdminConfigured => _adminPassword.Length > 0;

    private List<UserRecord> Load()
    {
        try
        {
            if (File.Exists(_path)) return JsonSerializer.Deserialize<List<UserRecord>>(File.ReadAllText(_path), Json) ?? [];
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Cannot read {Path}", _path);
        }
        return [];
    }

    private void Save() => File.WriteAllText(_path, JsonSerializer.Serialize(_users, Json));

    // ------------------------------------------------------------ passwords

    private static string Hash(string password, string salt) =>
        Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(salt), 120_000, HashAlgorithmName.SHA256, 32));

    private static bool Same(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));

    /// <summary>Checks the credentials. Error is a Russian message for the login page.</summary>
    public (AuthUser? User, string? Error) Check(string username, string password)
    {
        username = username.Trim();
        if (username.Equals(_adminName, StringComparison.OrdinalIgnoreCase))
        {
            if (!AdminConfigured) return (null, "Пароль админа не задан: впишите его в appsettings.json → Admin:Password.");
            return Same(password, _adminPassword) ? (new AuthUser(AdminId, _adminName, Roles.Admin), null) : (null, "Неверное имя или пароль.");
        }
        UserRecord? u;
        lock (_lock) u = _users.FirstOrDefault(x => x.Username.Equals(username, StringComparison.OrdinalIgnoreCase));
        // Hash even for an unknown name so the answer takes the same time.
        var salt = u?.Salt ?? Convert.ToBase64String(new byte[16]);
        var ok = Same(Hash(password, salt), u?.PasswordHash ?? "x") && u is not null;
        if (!ok) return (null, "Неверное имя или пароль.");
        if (u!.Disabled) return (null, "Пользователь остановлен администратором.");
        return (new AuthUser(u.Id, u.Username, Roles.User), null);
    }

    // ------------------------------------------------------------ lookup

    /// <summary>The user behind an id if it still exists and is not stopped.</summary>
    public AuthUser? Find(string id)
    {
        if (id == AdminId) return AdminConfigured ? new AuthUser(AdminId, _adminName, Roles.Admin) : null;
        lock (_lock)
        {
            var u = _users.FirstOrDefault(x => x.Id == id);
            return u is null || u.Disabled ? null : new AuthUser(u.Id, u.Username, Roles.User);
        }
    }

    /// <summary>The id of the account with this name (any state), or null.</summary>
    public string? IdByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim();
        if (name.Equals(_adminName, StringComparison.OrdinalIgnoreCase)) return AdminId;
        lock (_lock) return _users.FirstOrDefault(x => x.Username.Equals(name, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    public string? NameOf(string id) => id == AdminId ? _adminName : Snapshot(id)?.Username;

    private UserRecord? Snapshot(string id)
    {
        lock (_lock) return _users.FirstOrDefault(x => x.Id == id);
    }

    public IReadOnlyList<AdminUserDto> List()
    {
        lock (_lock)
            return [new(AdminId, _adminName, false, DateTimeOffset.MinValue, true),
                .. _users.OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase).Select(u => new AdminUserDto(u.Id, u.Username, u.Disabled, u.CreatedAt, false))];
    }

    // ------------------------------------------------------------ admin operations (Russian errors)

    public static string? CheckName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? "Введите имя пользователя."
        : name.Trim().Length is < 2 or > 30 ? "Имя: от 2 до 30 символов."
        : name.Trim().Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) ? "В имени не должно быть пробелов."
        : null;

    public static string? CheckPassword(string? pw) => string.IsNullOrEmpty(pw) || pw.Length < 4 ? "Пароль: минимум 4 символа." : pw.Length > 100 ? "Пароль слишком длинный." : null;

    public (AdminUserDto? User, string? Error) Add(string? username, string? password)
    {
        if (CheckName(username) is { } e1) return (null, e1);
        if (CheckPassword(password) is { } e2) return (null, e2);
        username = username!.Trim();
        lock (_lock)
        {
            if (username.Equals(_adminName, StringComparison.OrdinalIgnoreCase) || _users.Any(x => x.Username.Equals(username, StringComparison.OrdinalIgnoreCase)))
                return (null, "Такой пользователь уже есть.");
            var salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
            var u = new UserRecord { Id = Guid.NewGuid().ToString("N")[..12], Username = username, Salt = salt, PasswordHash = Hash(password!, salt), CreatedAt = DateTimeOffset.UtcNow };
            _users.Add(u);
            Save();
            return (new AdminUserDto(u.Id, u.Username, false, u.CreatedAt, false), null);
        }
    }

    public string? SetPassword(string id, string? password)
    {
        if (CheckPassword(password) is { } e) return e;
        lock (_lock)
        {
            var u = _users.FirstOrDefault(x => x.Id == id);
            if (u is null) return "Пользователь не найден.";
            u.Salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
            u.PasswordHash = Hash(password!, u.Salt);
            Save();
            return null;
        }
    }

    public string? SetDisabled(string id, bool disabled)
    {
        lock (_lock)
        {
            var u = _users.FirstOrDefault(x => x.Id == id);
            if (u is null) return "Пользователь не найден (админа остановить нельзя).";
            u.Disabled = disabled;
            Save();
            return null;
        }
    }

    public string? Remove(string id)
    {
        lock (_lock)
        {
            if (_users.RemoveAll(x => x.Id == id) == 0) return "Пользователь не найден (админа удалить нельзя).";
            Save();
            return null;
        }
    }

    // ------------------------------------------------------------ per-user default game settings

    private readonly ConcurrentDictionary<string, UserGameSettings> _adminSettings = new();
    private string AdminSettingsPath => Path.Combine(Path.GetDirectoryName(_path)!, "admin-settings.json");

    /// <summary>The saved defaults of a user; the expert bot's options are always filled in (defaults when never saved).</summary>
    public UserGameSettings GetSettings(string id)
    {
        var s = Read(id);
        return s with { Expert = (s.Expert ?? Belote.Engine.ExpertOptions.Default).Clamped() };
    }

    private UserGameSettings Read(string id)
    {
        if (id == AdminId)
        {
            try
            {
                if (File.Exists(AdminSettingsPath)) return JsonSerializer.Deserialize<UserGameSettings>(File.ReadAllText(AdminSettingsPath), Json) ?? new();
            }
            catch { /* defaults */ }
            return new();
        }
        return Snapshot(id)?.Settings ?? new();
    }

    public string? SetSettings(string id, UserGameSettings s)
    {
        // The bot's inner settings are the admin's: everybody else plays against the default bot.
        s = s with { Expert = id == AdminId ? (s.Expert ?? Belote.Engine.ExpertOptions.Default).Clamped() : Belote.Engine.ExpertOptions.Default };
        if (s.TargetScore is not (51 or 101 or 201)) return "Счёт: игра до 51, 101 или 201.";
        if (s.MoveSeconds is < 10 or > 60) return "Время на ход: от 10 до 60 секунд.";
        if (s.ReserveSeconds is < 0 or > 900) return "Запас времени: от 0 до 900 секунд.";
        if (!Belote.Engine.Bots.Names.Contains(s.Bot)) return "Неизвестный бот.";
        if (id == AdminId)
        {
            File.WriteAllText(AdminSettingsPath, JsonSerializer.Serialize(s, Json));
            return null;
        }
        lock (_lock)
        {
            var u = _users.FirstOrDefault(x => x.Id == id);
            if (u is null) return "Пользователь не найден.";
            u.Settings = s;
            Save();
            return null;
        }
    }
}

/// <summary>Folder for the server's own files (users, integrations, played-games log). <c>Data:Dir</c>, default <c>data</c> next to the app.</summary>
public sealed class DataPaths
{
    private readonly string _dir;

    public DataPaths(IConfiguration config, IHostEnvironment env)
    {
        _dir = config["Data:Dir"] is { Length: > 0 } d ? Path.GetFullPath(d, env.ContentRootPath) : Path.Combine(env.ContentRootPath, "data");
        Directory.CreateDirectory(_dir);
    }

    public string File(string name) => Path.Combine(_dir, name);
}

/// <summary>Login sessions (cookie → user id), in memory: a server restart signs everybody out.</summary>
public sealed class SessionStore
{
    private readonly ConcurrentDictionary<string, (string UserId, DateTimeOffset Expires)> _sessions = new();
    private readonly ConcurrentDictionary<string, (int Fails, DateTimeOffset Until)> _fails = new();
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    public string Create(string userId)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        _sessions[token] = (userId, DateTimeOffset.UtcNow + Lifetime);
        return token;
    }

    public string? UserId(string? token)
    {
        if (string.IsNullOrEmpty(token) || !_sessions.TryGetValue(token, out var s)) return null;
        if (s.Expires < DateTimeOffset.UtcNow) { _sessions.TryRemove(token, out _); return null; }
        return s.UserId;
    }

    public void Remove(string? token)
    {
        if (!string.IsNullOrEmpty(token)) _sessions.TryRemove(token, out _);
    }

    public void RemoveUser(string userId)
    {
        foreach (var kv in _sessions.Where(kv => kv.Value.UserId == userId)) _sessions.TryRemove(kv.Key, out _);
    }

    /// <summary>Seconds to wait before another attempt (0 = allowed). 5 failures in a row lock the name for a minute.</summary>
    public int LockedSeconds(string key)
    {
        if (_fails.TryGetValue(key, out var f) && f.Fails >= 5 && f.Until > DateTimeOffset.UtcNow) return (int)(f.Until - DateTimeOffset.UtcNow).TotalSeconds + 1;
        return 0;
    }

    public void Failed(string key) =>
        _fails.AddOrUpdate(key, (1, DateTimeOffset.UtcNow.AddMinutes(1)), (_, f) => (f.Fails + 1, DateTimeOffset.UtcNow.AddMinutes(1)));

    public void Succeeded(string key) => _fails.TryRemove(key, out _);
}
