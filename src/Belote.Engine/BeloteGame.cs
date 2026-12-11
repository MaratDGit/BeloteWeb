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
            MatchPhase.Bidding => BiddingActions(h, seat),
            MatchPhase.Playing => PlayingActions(state, seat),
            _ => [],
        };
    }

    private static List<LegalAction> BiddingActions(HandState h, int seat)
    {
        var jack = h.Upcard.Rank == Rank.Jack;
        if (h.Round == BiddingRound.First)
        {
            // A jack offered: the elder may pass, then the dealer must take it.
            if (jack && seat == h.Dealer) return [LegalAction.TakeAction()];
            return [LegalAction.TakeAction(), LegalAction.PassAction()];
        }
        var list = new List<LegalAction>();
        foreach (var suit in Deck.Suits.Where(s => s != h.Upcard.Suit))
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
        var trump = h.Trump!.Value;
        var list = new List<LegalAction>();

        if (h.Tricks.Length == 0)
        {
            var declared = h.Declared[seat].Select(c => c.Id).ToHashSet();
            list.AddRange(Combinations.Find(h.Hands[seat], state.Rules)
                .Where(c => !declared.Contains(c.Id))
                .Select(LegalAction.DeclareAction));
        }

        foreach (var card in LegalCards(h.Hands[seat], h.CurrentTrick, trump))
        {
            list.Add(LegalAction.PlayAction(card, belote: false));
            if (CanAnnounceBelote(h, seat, card, trump))
                list.Add(LegalAction.PlayAction(card, belote: true));
        }
        return list;
    }

    private static bool CanAnnounceBelote(HandState h, int seat, Card card, Suit trump) =>
        h.BeloteSeat is null
        && card.Suit == trump
        && card.Rank is Rank.King or Rank.Queen
        && h.Hands[seat].Contains(new Card(card.Rank == Rank.King ? Rank.Queen : Rank.King, trump));

    /// <summary>
    /// Cards that may be played: follow suit; trump led → beat the winning trump if possible; no suit → trump
    /// (beating a trump already played if possible); neither → any card.
    /// </summary>
    public static IReadOnlyList<Card> LegalCards(IReadOnlyList<Card> hand, IReadOnlyList<Card> trick, Suit trump)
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

        var next = legal.Type switch
        {
            ActionTypes.Take => ApplyTake(state, seat),
            ActionTypes.Pass => ApplyPass(state, seat),
            ActionTypes.Choose => ApplyChoose(state, seat, Card.ParseSuit(legal.Suit!), legal.TakeUpcard == true),
            ActionTypes.Declare => ApplyDeclare(state, seat, legal.Combination!.Id),
            ActionTypes.Play => ApplyPlay(state, seat, Card.Parse(legal.Card!), legal.Belote == true),
            _ => throw new RuleViolationException($"Unknown action type '{legal.Type}'."),
        };
        return next with { Version = state.Version + 1 };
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

    private static MatchState ApplyChoose(MatchState state, int seat, Suit suit, bool take) =>
        StartPlay(state, contractor: seat, trump: suit, takeUpcard: take);

    private static MatchState StartPlay(MatchState state, int contractor, Suit trump, bool takeUpcard)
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
                Contractor = contractor,
                Leader = h.Elder,
            },
        };
    }

    private static MatchState ApplyDeclare(MatchState state, int seat, string comboId)
    {
        var h = state.Hand;
        var combo = Combinations.Find(h.Hands[seat], state.Rules).First(c => c.Id == comboId);
        return state with { Hand = h with { Declared = h.Declared.SetItem(seat, h.Declared[seat].Add(combo)) } };
    }

    private static MatchState ApplyPlay(MatchState state, int seat, Card card, bool belote)
    {
        var h = state.Hand;
        var trump = h.Trump!.Value;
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
        if (!h.DeclarationsResolved)
        {
            h = h with
            {
                DeclarationsResolved = true,
                DeclarationWinner = Combinations.Winner([h.Declared[0], h.Declared[1]], firstDeclarer: h.Elder, trump),
            };
        }
        if (h.Hands[0].Length > 0 || h.Hands[1].Length > 0) return state with { Hand = h };
        return FinishHand(state with { Hand = h });
    }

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

    public static HandResult ScoreHand(HandState h, RuleSet rules, ImmutableArray<int> scoresBefore)
    {
        var trump = h.Trump!.Value;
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
        if (last is not null) cards[last.Winner] += rules.LastTrickBonus;

        var combos = new int[2];
        var scored = ImmutableArray<Combination>.Empty;
        if (h.DeclarationWinner is { } dw)
        {
            scored = h.Declared[dw];
            combos[dw] = scored.Sum(x => x.Value);
        }
        var belote = new int[2];
        if (h.BeloteSeat is { } bs) belote[bs] = rules.BeloteValue;

        // Belote counts in the comparison but always stays with the player who announced it.
        var contractorWon = cards[c] + combos[c] + belote[c] > cards[o] + combos[o] + belote[o];
        var score = new int[2];
        if (contractorWon)
        {
            var total = rules.HandTotal ?? cards[0] + cards[1];
            score[c] = total - cards[o] + combos[c];
            score[o] = cards[o] + combos[o];
        }
        else
        {
            score[o] = cards[o] + combos[o] + cards[c] + combos[c];
            score[c] = 0;
        }
        for (var s = 0; s < 2; s++) score[s] += belote[s];

        for (var s = 0; s < 2; s++)
        {
            var capot = rules.CapotMeansNoTricks ? tricks[s] == 0 : cards[s] == 0;
            if (capot) score[1 - s] += rules.CapotBonus;
        }

        if (rules.ScoreUnit > 1)
            for (var s = 0; s < 2; s++)
                score[s] = (int)Math.Round(score[s] / (double)rules.ScoreUnit, MidpointRounding.AwayFromZero);

        return new HandResult(
            h.Number, h.Dealer, c, trump, contractorWon,
            [.. cards], [.. combos], [.. belote], [.. tricks], [.. score],
            [scoresBefore[0] + score[0], scoresBefore[1] + score[1]],
            scored, last);
    }
}
