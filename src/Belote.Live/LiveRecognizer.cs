using Belote.Engine;

namespace Belote.Live;

/// <summary>
/// Turns the snapshots of a game on the other site (Totogaming Blot) into hands: deal, bids, declarations, tricks. Pure.
/// Works on both kinds of recordings: a history replay (the person's own cards face-up) and a table watched live or as a
/// guest (only the cards on the table are seen). Every recognised hand is checked against the rules with the engine
/// (trick winners, follow suit), so a mistake of the recognition shows up as a problem instead of a wrong game.
/// </summary>
public static class LiveRecognizer
{
    // The bubbles of the Armenian page.
    public const string Pass = "Չեմ ուզում";
    public const string Take = "Վերցնում եմ";
    public const string TakeWithoutCard = "Վերցնում եմ առանց տակի քարտի";
    /// <summary>«I take with the card under it» (round 2: another suit, the offered card goes to the taker too).</summary>
    public const string TakeWithCard = "Վերցնում եմ տակի քարտով";
    /// <summary>«I play open»: the player shows the rest of the hand face-up (a claim).</summary>
    public const string PlayOpen = "Ես խաղում եմ բաց";
    public const string Belote = "Բլոտ";
    public const string Rebelote = "Ռե բլոտ";
    public const string Concede = "Նետել քարտերը";
    /// <summary>«Surrender» (the whole match) and «the time is over»: the hand stops early as with a concession.</summary>
    public const string Surrender = "Հանձնվել";
    public const string TimeOver = "Ժամանակը ավարտվեց";
    /// <summary>The status «choosing the trump …» over the side to act while the trump is chosen.</summary>
    public const string ChoosingTrump = "Ղոզի ընտրություն";

    private static bool IsStatus(string text) => TableFrame.IsStatus(text);

    private static readonly Zone[] Table = [Zone.BoardFirst, Zone.BoardSecond, Zone.BeatBottom, Zone.BeatTop];

    public static LiveGame Recognize(IReadOnlyList<TableFrame> frames)
    {
        var hands = new List<HandBuilder>();
        HandBuilder? h = null;
        TableFrame? prev = null;
        (string Text, Side Side)? lastNote = null;
        var maxReplayHand = 0;
        var prevDealt = false;
        foreach (var f in frames)
        {
            // A replay that is rewound or started again: skip what was already seen.
            var replayHand = f.ReplayHand;
            if (replayHand is { } rh && rh < maxReplayHand) continue;

            // Bidding is on: the offered card is shown (only while bidding; the stock stays on the desk all hand) or the
            // status bubble «choosing the trump …» (the agent may miss the offered card).
            var dealt = f.Count(Zone.OpenCard) > 0 || f.Notifications.Any(st => IsStatus(st.Text));
            var openCard = f.Known(Zone.OpenCard).Cast<Card?>().FirstOrDefault();
            var newReplayHand = replayHand is { } r && r > maxReplayHand && h is not null;
            // A new deal: the offered card appears again after cards were played, or another offered card is shown.
            // (the offered card may stay on the table during the first trick: only its appearing counts)
            // (and it may flicker off and on during the first trick: a new deal has an empty board)
            var boardEmpty = f.Count(Zone.BoardFirst) == 0 && f.Count(Zone.BoardSecond) == 0;
            var dealAgain = dealt && !prevDealt && boardEmpty && h is not null && h.Played;
            var otherCard = openCard is { } oc && h?.OpenCard is { } hc && oc != hc;
            if (h is null || (replayHand is null ? dealAgain || otherCard : newReplayHand))
            {
                var stale = h is null ? [] : Table.SelectMany(f.Known).ToHashSet();
                h = new HandBuilder(f, partial: !dealt && replayHand is null, stale, h?.LastTrick);
                hands.Add(h);
                lastNote = null;
            }
            if (replayHand is { } r2) maxReplayHand = Math.Max(maxReplayHand, r2);
            if (openCard is { } card) h.OpenCard ??= card;

            // The bubble: a new text or the same text on the other side is a new event.
            var note = f.Notification;
            if (note is { } n && n.Text.Length > 0 && (lastNote is null || lastNote.Value != n) && !IsStatus(n.Text)) h.Note(n.Text, n.Side, f.Time);
            lastNote = note;

            h.See(f, prev);
            prev = f;
            prevDealt = dealt;
        }
        var result = hands.Select((b, i) => b.Build(i + 1, i + 1 < hands.Count ? hands[i + 1].ScoreBefore : frames.LastOrDefault()?.Score, cut: i + 1 == hands.Count)).ToList();
        return new LiveGame(frames.FirstOrDefault(f => f.Game is not null)?.Game, frames.Any(f => f.Guest), frames.Count, result)
        {
            Target = frames.Select(TargetOf).FirstOrDefault(t => t is not null),
            Prize = frames.Select(PrizeOf).FirstOrDefault(p => p is not null),
            OutOfTime = frames.Count > 0 ? OutOfTime(frames[^1]) : null,
        };
    }

