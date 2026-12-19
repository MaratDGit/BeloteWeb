using System.Collections.Immutable;

namespace Belote.Engine;

/// <summary>
/// The rules engine: pure functions over immutable <see cref="MatchState"/>. No IO, no clocks, no randomness except
/// the seed stored in the state — the same seed and the same actions always give the same match.
/// </summary>
public static class BeloteGame
{
    // ------------------------------------------------------------------ setup

    public static MatchState NewMatch(ulong seed, RuleSet? rules = null)
    {
        rules ??= RuleSet.Default;
        Validate(rules);
        var firstDealer = (int)(SplitMix64.Derive(seed, -1) % 2);
        return new MatchState
        {
            Rules = rules,
            Seed = seed,
            FirstDealer = firstDealer,
            Phase = MatchPhase.Bidding,
            Hand = Deal(rules, seed, number: 1, dealer: firstDealer),
        };
    }

    public static void Validate(RuleSet rules)
    {
        if (rules.InitialHandSize < 1 || rules.TakerExtraCards < 0 || rules.OtherExtraCards < 0)
            throw new ArgumentException("Card counts must be positive.");
        if (rules.InitialHandSize + 1 + rules.TakerExtraCards != rules.InitialHandSize + rules.OtherExtraCards
            || rules.ChooserWithoutUpcardExtraCards != rules.OtherExtraCards)
            throw new ArgumentException("Both players must end the deal with the same number of cards.");
        var needed = rules.InitialHandSize * 2 + 1 + Math.Max(rules.TakerExtraCards + rules.OtherExtraCards,
            rules.ChooserWithoutUpcardExtraCards + rules.OtherExtraCards);
        if (needed > 24) throw new ArgumentException("Not enough cards for this deal.");
        if (rules.ScoreUnit < 1 || rules.TargetScore < 1) throw new ArgumentException("Bad score settings.");
        if (rules.MoveSeconds < 1 || rules.ReserveSeconds < 0 || rules.ReconnectSeconds < 1)
            throw new ArgumentException("Bad clock settings.");
    }

    /// <summary>Deals a hand: InitialHandSize cards to each (elder first, alternately), then the offered card.</summary>
    public static HandState Deal(RuleSet rules, ulong matchSeed, int number, int dealer)
    {
        var deck = Deck.Shuffled(SplitMix64.Derive(matchSeed, number));
        var elder = 1 - dealer;
        var hands = new List<Card>[] { [], [] };
        var i = 0;
        for (var k = 0; k < rules.InitialHandSize; k++)
        {
            hands[elder].Add(deck[i++]);
            hands[dealer].Add(deck[i++]);
        }
        var upcard = deck[i++];
        return new HandState
        {
            Number = number,
            Dealer = dealer,
            Hands = [[.. hands[0].Order()], [.. hands[1].Order()]],
            Stock = [.. deck.Skip(i)],
            Upcard = upcard,
            BidTurn = elder,
            Leader = elder,
        };
    }

    // ------------------------------------------------------------------ legal actions

    public static IReadOnlyList<LegalAction> LegalActions(MatchState state, int seat)
    {
        if (state.ToAct != seat) return [];
        var h = state.Hand;
        return state.Phase switch
        {
            MatchPhase.Bidding => BiddingActions(h, seat, state.Rules),
            MatchPhase.Playing => PlayingActions(state, seat),
            _ => [],
        };
    }

    private static List<LegalAction> BiddingActions(HandState h, int seat, RuleSet rules)
    {
        var jack = h.Upcard.Rank == Rank.Jack;
        if (h.Round == BiddingRound.First)
        {
            // A jack offered: the elder may pass, then the dealer must take it.
            if (jack && seat == h.Dealer) return [LegalAction.TakeAction()];
            return [LegalAction.TakeAction(), LegalAction.PassAction()];
        }
        var list = new List<LegalAction>();
        IEnumerable<Suit?> options = Deck.Suits.Where(s => s != h.Upcard.Suit).Select(s => (Suit?)s);
        if (rules.AllowNoTrump) options = options.Append(null); // "бой"
        foreach (var suit in options)
        {
            list.Add(LegalAction.ChooseAction(suit, take: true));
            list.Add(LegalAction.ChooseAction(suit, take: false));
        }
        if (seat == h.Elder) list.Add(LegalAction.PassAction()); // the dealer must choose
        return list;
    }

