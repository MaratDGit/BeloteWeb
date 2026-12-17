using System.Security.Cryptography;
using System.Text.Json;
using Belote.Server.Auth;

namespace Belote.Server.Services;

/// <summary>One computer's key for the desktop agent (only the hash is kept).</summary>
public sealed record AgentToken(string Hash, string UserId, string UserName, DateTimeOffset Created);

/// <summary>The agent build the site hands out (published by <c>scripts/publish-agent.ps1</c> into <c>data/agent</c>).</summary>
public sealed record AgentBuild(string Version, long Size, string Sha256);

public sealed record AgentDevice(string Machine, string Version, DateTimeOffset LastSeen);

/// <summary>
/// Keys of the desktop agent (one per downloaded copy, at most <see cref="MaxPerUser"/> per user: a new download retires the
/// oldest), the published build (<c>data/agent/BeloteAgent.exe</c> + <c>version.txt</c>) and who was seen lately (memory).
/// </summary>
public sealed class AgentStore(DataPaths paths, ILogger<AgentStore> log)
{
    public const int MaxPerUser = 10;
    private readonly string _tokensPath = paths.File("agent-tokens.json");
    private readonly string _dir = paths.File("agent");
    private readonly object _lock = new();
    private List<AgentToken>? _tokens;
    private readonly Dictionary<string, AgentDevice> _seen = [];
    private (DateTime Stamp, AgentBuild Build)? _build;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string ExePath => Path.Combine(_dir, "BeloteAgent.exe");

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));

    private List<AgentToken> Tokens()
    {
        if (_tokens is not null) return _tokens;
        try { _tokens = File.Exists(_tokensPath) ? JsonSerializer.Deserialize<List<AgentToken>>(File.ReadAllText(_tokensPath), Json) ?? [] : []; }
        catch (Exception ex)
        {
            log.LogError(ex, "Cannot read {Path}", _tokensPath);
            _tokens = [];
        }
        return _tokens;
    }

    private void Save()
    {
        try { File.WriteAllText(_tokensPath, JsonSerializer.Serialize(_tokens, Json)); }
        catch (Exception ex) { log.LogError(ex, "Cannot write {Path}", _tokensPath); }
    }

    /// <summary>A new key for a computer of this user (shown once, inside the downloaded zip).</summary>
    public string NewToken(AuthUser user, DateTimeOffset now)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        lock (_lock)
        {
            var all = Tokens();
            all.Add(new AgentToken(Hash(token), user.Id, user.Username, now));
            var mine = all.Where(t => t.UserId == user.Id).OrderBy(t => t.Created).ToList();
            foreach (var old in mine.Take(Math.Max(0, mine.Count - MaxPerUser))) all.Remove(old);
            Save();
        }
        return token;
    }

    public AgentToken? Find(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        var h = Hash(token);
        lock (_lock) return Tokens().FirstOrDefault(t => t.Hash == h);
    }

    public void Ping(AgentToken t, string machine, string version, DateTimeOffset now)
    {
        lock (_lock) _seen[t.Hash] = new AgentDevice(machine.Length > 40 ? machine[..40] : machine, version.Length > 20 ? version[..20] : version, now);
    }

    /// <summary>Computers of this user that reported in (this run of the server) + how many keys exist.</summary>
    public (int Keys, IReadOnlyList<AgentDevice> Devices) Devices(string userId)
    {
        lock (_lock)
        {
            var mine = Tokens().Where(t => t.UserId == userId).ToList();
            return (mine.Count, mine.Where(t => _seen.ContainsKey(t.Hash)).Select(t => _seen[t.Hash]).OrderByDescending(d => d.LastSeen).ToList());
        }
    }

    /// <summary>The published build, or null when none was published.</summary>
    public AgentBuild? Build()
    {
        try
        {
            var info = new FileInfo(ExePath);
            var versionFile = Path.Combine(_dir, "version.txt");
            if (!info.Exists || !File.Exists(versionFile)) return null;
            lock (_lock)
            {
                if (_build is { } b && b.Stamp == info.LastWriteTimeUtc) return b.Build;
                using var s = info.OpenRead();
                var build = new AgentBuild(File.ReadAllText(versionFile).Trim(), info.Length, Convert.ToHexString(SHA256.HashData(s)));
                _build = (info.LastWriteTimeUtc, build);
                return build;
            }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Cannot read the agent build");
            return null;
        }
    }
}
