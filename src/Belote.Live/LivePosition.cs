using System.Collections.Immutable;
using Belote.Engine;

namespace Belote.Live;

/// <summary>
/// The position of a hand being played on the other site, as the engine's <see cref="MatchState"/> seen by the person (seat 0 =
/// the bottom player, seat 1 = the top one), so the strong bot can give a hint there too. Pure.
/// <para>
/// The engine needs whole hands, but only the person's own cards are known: the opponent gets cards that fit everything seen
/// (every card it played was legal, its declarations, its Belote) and the stock gets the rest. Only
/// <see cref="View"/> (seat 0) is used, which hides those made-up cards, so the hint depends on what the person
/// could know only. The recognised bids, declarations and cards are applied with <see cref="BeloteGame.Apply"/>: a position
/// that breaks the engine's rules gives no hint (<see cref="Result.Why"/>).
/// </para>
/// </summary>
public static class LivePosition
{
    public const int Bottom = 0, Top = 1;

    /// <summary><see cref="State"/>: the position (null: none, <see cref="Why"/> says why, in Russian).</summary>
    public sealed record Result(MatchState? State, string? Why)
    {
        /// <summary>The person is to act now and has a choice.</summary>
        public bool PersonToAct => State is { } s && s.ToAct == Bottom && BeloteGame.LegalActions(s, Bottom).Count > 0;
    }

    private static Result No(string why) => new(null, why);

