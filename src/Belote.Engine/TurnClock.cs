namespace Belote.Engine;

/// <summary>
/// Per-player move clock: <see cref="RuleSet.MoveSeconds"/> for each move, then the match reserve
/// (<see cref="RuleSet.ReserveSeconds"/>) drains. Pure: the caller passes the current time, so it is testable and
/// the server decides when to look at it.
/// </summary>
public sealed record TurnClock(int? Seat, DateTimeOffset TurnStarted, TimeSpan[] Reserve)
{
    public static TurnClock Start(RuleSet rules, int? seat, DateTimeOffset now) =>
        new(seat, now, [TimeSpan.FromSeconds(rules.ReserveSeconds), TimeSpan.FromSeconds(rules.ReserveSeconds)]);

    /// <summary>The seat to act has changed (or acted again): charge the elapsed time and restart the move timer.</summary>
    public TurnClock NextTurn(RuleSet rules, int? seat, DateTimeOffset now)
    {
        var reserve = (TimeSpan[])Reserve.Clone();
        if (Seat is { } s) reserve[s] = RemainingReserve(rules, s, now);
        return new TurnClock(seat, now, reserve);
    }

    /// <summary>Reserve left for a seat at <paramref name="now"/> (only the acting seat's reserve runs).</summary>
    public TimeSpan RemainingReserve(RuleSet rules, int seat, DateTimeOffset now)
    {
        if (Seat != seat) return Reserve[seat];
        var over = now - TurnStarted - TimeSpan.FromSeconds(rules.MoveSeconds);
        var left = over > TimeSpan.Zero ? Reserve[seat] - over : Reserve[seat];
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>Time left in the current move before the reserve starts.</summary>
    public TimeSpan RemainingMove(RuleSet rules, DateTimeOffset now)
    {
        var left = TimeSpan.FromSeconds(rules.MoveSeconds) - (now - TurnStarted);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>The acting seat has used its move time and its whole reserve.</summary>
    public bool IsFlagged(RuleSet rules, DateTimeOffset now) =>
        Seat is { } s && RemainingReserve(rules, s, now) <= TimeSpan.Zero;
}