    /// <summary>The game's info lists its values in order: time («2m. / 10sec.»), target score, prize.</summary>
    private static List<string> InfoValues(TableFrame f) => [.. f.Texts.Where(t => t.Class == "value").Select(t => t.Text)];

    private static decimal? PrizeOf(TableFrame f) => InfoValues(f) is { Count: >= 3 } v ? OpponentTracker.Money(v[2]) : null;

    private static int? TargetOf(TableFrame f)
    {
        var values = InfoValues(f);
        return values.Count >= 2 && int.TryParse(values[1], out var n) && n is > 0 and < 2000 ? n : null;
    }

    private static Side? OutOfTime(TableFrame f)
    {
        var zero = f.Texts.Where(t => t.Class == "timer_gameTime_text" && t.Text == "00:00").Select(t => t.Y < f.Height / 2 ? Side.Top : Side.Bottom).Distinct().ToList();
        return zero.Count == 1 ? zero[0] : null;
    }

    private sealed class TrickBuilder
    {
        public Card? Lead;
        public Card? Answer;
        public Side? Winner;
        public bool OrderSure = true;
        public bool Has(Card c) => Lead == c || Answer == c;
    }

    private sealed class HandBuilder(TableFrame first, bool partial, HashSet<Card> stale, HashSet<Card>? previousLastTrick)
    {
        /// <summary>The cards of the last trick seen (the page may draw it again at the start of the next hand).</summary>
        public HashSet<Card>? LastTrick => _tricks.LastOrDefault(t => t.Lead is not null && t.Answer is not null) is { } t ? [t.Lead!.Value, t.Answer!.Value] : null;

        public Card? OpenCard;
        private readonly List<TrickBuilder> _tricks = [];
        private readonly List<LiveBid> _bids = [];
        private readonly List<LiveCall> _calls = [];
        private readonly HashSet<Card> _topShown = [];
        private readonly List<Card> _bottomHand = [];
        private readonly List<Card> _bottomDealt = [];
        private readonly List<string> _problems = [];
        private Side? _firstLeadSide;
        private Side? _firstChooser;
        private string? _signFp;
        private string? _signSuit;
        private bool _gap;
        /// <summary>Frames come about every 0.5 s (unchanged ones at least every 4 s): a longer pause means the agent saw nothing.</summary>
        private static readonly TimeSpan MissedAfter = TimeSpan.FromSeconds(6);
        private bool _ownBeat;
        private DateTimeOffset _end = first.Time;
        public (int Bottom, int Top)? ScoreBefore { get; } = first.Score;

        /// <summary>A card was played: a fresh deal now starts a new hand.</summary>
        public bool Played => _tricks.Count > 0;

