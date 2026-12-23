namespace Belote.Live;

/// <summary>The row of the hall's table whose «watch» button the person pressed last (agent 0.6.9+). <paramref name="At"/>: when, by the page's clock (ms); it tells one press from another.</summary>
public sealed record HallWatch(long At, string? Player1, string? Player2, string? Score = null, string? Stake = null);

/// <summary>The players of a watched game: the IDs of the one below and the one above; <see cref="Stake"/> null = not seen.</summary>
public sealed record WatchedPlayers(string Bottom, string Top)
{
    public decimal? Stake { get; init; }
}

/// <summary>
/// Who plays the games one person watches as a guest on the other site. The card table calls the players P1 and P2, the row of the hall's
/// table the person opened it from has their IDs. The row belongs to the guest table that opens right after the press, and its score
/// must fit that table's. Hidden players («incognito» games have no IDs in the row) and unclear cases give nothing. Pure: time is passed in.
/// </summary>
public sealed class WatchTracker
{
    /// <summary>A table opens at most this long after the press.</summary>
    public static readonly TimeSpan OpensIn = TimeSpan.FromSeconds(45);
    /// <summary>The press may reach the site a moment after the table it opened.</summary>
    public static readonly TimeSpan LateBy = TimeSpan.FromSeconds(5);

    private (HallWatch Row, DateTimeOffset Seen)? _press;
    private long _lastPress;
    private (string Name, DateTimeOffset Start, int? Bottom, int? Top)? _open; // a guest table whose players are not known

    /// <summary>The person watches this game now (its score as the first frame shows it).</summary>
    public WatchedPlayers? TableOpened(string name, int? bottom, int? top, DateTimeOffset now)
    {
        var press = _press;
        _press = null; // one press = one table
        var found = press is { } p && now - p.Seen <= OpensIn ? Players(p.Row, bottom, top) : null;
        _open = found is null ? (name, now, bottom, top) : null;
        return found;
    }

    /// <summary>Another kind of table (the person's own game, a replay).</summary>
    public void OtherTable()
    {
        _press = null;
        _open = null;
    }

    /// <summary>The hall page says which row was pressed (the same press comes many times). Returns the players of the table open already.</summary>
    public (string Game, WatchedPlayers Players)? Pressed(HallWatch? row, DateTimeOffset now)
    {
        if (row is null || row.At == _lastPress) return null;
        _lastPress = row.At;
        if (_open is { } o && now - o.Start <= LateBy && Players(row, o.Bottom, o.Top) is { } found)
        {
            _open = null;
            return (o.Name, found);
        }
        _press = (row, now);
        return null;
    }

    private static WatchedPlayers? Players(HallWatch row, int? bottom, int? top)
    {
        if (!OpponentTracker.IsId(row.Player1) || !OpponentTracker.IsId(row.Player2)) return null;
        var (a, b) = (OpponentTracker.Key(row.Player1!), OpponentTracker.Key(row.Player2!));
        if (a == b) return null;
        var stake = OpponentTracker.Money(row.Stake);
        var parts = (row.Score ?? "").Split('-');
        if (parts.Length == 2 && int.TryParse(parts[0], out var one) && int.TryParse(parts[1], out var two) && bottom is { } x && top is { } y)
        {
            // Player 1 is P1, the one below; the score says so when it fits only the other way round
            if (!Fits(one, two, x, y))
                return Fits(two, one, x, y) ? new(b, a) { Stake = stake } : null;
        }
        return new(a, b) { Stake = stake };
    }

    /// <summary>The same match a little earlier or later: scores only grow, so both sides differ the same way.</summary>
    private static bool Fits(int one, int two, int bottom, int top) => (bottom >= one && top >= two) || (bottom <= one && top <= two);
}
