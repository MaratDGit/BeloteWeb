using Belote.Engine;
using System.Text.Json;
using Belote.Live;
using Xunit.Abstractions;

namespace Belote.Engine.Tests;

/// <summary>
/// The position of a hand on the air rebuilt for the strong bot's hint (<see cref="LivePosition"/>): at every moment of simulated
/// hands where the bottom player is to act, the rebuilt position shows the person exactly what the real one does.
/// </summary>
public class LivePositionTests(ITestOutputHelper output)
{
    [Fact]
    public void RebuildsWhatThePersonSees()
    {
        int checkedPositions = 0, missing = 0, showHints = 0;
        var why = new Dictionary<string, int>();
        for (var seed = 1UL; seed <= 40; seed++)
        {
            var states = new List<MatchState>();
            var (frames, _) = LiveRecognizerTests.Simulate(seed, guest: false, states);
            for (var n = 1; n < frames.Count; n++)
            {
                var truth = states[n - 1];
                if (truth.ToAct != LivePosition.Bottom || truth.Phase is not (MatchPhase.Bidding or MatchPhase.Playing) || truth.Hand.Number != 1) continue; // (the last frames: the next hand)
                if (BeloteGame.LegalActions(truth, LivePosition.Bottom).Count == 0) continue;
                var hand = Assert.Single(LiveRecognizer.Recognize(frames.Take(n).ToList()).Hands);
                var r = LivePosition.Build(hand);
                if (r.State is null)
                {
                    missing++;
                    why[r.Why!] = why.GetValueOrDefault(r.Why!) + 1;
                    // without the trump there is no position: only «бой», whose sign has no name in the simulation (a suit is read
                    // from its sign at once); anything else is a bug
                    Assert.True(r.Why == "козырь ещё не распознан" && truth.Hand.NoTrump, $"seed {seed}, frame {n}: {r.Why}\n{LiveRecognizerTests.Describe(hand)}");
                    continue;
                }
                checkedPositions++;
                // the person shows by itself: until it said its declaration again, showing is still to do (the bot tells it to)
                if (BeloteGame.LegalActions(truth, LivePosition.Bottom).Any(a => a.Type == ActionTypes.Show)) showHints++;
                var want = PlayerView.For(truth, LivePosition.Bottom);
                var got = LivePosition.View(hand, r.State);
                var at = $"seed {seed}, frame {n}";
                Assert.True(r.PersonToAct, at);
                Assert.Equal(want.Phase, got.Phase);
                Assert.Equal(want.BiddingRound, got.BiddingRound);
                Assert.Equal(want.Hand, got.Hand);
                Assert.Equal(want.OpponentCardCount, got.OpponentCardCount);
                Assert.Equal(want.StockCount, got.StockCount);
                Assert.Equal(want.Upcard, got.Upcard);
                Assert.Equal(want.Trump, got.Trump);
                Assert.Equal(want.Contractor, got.Contractor);
                Assert.Equal(want.CurrentTrick, got.CurrentTrick);
                Assert.Equal(want.Tricks.Select(t => (t.Leader, string.Join(" ", t.Cards), t.Winner)), got.Tricks.Select(t => (t.Leader, string.Join(" ", t.Cards), t.Winner)));
                Assert.Equal(want.BeloteSeat, got.BeloteSeat);
                Assert.True(want.Declarations[1].Select(c => c.Kind).SequenceEqual(got.Declarations[1].Select(c => c.Kind)), $"{at}: {string.Join(",", want.Declarations[1].Select(c => c.Kind))} vs {string.Join(",", got.Declarations[1].Select(c => c.Kind))} calls {string.Join(" | ", hand.Calls.Select(c => c.Side + ":" + c.Text))}\n{LiveRecognizerTests.Describe(hand)}");
                Assert.True(want.LegalActions.Select(a => a.Id).Order().SequenceEqual(got.LegalActions.Select(a => a.Id).Order()), $"{at}: {string.Join(",", want.LegalActions.Select(a => a.Id))} vs {string.Join(",", got.LegalActions.Select(a => a.Id))} calls {string.Join(" | ", hand.Calls.Select(c => c.Side + ":" + c.Text))} tricks {want.Tricks.Count}");
                // the strong bot's hint from the rebuilt view is a move the person really has
                if (checkedPositions % 25 == 0)
                    Assert.Contains(Bots.Create("expert", seed).Decide(got).ActionId, want.LegalActions.Select(a => a.Id));
            }
        }
        Assert.True(showHints > 0, "no position where the person is to show");
        output.WriteLine($"checked {checkedPositions} (to show {showHints}), without a position {missing}: " + string.Join("; ", why.Select(kv => $"{kv.Key} ×{kv.Value}")));
        Assert.True(checkedPositions > 100, $"only {checkedPositions} positions");
    }

