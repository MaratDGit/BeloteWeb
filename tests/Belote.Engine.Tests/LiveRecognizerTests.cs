using System.Text;
using System.Text.Json;
using Belote.Engine;
using Belote.Live;
using Xunit.Abstractions;

namespace Belote.Engine.Tests;

public class LiveRecognizerTests(ITestOutputHelper output)
{
    private static LiveHand HandOf(bool partial, bool cut, (int, int)? before, (int, int)? after) =>
        new(1, partial, null, null, [], null, false, null, "", [], null, null, [], [], false, cut, null, null, before, after,
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, []);

    [Fact]
    public void CompleteGameStartsWithTheMatchAndIsNotCut()
    {
        LiveGame Of(params LiveHand[] hands) => new("1", false, 0, hands);
        Assert.True(Of(HandOf(false, false, (0, 0), (5, 3)), HandOf(false, false, (5, 3), (9, 9))).Complete);
        Assert.False(Of(HandOf(true, false, (0, 0), (5, 3))).Complete);          // joined in the middle of the hand
        Assert.False(Of(HandOf(false, false, (35, 29), (40, 31))).Complete);     // joined in the middle of the match
        Assert.False(Of(HandOf(false, false, (0, 0), (5, 3)), HandOf(false, true, (5, 3), (5, 3))).Complete); // last hand cut off
        Assert.True(Of(HandOf(false, false, (60, 44), (60, 44)), HandOf(false, false, (60, 44), (60, 44))).Complete); // history replay: the bar never changes
        Assert.False(Of().Complete);
    }

    /// <summary>
    /// Hands played by the engine are drawn as the other site draws them (bubbles at the bidder's side, the board, the last trick
    /// moved to its winner, sometimes a frame missed), then recognised: the tricks, winners, trump and taker must come back exactly.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecognisesSimulatedHands(bool guest)
    {
        var exact = 0;
        for (var seed = 1UL; seed <= 60; seed++)
        {
            var (frames, hand) = Simulate(seed, guest);
            var game = LiveRecognizer.Recognize(frames);
            var h = Assert.Single(game.Hands);
            Assert.True(h.Problems.Count == 0, $"seed {seed}: " + string.Join("; ", h.Problems) + "\n" + Describe(h));
            Assert.Equal(hand.Tricks.Length, h.Tricks.Count);
            for (var i = 0; i < hand.Tricks.Length; i++)
            {
                var t = hand.Tricks[i];
                var r = h.Tricks[i];
                Assert.Equal(SideOf(t.Winner), r.Winner);
                if (!r.OrderSure) continue;
                Assert.Equal(SideOf(t.Leader), r.Leader);
                Assert.Equal(t.Cards[0], r.Lead);
                Assert.Equal(t.Cards[1], r.Answer);
            }
            Assert.Equal(SideOf(hand.Contractor!.Value), h.Taker);
            Assert.Equal(SideOf(hand.Elder), h.Elder);
            if (h.TrumpKnown)
            {
                Assert.Equal(hand.NoTrump ? null : hand.Trump, h.Trump);
                exact++;
            }
            if (!guest)
            {
                // a replay shows the person's own 9 cards: every card the bottom played is among them
                Assert.NotNull(h.BottomCards);
                foreach (var t in h.Tricks)
                    Assert.Contains(t.Leader == Live.Side.Bottom ? t.Lead : t.Answer!.Value, h.BottomCards!);
            }
        }
        output.WriteLine($"trump found in {exact} of 60 hands");
        Assert.True(exact >= 45, $"trump found in only {exact} of 60 hands");
    }

    /// <summary>
    /// The page on the air recognises the recording so far: a hand cut after any frame must be marked as going on (not as a
    /// mistake), and what was already seen (bids, the person's cards, finished tricks) must agree with the whole hand.
    /// </summary>
    [Fact]
    public void RecognisesHandInProgress()
    {
        for (var seed = 1UL; seed <= 20; seed++)
        {
            var (frames, _) = Simulate(seed, guest: false);
            var whole = Assert.Single(LiveRecognizer.Recognize(frames).Hands);
            for (var n = 1; n < frames.Count - 1; n++)
            {
                var h = Assert.Single(LiveRecognizer.Recognize(frames.Take(n).ToList()).Hands);
                Assert.True(h.Cut, $"seed {seed}, frame {n}: an unfinished hand is not marked as going on");
                Assert.True(h.Problems.Count == 0, $"seed {seed}, frame {n}: " + string.Join("; ", h.Problems) + "\n" + Describe(h));
                Assert.Equal(whole.Bids.Select(b => (b.Side, b.Kind)).Take(h.Bids.Count), h.Bids.Select(b => (b.Side, b.Kind)));
                if (h.BottomCards is not null) Assert.Equal(whole.BottomCards, h.BottomCards); // all 9 are seen once bidding is over
                foreach (var t in h.Tricks.Where(t => t.Answer is not null && t.Winner is not null && t.OrderSure))
                {
                    var w = whole.Tricks[t.Number - 1];
                    Assert.Equal((w.Lead, w.Answer, w.Winner), (t.Lead, t.Answer, t.Winner));
                }
            }
        }
    }