        public void Note(string text, Side side, DateTimeOffset time)
        {
            // After a take the bidding is over: «I don't want» then answers the offer to double («Քուանշի ընտրություն...»).
            var taken = _bids.Any(b => b.Kind != BidKind.Pass);
            if (text == Pass && !taken) _bids.Add(new LiveBid(side, BidKind.Pass, text, time));
            else if (text == TakeWithoutCard && !taken) _bids.Add(new LiveBid(side, BidKind.TakeWithoutCard, text, time));
            else if (text == TakeWithCard && !taken) _bids.Add(new LiveBid(side, BidKind.TakeWithCard, text, time));
            else if (text == Take && !taken) _bids.Add(new LiveBid(side, BidKind.Take, text, time));
            else _calls.Add(new LiveCall(side, text, time));
        }

        private TrickBuilder? Find(Card c) => _tricks.FirstOrDefault(t => t.Has(c));

        public void See(TableFrame f, TableFrame? prev)
        {
            _end = f.Time;
            // The agent saw nothing for a while before the first card (Chrome busy, the table redrawn): bubbles may be missing.
            if (_tricks.Count == 0 && prev is not null && f.Time - prev.Time > MissedAfter) _gap = true;
            // Cards of the previous hand still on the table: ignored until they are gone.
            if (stale.Count > 0) stale.IntersectWith(Table.SelectMany(f.Known));
            IReadOnlyList<Card> Fresh(Zone z) => [.. f.Known(z).Where(c => !stale.Contains(c))];

            // The person's own 9 cards (a replay or the person's own table): the first snapshot that shows them all.
            if (_bottomHand.Count == 0 && _tricks.Count == 0 && f.Count(Zone.BottomHand) == 9 && f.Known(Zone.BottomHand) is { Count: 9 } nine)
                _bottomHand.AddRange(nine);
            // Who chooses the trump first (the status «Ղոզի ընտրություն...» over the side to act): the elder, before any word is said.
            if (_bids.Count == 0 && _firstChooser is null && _tricks.Count == 0)
                foreach (var (text, side) in f.Notifications)
                    if (text.StartsWith(ChoosingTrump, StringComparison.Ordinal)) _firstChooser = side;
            // The trump's sign by the taker's side (the only place the page names a trump chosen in round 2).
            if (f.TrumpSign is { } sign && _bids.FirstOrDefault(b => b.Kind != BidKind.Pass) is { } take && (sign.Side is null || sign.Side == take.Side))
            {
                _signFp ??= sign.Fp;
                if (sign.Fp == _signFp) _signSuit ??= sign.Trump;
            }
            // The person's first 6 cards, while the trump is chosen (the strong bot's hint for the bidding needs them).
            if (_bottomDealt.Count == 0 && _bottomHand.Count == 0 && _tricks.Count == 0 && f.Count(Zone.BottomHand) == 6 && f.Known(Zone.BottomHand) is { Count: 6 } six)
                _bottomDealt.AddRange(six);
            foreach (var c in f.Known(Zone.TopHand)) _topShown.Add(c);

            // The last trick, moved to its winner's side (it may hold cards never seen on the board: the agent was slower).
            foreach (var zone in new[] { Zone.BeatBottom, Zone.BeatTop })
            {
                var side = zone == Zone.BeatBottom ? Side.Bottom : Side.Top;
                var cards = Fresh(zone);
                if (cards.Count != 2) continue;
                // Until this hand's first trick is collected, the page may draw the previous hand's last trick again.
                if (!_ownBeat && previousLastTrick is not null && previousLastTrick.SetEquals(cards)) continue;
                _ownBeat = true;
                var t = Find(cards[0]) ?? Find(cards[1]);
                if (t is null)
                {
                    t = new TrickBuilder { Lead = cards[0], Answer = cards[1], OrderSure = false };
                    _tricks.Add(t);
                }
                else if (t.Lead is null || t.Answer is null)
                {
                    var other = t.Has(cards[0]) ? cards[1] : cards[0];
                    if (Find(other) is null)
                    {
                        if (t.Lead is null) t.Lead = other;
                        else t.Answer = other;
                    }
                }
                if (t.Winner is { } w && w != side) _problems.Add($"взятка {cards[0]} {cards[1]} ушла то одному, то другому");
                t.Winner = side;
            }

            foreach (var c in Fresh(Zone.BoardFirst))
                if (Find(c) is null)
                {
                    if (_tricks.Count == 0 && prev is not null)
                    {
                        // Who led the first trick: the hand that got smaller.
                        var bottom = prev.Count(Zone.BottomHand) - f.Count(Zone.BottomHand);
                        var top = prev.Count(Zone.TopHand) - f.Count(Zone.TopHand);
                        if (bottom > 0 != top > 0) _firstLeadSide = bottom > 0 ? Side.Bottom : Side.Top;
                    }
                    _tricks.Add(new TrickBuilder { Lead = c });
                }
            foreach (var c in Fresh(Zone.BoardSecond))
                if (Find(c) is null)
                {
                    if (_tricks.Count > 0 && _tricks[^1] is { Answer: null, Lead: not null } last) last.Answer = c;
                    else _tricks.Add(new TrickBuilder { Answer = c });
                }
        }

