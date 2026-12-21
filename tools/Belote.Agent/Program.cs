namespace Belote.Agent;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // One agent per computer: a second start (also the one after an update) just ends.
        using var mutex = new Mutex(true, "Belote.Agent.SingleInstance" + (AgentConfig.TestRun ? ".test" : ""), out var first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
    }
}