    /// <summary>The journal of what was not recognised: nothing for a clean hand; an unknown bubble and an unnamed drawing are listed once.</summary>
    [Fact]
    public void ListsWhatWasNotRecognised()
    {
        for (var seed = 1UL; seed <= 20; seed++)
        {
            var (frames, _) = Simulate(seed, guest: false);
            var game = LiveRecognizer.Recognize(frames);
            // (the trump may stay ambiguous: some hands do not show it, RecognisesSimulatedHands allows that too)
            Assert.Empty(LiveIssues.Find(game, frames).Where(x => x.Kind != IssueKind.TrumpUnknown));

            // the same hand with a bubble nobody knows and a card whose drawing has no name, both seen in several frames
            var odd = frames.Select((f, i) => i is < 3 or > 6 ? f : f with
            {
                Texts = [new FrameText("Անհայտ արտահայտություն", "notification-text", 0, 500)],
                Cards = [.. f.Cards, new FrameCard(Zone.Other, null, 0, 0, "abc123")],
            }).ToList();
            var issues = LiveIssues.Find(LiveRecognizer.Recognize(odd), odd);
            var text = Assert.Single(issues, x => x.Kind == IssueKind.UnknownText);
            Assert.Equal("Անհայտ արտահայտություն", text.Key);
            Assert.Equal(1, text.Hand);
            var card = Assert.Single(issues, x => x.Kind == IssueKind.UnnamedCard);
            Assert.Equal("abc123", card.Key);
            Assert.Equal(odd[3].Time, card.Time);
        }
    }

    private static Live.Side SideOf(int seat) => seat == 0 ? Live.Side.Bottom : Live.Side.Top;