        public LiveHand Build(int number, (int Bottom, int Top)? scoreAfter, bool cut)
        {
            var problems = new List<string>(_problems);
            // The elder bids first and leads the first trick; the lead (a hand getting smaller) is surer than a bubble's height.
            var elder = _firstLeadSide ?? (_bids.Count > 0 ? _bids[0].Side : partial ? null : _firstChooser);
            // The agent missed the start of the bidding (a pause in the recording): the elder's first word was a pass.
            if (_gap && !partial && _firstLeadSide is { } el && _bids.Count > 0 && _bids[0].Side != el && _bids[0].Kind != BidKind.Pass)
                _bids.Insert(0, new LiveBid(el, BidKind.Pass, "(не записано: агент не видел стол)", _bids[0].Time));
            if (!partial && _bids.Count > 0 && _firstLeadSide is { } fl && fl != _bids[0].Side)
                problems.Add($"первым торговался {Who(_bids[0].Side)}, а первую карту положил {Who(fl)}");

            // The contract: a take before two passes is round 1 (the offered card's suit); otherwise the suit is found from the tricks.
            var takeAt = _bids.FindIndex(b => b.Kind != BidKind.Pass);
            var taker = takeAt >= 0 ? _bids[takeAt].Side : (Side?)null;
            var round1 = takeAt >= 0 && takeAt < 2 && _bids[takeAt].Kind == BidKind.Take;
            var conceded = _calls.Any(c => c.Text is Concede or Surrender or TimeOver)
                // a hand followed by a new deal before all cards were played was stopped (thrown cards, a claim): the bubble may be missed
                || (!cut && !partial && _tricks.Count is > 0 and < 9 && _tricks.All(t => t.Lead is not null));
            var plays = _tricks.SelectMany(t => new[] { t.Lead, t.Answer }).OfType<Card>().ToList();
            if (_tricks.Any(t => t.Lead is null)) problems.Add("взятка без первой карты");

            // Which trumps fit every trick whose winner was seen.
            var fitting = new List<Suit?> { Suit.Clubs, Suit.Diamonds, Suit.Hearts, Suit.Spades, null }.Where(t => Fits(elder, t)).ToList();
            bool trumpKnown;
            Suit? trump = null;
            string how;
            if (round1 && OpenCard is { } offered)
            {
                trumpKnown = true;
                trump = offered.Suit;
                how = "взята открытая карта";
                if (!fitting.Contains(trump)) problems.Add($"взятки не сходятся с козырем {Card.SuitCode(offered.Suit)}");
            }
            else if (SignTrump(_signSuit) is { } bySign)
            {
                trumpKnown = true;
                trump = bySign.Suit;
                how = "значок козыря";
                if (!fitting.Contains(trump)) problems.Add($"взятки не сходятся с козырем по значку {_signSuit}");
            }
            else
            {
                var pool = fitting;
                if (OpenCard is { } oc && takeAt >= 2) pool = [.. pool.Where(t => t != oc.Suit)];
                // «Բլոտ»: there is a trump suit, and its king or queen was played.
                if (_calls.Any(c => c.Text == Belote || c.Text == Rebelote))
                {
                    var kq = plays.Where(c => c.Rank is Rank.King or Rank.Queen).Select(c => (Suit?)c.Suit).ToHashSet();
                    pool = [.. pool.Where(t => t is not null && kq.Contains(t))];
                }
                // Round 1 is always the offered card's suit (also when the agent missed the card): never no-trump.
                if (takeAt is >= 0 and < 2 && _bids[takeAt].Kind == BidKind.Take) pool = [.. pool.Where(t => t is not null)];
                // The page announces «Բլոտ» by itself (every hand of the recordings where a side played the king and queen of trump):
                // a side that played both of a suit without it did not have them in trump.
                if (pool.Count > 1)
                {
                    var narrowed = pool.Where(t => t is not { } s || !BothWithoutBelote(elder, s)).ToList();
                    if (narrowed.Count > 0) pool = narrowed;
                }
                if (pool.Count == 1 && _tricks.Count(t => t.Winner is not null && t.Answer is not null) >= 2)
                {
                    trumpKnown = true;
                    trump = pool[0];
                    how = "по взяткам";
                }
                else
                {
                    trumpKnown = false;
                    how = pool.Count == 0 ? "ни один козырь не подходит" : "неоднозначно: " + string.Join(", ", pool.Select(t => t is { } s ? Card.SuitCode(s) : "бой"));
                    if (pool.Count == 0) problems.Add("ни один козырь не объясняет взятки");
                }
            }

            // Leaders follow from the elder and the winners; an unseen winner is computed by the rules.
            var tricks = new List<LiveTrick>();
            var leader = elder;
            for (var i = 0; i < _tricks.Count; i++)
            {
                var t = _tricks[i];
                var winner = t.Winner;
                if (t.Lead is not { } lead) break;
                if (trumpKnown && leader is { } ld && t.Answer is { } ans && t.OrderSure)
                {
                    var computed = CardValues.TrickWinner([lead, ans], trump) == 0 ? ld : Other(ld);
                    if (winner is { } w && w != computed) problems.Add($"взятка {i + 1}: {lead} {ans} забрал {Who(w)}, а по правилам — {Who(computed)}");
                    winner ??= computed;
                }
                tricks.Add(new LiveTrick(i + 1, leader ?? Side.Bottom, lead, t.Answer, winner, t.OrderSure));
                leader = winner ?? leader;
            }

            // Follow suit, for each side whose whole hand is known.
            IReadOnlyList<Card>? bottomCards = _bottomHand.Count == 9 ? [.. _bottomHand] : null;
            var topPlayed = tricks.Select(t => t.Leader == Side.Top ? t.Lead : t.Answer).OfType<Card>().ToList();
            IReadOnlyList<Card>? topCards = topPlayed.Count == 9 ? topPlayed : null;
            if (trumpKnown && elder is not null && tricks.All(t => t.OrderSure))
            {
                if (bottomCards is not null) CheckFollow(tricks, Side.Bottom, bottomCards, trump, problems);
                if (topCards is not null) CheckFollow(tricks, Side.Top, topCards, trump, problems);
            }
            if (bottomCards is not null && topCards is not null && bottomCards.Intersect(topCards).Any()) problems.Add("одна карта в обеих руках");
            // The last hand of a recording may simply be cut off (the person closed the table).
            cut &= plays.Count < 18 && !conceded;
            if (!partial && !conceded && !cut && plays.Count != 18) problems.Add($"сыграно {plays.Count} карт, а не 18");

            int? pointsBottom = null, pointsTop = null;
            if (trumpKnown && tricks.Count == 9 && tricks.All(t => t.Winner is not null && t.Answer is not null))
            {
                var rules = RuleSet.Default;
                int Sum(Side s) => tricks.Where(t => t.Winner == s).Sum(t => CardValues.Points(t.Lead, trump, rules) + CardValues.Points(t.Answer!.Value, trump, rules))
                    + (tricks[^1].Winner == s ? rules.LastTrickBonus : 0);
                pointsBottom = Sum(Side.Bottom);
                pointsTop = Sum(Side.Top);
            }

            return new LiveHand(number, partial, OpenCard, elder, _bids, taker, trumpKnown, trump, how, _calls, bottomCards, topCards,
                [.. _topShown], tricks, conceded, cut, pointsBottom, pointsTop, ScoreBefore, scoreAfter, first.Time, _end, problems)
            {
                BottomDealt = _bottomDealt.Count == 6 ? [.. _bottomDealt] : null,
                TrumpSign = _signFp,
                TrumpSignSuit = _signSuit,
            };
        }