    /// <summary>
    /// The opponent's hand in a rebuilt position is partly made up: none of those cards may reach the person's view as a fact.
    /// Every card the strong bot is sure of (the card map: hints, the desktop bot's cards window) is where it really is, on the
    /// opponent's move too, and no declaration that was said is missing (also with the offered card in it).
    /// </summary>
    [Fact]
    public void NothingMadeUpIsTakenForSure()
    {
        int positions = 0, sure = 0, withUpcard = 0;
        for (var seed = 1UL; seed <= 150; seed++)
        {
            var states = new List<MatchState>();
            var (frames, _) = LiveRecognizerTests.Simulate(seed, guest: false, states);
            for (var n = 1; n < frames.Count; n++)
            {
                var truth = states[n - 1];
                if (truth.Phase != MatchPhase.Playing || truth.Hand.Number != 1) continue;
                var hand = LiveRecognizer.Recognize(frames.Take(n).ToList()).Hands[^1];
                if (LivePosition.Build(hand).State is not { } state) continue;
                // (a frame between two states: the recognised table is the one before)
                if (state.Hand.Tricks.Length != truth.Hand.Tricks.Length || !state.Hand.CurrentTrick.SequenceEqual(truth.Hand.CurrentTrick)) continue;
                var want = ExpertBot.LiveCardMap(PlayerView.For(truth, LivePosition.Bottom))!;
                var got = ExpertBot.LiveCardMap(LivePosition.View(hand, state))!;
                positions++;
                var opponents = truth.Hand.Hands[LivePosition.Top].Select(c => c.Code).ToHashSet();
                if (want.Any(Wrong)) continue; // the simulated player kept a combination quiet: the inference itself is wrong there
                sure += got.Count(c => c.Place is CardPlaces.Opponent or CardPlaces.Stock);
                if (truth.Hand.Declared[LivePosition.Top].Any(d => d.Cards.Contains(hand.OpenCard!.Value)) && truth.Hand.Contractor == LivePosition.Top) withUpcard++;
                Assert.True(!got.Any(Wrong), $"seed {seed}, frame {n}: {string.Join(" ", got.Where(Wrong))} calls {string.Join(" | ", hand.Calls.Select(c => c.Side + ":" + c.Text))}\n{LiveRecognizerTests.Describe(hand)}");

                bool Wrong(ExplainCard c) => c.Place == CardPlaces.Opponent ? !opponents.Contains(c.Card) : c.Place == CardPlaces.Stock && opponents.Contains(c.Card);
            }
        }
        output.WriteLine($"positions {positions}, sure cards {sure}, with the taken card declared {withUpcard}");
        Assert.True(sure > 1000 && withUpcard > 20);
    }

