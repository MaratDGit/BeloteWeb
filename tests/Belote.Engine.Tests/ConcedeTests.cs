using Belote.Engine;
using static Belote.Engine.Tests.T;

namespace Belote.Engine.Tests;

/// <summary>
/// "Сброс карт" (user's rule, 2026-12-13): after the declarations are shown, the player on move may give up the rest of
/// the hand; what it took stays its own, everything else goes to the opponent.
/// </summary>
public class ConcedeTests
{
    /// <summary>Plays the first hand with greedy moves (never conceding) until <paramref name="stop"/> holds.</summary>
    private static MatchState PlayUntil(MatchState m, Func<MatchState, bool> stop)
    {
        var bot = new GreedyBot();
        while (m.Phase != MatchPhase.MatchOver && m.Hand.Number == 1 && !stop(m))
        {
            var seat = m.ToAct!.Value;
            var view = PlayerView.For(m, seat);
            view = view with { LegalActions = [.. view.LegalActions.Where(a => a.Type != ActionTypes.Concede)] };
            m = BeloteGame.Apply(m, seat, bot.ChooseAction(view));
        }
        return m;
    }

    private static bool Offered(MatchState m) =>
        BeloteGame.LegalActions(m, m.ToAct!.Value).Any(a => a.Id == ActionTypes.Concede);

    [Fact]
    public void NotOfferedBeforeDeclarationsAreSettled()
    {
        var m = BeloteGame.NewMatch(7);
        m = PlayUntil(m, x => x.Phase == MatchPhase.Playing && x.Hand.DeclarationsResolved);
        Assert.Equal(1, m.Hand.Number);
        // Every position before that point offered no concede.
        var replay = BeloteGame.NewMatch(7);
        PlayUntil(replay, x =>
        {
            if (x.Phase == MatchPhase.Playing && !x.Hand.DeclarationsResolved) Assert.False(Offered(x));
            return x.Phase == MatchPhase.Playing && x.Hand.DeclarationsResolved;
        });
        Assert.True(Offered(m));
    }

    [Fact]
    public void RestOfTheHandGoesToTheOpponent()
    {
        var m = BeloteGame.NewMatch(11);
        // Concede in the middle of a trick: the opponent has led, I am to answer.
        m = PlayUntil(m, x => x.Phase == MatchPhase.Playing && x.Hand.DeclarationsResolved && x.Hand.CurrentTrick.Length == 1);
        Assert.Equal(1, m.Hand.Number);
        var h = m.Hand;
        var quitter = m.ToAct!.Value;
        var taken = h.Tricks.Where(t => t.Winner == quitter).Sum(t => t.Points);
        var takenTricks = h.Tricks.Count(t => t.Winner == quitter);
        var inPlay = h.Tricks.Sum(t => t.Points)
            + h.Hands.SelectMany(x => x).Concat(h.CurrentTrick).Sum(c => CardValues.Points(c, h.Trump, m.Rules));

        var after = BeloteGame.Apply(m, quitter, "concede");

        var r = Assert.Single(after.History);
        Assert.Equal(quitter, r.ConcededBy);
        Assert.Equal(taken, r.CardPoints[quitter]);
        Assert.Equal(inPlay + m.Rules.LastTrickBonus, r.CardPoints[0] + r.CardPoints[1]);
        Assert.Equal(takenTricks, r.TricksWon[quitter]);
        Assert.Equal(9, r.TricksWon[0] + r.TricksWon[1]);
        Assert.True(after.Hand.Number == 2 || after.Phase == MatchPhase.MatchOver);
    }

    [Fact]
    public void ScoredLikeAnOrdinaryHand()
    {
        var m = BeloteGame.NewMatch(3);
        m = PlayUntil(m, x => x.Phase == MatchPhase.Playing && x.Hand.DeclarationsResolved);
        var quitter = m.ToAct!.Value;
        var after = BeloteGame.Apply(m, quitter, "concede");
        var r = after.History[0];
        var expected = BeloteGame.ComputeScore(r.CardPoints, r.TricksWon, r.CombinationPoints, r.BelotePoints, r.Contractor, m.Rules);
        Assert.Equal(expected.Score, r.HandScore);
    }

    [Fact]
    public void CanBeSwitchedOff()
    {
        var m = BeloteGame.NewMatch(7, RuleSet.Default with { ConcedeAllowed = false });
        m = PlayUntil(m, x => x.Phase == MatchPhase.Playing && x.Hand.DeclarationsResolved);
        Assert.False(Offered(m));
        Assert.Throws<RuleViolationException>(() => BeloteGame.Apply(m, m.ToAct!.Value, "concede"));
    }

    [Fact]
    public void RandomBotNeverConcedes()
    {
        var m = BeloteGame.NewMatch(5);
        m = PlayUntil(m, x => x.Phase == MatchPhase.Playing && x.Hand.DeclarationsResolved);
        var view = PlayerView.For(m, m.ToAct!.Value);
        for (ulong s = 1; s < 50; s++) Assert.NotEqual("concede", new RandomBot(s).ChooseAction(view));
    }

    /// <summary>Plays the rest of the current hand with greedy moves, never conceding; returns the hand's result.</summary>
    private static HandResult PlayOut(MatchState m)
    {
        var bot = new GreedyBot();
        var hand = m.Hand.Number;
        while (m.Phase == MatchPhase.Playing && m.Hand.Number == hand)
        {
            var seat = m.ToAct!.Value;
            var view = PlayerView.For(m, seat);
            view = view with { LegalActions = [.. view.LegalActions.Where(a => a.Type != ActionTypes.Concede)] };
            m = BeloteGame.Apply(m, seat, bot.ChooseAction(view));
        }
        return m.History[^1];
    }

    /// <summary>
    /// Bots concede only as the contractor of a certainly lost hand, where conceding changes no score: in every such
    /// position of many greedy games, the conceded result equals the result of playing the hand out.
    /// </summary>
    [Fact]
    public void BotsConcedeOnlyLostContractsAndItChangesNoScore()
    {
        var conceded = 0;
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var m = BeloteGame.NewMatch(seed);
            var bot = new GreedyBot();
            while (m.Phase != MatchPhase.MatchOver)
            {
                var seat = m.ToAct!.Value;
                var view = PlayerView.For(m, seat);
                var id = bot.ChooseAction(view);
                if (id == ActionTypes.Concede)
                {
                    conceded++;
                    Assert.Equal(seat, m.Hand.Contractor);
                    Assert.True(Bots.ContractCertainlyLost(view));
                    var played = PlayOut(m);
                    var after = BeloteGame.Apply(m, seat, id).History[^1];
                    Assert.False(after.ContractorWon);
                    Assert.False(played.ContractorWon);
                    Assert.Equal(played.HandScore.ToArray(), after.HandScore.ToArray());
                }
                m = BeloteGame.Apply(m, seat, id);
            }
        }
        Assert.True(conceded > 0, "no concede happened: the test checks nothing");
    }

    [Fact]
    public void NotTheContractorNeverConcedes()
    {
        var m = BeloteGame.NewMatch(9);
        m = PlayUntil(m, x => x.Phase == MatchPhase.Playing && x.Hand.DeclarationsResolved && x.ToAct != x.Hand.Contractor);
        Assert.Null(Bots.SafeConcedeAction(PlayerView.For(m, m.ToAct!.Value)));
    }
}
