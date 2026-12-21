using System.Text.Json;

namespace Belote.Agent;

/// <summary>
/// Where the site is and this computer's key. The zip from the site holds <c>agent.json</c> next to the exe; it is copied to
/// <c>%APPDATA%\BeloteAgent</c> on the first start, so the exe may be moved or replaced afterwards.
/// </summary>
public sealed record AgentConfig(string Server, string Token)
{
    /// <summary>The agent's folder; a test run may set another one (BELOTE_AGENT_FOLDER), so the person's agent is not touched.</summary>
    public static string Folder => Environment.GetEnvironmentVariable("BELOTE_AGENT_FOLDER") is { Length: > 0 } test
        ? test
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BeloteAgent");

    /// <summary>True in a test run (another folder): no agent.json is taken from beside the exe.</summary>
    public static bool TestRun => Environment.GetEnvironmentVariable("BELOTE_AGENT_FOLDER") is { Length: > 0 };
    private static string Saved => Path.Combine(Folder, "agent.json");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static AgentConfig? Load()
    {
        Directory.CreateDirectory(Folder);
        var beside = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? ".", "agent.json");
        if (!TestRun && File.Exists(beside))
        {
            try
            {
                if (Read(beside) is { } fresh)
                {
                    File.WriteAllText(Saved, JsonSerializer.Serialize(fresh, Json));
                    return fresh;
                }
            }
            catch { /* fall back to the saved copy */ }
        }
        return File.Exists(Saved) ? Read(Saved) : null;
    }

    private static AgentConfig? Read(string path)
    {
        var c = JsonSerializer.Deserialize<AgentConfig>(File.ReadAllText(path), Json);
        return c is { Server.Length: > 0, Token.Length: > 0 } ? c with { Server = c.Server.TrimEnd('/') } : null;
    }
}
