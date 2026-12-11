using Belote.Engine;

namespace Belote.Engine.Tests;

public class TurnClockTests
{
    private static readonly RuleSet Rules = RuleSet.Default with { MoveSeconds = 30, ReserveSeconds = 240 };
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Move_time_does_not_touch_reserve()
    {
        var c = TurnClock.Start(Rules, 0, T0);
        Assert.Equal(TimeSpan.FromSeconds(240), c.RemainingReserve(Rules, 0, T0.AddSeconds(25)));
        Assert.Equal(TimeSpan.FromSeconds(5), c.RemainingMove(Rules, T0.AddSeconds(25)));
        Assert.False(c.IsFlagged(Rules, T0.AddSeconds(29)));
    }

    [Fact]
    public void Overtime_drains_reserve_and_is_kept_for_next_turns()
    {
        var c = TurnClock.Start(Rules, 0, T0);
        c = c.NextTurn(Rules, 1, T0.AddSeconds(100)); // 70 s of reserve used
        Assert.Equal(TimeSpan.FromSeconds(170), c.Reserve[0]);
        Assert.Equal(TimeSpan.FromSeconds(240), c.RemainingReserve(Rules, 1, T0.AddSeconds(110)));
    }

    [Fact]
    public void Flagged_when_reserve_is_gone()
    {
        var c = TurnClock.Start(Rules, 1, T0);
        Assert.False(c.IsFlagged(Rules, T0.AddSeconds(269)));
        Assert.True(c.IsFlagged(Rules, T0.AddSeconds(270)));
    }
}
