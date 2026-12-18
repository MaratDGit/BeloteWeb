using Belote.Engine;
using Belote.Live;

namespace Belote.Server.Endpoints;

/// <summary>The recognised hands of a recording as JSON (card codes, sides "bottom" / "top"), for the «Записи партий» block.</summary>
public static class LiveHandsDto
{
    private static string? S(Side? side) => side switch { Side.Bottom => "bottom", Side.Top => "top", _ => null };

    private static object? Score((int Bottom, int Top)? s) => s is { } v ? new { bottom = v.Bottom, top = v.Top } : null;

    public static object From(LiveGame g) => new
    {
        game = g.Game,
        guest = g.Guest,
        frames = g.Frames,
        consistent = g.Consistent,
        hands = g.Hands.Select(h => new
        {
            number = h.Number,
            partial = h.Partial,
            cut = h.Cut,
            conceded = h.Conceded,
            openCard = h.OpenCard?.Code,
            elder = S(h.Elder),
            taker = S(h.Taker),
            trumpKnown = h.TrumpKnown,
            trump = h.TrumpKnown ? h.Trump is { } t ? Card.SuitCode(t) : "NT" : null,
            trumpHow = h.TrumpHow,
            bids = h.Bids.Select(b => new { side = S(b.Side), kind = b.Kind.ToString().ToLowerInvariant(), text = b.Text }),
            calls = h.Calls.Select(c => new { side = S(c.Side), text = c.Text, meaning = Belote.Live.LiveIssues.Meaning(c.Text) }),
            bottomCards = h.BottomCards?.Select(c => c.Code),
            topCards = h.TopCards?.Select(c => c.Code),
            tricks = h.Tricks.Select(t => new { number = t.Number, leader = S(t.Leader), lead = t.Lead.Code, answer = t.Answer?.Code, winner = S(t.Winner), orderSure = t.OrderSure }),
            pointsBottom = h.CardPointsBottom,
            pointsTop = h.CardPointsTop,
            scoreBefore = Score(h.ScoreBefore),
            scoreAfter = Score(h.ScoreAfter),
            start = h.Start,
            end = h.End,
            problems = h.Problems,
        }),
    };
}