    /// <summary>
    /// The recordings of the dev machine (not in git): at many moments of the person's own games, how often a position for the
    /// hint is rebuilt and why not (a report; nothing is required of it).
    /// </summary>
    [Fact]
    public void LocalRecordingPositions()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "BeloteWeb.sln"))) root = Path.GetDirectoryName(root);
        var data = root is null ? null : Path.Combine(root, "src", "Belote.Server", "data");
        if (data is null || !Directory.Exists(Path.Combine(data, "live")) || !File.Exists(Path.Combine(data, "live-cards.json"))) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "live-cards.json")));
        var labels = doc.RootElement.GetProperty("labels").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");
        int cuts = 0, toAct = 0, other = 0;
        var why = new Dictionary<string, int>();
        foreach (var file in Directory.GetFiles(Path.Combine(data, "live"), "*.jsonl").Order())
        {
            var frames = LiveRecording.Frames(File.ReadLines(file), labels);
            if (frames.Count == 0 || frames.Any(f => f.Guest)) continue;
            var step = Math.Max(1, frames.Count / 60);
            for (var n = step; n < frames.Count; n += step)
            {
                var game = LiveRecognizer.Recognize(frames.Take(n).ToList());
                if (game.Hands.Count == 0) continue;
                cuts++;
                var r = LivePosition.Build(game.Hands[^1]);
                if (r.State is null) why[r.Why!] = why.GetValueOrDefault(r.Why!) + 1;
                else if (r.PersonToAct) toAct++;
                else other++;
            }
        }
        output.WriteLine($"moments {cuts}: the person to act {toAct}, the opponent to act {other}; no position: "
            + string.Join("; ", why.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} ×{kv.Value}")));
    }

    /// <summary>The trump's sign of the page: read with the taker's side, a known drawing gives the suit, a label «trump:X» too.</summary>
    [Fact]
    public void ReadsTheTrumpSign()
    {
        using var doc = JsonDocument.Parse("""
            {"sig":"1","game":"g","guest":false,"vh":467,"cards":[],"texts":[],
             "marks":[{"cls":"action_notifications-suits.action-notification<action_notifications.opponent","x":22,"y":97,"w":32,"h":32,"src":"","fp":"7392e73d"},
                      {"cls":"other-suit<x","x":1,"y":1,"w":9,"h":9,"src":"a.png","fp":null}]}
            """);
        var f = TableFrame.Parse(doc.RootElement, DateTimeOffset.UnixEpoch, new Dictionary<string, string>());
        Assert.Equal(2, f.Marks.Count);
        Assert.Equal((Side.Top, "H"), (f.TrumpSign!.Side, f.TrumpSign.Trump));
        Assert.Equal("NT", TableFrame.TrumpOf("abc", new Dictionary<string, string> { ["abc"] = "trump:NT" }));
        Assert.Null(TableFrame.TrumpOf("abc", new Dictionary<string, string>()));
    }

    /// <summary>The page says a declaration again when it is shown: counted once; the high card named is kept.</summary>
    [Fact]
    public void CountsADeclarationOnce()
    {
        var t = DateTimeOffset.UnixEpoch;
        LiveCall Call(Side side, string text) => new(side, text, t);
        var (kinds, high, shown) = LivePosition.Declared([
            Call(Side.Bottom, "Թերզ"), Call(Side.Top, "Թերզ"), Call(Side.Top, "K Ղոզով"), Call(Side.Bottom, "Իմը ցածր է"),
            Call(Side.Top, "Թերզ"), Call(Side.Top, "Բլոտ"),
        ]);
        Assert.Equal([CombinationKind.Tierce], kinds[LivePosition.Bottom]);
        Assert.Equal([CombinationKind.Tierce], kinds[LivePosition.Top]);
        Assert.Equal((Rank.King, true), high[LivePosition.Top]);
        Assert.Null(high[LivePosition.Bottom]);
        Assert.True(shown[LivePosition.Top]);
        Assert.False(shown[LivePosition.Bottom]);
        var (two, _, _) = LivePosition.Declared([Call(Side.Top, "Երկու թերզ"), Call(Side.Top, "Երկու թերզ")]);
        Assert.Equal([CombinationKind.Tierce, CombinationKind.Tierce], two[LivePosition.Top]);
    }

    [Theory]
    [InlineData("Թերզ", new[] { CombinationKind.Tierce })]
    [InlineData("Երկու թերզ", new[] { CombinationKind.Tierce, CombinationKind.Tierce })]
    [InlineData("Չորս թուղթ և թերզ", new[] { CombinationKind.FourOfAKind, CombinationKind.Tierce })]
    [InlineData("50", new[] { CombinationKind.Fifty })]
    [InlineData("Բլոտ", new CombinationKind[0])]
    public void ReadsDeclarations(string text, CombinationKind[] kinds) => Assert.Equal(kinds, LivePosition.Declarations(text));
}