    private static List<LegalAction> PlayingActions(MatchState state, int seat)
    {
        var h = state.Hand;
        var trump = h.Trump;
        var list = new List<LegalAction>();

        if (h.Tricks.Length == 0)
        {
            var declared = h.Declared[seat].Select(c => c.Id).ToHashSet();
            list.AddRange(Combinations.Available(h.Hands[seat], h.Declared[seat], state.Rules, h.NoTrump)
                .Where(c => !declared.Contains(c.Id))
                .Select(LegalAction.DeclareAction));
        }
        if (CanShowNow(h, seat))
            list.Add(LegalAction.ShowAction());

        foreach (var card in LegalCards(h.Hands[seat], h.CurrentTrick, trump))
        {
            var belote = CanAnnounceBelote(h, seat, card, trump);
            // A mandatory Belote: the first of K+Q of trump is only played with the announcement.
            if (!(belote && state.Rules.BeloteMandatory))
                list.Add(LegalAction.PlayAction(card, belote: false));
            if (belote)
                list.Add(LegalAction.PlayAction(card, belote: true));
        }
        // "Сброс карт": only once nobody may show any more, so the declarations are already settled.
        if (state.Rules.ConcedeAllowed && h.DeclarationsResolved)
            list.Add(LegalAction.ConcedeAction());
        return list;
    }

    // No Belote in "бой" (there is no trump suit).
    private static bool CanAnnounceBelote(HandState h, int seat, Card card, Suit? trump) =>
        trump is { } t
        && h.BeloteSeat is null
        && card.Suit == t
        && card.Rank is Rank.King or Rank.Queen
        && h.Hands[seat].Contains(new Card(card.Rank == Rank.King ? Rank.Queen : Rank.King, t));

    /// <summary>
    /// Cards that may be played: follow suit; trump led → beat the winning trump if possible; no suit → trump
    /// (beating a trump already played if possible); neither → any card. In "бой" (<c>trump == null</c>): follow suit, else any.
    /// </summary>
    public static IReadOnlyList<Card> LegalCards(IReadOnlyList<Card> hand, IReadOnlyList<Card> trick, Suit? trump)
    {
        if (trick.Count == 0) return hand;
        var lead = trick[0];
        var winning = trick[CardValues.TrickWinner(trick, trump)];

        var follow = hand.Where(c => c.Suit == lead.Suit).ToList();
        if (follow.Count > 0)
        {
            if (lead.Suit != trump) return follow;
            var higher = follow.Where(c => CardValues.Beats(c, winning, trump)).ToList();
            return higher.Count > 0 ? higher : follow;
        }

        if (trump is null) return hand;
        var trumps = hand.Where(c => c.Suit == trump).ToList();
        if (trumps.Count > 0)
        {
            var higher = trumps.Where(c => CardValues.Beats(c, winning, trump)).ToList();
            return higher.Count > 0 ? higher : trumps;
        }
        return hand;
    }

    // ------------------------------------------------------------------ apply

    /// <summary>Applies the action with the given id for the given seat. Throws <see cref="RuleViolationException"/> when it is not legal.</summary>
    public static MatchState Apply(MatchState state, int seat, string actionId)
    {
        if (state.Phase == MatchPhase.MatchOver) throw new RuleViolationException("The match is over.");
        if (state.ToAct != seat) throw new RuleViolationException("Not your turn.");
        var legal = LegalActions(state, seat).FirstOrDefault(a => string.Equals(a.Id, actionId, StringComparison.OrdinalIgnoreCase))
            ?? throw new RuleViolationException($"Illegal action '{actionId}'.");

        if (EventFor(state, seat, legal) is { } ev)
            state = state with { Hand = state.Hand with { Events = state.Hand.Events.Add(ev) } };

        var next = legal.Type switch
        {
            ActionTypes.Take => ApplyTake(state, seat),
            ActionTypes.Pass => ApplyPass(state, seat),
            ActionTypes.Choose => StartPlay(state, seat,
                legal.Suit == LegalAction.NoTrumpCode ? null : Card.ParseSuit(legal.Suit!), legal.TakeUpcard == true),
            ActionTypes.Declare => ApplyDeclare(state, seat, legal.Combination!.Id),
            ActionTypes.Show => state with { Hand = state.Hand with { Shown = state.Hand.Shown.SetItem(seat, true) } },
            ActionTypes.Play => ApplyPlay(state, seat, Card.Parse(legal.Card!), legal.Belote == true),
            ActionTypes.Concede => FinishHand(state with { Hand = state.Hand with { ConcededBy = seat } }),
            _ => throw new RuleViolationException($"Unknown action type '{legal.Type}'."),
        };
        return next with { Version = state.Version + 1 };
    }

