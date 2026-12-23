using Belote.Live;

namespace Belote.Engine.Tests;

/// <summary>Rating players by their decisions (<see cref="DecisionJudge"/>) and the finished hands of the other site as decisions (<see cref="LivePosition.Steps"/>).</summary>
public class DecisionJudgeTests
{
    private static double LossPerHand(Func<ulong, IBot> player, int hands)
    {
        var loss = 0.0;
        for (var seed = 1UL; seed <= (ulong)hands; seed++)
        {
            var judge = new DecisionJudge(seed, 40, 10);
            var bot = player(seed);
            var s = BeloteGame.NewMatch(seed);
            while (s.History.Length == 0)
            {
                var view = PlayerView.For(s, s.ToAct!.Value);
                var id = bot.ChooseAction(view);
                loss += judge.Judge(view, id)?.Loss ?? 0;
                s = BeloteGame.Apply(s, view.Seat, id);
            }
        }
        return loss / hands / 2;
    }

    [Fact]
    public void AStrongPlayerLosesLittleAWeakOneMuch()
    {
        var strong = LossPerHand(s => new ExpertBot(s, 40, 10), 8);
        var weak = LossPerHand(s => new RandomBot(s), 8);
        Assert.InRange(strong, -1.5, 1.5);
        Assert.True(weak > strong + 4, $"strong {strong:0.0}, weak {weak:0.0}");
    }

    [Fact]
    public void AFinishedRecordedHandGivesEveryDecision()
    {
        var found = 0;
        for (var seed = 1UL; seed <= 30; seed++)
        {
            var states = new List<MatchState>();
            var (frames, _) = LiveRecognizerTests.Simulate(seed, guest: false, states);
            var hand = LiveRecognizer.Recognize(frames).Hands[0];
            if (LivePosition.Steps(hand, RuleSet.Default) is not { } steps) continue;
            found++;
            var truth = states.Where(s => s.Hand.Number == 1 && s.Phase == MatchPhase.Playing).ToList();
            foreach (var step in steps)
            {
                Assert.Contains(step.ActionId, BeloteGame.LegalActions(step.Before, step.Seat).Select(a => a.Id));
                if (step.Before.Phase != MatchPhase.Playing) continue;
                // both hands at that moment are the real ones
                var same = truth.First(t => t.Hand.Tricks.Length == step.Before.Hand.Tricks.Length && t.Hand.CurrentTrick.Length == step.Before.Hand.CurrentTrick.Length);
                for (var seat = 0; seat < 2; seat++) Assert.Equal(same.Hand.Hands[seat].Order(), step.Before.Hand.Hands[seat].Order());
            }
            var first = truth[0].Hand;
            var six = LivePosition.PossibleSixes(hand);
            Assert.Equal(first.UpcardTaken && first.Contractor == LivePosition.Top ? 28 : 84, six.Count);
        }
        Assert.True(found >= 10, $"only {found} hands");
    }
}
