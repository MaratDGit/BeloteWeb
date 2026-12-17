using System.Text.Json;

namespace Belote.Agent;

/// <summary>What the agent sees in the Chrome it opened: which known card site is open, and whether its game is.</summary>
public sealed record SiteStatus(string Site, bool GameOpen)
{
    public string Text => GameOpen ? $"{Site}: игра Блот открыта" : $"{Site}: сайт открыт";
}

/// <summary>
/// Recognises a known site from the list of Chrome's tabs and frames (<c>http://127.0.0.1:9222/json</c>: type, url).
/// Only hosts are looked at; addresses (they hold session tokens) are never stored or logged. Pure, covered by tests
/// (the file is linked into the test project). New sites are added to <see cref="Known"/>.
/// </summary>
public static class SiteDetect
{
    private sealed record Known(string Name, string[] SiteHosts, string[] GameHosts);

    private static readonly Known[] Sites =
    [
        // Totogaming: the site itself; the Blot game runs in a frame of the games provider (gameKindId=15 or /game/15 is Blot).
        new("Totogaming", ["totogaming.am"], ["skillgames-p2p.bet"]),
    ];

    private static bool HostIs(string host, string[] names) =>
        names.Any(n => host.Equals(n, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + n, StringComparison.OrdinalIgnoreCase));

    /// <summary>The best match among all targets, or null when no known site is open.</summary>
    public static SiteStatus? Detect(string targetsJson)
    {
        SiteStatus? best = null;
        try
        {
            using var doc = JsonDocument.Parse(targetsJson);
            foreach (var t in doc.RootElement.EnumerateArray())
            {
                var type = t.TryGetProperty("type", out var ty) ? ty.GetString() : null;
                if (type is not ("page" or "iframe")) continue;
                if (!t.TryGetProperty("url", out var u) || !Uri.TryCreate(u.GetString(), UriKind.Absolute, out var uri)) continue;
                foreach (var s in Sites)
                {
                    if (HostIs(uri.Host, s.GameHosts))
                    {
                        var blot = uri.Query.Contains("gameKindId=15", StringComparison.OrdinalIgnoreCase) || uri.AbsolutePath.Contains("/game/15", StringComparison.OrdinalIgnoreCase);
                        if (blot || best is null) best = new SiteStatus(s.Name, GameOpen: blot);
                    }
                    else if (HostIs(uri.Host, s.SiteHosts) && best is null) best = new SiteStatus(s.Name, GameOpen: false);
                }
            }
        }
        catch (JsonException) { /* not a list: nothing found */ }
        return best;
    }
}