    /// <summary>The bubble texts of the declarations (joined ones are split at « և »).</summary>
    public static IReadOnlyList<CombinationKind> Declarations(string text)
    {
        var list = new List<CombinationKind>();
        foreach (var part in text.Split(" և ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part)
            {
                case "Թերզ" or "թերզ": list.Add(CombinationKind.Tierce); break;
                case "Երկու թերզ" or "երկու թերզ": list.Add(CombinationKind.Tierce); list.Add(CombinationKind.Tierce); break;
                case "50": list.Add(CombinationKind.Fifty); break;
                case "100": list.Add(CombinationKind.Hundred); break;
                case "Չորս թուղթ" or "չորս թուղթ": list.Add(CombinationKind.FourOfAKind); break;
            }
        }
        return list;
    }

    /// <summary>The high card said while two declarations of a kind are compared: «A», «K Ղոզով» (Ղոզով = in trump).</summary>
    public static (Rank Rank, bool InTrump)? HighCard(string text)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is 0 or > 2 || (parts.Length == 2 && parts[1] != "Ղոզով")) return null;
        Rank? rank = parts[0] switch
        {
            "9" => Rank.Nine, "10" => Rank.Ten, "J" => Rank.Jack, "Q" => Rank.Queen, "K" => Rank.King, "A" => Rank.Ace, _ => null,
        };
        return rank is { } r ? (r, parts.Length == 2) : null;
    }

    /// <summary>
    /// What each side declared in the first trick, and the high card it named. The page says a declaration again when it is
    /// shown (the second trick: «Թերզ» … «Թերզ»), so a repeated text of the same side is the showing, not another combination.
    /// </summary>
    public static (List<CombinationKind>[] Kinds, (Rank Rank, bool InTrump)?[] High, bool[] Shown) Declared(IEnumerable<LiveCall> calls)
    {
        var kinds = new[] { new List<CombinationKind>(), new List<CombinationKind>() };
        var high = new (Rank, bool)?[2];
        var said = new[] { new HashSet<string>(), new HashSet<string>() };
        var shown = new bool[2];
        foreach (var c in calls)
        {
            var seat = SeatOf(c.Side);
            if (shown[seat]) continue;
            var k = Declarations(c.Text);
            if (k.Count > 0)
            {
                if (!said[seat].Add(c.Text)) shown[seat] = true;
                else kinds[seat].AddRange(k);
            }
            else if (HighCard(c.Text) is { } hc) high[seat] ??= hc;
        }
        return (kinds, high, shown);
    }

    /// <summary>The latest position of <paramref name="hand"/> (the hand going on now, the last one of a recording on the air).</summary>
    public static Result Build(LiveHand hand, RuleSet? rules = null)
    {
        rules ??= RuleSet.Default;
        if (hand.Partial) return No("раздача началась до записи");
        if (hand.Conceded || !hand.Cut) return No("раздача окончена");
        if (hand.Elder is not { } elderSide) return No("не видно, кто ходит первым");
        if (hand.OpenCard is not { } up) return No("не видно открытой карты");
        var elder = SeatOf(elderSide);
        var dealer = 1 - elder;

        var bids = hand.Bids;
        var takeAt = -1;
        for (var i = 0; i < bids.Count; i++)
            if (bids[i].Kind != BidKind.Pass) { takeAt = i; break; }
        if (bids.Count > (takeAt >= 0 ? takeAt + 1 : 4)) return No("лишние слова в торговле");
        var biddingOver = takeAt >= 0;
        var round1 = takeAt is 0 or 1;
        if (round1 && bids[takeAt].Kind != BidKind.Take) return No("в первом круге взяли не открытую карту");
        if (biddingOver && !round1 && !hand.TrumpKnown) return No("козырь ещё не распознан");
        var contractor = biddingOver ? SeatOf(bids[takeAt].Side) : -1;
        var tookCard = round1 || (biddingOver && bids[takeAt].Kind != BidKind.TakeWithoutCard);

        // The person's cards: 6 while bidding, all 9 after it.
        var nine = hand.BottomCards;
        if (biddingOver && nine is null) return No("не видно моих карт");
        var six = hand.BottomDealt;
        if (nine is not null)
        {
            var mineWithoutUp = nine.Where(c => !(contractor == Bottom && tookCard && c == up)).ToList();
            if (six is null || !six.All(mineWithoutUp.Contains)) six = mineWithoutUp.Take(rules.InitialHandSize).ToList();
        }
        if (six is null || six.Count != rules.InitialHandSize) return No("не видно моих карт");
        if (six.Contains(up)) return No("открытая карта в моей руке");
        IReadOnlyList<Card> mine = nine ?? six;

        // Who played which card: the person's are known, every other one is the opponent's.
        var tricks = hand.Tricks.Select(t => (Cards: t.Answer is { } a ? new[] { t.Lead, a } : [t.Lead], t.OrderSure)).ToList();
        if (!biddingOver && tricks.Count > 0) return No("карты сыграны до выбора козыря");
        var topPlayed = tricks.SelectMany(t => t.Cards).Where(c => !mine.Contains(c)).ToList();
        if (topPlayed.Count > 9) return No("слишком много карт соперника");

        // Declarations in the bubbles, per side; Belote of the opponent.
        var (declared, high, shownSaid) = Declared(hand.Calls);
        var topBelote = hand.Calls.Any(c => c.Side == Side.Top && c.Text is LiveRecognizer.Belote or LiveRecognizer.Rebelote);
        Suit? trump = biddingOver ? (round1 ? up.Suit : hand.Trump) : null;
        // The opponent's combination as far as it is known: the cards it showed, the high card it named.
        var topShown = hand.TopShown.Where(c => !(nine ?? six).Contains(c)).ToHashSet();

        var known = new HashSet<Card>(mine) { up };
        foreach (var c in topPlayed) known.Add(c);
        var topMust = topPlayed.Concat(hand.TopShown.Where(c => !mine.Contains(c))).Where(c => c != up).Distinct().ToList();
        foreach (var c in topMust) known.Add(c);
        var pool = Deck.Standard24.Where(c => !known.Contains(c)).ToList();

        // Suits the opponent did not have: it answered a lead with another suit (and no trump: then it had no trump either).
        var lacks = new HashSet<Suit>();
        if (biddingOver)
            foreach (var (cards, _) in tricks)
                if (cards.Length == 2 && cards.Count(c => mine.Contains(c)) == 1)
                {
                    var lead = cards[0];
                    var answer = cards[1];
                    if (mine.Contains(answer)) continue; // (a guessed order is checked by the replay)
                    if (answer.Suit != lead.Suit)
                    {
                        lacks.Add(lead.Suit);
                        if (trump is { } t && answer.Suit != t) lacks.Add(t);
                    }
                }
        var allowed = pool.Where(c => !lacks.Contains(c.Suit)).ToList();

        var topCount = biddingOver ? 9 : rules.InitialHandSize; // the opponent's cards dealt so far (with the upcard if it took it)
        var rng = new SplitMix64(SplitMix64.Derive((ulong)hand.Start.UtcTicks, hand.Number));
        string? lastWhy = null;
        foreach (var strict in new[] { true, false })
            for (var attempt = 0; attempt < 400; attempt++)
            {
                var top = new List<Card>(biddingOver ? topMust : []);
                if (topBelote && strict && trump is { } bt)
                    foreach (var kq in new[] { new Card(Rank.King, bt), new Card(Rank.Queen, bt) })
                        if (!top.Contains(kq) && allowed.Contains(kq)) top.Add(kq);
                var source = biddingOver ? allowed : pool;
                if (biddingOver && strict)
                    foreach (var kind in declared[Top])
                    {
                        // the offered card it took may be a part of the combination
                        var held = contractor == Top && tookCard && !top.Contains(up) ? [.. top, up] : top;
                        if (!Fits(held, kind, rules) && Pick(Named(Candidates(kind, rules), kind, high[Top], trump), held, source, topCount, ref rng) is { } add)
                            top.AddRange(add);
                    }
                var rest = Shuffle(source.Where(c => !top.Contains(c)).ToList(), ref rng);
                var need = topCount - top.Count - (biddingOver && contractor == Top && tookCard && !top.Contains(up) ? 1 : 0);
                if (need < 0 || rest.Count < need) { lastWhy = "карты соперника не сходятся"; continue; }
                top.AddRange(rest.Take(need));
                if (biddingOver && contractor == Top && tookCard && !top.Contains(up)) top.Add(up);
                // No Belote said when it played the king or queen of trump: it did not hold the other one (the page says it by itself).
                // (unless both were played: then the bubble was missed; both still in hand is possible: it is said with the first)
                if (trump is { } tr && !topBelote && new[] { new Card(Rank.King, tr), new Card(Rank.Queen, tr) } is var pair
                    && pair.All(top.Contains) && pair.Any(topPlayed.Contains) && !pair.All(topPlayed.Contains))
                {
                    lastWhy = "у соперника король и дама козыря без «Блота»";
                    continue;
                }

                var r = Replay(hand, rules, elder, dealer, up, six, nine, top, pool, contractor, tookCard, trump, tricks, declared, strict,
                    [Prefer(null, high[Bottom], trump), Prefer(topShown, high[Top], trump)], shownSaid[Bottom]);
                if (r.State is not null) return r;
                lastWhy = r.Why;
            }
        return No(lastWhy ?? "позиция не сходится с правилами");
    }

    /// <summary>One decision of a finished hand: the position before it, who acted (0 = the bottom player) and what they did.</summary>
    public sealed record Step(MatchState Before, int Seat, string ActionId);

    /// <summary>
    /// Every bid and card of a finished hand as engine positions, for judging the players (<see cref="DecisionJudge"/>). Needs all 9 cards of both,
    /// so a hand whose cards were thrown has none (null). Which 6 of the top player's cards were dealt first is not seen: in the bidding positions
    /// its hand is one possible choice (<see cref="PossibleSixes"/> has the others); the card play does not depend on it.
    /// </summary>
    public static IReadOnlyList<Step>? Steps(LiveHand hand, RuleSet rules)
    {
        if (hand.Partial || hand.Cut || hand.Conceded || hand.Problems.Count > 0 || hand.Tricks.Count != 9 || hand.Tricks.Any(t => t.Answer is null)) return null;
        if (hand.BottomCards is not { Count: 9 } nine || hand.TopCards is not { Count: 9 } top || hand.BottomDealt is not { Count: 6 } six) return null;
        if (hand.Elder is not { } elder || hand.OpenCard is not { } up || !hand.TrumpKnown || hand.Bids.Count == 0) return null;
        var take = hand.Bids[^1];
        if (take.Kind == BidKind.Pass || !six.All(nine.Contains)) return null;
        var tricks = hand.Tricks.Select(t => (new[] { t.Lead, t.Answer!.Value }, t.OrderSure)).ToList();
        var pool = Deck.Standard24.Where(c => !nine.Contains(c) && !top.Contains(c) && c != up).ToList();
        var (declared, high, shown) = Declared(hand.Calls);
        var steps = new List<Step>();
        Replay(hand, rules, SeatOf(elder), 1 - SeatOf(elder), up, six, nine, [.. top], pool, SeatOf(take.Side), take.Kind != BidKind.TakeWithoutCard, hand.Trump,
            tricks, declared, strict: false, [Prefer(null, high[Bottom], hand.Trump), Prefer(hand.TopShown.ToHashSet(), high[Top], hand.Trump)], shown[Bottom], steps);
        return steps.Count(s => s.Before.Phase == MatchPhase.Playing) == 18 ? steps : null;
    }

    /// <summary>Every 6 cards the top player may have been dealt first, given its 9 (never the offered card).</summary>
    public static IReadOnlyList<IReadOnlyList<Card>> PossibleSixes(LiveHand hand)
    {
        var cards = (hand.TopCards ?? []).Where(c => c != hand.OpenCard).ToList();
        return [.. Enumerable.Range(0, 1 << cards.Count).Where(m => System.Numerics.BitOperations.PopCount((uint)m) == 6)
            .Select(m => (IReadOnlyList<Card>)[.. cards.Where((_, i) => (m >> i & 1) == 1)])];
    }

    /// <summary>
    /// What the person sees in the rebuilt position of <paramref name="hand"/>. The opponent's cards in <paramref name="state"/> are
    /// partly made up, and its declarations with them (the engine shows them by itself in the second trick, settles them, …), so
    /// a declaration of the opponent is seen in full only when its cards were really seen (shown, played, the offered card it
    /// took) or named exactly («K Ղոզով»: to the king in trump); else only its kind is known, as it was said. One that was heard
    /// but did not fit into the position is there as its kind too: the opponent was not silent.
    /// </summary>
    public static PlayerView View(LiveHand hand, MatchState state)
    {
        var view = PlayerView.For(state, Bottom);
        var (declared, high, _) = Declared(hand.Calls);
        var seen = hand.TopShown.Select(c => c.Code).Concat(view.Tricks.SelectMany(t => t.Cards)).Concat(view.CurrentTrick).ToHashSet();
        if (view.Contractor == Top && view.UpcardTaken && hand.OpenCard is { } up) seen.Add(up.Code);

        CombinationInfo Seen(CombinationInfo c)
        {
            if (c.Hidden || CodesOf(c).All(seen.Contains)) return c;
            if (high[Top] is { InTrump: true } h && c.Suit is not null && c.Suit == view.Trump && c.HighRank == Card.RankCode(h.Rank)) return c;
            return CombinationInfo.Mask(Enum.Parse<CombinationKind>(c.Kind));
        }

        var top = view.Declarations[Top].Select(Seen).ToList();
        if (state.Phase == MatchPhase.Playing && state.Rules.CombinationsEnabled)
            foreach (var kind in declared[Top].GroupBy(k => k))
                for (var i = top.Count(c => c.Kind == kind.Key.ToString()); i < kind.Count(); i++) top.Add(CombinationInfo.Mask(kind.Key));
        return view with
        {
            Declarations = [view.Declarations[Bottom], top],
            Events = [.. view.Events.Select(e => e.Seat == Top && e.Combinations is { } cs ? e with { Combinations = [.. cs.Select(Seen)] } : e)],
        };
    }

    /// <summary>The cards a combination named with its suit and high card consists of.</summary>
    private static IEnumerable<string> CodesOf(CombinationInfo c)
    {
        if (c.Cards is not null) return c.Cards;
        if (c.Suit is null) return Deck.Suits.Select(s => c.HighRank + Card.SuitCode(s));
        var ranks = Deck.Ranks.Select(Card.RankCode).ToList();
        var high = ranks.IndexOf(c.HighRank);
        return Enumerable.Range(high - c.Length + 1, c.Length).Select(i => ranks[i] + c.Suit);
    }

    private static int SeatOf(Side s) => s == Side.Bottom ? Bottom : Top;

    /// <summary>Deals the made-up deal and applies the recognised bids, declarations and cards.</summary>
    private static Result Replay(LiveHand hand, RuleSet rules, int elder, int dealer, Card up, IReadOnlyList<Card> six, IReadOnlyList<Card>? nine,
        List<Card> top, List<Card> pool, int contractor, bool tookCard, Suit? trump, List<(Card[] Cards, bool OrderSure)> tricks,
        List<CombinationKind>[] declared, bool strict, Func<CombinationInfo, int>[] prefer, bool personShowed, List<Step>? steps = null)
    {
        var biddingOver = contractor >= 0;
        // The opponent's first 6 (never the upcard) and the cards it gets after bidding.
        var topDealt = top.Where(c => !(biddingOver && contractor == Top && tookCard && c == up)).ToList();
        var topSix = topDealt.Take(rules.InitialHandSize).ToList();
        var extras = new List<Card>[2];
        extras[Bottom] = nine is null ? [] : [.. nine.Where(c => !six.Contains(c) && !(contractor == Bottom && tookCard && c == up))];
        extras[Top] = [.. topDealt.Skip(rules.InitialHandSize)];
        if (biddingOver)
        {
            var want = new int[2];
            want[contractor] = tookCard ? rules.TakerExtraCards : rules.ChooserWithoutUpcardExtraCards;
            want[1 - contractor] = rules.OtherExtraCards;
            if (extras[Bottom].Count != want[Bottom] || extras[Top].Count != want[Top]) return No("число карт не сходится с правилами");
        }
        var used = new HashSet<Card>(six.Concat(topSix).Concat(extras[0]).Concat(extras[1])) { up };
        var stock = extras[elder].Concat(extras[dealer]).Concat(pool.Where(c => !used.Contains(c))).ToList();
        if (used.Count + stock.Count - extras[0].Count - extras[1].Count != 24) return No("колода не сходится");

        var state = new MatchState
        {
            Rules = rules,
            Seed = 0,
            FirstDealer = dealer,
            Phase = MatchPhase.Bidding,
            Scores = hand.ScoreBefore is { } s ? [s.Bottom, s.Top] : [0, 0],
            Hand = new HandState
            {
                Number = hand.Number,
                Dealer = dealer,
                Hands = [[.. six.Order()], [.. topSix.Order()]],
                Stock = [.. stock],
                Upcard = up,
                BidTurn = elder,
                Leader = elder,
            },
        };
        try
        {
            foreach (var b in hand.Bids)
            {
                var seat = SeatOf(b.Side);
                string id;
                if (b.Kind == BidKind.Pass) id = ActionTypes.Pass;
                else if (state.Hand.Round == BiddingRound.First) id = ActionTypes.Take;
                else id = LegalAction.ChooseAction(trump, take: tookCard).Id;
                steps?.Add(new Step(state, seat, id));
                state = BeloteGame.Apply(state, seat, id);
            }
            if (biddingOver && state.Phase != MatchPhase.Playing) return No("торговля не сходится");

            var pending = new[] { new List<CombinationKind>(declared[0]), new List<CombinationKind>(declared[1]) };
            foreach (var (cards, sure) in tricks)
            {
                var order = cards;
                if (!sure && cards.Length == 2 && Owner(cards[0], nine) != state.ToAct) order = [cards[1], cards[0]];
                foreach (var card in order)
                {
                    var seat = Owner(card, nine);
                    if (state.ToAct != seat) return No("очерёдность ходов не сходится");
                    state = BeforeCard(state, seat, pending[seat], strict && seat == Top, prefer[seat]);
                    if (state.ToAct != seat) return No("очерёдность ходов не сходится");
                    var play = BeloteGame.LegalActions(state, seat).FirstOrDefault(a => a.Type == ActionTypes.Play && a.Card == card.Code);
                    if (play is null) return No($"карта {card} не по правилам");
                    steps?.Add(new Step(state, seat, play.Id));
                    state = BeloteGame.Apply(state, seat, play.Id);
                }
            }
            if (state.Phase == MatchPhase.MatchOver || state.Hand.Number != hand.Number) return No("раздача окончена");
            // The person to act: what was already said before the card is applied first: the declarations, and the showing only
            // when the person said it already (on that site the person shows by itself: the bot is to tell it to).
            if (state.ToAct == Bottom && state.Phase == MatchPhase.Playing)
                state = BeforeCard(state, Bottom, pending[Bottom], strict: false, prefer[Bottom], show: personShowed);
            return new Result(state, null);
        }
        catch (RuleViolationException e)
        {
            return No("позиция не сходится с правилами: " + e.Message);
        }
        catch (InvalidOperationException e)
        {
            return No("позиция не сходится с правилами: " + e.Message);
        }
    }

    private static int Owner(Card c, IReadOnlyList<Card>? nine) => nine is not null && nine.Contains(c) ? Bottom : Top;

    /// <summary>
    /// Before a card of <paramref name="seat"/>: its declarations of the first trick (the strongest of each kind said) and the
    /// showing in the second trick (<paramref name="show"/>; a card already played after it means it was shown, a missed bubble
    /// is likelier than a combination not shown). <paramref name="strict"/>: a declaration that does not fit fails.
    /// </summary>
    private static MatchState BeforeCard(MatchState state, int seat, List<CombinationKind> pending, bool strict, Func<CombinationInfo, int> prefer, bool show = true)
    {
        if (state.Hand.Tricks.Length == 0)
            while (pending.Count > 0)
            {
                var kind = pending[0];
                pending.RemoveAt(0);
                var best = BeloteGame.LegalActions(state, seat)
                    .Where(a => a.Type == ActionTypes.Declare && a.Combination is { } c && c.Kind == kind.ToString())
                    .OrderByDescending(a => prefer(a.Combination!)).ThenByDescending(a => a.Combination!.Value).FirstOrDefault();
                if (best is null)
                {
                    if (strict) throw new RuleViolationException($"no {kind} to declare");
                    continue;
                }
                state = BeloteGame.Apply(state, seat, best.Id);
            }
        else pending.Clear();
        if (show && BeloteGame.LegalActions(state, seat).Any(a => a.Type == ActionTypes.Show)) state = BeloteGame.Apply(state, seat, ActionTypes.Show);
        return state;
    }

    /// <summary>
    /// Which of the combinations a side may declare it really declared: the one whose cards it showed, else the one with the
    /// high card it named («K Ղոզով»: in trump), else the most valuable.
    /// </summary>
    private static Func<CombinationInfo, int> Prefer(HashSet<Card>? shown, (Rank Rank, bool InTrump)? high, Suit? trump) => c =>
    {
        var score = 0;
        if (shown is { Count: > 0 } && c.Cards is { Count: > 0 } cards && cards.All(x => shown.Contains(Card.Parse(x)))) score += 2;
        if (high is { } h && c.Kind != nameof(CombinationKind.FourOfAKind) && c.HighRank == Card.RankCode(h.Rank)
            && (!h.InTrump || (trump is { } t && c.Suit == Card.SuitCode(t)))) score += 1;
        return score;
    };

    /// <summary>The candidates of a run with the named high card (in trump when said so); all of them when none fits.</summary>
    private static IReadOnlyList<Card[]> Named(IReadOnlyList<Card[]> candidates, CombinationKind kind, (Rank Rank, bool InTrump)? high, Suit? trump)
    {
        if (high is not { } h || kind == CombinationKind.FourOfAKind) return candidates;
        var named = candidates.Where(c => c[^1].Rank == h.Rank && (!h.InTrump || c[^1].Suit == trump)).ToList();
        return named.Count > 0 ? named : candidates;
    }

    private static bool Fits(List<Card> hand, CombinationKind kind, RuleSet rules) => Combinations.Find(hand, rules).Any(c => c.Kind == kind);

    /// <summary>Every set of cards that makes a combination of this kind.</summary>
    private static IReadOnlyList<Card[]> Candidates(CombinationKind kind, RuleSet rules)
    {
        var list = new List<Card[]>();
        if (kind == CombinationKind.FourOfAKind)
        {
            foreach (var r in Deck.Ranks) list.Add([.. Deck.Suits.Select(s => new Card(r, s))]);
            return list;
        }
        var length = kind switch { CombinationKind.Tierce => 3, CombinationKind.Fifty => 4, _ => 5 };
        foreach (var s in Deck.Suits)
            for (var i = 0; i + length <= Deck.Ranks.Count; i++)
                list.Add([.. Deck.Ranks.Skip(i).Take(length).Select(r => new Card(r, s))]);
        return list;
    }

    /// <summary>A random candidate that the opponent can hold besides <paramref name="hand"/>: its missing cards, or null.</summary>
    private static List<Card>? Pick(IReadOnlyList<Card[]> candidates, List<Card> hand, List<Card> source, int room, ref SplitMix64 rng)
    {
        var fitting = candidates
            .Select(c => c.Where(x => !hand.Contains(x)).ToList())
            .Where(missing => missing.All(source.Contains) && hand.Count + missing.Count <= room)
            .ToList();
        return fitting.Count == 0 ? null : fitting[(int)rng.NextBelow((ulong)fitting.Count)];
    }

    private static List<Card> Shuffle(List<Card> cards, ref SplitMix64 rng)
    {
        for (var i = cards.Count - 1; i > 0; i--)
        {
            var j = (int)rng.NextBelow((ulong)(i + 1));
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
        return cards;
    }
}