    /// <summary>What the table hears: bidding words, announcements, Belote / Rebelote. Plain card plays are not events.</summary>
    private static GameEvent? EventFor(MatchState state, int seat, LegalAction a)
    {
        var h = state.Hand;
        switch (a.Type)
        {
            case ActionTypes.Take:
                return new GameEvent(seat, GameEventTypes.Take, Suit: Card.SuitCode(h.Upcard.Suit), TakeUpcard: true, Card: h.Upcard);
            case ActionTypes.Pass:
                return new GameEvent(seat, GameEventTypes.Pass);
            case ActionTypes.Choose:
                return new GameEvent(seat, GameEventTypes.Choose, Suit: a.Suit, TakeUpcard: a.TakeUpcard,
                    Card: a.TakeUpcard == true ? h.Upcard : null);
            case ActionTypes.Declare:
                var combo = Combinations.Available(h.Hands[seat], h.Declared[seat], state.Rules, h.NoTrump).First(c => c.Id == a.Combination!.Id);
                return new GameEvent(seat, GameEventTypes.Declare, Combinations: [combo]);
            case ActionTypes.Show:
                return new GameEvent(seat, GameEventTypes.Show, Combinations: h.Declared[seat]);
            case ActionTypes.Play:
                var card = Card.Parse(a.Card!);
                if (a.Belote == true) return new GameEvent(seat, GameEventTypes.Belote, Card: card);
                if (h.BeloteSeat == seat && card.Suit == h.Trump && card.Rank is Rank.King or Rank.Queen)
                    return new GameEvent(seat, GameEventTypes.Rebelote, Card: card);
                return null;
            case ActionTypes.Concede:
                return new GameEvent(seat, GameEventTypes.Concede);
            default:
                return null;
        }
    }

    /// <summary>Ends the match: <paramref name="loser"/> loses (timeout, disconnect, resign).</summary>
    public static MatchState Forfeit(MatchState state, int loser, string reason) =>
        state.Phase == MatchPhase.MatchOver
            ? state
            : state with { Phase = MatchPhase.MatchOver, Winner = 1 - loser, EndReason = reason, Version = state.Version + 1 };

    private static MatchState ApplyTake(MatchState state, int seat) =>
        StartPlay(state, contractor: seat, trump: state.Hand.Upcard.Suit, takeUpcard: true);

    private static MatchState ApplyPass(MatchState state, int seat)
    {
        var h = state.Hand;
        if (h.Round == BiddingRound.First)
        {
            if (seat == h.Elder) return state with { Hand = h with { BidTurn = h.Dealer } };
            return state with { Hand = h with { Round = BiddingRound.Second, BidTurn = h.Elder } };
        }
        // Second round: only the elder may pass; the dealer then must choose.
        return state with { Hand = h with { BidTurn = h.Dealer } };
    }

