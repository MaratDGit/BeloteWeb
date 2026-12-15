using Belote.Engine;

namespace Belote.Engine.Tests;

public class MatchReplayTests
{
    /// <summary>Plays a whole match like the server: journal of actions with the bots' reasons.</summary>
    private static (MatchState Final, List<JournalStep> Journal) Play(ulong seed, IBot b0, IBot b1)
    {
        IBot[] bots = [b0, b1];
        var m = BeloteGame.NewMatch(seed);
        var journal = new List<JournalStep>();
        while (m.Phase != MatchPhase.MatchOver)
        {
            var seat = m.ToAct!.Value;
            var d = bots[seat].Decide(PlayerView.For(m, seat));
            journal.Add(new JournalStep(seat, d.ActionId, d.Explanation));
            m = BeloteGame.Apply(m, seat, d.ActionId);
        }
        return (m, journal);
    }

    [Fact]
    public void Replay_describes_every_hand_and_step_of_a_match()
    {
        var (final, journal) = Play(3, new ExpertBot(1, playSamples: 20, bidSamples: 12), new GreedyBot());
        var review = MatchReplay.Build(final.Seed, final.Rules, journal, final);

        Assert.Equal(final.History.Length, review.Hands.Count);
        Assert.Equal(journal.Count, review.Hands.Sum(h => h.Steps.Count));
        Assert.Equal(final.Winner, review.Winner);
        for (var i = 0; i < review.Hands.Count; i++)
        {
            var hand = review.Hands[i];
            Assert.Equal(i + 1, hand.Number);
            Assert.NotNull(hand.Result);
            Assert.Equal(final.History[i].TotalAfter.ToArray(), hand.Result!.TotalAfter);
            // 6 cards each at the start, all of them visible after the match.
            Assert.All(hand.StartingHands, h => Assert.Equal(6, h.Count));
            // Tricks completed in the hand: 9, or fewer when it ended with a concession.
            var completed = hand.Steps.Count(s => s.CompletedTrick is not null);
            Assert.True(completed <= 9);
        }
    }

    [Fact]
    public void Expert_explains_bids_and_plays_with_the_chosen_option_on_top()
    {
        var (final, journal) = Play(5, new ExpertBot(2, playSamples: 20, bidSamples: 12), new ExpertBot(3, playSamples: 20, bidSamples: 12));
        var review = MatchReplay.Build(final.Seed, final.Rules, journal, final);
        var steps = review.Hands.SelectMany(h => h.Steps).ToList();

        Assert.All(steps, s => Assert.NotNull(s.Explanation));
        var compared = steps.Where(s => s.Explanation!.Options is { Count: > 0 }).ToList();
        Assert.NotEmpty(compared);
        Assert.Contains(compared, s => s.Explanation!.Kind == ExplanationKinds.Bid);
        Assert.Contains(compared, s => s.Explanation!.Kind == ExplanationKinds.Play);
        foreach (var s in compared)
        {
            var options = s.Explanation!.Options!;
            var chosen = Assert.Single(options, o => o.Chosen);
            Assert.Equal(s.ActionId, chosen.ActionId);
            // A play is the best average, or within the tie margin of it (then the cheapest card is played), or a
            // plain card instead of a trump within the trump-control margin; a bid may pick "pass" over a contract
            // only inside the bid margin.
            var bot = new ExpertBot(0);
            var allowed = s.Explanation.TrumpRule switch
            {
                "last" => bot.KeepLastTrumpMargin,
                "spare" => bot.SpareTrumpMargin,
                "safe" => bot.SafeTrumpMargin,
                "draw" => bot.DrawTrumpMargin,
                _ => bot.TieMargin,
            };
            if (s.Explanation.Kind == ExplanationKinds.Play)
                Assert.True(chosen.Value >= options.Max(o => o.Value) - allowed - 1e-9);
        }
    }

    /// <summary>The first play decision of a match with several cards to choose from, for the given scores.</summary>
    private static PlayerView FirstPlayChoice(int score0, int score1)
    {
        var greedy = new GreedyBot();
        var m = BeloteGame.NewMatch(21);
        while (true)
        {
            var seat = m.ToAct!.Value;
            var view = PlayerView.For(m with { Scores = [score0, score1] }, seat);
            if (m.Phase == MatchPhase.Playing && view.LegalActions.Count(a => a.Type == ActionTypes.Play) > 1 && m.Hand.Tricks.Length >= 1)
                return view;
            m = BeloteGame.Apply(m, seat, greedy.ChooseAction(PlayerView.For(m, seat)));
        }
    }

    [Fact]
    public void Hand_points_count_in_full_only_when_the_match_is_decided()
    {
        var bot = new ExpertBot(4, playSamples: 10, bidSamples: 10);
        var open = bot.Decide(FirstPlayChoice(0, 0)).Explanation!;
        var decided = bot.Decide(FirstPlayChoice(3, 48)).Explanation!;
        Assert.True(open.PointsWeight < 0.05, $"open match: {open.PointsWeight}");
        Assert.True(decided.PointsWeight > 0.5, $"decided match: {decided.PointsWeight}");
    }

    [Fact]
    public void Bid_options_show_the_combination_points_of_both_sides()
    {
        var bot = new ExpertBot(6, playSamples: 10, bidSamples: 60);
        var m = BeloteGame.NewMatch(8);
        var d = bot.Decide(PlayerView.For(m, m.ToAct!.Value));
        var options = d.Explanation!.Options!;
        Assert.Contains(options, o => o.MyCombos is not null && o.OppCombos is not null);
        Assert.All(options.Where(o => o.OppCombos is not null), o => Assert.InRange(o.OppCombos!.Value, 0, 400));
    }

    [Fact]
    public void Review_of_a_forfeited_match_keeps_the_unfinished_hand()
    {
        var m = BeloteGame.NewMatch(11);
        var seat = m.ToAct!.Value;
        var journal = new List<JournalStep> { new(seat, "pass") };
        m = BeloteGame.Apply(m, seat, "pass");
        var final = BeloteGame.Forfeit(m, loser: 0, "resign");

        var review = MatchReplay.Build(final.Seed, final.Rules, journal, final);

        var hand = Assert.Single(review.Hands);
        Assert.Null(hand.Result);
        Assert.Single(hand.Steps);
        Assert.Equal("resign", review.EndReason);
        Assert.Equal(1, review.Winner);
    }
}
