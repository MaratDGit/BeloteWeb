using Belote.Engine;

namespace Belote.Live;

/// <summary>How many combinations one side declared: tierces, fifties, hundreds, fours of a kind, Belotes.</summary>
public sealed record ComboCount(int Tierce, int Fifty, int Hundred, int Four, int Belote)
{
    public static ComboCount operator +(ComboCount a, ComboCount b) =>
        new(a.Tierce + b.Tierce, a.Fifty + b.Fifty, a.Hundred + b.Hundred, a.Four + b.Four, a.Belote + b.Belote);
}

/// <summary>
/// Counts what both sides announced in a recorded match, from the bubbles of the page: the same source for both, since the
/// opponent's cards are not all known (a combination nobody announced is not counted). Pure.
/// </summary>
public static class LiveCombos
{
    public static (ComboCount Bottom, ComboCount Top) Of(LiveGame game)
    {
        var sum = new[] { new ComboCount(0, 0, 0, 0, 0), new ComboCount(0, 0, 0, 0, 0) };
        foreach (var h in game.Hands)
        {
            var kinds = LivePosition.Declared(h.Calls).Kinds;
            for (var s = 0; s < 2; s++)
            {
                int N(CombinationKind k) => kinds[s].Count(x => x == k);
                var side = s == 0 ? Side.Bottom : Side.Top;
                sum[s] += new ComboCount(N(CombinationKind.Tierce), N(CombinationKind.Fifty), N(CombinationKind.Hundred), N(CombinationKind.FourOfAKind),
                    h.Calls.Any(c => c.Side == side && (c.Text is LiveRecognizer.Belote or LiveRecognizer.Rebelote)) ? 1 : 0);
            }
        }
        return (sum[0], sum[1]);
    }
}
