using Belote.Live;

namespace Belote.Engine.Tests;

public class HallBoardTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static HallTable Table(int rows) =>
        new(rows, [], Enumerable.Range(1, rows).Select(i => new HallRow("3", "", "", "101", $"{i}/1", "-", "-", [], "100")).ToList());

    [Fact]
    public void NothingUntilAnAgentSendsATable() => Assert.Null(new HallBoard().Current(T0));

    [Fact]
    public void SameTableKeepsItsRevisionAndIsNotSentAgain()
    {
        var b = new HallBoard();
        b.Update("a", Table(2), "x", T0);
        var first = b.Current(T0)!;
        b.Update("a", Table(2), "x", T0.AddSeconds(4));
        var again = b.Current(T0.AddSeconds(4), first.Rev)!;
        Assert.Equal(first.Rev, again.Rev);
        Assert.Null(again.Table);
        Assert.Equal(T0.AddSeconds(4), again.Updated);

        b.Update("a", Table(3), "y", T0.AddSeconds(5));
        var changed = b.Current(T0.AddSeconds(5), first.Rev)!;
        Assert.True(changed.Rev > first.Rev);
        Assert.Equal(3, changed.Table!.Rows!.Count);
    }

    [Fact]
    public void AnOldTableIsShownButNotLive()
    {
        var b = new HallBoard();
        b.Update("a", Table(2), "x", T0);
        Assert.True(b.Current(T0.AddSeconds(5))!.Live);
        var old = b.Current(T0.AddSeconds(30))!;
        Assert.False(old.Live);
        Assert.NotNull(old.Table);
    }

    [Fact]
    public void ALiveTableGoesBeforeAFullerOldOne()
    {
        var b = new HallBoard();
        b.Update("a", Table(9), "a", T0);
        b.Update("b", Table(2), "b", T0.AddSeconds(5));
        Assert.Equal(9, b.Current(T0.AddSeconds(6))!.Table!.Rows!.Count); // both live: the fuller one
        Assert.Equal(2, b.Current(T0.AddSeconds(14))!.Table!.Rows!.Count);
    }
}