    /// <summary>Trump decided (<paramref name="trump"/> null = "бой"): deal the extra cards, the elder leads.</summary>
    private static MatchState StartPlay(MatchState state, int contractor, Suit? trump, bool takeUpcard)
    {
        var h = state.Hand;
        var rules = state.Rules;
        var other = 1 - contractor;
        var hands = new[] { h.Hands[0].ToList(), h.Hands[1].ToList() };
        var stock = new Queue<Card>(h.Stock);

        if (takeUpcard) hands[contractor].Add(h.Upcard);
        var extra = new int[2];
        extra[contractor] = takeUpcard ? rules.TakerExtraCards : rules.ChooserWithoutUpcardExtraCards;
        extra[other] = rules.OtherExtraCards;
        // Elder first, then dealer.
        foreach (var s in new[] { h.Elder, h.Dealer })
            for (var k = 0; k < extra[s]; k++)
                hands[s].Add(stock.Dequeue());

        return state with
        {
            Phase = MatchPhase.Playing,
            Hand = h with
            {
                Hands = [[.. hands[0].Order()], [.. hands[1].Order()]],
                Stock = [.. stock],
                UpcardTaken = takeUpcard,
                Trump = trump,
                NoTrump = trump is null,
                Contractor = contractor,
                Leader = h.Elder,
            },
        };
    }

    private static MatchState ApplyDeclare(MatchState state, int seat, string comboId)
    {
        var h = state.Hand;
        var combo = Combinations.Available(h.Hands[seat], h.Declared[seat], state.Rules, h.NoTrump).First(c => c.Id == comboId);
        return state with { Hand = h with { Declared = h.Declared.SetItem(seat, h.Declared[seat].Add(combo)) } };
    }

    private static MatchState ApplyPlay(MatchState state, int seat, Card card, bool belote)
    {
        var h = state.Hand;
        var trump = h.Trump;
        h = h with
        {
            Hands = h.Hands.SetItem(seat, h.Hands[seat].Remove(card)),
            CurrentTrick = h.CurrentTrick.Add(card),
            BeloteSeat = belote ? seat : h.BeloteSeat,
        };
        if (h.CurrentTrick.Length < 2) return state with { Hand = h };

        // Trick complete.
        var winnerIndex = CardValues.TrickWinner(h.CurrentTrick, trump);
        var winner = (h.Leader + winnerIndex) % 2;
        var points = h.CurrentTrick.Sum(c => CardValues.Points(c, trump, state.Rules));
        h = h with
        {
            Tricks = h.Tricks.Add(new Trick(h.Leader, h.CurrentTrick, winner, points)),
            CurrentTrick = [],
            Leader = winner,
        };
        // Once nobody may show any more (after the second trick, or the third when the junior shows there): only shown
        // declarations count; the oldest shown one wins.
        if (!h.DeclarationsResolved && ((h.Tricks.Length >= 2 && !MayStillShow(h, 0) && !MayStillShow(h, 1)) || h.Hands[0].Length == 0))
        {
            IReadOnlyList<Combination> Counted(int s) => h.Shown[s] ? h.Declared[s] : [];
            h = h with
            {
                DeclarationsResolved = true,
                DeclarationWinner = Combinations.Winner([Counted(0), Counted(1)], firstDeclarer: h.Elder, trump),
            };
        }
        if (h.Hands[0].Length > 0 || h.Hands[1].Length > 0) return state with { Hand = h };
        return FinishHand(state with { Hand = h });
    }

    // ------------------------------------------------------------------ showing declarations

    /// <summary>
    /// The trick (0-based) before whose card <paramref name="seat"/> may show its declarations, or null if it may not
    /// (nothing declared, already shown, or no longer allowed). "Объявленную надо показать во второй руке":
    /// <list type="bullet">
    /// <item>alone, or the senior of two declarers (stronger best combination; equal → the trump run; else the player on
    /// move, <see cref="Combinations.Winner"/>): in the second trick (index 1), before playing its card;</item>
    /// <item>the junior: only if the senior did not show before playing its second-trick card — then right away in the
    /// second trick if it answers the senior there, else in the third trick (index 2) before its card. Once the senior
    /// has shown, the junior may not show at all.</item>
    /// </list>
    /// </summary>
    public static int? ShowTrick(HandState h, int seat)
    {
        if (h.Declared[seat].Length == 0 || h.Shown[seat]) return null;
        var other = 1 - seat;
        if (h.Declared[other].Length == 0) return 1; // alone: shows in the second trick (not shown = does not count)
        var senior = Combinations.Winner([h.Declared[0], h.Declared[1]], h.Elder, h.Trump);
        if (senior != other) return 1;
        if (h.Shown[other]) return null;
        // Who leads the second trick: known once the first one is over (the winner of the first trick).
        int? secondLeader = h.Tricks.Length >= 2 ? h.Tricks[1].Leader : h.Tricks.Length == 1 ? h.Leader : null;
        return secondLeader == other || secondLeader is null ? 1 : 2;
    }