        /// <summary>One side played the king and the queen of this suit (tricks of a sure order, leaders from the seen winners) and said no «Բլոտ».</summary>
        private bool BothWithoutBelote(Side? elder, Suit suit)
        {
            if (elder is not { } leader) return false;
            var bottom = new HashSet<Card>();
            var top = new HashSet<Card>();
            foreach (var t in _tricks)
            {
                if (t.Lead is not { } lead || t.Answer is not { } ans || t.Winner is not { } w || !t.OrderSure) break;
                (leader == Side.Bottom ? bottom : top).Add(lead);
                (leader == Side.Bottom ? top : bottom).Add(ans);
                leader = w;
            }
            bool Both(HashSet<Card> cards) => cards.Contains(new Card(Rank.King, suit)) && cards.Contains(new Card(Rank.Queen, suit));
            bool Said(Side side) => _calls.Any(c => c.Side == side && (c.Text == Belote || c.Text == Rebelote));
            return Both(bottom) && !Said(Side.Bottom) || Both(top) && !Said(Side.Top);
        }

        /// <summary>The suit code of the trump's sign as a trump: (null) = «бой»; null = no (known) sign.</summary>
        private static (Suit? Suit, bool _)? SignTrump(string? code) => code switch
        {
            "NT" => (null, true),
            "C" => (Suit.Clubs, true),
            "D" => (Suit.Diamonds, true),
            "H" => (Suit.Hearts, true),
            "S" => (Suit.Spades, true),
            _ => null,
        };