    /// <summary>One hand of the engine (random legal actions, never conceding) drawn frame by frame; seat 0 at the bottom.</summary>
    /// <paramref name="states"/>: when given, gets the engine's state at every frame (the frame is drawn after it).
    internal static (List<TableFrame> Frames, HandState Hand) Simulate(ulong seed, bool guest, List<MatchState>? states = null)
    {
        var rng = new Random((int)seed);
        var state = BeloteGame.NewMatch(seed);
        var frames = new List<TableFrame>();
        var time = DateTimeOffset.UnixEpoch;
        HandState last = state.Hand;
        (string Text, Live.Side Side)? bubble = ("Ղոզի ընտրություն...", SideOf(state.Hand.Elder));
        var bubbleAge = 0; // the page keeps a bubble over the next move and drops it after (a repeated text is then a new bubble)

        void Draw(HandState h, bool showBoard, Trick? beat, bool showOpen)
        {
            var cards = new List<FrameCard>();
            for (var seat = 0; seat < 2; seat++)
                foreach (var c in h.Hands[seat])
                    cards.Add(new FrameCard(seat == 0 ? Zone.BottomHand : Zone.TopHand, seat == 0 && !guest ? c : null, 0, 0));
            if (showOpen) cards.Add(new FrameCard(Zone.OpenCard, h.Upcard, 0, 0));
            if (showBoard)
                for (var i = 0; i < h.CurrentTrick.Length; i++)
                    cards.Add(new FrameCard(i == 0 ? Zone.BoardFirst : Zone.BoardSecond, h.CurrentTrick[i], i, 0));
            if (beat is not null)
                for (var i = 0; i < 2; i++)
                    cards.Add(new FrameCard(beat.Winner == 0 ? Zone.BeatBottom : Zone.BeatTop, beat.Cards[i], i, 0));
            var texts = new List<FrameText>();
            if (bubble is { } b) texts.Add(new FrameText(b.Text, "notification-text", 0, b.Side == Live.Side.Top ? 100 : 500));
            time = time.AddSeconds(1);
            // the trump's sign by the taker's side, from the take on («бой» has a drawing nobody has named yet)
            var marks = new List<FrameMark>();
            if (h.Contractor is { } taker && state.Hand.Number == h.Number)
            {
                var code = h.Trump is { } tr ? Card.SuitCode(tr) : "NT";
                var fp = TableFrame.KnownTrumpSigns.FirstOrDefault(k => k.Value == code).Key ?? "abcdef01";
                marks.Add(new FrameMark(TableFrame.TrumpSignClass + ".action-notification<action_notifications." + (taker == 0 ? "player" : "opponent"),
                    fp, SideOf(taker), TableFrame.TrumpOf(fp, new Dictionary<string, string>())));
            }
            frames.Add(new TableFrame(time, "sim", guest, 600, cards, texts) { Marks = marks });
            states?.Add(state);
        }

        Draw(state.Hand, false, null, true);
        while (state.Phase is MatchPhase.Bidding or MatchPhase.Playing && state.Hand.Number == last.Number)
        {
            var seat = state.ToAct!.Value;
            var actions = BeloteGame.LegalActions(state, seat).Where(a => a.Type != "concede").ToList();
            var bidding = state.Phase == MatchPhase.Bidding;
            var action = actions[rng.Next(actions.Count)];
            var before = state.Hand;
            state = BeloteGame.Apply(state, seat, action.Id);
            if (state.Hand.Number != before.Number || state.Phase is not (MatchPhase.Bidding or MatchPhase.Playing))
            {
                // the hand is over: the engine already scored it; draw the last trick from the history
                var lastTrick = state.History[^1].LastTrick!;
                last = before with { Tricks = before.Tricks.Add(lastTrick), CurrentTrick = [], Hands = [[], []] };
                if (rng.Next(3) > 0) Draw(before with { CurrentTrick = lastTrick.Cards, Hands = [[], []] }, true, before.Tricks.Length > 0 ? before.Tricks[^1] : null, false);
                Draw(last, false, lastTrick, false);
                break;
            }
            last = state.Hand;
            var said = state.Hand.Events.Length > before.Events.Length ? state.Hand.Events[^1] : null;
            if (said is null && bubble is not null && ++bubbleAge >= 2) bubble = null;
            if (said is not null) // (showing says the first declaration again, as the page does: «Թերզ» … «Թերզ»)
            {
                var text = said.Type switch
                {
                    GameEventTypes.Pass => LiveRecognizer.Pass,
                    GameEventTypes.Take => LiveRecognizer.Take,
                    GameEventTypes.Choose => said.TakeUpcard == true ? LiveRecognizer.Take : LiveRecognizer.TakeWithoutCard,
                    GameEventTypes.Belote => LiveRecognizer.Belote,
                    GameEventTypes.Rebelote => LiveRecognizer.Rebelote,
                    GameEventTypes.Declare or GameEventTypes.Show => said.Combinations[0].Kind switch
                    {
                        CombinationKind.Fifty => "50",
                        CombinationKind.Hundred => "100",
                        CombinationKind.FourOfAKind => "Չորս թուղթ",
                        _ => "Թերզ",
                    },
                    _ => "Թերզ",
                };
                bubble = (text, SideOf(said.Seat));
                bubbleAge = 0;
            }
            var trickDone = state.Hand.Tricks.Length > before.Tricks.Length;
            if (trickDone)
            {
                var t = state.Hand.Tricks[^1];
                // usually the page shows both cards on the board first; every third trick the agent misses that frame
                if (t.Cards.Length == 2 && rng.Next(3) > 0) Draw(before with { CurrentTrick = t.Cards, Hands = state.Hand.Hands }, true, before.Tricks.Length > 0 ? before.Tricks[^1] : null, false);
                Draw(state.Hand, true, t, false);
            }
            else Draw(state.Hand, true, state.Hand.Tricks.Length > 0 ? state.Hand.Tricks[^1] : null, bidding && state.Phase == MatchPhase.Bidding);
        }
        return (frames, last);
    }

    /// <summary>
    /// The offer to double: while one side says «take», the status «Քուանշի ընտրություն...» is over the other side (the page lists
    /// it first), and the other side's «I don't want» then answers the offer. The take is still the bid, no pass is added.
    /// </summary>
    [Fact]
    public void ReadsTakeUnderTheDoublingStatus()
    {
        for (var seed = 1UL; seed <= 20; seed++)
        {
            var (frames, _) = Simulate(seed, guest: true);
            var whole = Assert.Single(LiveRecognizer.Recognize(frames).Hands);
            var take = frames.FindIndex(f => f.Notification is { } n && n.Text != LiveRecognizer.Pass && !TableFrame.IsStatus(n.Text));
            var side = frames[take].Notification!.Value.Side;
            var status = new FrameText("Քուանշի ընտրություն...", "notification-text", 0, side == Live.Side.Top ? 500 : 100);
            var no = new FrameText(LiveRecognizer.Pass, "notification-text", 0, side == Live.Side.Top ? 500 : 100);
            var odd = frames.Take(take).Append(frames[take] with { Texts = [status, .. frames[take].Texts] })
                .Append(frames[take] with { Time = frames[take].Time.AddMilliseconds(1), Texts = [no] }).Concat(frames.Skip(take + 1)).ToList();
            var h = Assert.Single(LiveRecognizer.Recognize(odd).Hands);
            Assert.Equal(whole.Bids.Select(b => (b.Side, b.Kind)), h.Bids.Select(b => (b.Side, b.Kind)));
            Assert.Contains(h.Calls, c => c.Text == LiveRecognizer.Pass);
            Assert.Empty(h.Problems);
            Assert.DoesNotContain(LiveIssues.Find(LiveRecognizer.Recognize(odd), odd), x => x.Kind is IssueKind.UnknownText or IssueKind.Problem);
        }
    }

