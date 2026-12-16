using System.Diagnostics;
using Belote.Engine;
using Xunit;
using Xunit.Abstractions;

namespace Belote.Engine.Tests;

public class BotWorkersTests(ITestOutputHelper output)
{
    /// <summary>Plays one bot-vs-bot match, the first seat deciding with <paramref name="workers"/> threads; returns its action ids.</summary>
    private static (List<string> Actions, long Ms) Play(int workers, ulong seed)
    {
        var o = new ExpertOptions { PlaySamples = 300, BidSamples = 100 };
        IBot[] bots = [o.ToBot(seed * 2 + 1, workers), new ExpertBot(seed * 2 + 2, 60, 30)];
        var state = BeloteGame.NewMatch(seed, RuleSet.Default);
        var actions = new List<string>();
        var sw = new Stopwatch();
        long ms = 0;
        while (state.Phase != MatchPhase.MatchOver)
        {
            var seat = state.ToAct!.Value;
            var view = PlayerView.For(state, seat);
            sw.Restart();
            var id = bots[seat].ChooseAction(view);
            if (seat == 0) ms += sw.ElapsedMilliseconds;
            actions.Add(id);
            state = BeloteGame.Apply(state, seat, id);
        }
        return (actions, ms);
    }

    [Fact]
    public void Parts_give_the_same_answers_whatever_the_thread_timing()
    {
        var a = Play(4, 7);
        var b = Play(4, 7);
        Assert.Equal(a.Actions, b.Actions);
    }

    [Fact]
    public void Several_threads_are_faster_than_one()
    {
        var one = Play(1, 11);
        var four = Play(4, 11);
        output.WriteLine($"1 thread: {one.Ms} ms, 4 threads: {four.Ms} ms");
        Assert.True(four.Ms < one.Ms || Environment.ProcessorCount < 2);
    }
}
