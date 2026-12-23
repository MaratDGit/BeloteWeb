namespace Belote.Live;

/// <summary>A condition of a game in the hall's table: the icon's class (<c>icon-Boy</c>) and its tooltip.</summary>
public sealed record HallCondition(string? Icon, string? Text);

/// <summary>
/// One created game in the hall of the other site, texts as the page shows them. <paramref name="Status"/> is the page's own
/// <c>data-status</c>: "3" = waits for an opponent, "4" = being played.
/// </summary>
public sealed record HallRow(string? Status, string? Type, string? Time, string? Target, string? Player1, string? Score, string? Player2,
    IReadOnlyList<HallCondition>? Conditions, string? Stake);

/// <summary>A popup over the hall that names a player: its title, how many buttons it has, the IDs in it, its text.</summary>
public sealed record HallPopup(string? Title, int Buttons, IReadOnlyList<string>? Ids, string? Text);

/// <summary>A game of the person's own history on the other site: its ID, the opponent's («101053791/1»), the stake («1,000»), the win («1,920», «-» =
/// lost) and what the lucky spin made of the win («x4/7680», «-» = none).</summary>
public sealed record HallPast(string? Game, string? Opponent, string? Stake = null, string? Win = null, string? Spin = null);

/// <param name="Tables">the page's own number of tables</param>
/// <param name="Filters">the switches that are on in the page: they hide games from its table</param>
/// <param name="Rows">null: the table is not on the page (only a popup)</param>
/// <param name="Popups">for <see cref="OpponentTracker"/> only, never shown to others</param>
/// <param name="History">the person's history page (agent 0.6.6+), for the opponents' IDs; never shown to others</param>
/// <param name="Watched">the row the person opened to watch (agent 0.6.9+), for <see cref="WatchTracker"/>; never shown to others</param>
public sealed record HallTable(int? Tables, IReadOnlyList<string>? Filters, IReadOnlyList<HallRow>? Rows, IReadOnlyList<HallPopup>? Popups = null,
    IReadOnlyList<HallPast>? History = null, HallWatch? Watched = null);

/// <param name="Live">the table came within <see cref="HallBoard.LiveFor"/></param>
/// <param name="Table">null when nothing changed since the revision the caller has</param>
public sealed record HallState(long Rev, bool Live, DateTimeOffset Updated, HallTable? Table);

/// <summary>
/// The latest table of created games of the other site, per agent that reads it (memory only). The hall is the same for
/// everybody, so everybody gets one table: a live one before an old one, then the fullest (filters hide games). Time is passed in.
/// </summary>
public sealed class HallBoard
{
    public static readonly TimeSpan LiveFor = TimeSpan.FromSeconds(12);
    public const int MaxRows = 300;

    private sealed record Source(HallTable Table, string Json, long Rev, DateTimeOffset Updated);

    private readonly object _lock = new();
    private readonly Dictionary<string, Source> _sources = [];
    private long _rev;

    /// <param name="json">the table as text: another text = a new revision</param>
    public void Update(string userId, HallTable table, string json, DateTimeOffset now)
    {
        lock (_lock)
        {
            // revisions keep growing over a restart of the site, so an open page never takes a new table for its old one
            if (_rev == 0) _rev = now.ToUnixTimeMilliseconds();
            _sources[userId] = _sources.TryGetValue(userId, out var s) && s.Json == json
                ? s with { Updated = now }
                : new Source(table, json, ++_rev, now);
        }
    }

    /// <summary>The table to show, or null when no agent has sent one since the start of the site.</summary>
    public HallState? Current(DateTimeOffset now, long? since = null)
    {
        lock (_lock)
        {
            var live = _sources.Where(s => now - s.Value.Updated < LiveFor).ToList();
            var best = live.Count > 0
                ? live.OrderByDescending(s => s.Value.Table.Rows?.Count ?? 0).ThenBy(s => s.Key, StringComparer.Ordinal).First().Value
                : _sources.Values.MaxBy(s => s.Updated);
            return best is null ? null : new HallState(best.Rev, live.Count > 0, best.Updated, since == best.Rev ? null : best.Table);
        }
    }
}
