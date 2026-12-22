using Belote.Live;

namespace Belote.Engine.Tests;

public class LiveCombosTests
{
    private static LiveHand Hand(params (Side Side, string Text)[] calls)
    {
        var t = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        return new LiveHand(1, false, null, null, [], null, false, null, "", [.. calls.Select(c => new LiveCall(c.Side, c.Text, t))], null, null, [], [],
            false, false, null, null, null, null, t, t, []);
    }

    [Fact]
    public void AnnouncedCombinationsOfBothSidesAreCountedOnce()
    {
        var game = new LiveGame("1", false, 1,
        [
            // said in the first trick, said again when shown in the second
            Hand((Side.Bottom, "50 և թերզ"), (Side.Top, "Թերզ"), (Side.Bottom, "50 և թերզ"), (Side.Top, LiveRecognizer.Belote), (Side.Top, LiveRecognizer.Rebelote)),
            Hand((Side.Top, "Երկու թերզ"), (Side.Top, "Երկու թերզ"), (Side.Bottom, LiveRecognizer.Concede)),
            Hand((Side.Bottom, "Չորս թուղթ"), (Side.Bottom, "100")),
        ]);
        var (mine, theirs) = LiveCombos.Of(game);
        Assert.Equal(new ComboCount(1, 1, 1, 1, 0), mine);
        Assert.Equal(new ComboCount(3, 0, 0, 0, 1), theirs);
    }
}
