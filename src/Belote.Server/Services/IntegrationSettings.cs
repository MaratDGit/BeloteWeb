using System.Text.Json;
using Belote.Server.Auth;

namespace Belote.Server.Services;

/// <summary>Server-wide integration settings (admin only), kept in <c>data/integrations.json</c>.</summary>
public sealed class IntegrationData
{
    public string TelegramToken { get; set; } = "";
    /// <summary>The chat that gets results and may use the keyword (bound by the keyword when empty).</summary>
    public string TelegramChatId { get; set; } = "";
    public bool TelegramNotify { get; set; } = true;
    /// <summary>A message with exactly this text opens the tunnel and answers with the link.</summary>
    public string TelegramKeyword { get; set; } = "";
    /// <summary>How long a tunnel stays open (minutes, 0 = until stopped).</summary>
    public int TunnelMinutes { get; set; } = 60;
}

public sealed class IntegrationSettings(DataPaths paths, ILogger<IntegrationSettings> log)
{
    private readonly string _path = paths.File("integrations.json");
    private readonly object _lock = new();
    private IntegrationData? _data;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public IntegrationData Get()
    {
        lock (_lock)
        {
            if (_data is null)
            {
                try { _data = File.Exists(_path) ? JsonSerializer.Deserialize<IntegrationData>(File.ReadAllText(_path), Json) : null; }
                catch (Exception ex) { log.LogError(ex, "Cannot read {Path}", _path); }
                _data ??= new();
            }
            return _data;
        }
    }

    public void Update(Action<IntegrationData> change)
    {
        lock (_lock)
        {
            var d = Get();
            change(d);
            File.WriteAllText(_path, JsonSerializer.Serialize(d, Json));
        }
    }
}