        private static Side Other(Side s) => s == Side.Bottom ? Side.Top : Side.Bottom;

        private static string Who(Side s) => s == Side.Bottom ? "нижний" : "верхний";

        /// <summary>True when every trick with a seen winner is won by that side under this trump (a guessed order may be either way).</summary>
        private bool Fits(Side? elder, Suit? trump)
        {
            if (elder is not { } leader) return Fits(Side.Bottom, trump) || Fits(Side.Top, trump);
            foreach (var t in _tricks)
            {
                if (t.Lead is not { } lead || t.Answer is not { } ans || t.Winner is not { } w) return true; // the rest cannot be followed
                var computed = CardValues.TrickWinner([lead, ans], trump) == 0 ? leader : Other(leader);
                if (computed != w)
                {
                    if (t.OrderSure) return false;
                    var swapped = CardValues.TrickWinner([ans, lead], trump) == 0 ? leader : Other(leader);
                    if (swapped != w) return false;
                }
                leader = w;
            }
            return true;
        }

        private static void CheckFollow(List<LiveTrick> tricks, Side side, IReadOnlyList<Card> cards, Suit? trump, List<string> problems)
        {
            var hand = cards.ToList();
            foreach (var t in tricks)
            {
                var mine = t.Leader == side ? t.Lead : t.Answer;
                if (mine is not { } card) break;
                var trick = t.Leader == side ? new List<Card>() : [t.Lead];
                if (!hand.Contains(card))
                {
                    problems.Add($"взятка {t.Number}: {Who(side)} сыграл {card}, которой у него нет");
                    break;
                }
                if (!BeloteGame.LegalCards(hand, trick, trump).Contains(card))
                    problems.Add($"взятка {t.Number}: {Who(side)} сыграл {card} не по правилам (масть / козырь)");
                hand.Remove(card);
            }
        }
    }
}