    /// <summary>Whether <paramref name="seat"/> may show now: its show trick is the current one and it has not played in it.</summary>
    public static bool CanShowNow(HandState h, int seat) =>
        ShowTrick(h, seat) is { } t && t == h.Tricks.Length && !PlayedInCurrentTrick(h, seat);

    /// <summary>Whether <paramref name="seat"/> may still show, now or in a later trick.</summary>
    private static bool MayStillShow(HandState h, int seat) =>
        ShowTrick(h, seat) is { } t && (t > h.Tricks.Length || (t == h.Tricks.Length && !PlayedInCurrentTrick(h, seat)));

    private static bool PlayedInCurrentTrick(HandState h, int seat) =>
        h.CurrentTrick.Length > (seat == h.Leader ? 0 : 1);

    // ------------------------------------------------------------------ scoring

    /// <summary>Scores the finished hand, appends it to the table and deals the next one (or ends the match).</summary>
    private static MatchState FinishHand(MatchState state)
    {
        var result = ScoreHand(state.Hand, state.Rules, state.Scores);
        var scores = result.TotalAfter;
        var history = state.History.Add(result);

        var target = state.Rules.TargetScore;
        if ((scores[0] >= target || scores[1] >= target) && scores[0] != scores[1])
        {
            return state with
            {
                Scores = scores,
                History = history,
                Phase = MatchPhase.MatchOver,
                Winner = scores[0] > scores[1] ? 0 : 1,
                EndReason = "score",
            };
        }

        var number = state.Hand.Number + 1;
        var dealer = state.Rules.RotateDealer ? 1 - state.Hand.Dealer : state.Hand.Dealer;
        return state with
        {
            Scores = scores,
            History = history,
            Phase = MatchPhase.Bidding,
            Hand = Deal(state.Rules, state.Seed, number, dealer),
        };
    }

    /// <summary>
    /// Scores a finished hand in result units (<see cref="RuleSet.ScoreUnit"/>; tens by default):
    /// contractor's cards + combinations + Belote > the opponent's → contractor gets total − opponent's cards + own
    /// combinations, the opponent keeps own cards + combinations; equal totals win for the contractor too
    /// (<see cref="RuleSet.TieGoesToContractor"/>). Otherwise the contractor gets 0 and
    /// the opponent gets the whole total + all counted combinations (only one side's combinations count anyway).
    /// Belote stays with its announcer (a losing contractor's goes to the opponent, <see cref="RuleSet.ContractorLosesBelote"/>). Capot (the other side took no tricks): <see cref="RuleSet.CapotBonus"/>
    /// instead of the hand total (or added, <see cref="RuleSet.CapotAddsToTotal"/>).
    /// A conceded hand (<see cref="HandState.ConcededBy"/>): every card still in play, the tricks left and the
    /// last-trick bonus count for the other seat; K+Q of trump still held count as Belote for that seat, and for the conceder
    /// too when Belote is mandatory (<see cref="RuleSet.BeloteMandatory"/>).
    /// </summary>
    public static HandResult ScoreHand(HandState h, RuleSet rules, ImmutableArray<int> scoresBefore)
    {
        var trump = h.Trump;
        var c = h.Contractor!.Value;
        var o = 1 - c;

        var cards = new int[2];
        var tricks = new int[2];
        foreach (var t in h.Tricks)
        {
            cards[t.Winner] += t.Points;
            tricks[t.Winner]++;
        }
        var last = h.Tricks.Length > 0 ? h.Tricks[^1] : null;
        if (h.ConcededBy is { } quitter)
        {
            var taker = 1 - quitter;
            cards[taker] += h.Hands.SelectMany(x => x).Concat(h.CurrentTrick).Sum(x => CardValues.Points(x, trump, rules))
                + rules.LastTrickBonus;
            tricks[taker] += Math.Max(h.Hands[0].Length, h.Hands[1].Length);
        }
        else if (last is not null) cards[last.Winner] += rules.LastTrickBonus;

        var combos = new int[2];
        var scored = ImmutableArray<Combination>.Empty;
        if (h.DeclarationWinner is { } dw)
        {
            scored = h.Declared[dw];
            combos[dw] = scored.Sum(x => x.Value);
        }
        var belote = new int[2];
        if (h.BeloteSeat is { } bs) belote[bs] = rules.BeloteValue;
        // A conceded hand: K+Q of trump still in a hand would have been announced. The opponent keeps it always; the
        // conceder too when Belote is mandatory (it is said automatically), else the conceder's unannounced Belote is lost.
        else if (h.ConcededBy is { } q && trump is { } tr)
        {
            bool HoldsBoth(int s) => h.Hands[s].Contains(new Card(Rank.King, tr)) && h.Hands[s].Contains(new Card(Rank.Queen, tr));
            if (HoldsBoth(1 - q)) belote[1 - q] = rules.BeloteValue;
            else if (rules.BeloteMandatory && HoldsBoth(q)) belote[q] = rules.BeloteValue;
        }

        var (score, contractorWon) = ComputeScore(cards, tricks, combos, belote, c, rules);

        return new HandResult(
            h.Number, h.Dealer, c, trump, contractorWon,
            [.. cards], [.. combos], [.. belote], [.. tricks], [.. score],
            [scoresBefore[0] + score[0], scoresBefore[1] + score[1]],
            scored, last, h.ConcededBy);
    }