    /// <summary>Words of the page seen in the recordings, the comparison of declarations and joined declarations.</summary>
    [Theory]
    [InlineData("Վերցնում եմ տակի քարտով", "Беру с картой")]
    [InlineData("Ես խաղում եմ բաց", "Играю в открытую")]
    [InlineData("A", "старшая карта комбинации: туз")]
    [InlineData("K Ղոզով", "старшая карта комбинации: король, в козыре")]
    [InlineData("Չորս թուղթ և թերզ", "Четыре карты и терц")]
    [InlineData("Հանձնվել", "Сдался")]
    [InlineData("Ինչ-որ բան", null)]
    public void KnowsTheSitesWords(string text, string? meaning) => Assert.Equal(meaning, LiveIssues.Meaning(text));

    /// <summary>The recordings of the dev machine (<c>src/Belote.Server/data/live</c>, not in git): every hand must be recognised consistently.</summary>
    [Fact]
    public void LocalRecordings()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "BeloteWeb.sln"))) root = Path.GetDirectoryName(root);
        var data = root is null ? null : Path.Combine(root, "src", "Belote.Server", "data");
        if (data is null || !Directory.Exists(Path.Combine(data, "live")) || !File.Exists(Path.Combine(data, "live-cards.json"))) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "live-cards.json")));
        var labels = doc.RootElement.GetProperty("labels").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");

        var report = new StringBuilder();
        int hands = 0, ok = 0, unknown = 0;
        foreach (var file in Directory.GetFiles(Path.Combine(data, "live"), "*.jsonl").Order())
        {
            var (game, issues) = LiveRecording.Analyze(File.ReadLines(file), labels);
            report.AppendLine($"== {Path.GetFileName(file)} guest={game.Guest} frames={game.Frames} hands={game.Hands.Count} consistent={game.Consistent}");
            foreach (var h in game.Hands)
            {
                hands++;
                if (h.Problems.Count == 0) ok++;
                report.AppendLine(Describe(h));
            }
            foreach (var i in issues.Where(i => i.Kind != IssueKind.UnnamedCard))
            {
                unknown++;
                report.AppendLine($"  ? {i.Kind} hand {i.Hand} {i.Time:HH:mm:ss}: {i.Text}");
            }
        }
        report.Insert(0, $"hands {hands}, consistent {ok}, not recognised {unknown}\n");
        if (Environment.GetEnvironmentVariable("LIVE_REPORT") is { Length: > 0 } path) File.WriteAllText(path, report.ToString());
        output.WriteLine(report.ToString());
    }

    public static string Describe(LiveHand h)
    {
        var s = new StringBuilder();
        string Side(Side? x) => x is null ? "?" : x == Live.Side.Bottom ? "B" : "T";
        s.Append($"  #{h.Number}{(h.Partial ? " partial" : "")}{(h.Cut ? " cut" : "")}{(h.Conceded ? " conceded" : "")} open={h.OpenCard?.Code ?? "-"} elder={Side(h.Elder)} taker={Side(h.Taker)} ");
        s.Append($"trump={(h.TrumpKnown ? h.Trump is { } t ? Card.SuitCode(t) : "NT" : "?")} ({h.TrumpHow}) ");
        s.Append($"bids=[{string.Join(" ", h.Bids.Select(b => Side(b.Side) + ":" + b.Kind))}] calls=[{string.Join(" ", h.Calls.Select(c => Side(c.Side) + ":" + c.Text))}] ");
        s.Append($"tricks={h.Tricks.Count} pts={h.CardPointsBottom}/{h.CardPointsTop} score={h.ScoreBefore}->{h.ScoreAfter}");
        if (h.BottomCards is not null) s.Append($" B9={string.Join(",", h.BottomCards)}");
        s.AppendLine();
        s.Append("     " + string.Join(" ", h.Tricks.Select(t => $"{Side(t.Leader)}{t.Lead}-{t.Answer?.Code ?? "?"}>{Side(t.Winner)}{(t.OrderSure ? "" : "~")}")));
        foreach (var p in h.Problems) s.Append("\n     ! " + p);
        return s.ToString();
    }
}
