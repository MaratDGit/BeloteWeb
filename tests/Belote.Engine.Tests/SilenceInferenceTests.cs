using Belote.Engine;
using Xunit;

namespace Belote.Engine.Tests;

/// <summary>"It did not declare it, so it does not hold it": <see cref="ExpertBot.NotHeldBySilence"/> must never be wrong against bots, which declare everything.</summary>
public class SilenceInferenceTests
{
    [Fact]
    public void Silence_conclusions_are_true_in_whole_bot_matches()
    {
        var found = new Dictionary<string, int>();
        for (ulong seed = 1; seed <= 12; seed++)
        {
            IBot[] bots = [new ExpertBot(seed, 8, 6), new ExpertBot(seed + 90, 8, 6)];
            var state = BeloteGame.NewMatch(seed);
            while (state.Phase != MatchPhase.MatchOver)
            {
                var seat = state.ToAct!.Value;
                var view = PlayerView.For(state, seat);
                if (state.Phase == MatchPhase.Playing)
                {
                    var opp = 1 - seat;
                    var played = new List<Card>();
                    foreach (var t in view.Tricks)
                        played.Add(Card.Parse(t.Cards[t.Leader == opp ? 0 : 1]));
                    for (var i = 0; i < view.CurrentTrick.Count; i++)
                        if ((i == 0 ? view.Leader : 1 - view.Leader) == opp) played.Add(Card.Parse(view.CurrentTrick[i]));
                    var start = state.Hand.Hands[opp].Concat(played).ToHashSet();
                    foreach (var (card, why) in ExpertBot.NotHeldBySilence(view, played))
                    {
                        Assert.DoesNotContain(card, start);
                        found[why] = found.GetValueOrDefault(why) + 1;
                    }
                }
                state = BeloteGame.Apply(state, seat, bots[seat].ChooseAction(view));
            }
        }
        Assert.True(found.GetValueOrDefault("no-run") > 0, "no run conclusion in 12 matches");
    }

    [Fact]
    public void Announced_belote_without_a_tierce_rules_out_the_jack_and_the_ace_of_trump()
    {
        var checkedViews = 0;
        for (ulong seed = 1; seed <= 40 && checkedViews < 3; seed++)
        {
            IBot[] bots = [new ExpertBot(seed, 8, 6), new ExpertBot(seed + 90, 8, 6)];
            var state = BeloteGame.NewMatch(seed);
            while (state.Phase != MatchPhase.MatchOver)
            {
                var seat = state.ToAct!.Value;
                var view = PlayerView.For(state, seat);
                var opp = 1 - seat;
                if (state.Phase == MatchPhase.Playing && view.BeloteSeat == opp && view.Declarations[opp].Count == 0
                    && (view.Elder == opp || view.Declarations[seat].Count == 0) && view.Trump is { } code && code != LegalAction.NoTrumpCode)
                {
                    var trump = Card.ParseSuit(code);
                    var gone = view.Hand.Select(Card.Parse).Concat(view.Tricks.SelectMany(t => t.Cards.Select(Card.Parse))).Concat(view.CurrentTrick.Select(Card.Parse)).ToHashSet();
                    var map = ExpertBot.LiveCardMap(view)!;
                    foreach (var c in new[] { new Card(Rank.Jack, trump), new Card(Rank.Ace, trump) }.Where(c => !gone.Contains(c)))
                    {
                        var e = map.Single(x => x.Card == c.Code);
                        Assert.Equal("no-run", e.Why);
                        Assert.Equal(CardPlaces.Stock, e.Place);
                    }
                    checkedViews++;
                }
                state = BeloteGame.Apply(state, seat, bots[seat].ChooseAction(view));
            }
        }
        Assert.True(checkedViews > 0, "no hand with an announced Belote and no declaration found");
    }

    [Fact]
    public void Switched_off_the_bot_does_not_use_it()
    {
        var on = new ExpertOptions();
        var off = on with { DeclarationInference = false };
        Assert.True(on.ToBot(1).DeclarationInference);
        Assert.False(off.ToBot(1).DeclarationInference);
    }
}
