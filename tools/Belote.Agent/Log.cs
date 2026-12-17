namespace Belote.Agent;

/// <summary>A small log in <c>%APPDATA%\BeloteAgent\agent.log</c> (what the agent noticed; no addresses, no keys). Cut at 200 KB.</summary>
public static class Log
{
    private static readonly object Lock = new();
    private static string PathName => Path.Combine(AgentConfig.Folder, "agent.log");

    public static void Write(string text)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(AgentConfig.Folder);
                var f = new FileInfo(PathName);
                if (f.Exists && f.Length > 200_000) File.Delete(PathName);
                File.AppendAllText(PathName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
            }
        }
        catch { /* the log is a convenience */ }
    }
}
