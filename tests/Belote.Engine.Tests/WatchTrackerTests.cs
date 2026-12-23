using Belote.Live;

namespace Belote.Engine.Tests;

public class WatchTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset At(double s) => T0.AddSeconds(s);
    private static HallWatch Row(long at, string score = "12-30", string p1 = "100000001/1", string p2 = "100000002/1") => new(at, p1, p2, score, "1,000/ 2,000");
    private static readonly WatchedPlayers Straight = new("100000001", "100000002") { Stake = 1000 };
    private static readonly WatchedPlayers Swapped = new("100000002", "100000001") { Stake = 1000 };

    [Fact]
    public void TheTableThatOpensAfterThePressHasTheRowsPlayers()
    {
        var t = new WatchTracker();
        Assert.Null(t.Pressed(Row(1), At(0)));
        Assert.Equal(Straight, t.TableOpened("1", 12, 30, At(3)));
        Assert.Null(t.Pressed(Row(1), At(4))); // the same press told again
        Assert.Null(t.TableOpened("2", 12, 30, At(10))); // one press = one table
    }

    [Theory]
    [InlineData(20, 45, true)] // a hand ended meanwhile
    [InlineData(5, 30, true)] // the table is a hand behind the hall
    [InlineData(30, 12, false)]
    public void TheScoreSaysWhoIsBelow(int bottom, int top, bool straight)
    {
        var t = new WatchTracker();
        t.Pressed(Row(1), At(0));
        Assert.Equal(straight ? Straight : Swapped, t.TableOpened("1", bottom, top, At(3)));
    }

    [Fact]
    public void AnUnclearTableGetsNobody()
    {
        var t = new WatchTracker();
        t.Pressed(Row(1, "20-20"), At(0));
        Assert.Null(t.TableOpened("1", 5, 40, At(3))); // the score of another match
        t.Pressed(Row(2), At(100));
        Assert.Null(t.TableOpened("2", 12, 30, At(200))); // too long after
        t.Pressed(Row(3, p1: "Խաղացող 1", p2: "Խաղացող 2"), At(300));
        Assert.Null(t.TableOpened("3", 12, 30, At(302))); // incognito
        t.Pressed(Row(4), At(400));
        t.OtherTable();
        Assert.Null(t.TableOpened("4", 12, 30, At(405)));
    }

    [Fact]
    public void ThePressMayComeJustAfterTheTable()
    {
        var t = new WatchTracker();
        t.TableOpened("1", 12, 30, At(0));
        Assert.Equal(("1", Straight), t.Pressed(Row(1), At(1)));
        t.TableOpened("2", 12, 30, At(10));
        Assert.Null(t.Pressed(Row(2), At(20))); // that is the next table's
        Assert.Equal(Straight, t.TableOpened("3", 12, 30, At(22)));
    }
}