    /// <summary>
    /// The scoring formula on totals (full points in, result units out). Shared by <see cref="ScoreHand"/> and bots,
    /// which evaluate imagined endings of a hand with it.
    /// </summary>
    public static (int[] Score, bool ContractorWon) ComputeScore(
        IReadOnlyList<int> cards, IReadOnlyList<int> tricks, IReadOnlyList<int> combos, IReadOnlyList<int> belote, int c, RuleSet rules)
    {
        var o = 1 - c;
        // Comparison in full points; Belote counts here. It stays with its announcer, except that a losing contractor
        // loses it to the opponent (RuleSet.ContractorLosesBelote).
        var mine = cards[c] + combos[c] + belote[c];
        var theirs = cards[o] + combos[o] + belote[o];
        var contractorWon = mine > theirs || (rules.TieGoesToContractor && mine == theirs);
        var total = rules.ToUnits(rules.HandTotal ?? cards[0] + cards[1]);
        var unitCombos = combos.Select(rules.ToUnits).ToArray();
        // Card part of each side's score, then combinations and Belote on top.
        var cardPart = new int[2];
        var comboPart = new int[2];
        var belotePart = belote.ToArray();
        if (contractorWon)
        {
            var oppCards = rules.ToUnits(cards[o]);
            cardPart[c] = total - oppCards;
            cardPart[o] = oppCards;
            comboPart[c] = unitCombos[c];
            comboPart[o] = unitCombos[o];
        }
        else
        {
            cardPart[o] = total;
            comboPart[o] = unitCombos[o] + unitCombos[c];
            if (rules.ContractorLosesBelote)
            {
                belotePart[o] += belotePart[c];
                belotePart[c] = 0;
            }
        }

        // Capot: the side that took every trick gets CapotBonus instead of the hand total (or on top of it).
        for (var s = 0; s < 2; s++)
        {
            var capot = rules.CapotMeansNoTricks ? tricks[s] == 0 : cards[s] == 0;
            if (capot)
                cardPart[1 - s] = rules.CapotAddsToTotal ? cardPart[1 - s] + rules.CapotBonus : rules.CapotBonus;
        }

        var score = new int[2];
        for (var s = 0; s < 2; s++) score[s] = cardPart[s] + comboPart[s] + rules.ToUnits(belotePart[s]);
        return (score, contractorWon);
    }
}
