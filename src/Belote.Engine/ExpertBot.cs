namespace Belote.Engine;

/// <summary>
/// Strong bot. Decides from its <see cref="PlayerView"/> only (no peeking), like an external agent:
/// <list type="number">
/// <item><b>Counting</b>: every card it has not seen is either in the opponent's hand or in the stock.</item>
/// <item><b>Inference</b> from the opponent's behaviour: did not follow suit → void; did not trump → no trumps; did not
/// overtrump → no higher trump; took the offered card → holds it; declared a combination → holds those cards; Belote →
/// holds the other of K/Q; passed / took / named a trump → weak / strong in that suit (soft); did not declare → probably
/// has no combination (soft).</item>
/// <item><b>Sampling</b>: many deals of the unseen cards consistent with all of that, weighted by how well they explain
/// the opponent's bidding and declarations.</item>
/// <item><b>Exact search</b>: in every sampled deal the rest of the hand is solved exactly over all possible move
/// sequences (<see cref="DoubleDummySolver"/>), and the result is turned into the real hand score (contractor's threshold,
/// combinations, Belote, tens). The move with the best average score wins.</item>
/// </list>
/// Bidding is decided the same way: each option is played out over sampled deals. Deterministic for a given seed.
/// </summary>
public sealed class ExpertBot(ulong seed, int playSamples = 400, int bidSamples = 120) : IBot
{
    private readonly Worker _main = new(seed);
    private readonly object _lock = new();
    private Worker[] _pool = [];
    private readonly InfoSetSearch _infoSet = new();

    public string Name => "expert";

    public void Reseed(ulong newSeed)
    {
        lock (_lock) _main.Rng = new SplitMix64(newSeed);
    }

    /// <summary>
    /// Threads that share the sampled deals of one decision (play and bidding). 1 = everything on the calling thread (the
    /// stream of random numbers is then exactly the old one). More: the same number of samples, split into this many
    /// fixed parts with their own generator and solver, so the answer does not depend on the machine's speed — only on
    /// this number — and the strength is the same, the waiting time is divided.
    /// </summary>
    public int Workers { get; init; } = 1;

    /// <summary>Everything one thread needs to value sampled deals: its own random numbers and solver (neither is thread-safe).</summary>
    private sealed class Worker(ulong seed)
    {
        public SplitMix64 Rng = new(seed);
        public readonly DoubleDummySolver Dd = new();
        public int[] LastCombos = new int[2]; // counted combination points per seat in the deal last valued by ContractValue
    }

    /// <summary>Runs <paramref name="run"/> over <paramref name="samples"/> deals, in <see cref="Workers"/> parts (worker, index of its first deal, number of deals) on as many threads; results in part order.</summary>
    private T[] Fan<T>(int samples, Func<Worker, int, int, T> run)
    {
        var n = Math.Min(Math.Max(Workers, 1), Math.Max(samples, 1));
        if (n <= 1) return [run(_main, 0, samples)];
        if (_pool.Length != n) _pool = Enumerable.Range(0, n).Select(_ => new Worker(0)).ToArray();
        for (var i = 0; i < n; i++) _pool[i].Rng = new SplitMix64(_main.Rng.Next());
        var results = new T[n];
        Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = n },
            i => results[i] = run(_pool[i], samples / n * i + Math.Min(i, samples % n), samples / n + (i < samples % n ? 1 : 0)));
        return results;
    }

    /// <summary>Bidding: a contract is taken only if it is worth at least this many result units more than passing.</summary>
    public double BidMargin { get; init; } = 0.5;

    /// <summary>
    /// Bidding: value "pass" by what follows it (the opponent may take or choose, or I choose later in round 2).
    /// False = the old model, passing is worth 0 (kept for arena comparisons).
    /// </summary>
    public bool ModelPass { get; init; } = true;

    /// <summary>
    /// Play for the match, not only for the hand: a hand result is worth my chance to win the match after it
    /// (<see cref="MatchOdds"/>), on the scale of result units. False = the old "units of this hand" (arena comparisons).
    /// </summary>
    public bool MatchAware { get; init; } = true;

    /// <summary>
    /// Match aware play counts hand points only as a tie-break (0.01 per unit) while the match is open. When the match is
    /// already decided (win chance near 0 or 1 before the hand) the chance cannot move, so hand points count in full
    /// (<see cref="PointsWeight"/>) — the bot then simply takes as many points as it can. Cannot lower the win chance.
    /// </summary>
    public bool PointsWhenDecided { get; init; } = true;

    /// <summary>
    /// Play: cards whose average value is within this many units of the best one are equal for practical purposes (the
    /// estimate is noisy); among them the cheapest card is played (no trump, fewest points, weakest), so a trump or a
    /// valuable card is not spent for nothing. 0 = off (always the arithmetic best).
    /// </summary>
    public double TieMargin { get; init; } = 0;

    /// <summary>
    /// Do not declare when the declaration cannot count: the opponent has already declared (its window is over, so its
    /// declarations are final) and its best combination outranks the best I could ever declare. Declaring then scores
    /// nothing and only tells the opponent my cards. Off by default until the arena confirms it (arena: <c>smartdecl=1</c>).
    /// </summary>
    public bool SmartDeclare { get; init; }

    /// <summary>
    /// Soft inference from the opponent's card play: when it gave a trick away it usually threw its cheapest card, so
    /// deals where it threw a 10 while holding a king are less likely (<see cref="PlayLikelihood"/>). Off by default until
    /// the arena confirms it (arena: <c>infer=1</c>).
    /// </summary>
    public bool PlayInference { get; init; }

    /// <summary>
    /// A human-like discipline for the arena (not for the server): when answering a lead it cannot beat, play the cheapest
    /// legal card (fewest points, then the weakest) instead of the searched one. People do this about 95 % of the time, so
    /// it is the opponent against which <see cref="PlayInference"/> is meant to be measured (arena: <c>cheap=1</c>).
    /// </summary>
    public bool CheapDiscard { get; init; }

    /// <summary>
    /// Hide information: among plays whose value is within this many units of the best, prefer a card the opponent already
    /// knows I hold (it is in a combination I declared, e.g. the J of a declared J-Q-K) over one that would tell it
    /// something new (the 9 of the same suit). The sampled search sees both as equal because it cannot value what the
    /// opponent learns. 0 = off (arena: <c>hide=X</c>, try 0.3).
    /// </summary>
    public double HideMargin { get; init; }

    /// <summary>
    /// The play rules (<see cref="HideMargin"/>, safe / draw trump, keep / spare trump) measure their margin from the
    /// arithmetic best move, not from the move an earlier rule already put in its place. False = the old chain, where
    /// every rule may lose its margin again on top of the previous one (with all of them on, up to the sum of the
    /// margins). Arena key <c>strict=0|1</c>.
    /// </summary>
    public bool StrictMargins { get; init; }

    /// <summary>
    /// Trump control: when all 6 trumps are mine or already played (my trumps + played trumps = 6, so the opponent has
    /// none), my trumps are sure tricks. Then my last trump is kept for the last trick (+10) unless playing it now is
    /// worth more than this many units over the best other card. The sampled search undervalues this: in each imagined
    /// deal it knows which plain card will win the last trick (strategy fusion), so spending the trump early looks free.
    /// 0 = off (arena: <c>keeptrump=X</c>).
    /// </summary>
    public double KeepLastTrumpMargin { get; init; } = 1.0;

    /// <summary>
    /// Same situation with two or more trumps: a trump is not spent when another card is within this many units of it
    /// (the trump wins any trick later just as well). 0 = off (arena: <c>sparetrump=X</c>).
    /// </summary>
    public double SpareTrumpMargin { get; init; } = 0.3;

    /// <summary>
    /// Trump control also when the opponent is known to have no trumps (it did not follow a trump lead): the trumps still
    /// unseen are in the dead stock, so my trumps are sure tricks just like when all 6 are accounted for, and the keep /
    /// spare rules above apply (a trump can take a plain ace later instead of being cashed now for nothing). Off by
    /// default until the arena confirms it (arena: <c>voidctl=1</c>).
    /// </summary>
    public bool VoidTrumpControl { get; init; }

    /// <summary>
    /// "Бой" (no trump) when the opponent leads the first trick: whoever leads can run a long suit with an ace for many
    /// tricks in a row, and the sampled estimate is optimistic about it (in each imagined deal I answer with full
    /// knowledge). So "бой" without the first lead must beat the best other option by this many units more. When I lead
    /// (I am the elder) nothing changes. 0 = off (arena: <c>ntmargin=X</c>).
    /// </summary>
    public double NoTrumpFollowerMargin { get; init; }

    /// <summary>
    /// No risky trump lead: while the jack of trump may be in the opponent's hand (not mine, not played), I do not lead
    /// the 9 or the ace of trump (the jack would take it, 14 / 11 points) when I hold another trump to lead instead —
    /// unless the risky lead is worth more than this many units over the best safe card (a critical position where only
    /// the risk can win the hand or the match). 0 = off (arena: <c>safetrump=X</c>).
    /// </summary>
    public double SafeTrumpMargin { get; init; } = 1.0;

    /// <summary>
    /// Drawing trumps: when I chose the trump and lead while the opponent may still hold trumps, I lead a (safe) trump
    /// to pull its trumps out if that costs at most this many units against the best card. 0 = off (arena:
    /// <c>drawtrump=X</c>).
    /// </summary>
    public double DrawTrumpMargin { get; init; } = 0.5;

    /// <summary>
    /// The opponent played K or Q of trump without announcing Belote (and the other was still out) → it does not hold
    /// the other one (<see cref="NotHeldByBelote"/>). Arena key <c>belinf=0|1</c>.
    /// </summary>
    public bool BeloteInference { get; init; } = true;

    /// <summary>
    /// A declared run that is fully visible tells the opponent's hand: the card above it is not held (the run would be
    /// longer), nor the card below it when the run is shorter than the longest counted run (3 or 4 cards; 5 with "100").
    /// Only while all its declarations are visible, and never for a card that is in another declared combination.
    /// Arena key <c>runinf=0|1</c>.
    /// </summary>
    public bool RunInference { get; init; } = true;

    /// <summary>
    /// A combination the opponent did not declare is not in its hand (<see cref="NotHeldBySilence"/>): three cards of a rank
    /// played / known and no "каре" declared → it lacks the fourth; two cards of a suit that sit within three ranks (J and 10,
    /// or K and Q of the Belote) and no run declared → it lacks the third card of that run. Only where the opponent would
    /// have declared: it declared blind (elder), or my own declarations are all lower than that combination. Arena key
    /// <c>declinf=0|1</c>.
    /// </summary>
    public bool DeclarationInference { get; init; } = true;

    /// <summary>
    /// The opponent announced only the KIND of a combination ("Терц", "Каре": no suit, no cards). From my own 9 cards the bot
    /// lists the combinations of that kind that can still be the opponent's (<see cref="KindAssignments"/>): none of their
    /// cards may be mine, played by me, or excluded by what is known. Cards common to every possibility are certainly the
    /// opponent's (reason <c>declared-kind</c>) — if only one combination is possible, several cards are known before the first
    /// lead — and imagined deals are drawn from the possibilities. Arena key <c>kindinf=0|1</c>.
    /// </summary>
    public bool KindInference { get; init; } = true;

    /// <summary>
    /// The opponent gave the 9 of trump (14 points) under my jack: it would have given any other trump instead, so it hardly
    /// has one left (<see cref="GaveNineUnderJack"/>): imagined deals where it does count <see cref="NineTrust"/>. Arena key
    /// <c>nineinf=0|1</c>, arena mode <c>nine</c>.
    /// </summary>
    public bool NineInference { get; init; } = true;

    /// <summary>
    /// How often a player with another trump gives the 9 under the jack all the same: people did 4 times out of 163 in the
    /// stored games (28 times the 9 was their only trump), so after it about 9 of 10 have no trump, not all.
    /// </summary>
    public const double NineTrust = 0.03;

    /// <summary>Redraws of one imagined deal until it agrees with the 9 under the jack (without them few deals would count).</summary>
    private const int NineRetries = 200;

    /// <summary>The card map of a play-phase view with the reason of every certain card (null while bidding). For live notes.</summary>
    public static IReadOnlyList<ExplainCard>? LiveCardMap(PlayerView v, bool beloteInference = true, bool runInference = true, bool declarationInference = true, bool kindInference = true) =>
        v.Phase == nameof(MatchPhase.Playing) ? Infer(v, beloteInference, runInference, declarationInference, kindInference).Map.ForReview() : null;

    /// <summary>Play inference: softness of "throws the cheapest card" (points; larger = weaker evidence).</summary>
    public double DiscardTemperature { get; init; } = 4.0;

    /// <summary>Play inference: share of "any losing card" mixed in, so a strategic discard does not rule a deal out.</summary>
    public const double DiscardFloor = 0.3;

    /// <summary>
    /// With this many cards or fewer in my hand, play by <see cref="InfoSetSearch"/> over ALL possible opponent hands
    /// (weighted like the samples) instead of solving sampled deals one by one — no "strategy fusion" in the endgame.
    /// 0 = off (arena: <c>infoset=N</c>).
    /// </summary>
    public int InfoSetTricks { get; init; }

    /// <summary>More possible opponent hands than this → the sampled search is used instead (time).</summary>
    public int InfoSetMaxWorlds { get; init; } = 400;

    /// <summary>Opponent model: takes the offered card in round 1 with probability sigmoid(strength − this).</summary>
    public double OpponentTakeThreshold { get; init; } = 5.25;

    /// <summary>Opponent model: names a trump (or "бой") in round 2 with probability sigmoid(best strength − this).</summary>
    public double OpponentChooseThreshold { get; init; } = 5.0;

    /// <summary>
    /// Opponent model fitted to people (<see cref="HumanBid"/>): the opponent's take / pass / choice follows the human strength
    /// rule with a sharp threshold instead of the soft greedy one (arena: <c>humanopp=1</c>; OpponentTake / ChooseThreshold are ignored).
    /// </summary>
    public bool HumanOpponent { get; init; }

    /// <summary>
    /// Bidding words the opponent was forced to say are not read as strength: the dealer must take an offered jack after
    /// the elder passed (no evidence) and must name a trump after three passes (evidence only that the named option was
    /// its best). False = every take / choose counts as a free one (arena: <c>forcedinf=0|1</c>).
    /// </summary>
    public bool ForcedBidInference { get; init; } = true;

    /// <summary>
    /// The opponent's past bids are read with the same thresholds that predict its next bid
    /// (<see cref="OpponentTakeThreshold"/>, <see cref="OpponentChooseThreshold"/>) instead of the fixed 5.5 / 5 / 5.5 / 4.5.
    /// Off until the arena shows it (arena: <c>thrinf=1</c>).
    /// </summary>
    public bool ThresholdsInInference { get; init; }

    /// <summary>
    /// A pass in round 2 is a refusal of "бой" too (when it is allowed): the strength the pass is read against is the best
    /// of the three suits AND "бой". False = the suits only (arena: <c>ntpass=0|1</c>).
    /// </summary>
    public bool NoTrumpPassInference { get; init; } = true;

    /// <summary>
    /// A dealer that did not declare a combination which mine outrank was allowed to keep quiet (it heard my kind first):
    /// the declaration weight of a deal does not count such a combination as "should have declared", the same rule as
    /// <see cref="DeclarationInference"/>. False = every undeclared combination costs <see cref="DeclarationTrust"/>
    /// (arena: <c>quietinf=0|1</c>).
    /// </summary>
    public bool QuietDeclarations { get; init; } = true;

    /// <summary>
    /// The opponent bid with its first 6 cards, but in the play phase an imagined hand has 9: the likelihood of its words is
    /// averaged over every 6 of them (<see cref="BidReader"/>), the offered card in full. False = the old reading: strength of
    /// all 9 × 6/9, which also cut the offered card and used 6/9 where only 8 cards are unknown. Off until the arena shows it
    /// (arena: <c>bidexact=1</c>).
    /// </summary>
    public bool ExactBidReading { get; init; }

    /// <summary>
    /// Play: when the opponent can hold no more different hands than there are samples, value each of them once with its exact
    /// weight instead of drawing hands at random (no repeats, no sampling noise, never more work). Off until the arena shows it
    /// (arena: <c>allhands=1</c>).
    /// </summary>
    public bool AllHands { get; init; }

    /// <summary>
    /// Margins are in units of the hand (points of the score table). When the bot plays for the match the values it
    /// compares are win chances, where one unit of the hand is worth more or less depending on the score; this turns every
    /// margin (bid, "бой", tie, hide, trump rules) into the same number of hand units at the current score. Off until the
    /// arena shows it (arena: <c>scaled=1</c>).
    /// </summary>
    public bool ScaledMargins { get; init; }

    /// <summary>
    /// Weight of a deal per combination the opponent "should have" declared (or declared differently). Not zero: a
    /// player may keep a combination quiet on purpose.
    /// </summary>
    public const double DeclarationTrust = 0.04;

    /// <summary>Redraws per sample looking for a deal that matches the declarations exactly.</summary>
    private const int DeclarationRetries = 24;

    public string ChooseAction(PlayerView view)
    {
        lock (_lock) return Decide(view, explain: false).ActionId; // the solver and the random generator are not thread-safe
    }

    /// <summary>Like <see cref="ChooseAction"/>, with the reason: options compared, average values, what it knew.</summary>
    public BotDecision Decide(PlayerView view)
    {
        lock (_lock) return Decide(view, explain: true);
    }

    private BotDecision Decide(PlayerView view, bool explain)
    {
        var actions = view.LegalActions;
        if (actions.Count == 0) throw new InvalidOperationException("No legal actions.");
        BotDecision Simple(string id, string kind) => new(id, explain ? new Explanation(kind, Cards: MapForReview(view)) : null);
        // Give up a hand that is lost for certain (changes no score, only saves time).
        if (Bots.SafeConcedeAction(view) is { } concede) return Simple(concede, ExplanationKinds.Concede);
        if (actions.Count(a => a.Type != ActionTypes.Concede) == 1)
            return Simple(actions.First(a => a.Type != ActionTypes.Concede).Id, ExplanationKinds.Forced);

        // Declaring only adds points (the opponent learns the cards, which it would see when shown anyway).
        if (Bots.BestDeclareAction(view) is { } declare && !(SmartDeclare && DeclarationCannotCount(view)))
            return Simple(declare, ExplanationKinds.Declare);

        // "show" is offered only when it counts: to the only / senior declarer, or to the junior after the senior did
        // not show (BeloteGame.ShowTrick). Showing then always scores, so always show.
        if (actions.Any(a => a.Type == ActionTypes.Show))
            return Simple(ActionTypes.Show, ExplanationKinds.Show);

        return view.Phase == nameof(MatchPhase.Bidding) ? Bid(view, explain) : Play(view, explain);
    }

    /// <summary>
    /// True when the opponent's declarations are final (it has played its first-trick card, I answer it) and they beat
    /// everything I could declare, so mine would not count. The elder declares blind and never gets here.
    /// </summary>
    private static bool DeclarationCannotCount(PlayerView v)
    {
        var me = v.Seat;
        if (v.Tricks.Count != 0 || v.Leader == me || v.CurrentTrick.Count == 0) return false;
        if (v.Declarations[1 - me].Count == 0) return false;
        if (v.Declarations[1 - me].Any(c => c.Hidden)) return false; // only its kind is known: cannot tell what outranks what
        var trump = Trump(v);
        var noTrump = v.Trump == LegalAction.NoTrumpCode;
        var mine = v.Declarations[me].Select(FromInfo).ToList();
        var used = mine.SelectMany(c => c.Cards).ToHashSet();
        mine.AddRange(Combinations.Best(v.Hand.Select(Card.Parse).Where(c => !used.Contains(c)), v.Rules, noTrump, trump));
        var theirs = v.Declarations[1 - me].Select(FromInfo).ToList();
        IReadOnlyList<Combination>[] decl = [[], []];
        decl[me] = mine;
        decl[1 - me] = theirs;
        return Combinations.Winner(decl, v.Elder, trump) != me;
    }

    // ------------------------------------------------------------------ helpers on the view

    private static Suit? Trump(PlayerView v) => GreedyBot.ParseTrump(v.Trump);

    private static Combination FromInfo(CombinationInfo c)
    {
        var kind = Enum.Parse<CombinationKind>(c.Kind);
        var high = Card.Parse(c.HighRank + "C").Rank;
        Suit? suit = c.Suit is null ? null : Card.ParseSuit(c.Suit);
        return new Combination(kind, high, suit, CardsOf(kind, high, suit, c.Length), c.Value);
    }

    /// <summary>The exact cards of an announced combination (its id gives kind, suit, high card and length).</summary>
    private static Card[] CardsOf(CombinationKind kind, Rank high, Suit? suit, int length) =>
        kind == CombinationKind.FourOfAKind
            ? Deck.Suits.Select(s => new Card(high, s)).ToArray()
            : Enumerable.Range((int)high - length + 1, length).Select(r => new Card((Rank)r, suit!.Value)).ToArray();

    private static int Strength(IEnumerable<Card> hand, Suit? suit) => suit is { } s
        ? hand.Where(c => c.Suit == s).Sum(c => c.Rank switch { Rank.Jack => 4, Rank.Nine => 3, Rank.Ace => 2, _ => 1 })
        : hand.Sum(c => c.Rank switch { Rank.Ace => 3, Rank.Ten => 1, _ => 0 });

    private static double Sigmoid(double x) => 1 / (1 + Math.Exp(-x));

    /// <summary>
    /// How plausible the opponent's bidding words are for a hand (soft evidence; floor keeps it robust). A word it was
    /// forced to say tells less (<see cref="ForcedBidInference"/>): the dealer must take an offered jack (nothing to learn)
    /// and must name a trump in round 2 (only that the named option was its best, not that it is strong).
    /// </summary>
    private double BiddingLikelihood(PlayerView v, IReadOnlyList<Card> oppCards, Card? upcardOrNull, double scale) =>
        upcardOrNull is not { } upcard ? 1.0
        : BiddingLikelihood(v, upcard, s => BidStrength(oppCards, s) * scale, BidStrength([.. oppCards, upcard], upcard.Suit) * scale);

    /// <summary>The strength the opponent model reads a bid against: the human rule or the soft greedy one. A sum over the cards.</summary>
    private int BidStrength(IEnumerable<Card> cards, Suit? suit) => HumanOpponent ? HumanBid.Strength(cards, suit) : Strength(cards, suit);

    /// <param name="strength">Strength of its first cards (without the offered one) in a suit, null = "бой".</param>
    /// <param name="withUpcard">Their strength in the offered suit together with the offered card.</param>
    private double BiddingLikelihood(PlayerView v, Card upcard, Func<Suit?, double> strength, double withUpcard)
    {
        var opp = 1 - v.Seat;
        var w = 1.0;
        var passes = 0;
        var allowNoTrump = v.Rules.AllowNoTrump;
        // Round-2 options (suits other than the offered one, "бой" when allowed), as people and the soft model value them.
        IEnumerable<Suit?> Round2() =>
            Deck.Suits.Where(s => s != upcard.Suit).Select(s => (Suit?)s).Concat(allowNoTrump && NoTrumpPassInference ? [null] : []);
        // Thresholds of the soft model: the settings (ThresholdsInInference) or the old fixed ones.
        var passTake = ThresholdsInInference ? OpponentTakeThreshold : 5.5;
        var take = ThresholdsInInference ? OpponentTakeThreshold : 5.0;
        var passChoose = ThresholdsInInference ? OpponentChooseThreshold : 5.5;
        var choose = ThresholdsInInference ? OpponentChooseThreshold : 4.5;
        foreach (var e in v.Events)
        {
            var passIndex = passes;
            if (e.Type == GameEventTypes.Pass) passes++;
            if (e.Seat != opp) continue;
            // Forced words: the dealer after the elder passed an offered jack, or after three passes (round 2).
            var forced = ForcedBidInference && e.Seat == v.Dealer
                && ((e.Type == GameEventTypes.Take && upcard.Rank == Rank.Jack && passIndex == 1)
                    || (e.Type == GameEventTypes.Choose && passIndex == 3));
            if (forced)
            {
                if (e.Type == GameEventTypes.Choose)
                {
                    // It named its best option: likely when no other option looks clearly stronger.
                    var named = GreedyBot.ParseTrump(e.Suit);
                    var str = strength(named);
                    var other = Round2().Where(s => s != named).Select(strength).DefaultIfEmpty(0).Max();
                    w *= 0.25 + 0.75 * Sigmoid(str - other + 1);
                }
                continue;
            }
            switch (e.Type)
            {
                case GameEventTypes.Pass when HumanOpponent:
                    if (passIndex < 2) w *= 0.1 + 0.9 * Sigmoid(2.0 * (HumanBid.TakeThreshold - 0.5 - withUpcard));
                    else w *= 0.1 + 0.9 * Sigmoid(2.0 * (HumanBid.ChooseThreshold - 0.5 - Round2().Max(strength)));
                    break;
                case GameEventTypes.Take when HumanOpponent:
                    w *= 0.1 + 0.9 * Sigmoid(2.0 * (withUpcard - (HumanBid.TakeThreshold - 0.5)));
                    break;
                case GameEventTypes.Choose when HumanOpponent:
                    w *= 0.1 + 0.9 * Sigmoid(2.0 * (strength(GreedyBot.ParseTrump(e.Suit)) - (HumanBid.ChooseThreshold - 0.5 - 1)));
                    break;
                case GameEventTypes.Pass:
                    var round1 = passIndex < 2; // round 1: elder, then dealer; the third pass is the elder in round 2
                    w *= round1
                        ? 0.25 + 0.75 * Sigmoid(passTake - withUpcard)
                        : 0.25 + 0.75 * Sigmoid(passChoose - Round2().Max(strength));
                    break;
                case GameEventTypes.Take:
                    w *= 0.25 + 0.75 * Sigmoid(withUpcard - take);
                    break;
                case GameEventTypes.Choose:
                    w *= 0.25 + 0.75 * Sigmoid(strength(GreedyBot.ParseTrump(e.Suit)) - choose);
                    break;
            }
        }
        return w;
    }

    /// <summary>
    /// How plausible the opponent's bidding is when only its hand after the deal is known (the cards it started play with).
    /// It bid with its first cards only, the rest came later, and which ones is unknown: the exact answer is the average over
    /// every choice of the first cards (28 or 84 of them), the offered card always counted in full. Card strengths add
    /// up, so a choice is one packed sum, and equal sums are looked up. One reader per thread and decision.
    /// </summary>
    private sealed class BidReader
    {
        private const int Bits = 8; // per suit and "бой"; a whole suit is worth less than 32
        private readonly ExpertBot _bot;
        private readonly PlayerView _view;
        private readonly Card _upcard;
        private readonly long[] _packed = new long[24];
        private readonly Dictionary<long, double> _known = new();

        public BidReader(ExpertBot bot, PlayerView view, Card upcard)
        {
            (_bot, _view, _upcard) = (bot, view, upcard);
            foreach (var c in Deck.Standard24)
            {
                long p = 0;
                foreach (var s in Deck.Suits) p |= (long)bot.BidStrength([c], s) << (Bits * (int)s);
                _packed[DoubleDummySolver.Index(c)] = p | (long)bot.BidStrength([c], null) << (Bits * 4);
            }
        }

        /// <param name="cards">The opponent's cards at the start of play without the offered card.</param>
        public double Likelihood(IReadOnlyList<Card> cards)
        {
            var later = Math.Max(0, cards.Count - _view.Rules.InitialHandSize);
            Span<long> p = stackalloc long[cards.Count];
            long all = 0;
            for (var i = 0; i < p.Length; i++) all += p[i] = _packed[DoubleDummySolver.Index(cards[i])];
            var count = 0;
            return Sum(p, 0, later, all, ref count) / count;
        }

        /// <summary>Sum of the likelihoods over every way to take <paramref name="later"/> more cards (from <paramref name="from"/> on) out of the hand.</summary>
        private double Sum(ReadOnlySpan<long> p, int from, int later, long rest, ref int count)
        {
            if (later == 0)
            {
                count++;
                if (!_known.TryGetValue(rest, out var w)) _known[rest] = w = Of(rest);
                return w;
            }
            var sum = 0.0;
            for (var i = from; i <= p.Length - later; i++) sum += Sum(p, i + 1, later - 1, rest - p[i], ref count);
            return sum;
        }

        private double Of(long packed)
        {
            double Str(Suit? s) => (packed >> (Bits * (s is { } x ? (int)x : 4))) & ((1 << Bits) - 1);
            return _bot.BiddingLikelihood(_view, _upcard, Str, Str(_upcard.Suit) + _bot.BidStrength([_upcard], _upcard.Suit));
        }
    }

    /// <summary>
    /// Likelihood of the opponent's bidding for its cards at the start of play (<paramref name="original"/>, the offered card too
    /// if it took it): exact (<see cref="ExactBidReading"/>) or the old "strength × 6/9". <see cref="BidWeight"/> is the same as a
    /// function to call for many hands of one decision (not thread-safe).
    /// </summary>
    public double BidLikelihood(PlayerView v, IReadOnlyList<Card> original) => BidWeight(v, UpcardOf(v))(original);

    private Func<IReadOnlyList<Card>, double> BidWeight(PlayerView v, Card? upcard)
    {
        if (!ExactBidReading || upcard is not { } up)
            return original => BiddingLikelihood(v, original.Where(c => c != upcard).ToList(), upcard, 6.0 / 9);
        var reader = new BidReader(this, v, up);
        return original => reader.Likelihood(original.Where(c => c != up).ToList());
    }

    // ------------------------------------------------------------------ inference

    private sealed class Knowledge
    {
        public readonly HashSet<Card> KnownOpp = [];
        /// <summary>Why a card is in <see cref="KnownOpp"/> (first reason): took-upcard, declared, belote.</summary>
        public readonly Dictionary<Card, string> Why = new();
        public readonly bool[] Void = new bool[4];
        public bool NoTrumps;
        public int TrumpCeiling = int.MaxValue; // no trump stronger than this
        public readonly List<Card> Unseen = [];
        public readonly List<Card> OppPlayed = [];

        /// <summary>Cards the opponent certainly does not hold beyond voids and trump limits (see <see cref="NotHeldByBelote"/>).</summary>
        public readonly HashSet<Card> NotHeld = [];
        /// <summary>Why a card is in <see cref="NotHeld"/>: not-belote, run-end, no-run or no-fourth.</summary>
        public readonly Dictionary<Card, string> NotHeldWhy = new();
        /// <summary>All 24 cards placed from the evidence above (the validation layer, see <see cref="CardMap"/>).</summary>
        public CardMap Map = null!;
        /// <summary>The card sets the opponent's kind-only declarations can stand for (see <see cref="KindInference"/>), null = no such declarations.</summary>
        public IReadOnlyList<IReadOnlyList<Card>>? KindSets;
        /// <summary>The trump suit the opponent most likely has no card of (see <see cref="NineInference"/>), null = nothing known.</summary>
        public Suit? HardlyTrumps;

        /// <summary>Why the opponent cannot hold <paramref name="c"/> (reason code of <see cref="CardReasons"/>), null if it can.</summary>
        public string? WhyNot(Card c, Suit? trump) =>
            Void[(int)c.Suit] ? "void:" + Card.SuitCode(c.Suit)
            : NotHeld.Contains(c) ? NotHeldWhy.GetValueOrDefault(c, "not-belote")
            : trump is { } t && c.Suit == t && NoTrumps ? "no-trumps"
            : trump is { } t2 && c.Suit == t2 && CardValues.Strength(c, t2) > TrumpCeiling ? "no-higher-trump"
            : null;

        public bool Allowed(Card c, Suit? trump) =>
            !Void[(int)c.Suit] && !NotHeld.Contains(c)
            && !(trump is { } t && c.Suit == t && (NoTrumps || CardValues.Strength(c, t) > TrumpCeiling));
    }

    private static Knowledge Infer(PlayerView v, bool beloteInference, bool runInference = true, bool declarationInference = true, bool kindInference = true)
    {
        var k = new Knowledge();
        var trump = Trump(v);
        var me = v.Seat;
        var played = new HashSet<Card>();

        foreach (var t in v.Tricks)
        {
            var lead = Card.Parse(t.Cards[0]);
            var resp = Card.Parse(t.Cards[1]);
            played.Add(lead);
            played.Add(resp);
            if (t.Leader != me)
            {
                k.OppPlayed.Add(lead);
                continue;
            }
            k.OppPlayed.Add(resp);
            if (resp.Suit != lead.Suit)
            {
                k.Void[(int)lead.Suit] = true;
                if (trump is { } tr && resp.Suit != tr) k.NoTrumps = true;
            }
            else if (lead.Suit == trump && !CardValues.Beats(resp, lead, trump))
            {
                k.TrumpCeiling = Math.Min(k.TrumpCeiling, CardValues.Strength(lead, trump));
            }
        }
        foreach (var c in v.CurrentTrick.Select(Card.Parse))
        {
            played.Add(c);
            if (v.Leader != me) k.OppPlayed.Add(c);
        }

        var opp = 1 - me;
        foreach (var e in v.Events.Where(e => e.Seat == opp && e.TakeUpcard == true && e.Card is not null))
        {
            var taken = Card.Parse(e.Card!);
            k.KnownOpp.Add(taken);
            k.Why.TryAdd(taken, "took-upcard");
        }
        foreach (var e in v.Events.Where(e => e.Seat == opp))
        {
            if (e.Combinations is not null)
                foreach (var c in e.Combinations.Where(c => !c.Hidden))
                    foreach (var card in FromInfo(c).Cards)
                    {
                        k.KnownOpp.Add(card);
                        k.Why.TryAdd(card, "declared");
                    }
            if (e.Type == GameEventTypes.Belote && e.Card is not null && trump is { } tr)
            {
                var played1 = Card.Parse(e.Card);
                var other = new Card(played1.Rank == Rank.King ? Rank.Queen : Rank.King, tr);
                k.KnownOpp.Add(other);
                k.Why.TryAdd(other, "belote");
            }
        }

        foreach (var d in v.Declarations[opp].Where(d => !d.Hidden))
            foreach (var card in FromInfo(d).Cards)
            {
                k.KnownOpp.Add(card);
                k.Why.TryAdd(card, "declared");
            }

        var mine = v.Hand.Select(Card.Parse).ToHashSet();
        var visibleUpcard = v.Upcard is not null ? Card.Parse(v.Upcard) : (Card?)null;
        foreach (var c in Deck.Standard24)
            if (!mine.Contains(c) && !played.Contains(c) && c != visibleUpcard)
                k.Unseen.Add(c);
        k.KnownOpp.RemoveWhere(c => !k.Unseen.Contains(c));
        if (beloteInference)
            foreach (var c in NotHeldByBelote(v))
                if (k.Unseen.Contains(c) && !k.KnownOpp.Contains(c))
                {
                    k.NotHeld.Add(c);
                    k.NotHeldWhy[c] = "not-belote";
                }
        if (runInference && v.Declarations[opp].Count > 0 && v.Declarations[opp].All(d => !d.Hidden))
        {
            var maxRun = v.Rules.HundredEnabled ? 5 : 4;
            foreach (var d in v.Declarations[opp])
            {
                if (d.Kind is not (nameof(CombinationKind.Tierce) or nameof(CombinationKind.Fifty) or nameof(CombinationKind.Hundred)) || d.Suit is null) continue;
                var run = FromInfo(d);
                var suit = Card.ParseSuit(d.Suit);
                var ends = new List<Card>();
                if (run.HighRank < Rank.Ace) ends.Add(new Card(run.HighRank + 1, suit));
                if (run.Length < maxRun && run.HighRank - run.Length >= Rank.Nine) ends.Add(new Card(run.HighRank - run.Length, suit));
                foreach (var c in ends)
                    if (k.Unseen.Contains(c) && !k.KnownOpp.Contains(c) && k.NotHeld.Add(c)) k.NotHeldWhy[c] = "run-end";
            }
        }
        if (declarationInference)
            foreach (var (c, why) in NotHeldBySilence(v, k.OppPlayed.Concat(k.KnownOpp).ToList()))
                if (k.Unseen.Contains(c) && !k.KnownOpp.Contains(c) && k.NotHeld.Add(c)) k.NotHeldWhy[c] = why;
        if (kindInference)
        {
            var kinds = v.Declarations[opp].Where(d => d.Hidden && d.Value > 0).Select(d => Enum.Parse<CombinationKind>(d.Kind)).ToList();
            if (kinds.Count > 0)
            {
                var held = k.OppPlayed.Concat(k.KnownOpp).ToHashSet();
                var visibleUsed = v.Declarations[opp].Where(d => !d.Hidden).SelectMany(d => FromInfo(d).Cards).ToHashSet();
                var sets = KindAssignments(v.Rules, v.Trump == LegalAction.NoTrumpCode, kinds, visibleUsed,
                    c => held.Contains(c) || (k.Unseen.Contains(c) && k.Allowed(c, trump)), held, v.Declarations[opp].Count == 1);
                if (sets.Count > 0)
                {
                    k.KindSets = sets;
                    foreach (var c in sets[0].Where(c => sets.All(s => s.Contains(c))))
                        if (k.Unseen.Contains(c) && k.KnownOpp.Add(c)) k.Why.TryAdd(c, "declared-kind");
                }
            }
        }
        k.Map = new CardMap(v, k.KnownOpp, c => k.Allowed(c, trump), c => k.Why.GetValueOrDefault(c), c => k.WhyNot(c, trump));
        return k;
    }

    /// <summary>I led the jack of trump, the opponent answered with the 9, and no trump of its was seen after that.</summary>
    public static bool GaveNineUnderJack(PlayerView v)
    {
        if (Trump(v) is not { } trump) return false;
        var (jack, nine) = (new Card(Rank.Jack, trump).Code, new Card(Rank.Nine, trump).Code);
        var given = false;
        foreach (var t in v.Tricks)
        {
            if (given && Card.Parse(t.Cards[t.Leader == v.Seat ? 1 : 0]).Suit == trump) return false;
            if (t.Leader == v.Seat && t.Cards[0] == jack && t.Cards[1] == nine) given = true;
        }
        return given && !(v.Leader != v.Seat && v.CurrentTrick.Count > 0 && Card.Parse(v.CurrentTrick[0]).Suit == trump);
    }

    /// <summary>
    /// What the opponent's silence tells. A player declares what it holds (a run of 3+ in a suit, four of a kind) during the
    /// first trick, so once its declaring window is over: if it played / is known to hold three cards of a rank and declared
    /// no four, it lacks the fourth ("no-fourth"); if it holds two cards of a suit within three consecutive ranks (10 and J;
    /// K and Q of an announced Belote) and declared no run with them, it lacks the third card of that window ("no-run").
    /// Not drawn when it may have kept quiet on purpose: only if it declared blind (the elder says its combinations before
    /// it hears mine) or every combination I declared is lower than the one in question (the dealer, who saw my kind, could
    /// then have been outranked). Combinations it did declare are left alone (a card counts in one combination only), and
    /// when it held a whole combination without declaring it nothing is concluded at all. Returns (card it lacks, reason).
    /// </summary>
    public static IReadOnlyList<(Card Card, string Why)> NotHeldBySilence(PlayerView v, IReadOnlyCollection<Card> heldAtStart)
    {
        var opp = 1 - v.Seat;
        var rules = v.Rules;
        if (!rules.CombinationsEnabled) return [];
        if (!(v.Tricks.Count > 0 || (v.Leader == opp && v.CurrentTrick.Count > 0))) return []; // its declaring window is not over
        var declared = v.Declarations[opp];
        if (declared.Any(d => d.Hidden)) return []; // only kinds are known: the cards it used are not
        var mineInfo = v.Declarations[v.Seat];
        if (v.Elder != opp && mineInfo.Any(d => d.Hidden)) return [];
        var trump = Trump(v);
        var noTrump = v.Trump == LegalAction.NoTrumpCode;
        var used = declared.SelectMany(d => FromInfo(d).Cards).ToHashSet();
        var mine = mineInfo.Select(FromInfo).ToList();
        var held = heldAtStart.ToHashSet();
        // Would the opponent have declared this combination? (blind, or it beats everything I declared)
        bool WouldDeclare(Combination c) => v.Elder == opp || mine.All(m => Combinations.Compare(c, m, trump) > 0);

        var result = new List<(Card, string)>();
        foreach (var suit in Deck.Suits)
            for (var top = Rank.Jack; top <= Rank.Ace; top++)
            {
                Card[] window = [new(top - 2, suit), new(top - 1, suit), new(top, suit)];
                if (window.Any(used.Contains)) continue;
                if (!WouldDeclare(new Combination(CombinationKind.Tierce, top, suit, window, rules.TierceValue))) continue;
                var have = window.Count(held.Contains);
                if (have == 3) return []; // it held a run and kept quiet: it does not declare everything
                if (have == 2) result.Add((window.First(c => !held.Contains(c)), "no-run"));
            }
        if (rules.FourOfAKindEnabled)
        {
            var fours = noTrump ? rules.FourOfAKindValuesNoTrump : rules.FourOfAKindValues;
            foreach (var rank in Deck.Ranks)
            {
                if (!fours.TryGetValue(rank, out var value) || value <= 0) continue;
                var cards = Deck.Suits.Select(s => new Card(rank, s)).ToArray();
                if (cards.Any(used.Contains)) continue;
                if (!WouldDeclare(new Combination(CombinationKind.FourOfAKind, rank, null, cards, value))) continue;
                var have = cards.Count(held.Contains);
                if (have == 4) return [];
                if (have == 3) result.Add((cards.First(c => !held.Contains(c)), "no-fourth"));
            }
        }
        return result;
    }

    /// <summary>
    /// What a kind-only declaration can stand for: every way to pick one combination of each announced kind (no shared
    /// cards, none of <paramref name="used"/>, every card <paramref name="possible"/> for the opponent) as the card set it
    /// needs. <paramref name="strictEnds"/> (only one combination declared): a tierce / fifty is a run of exactly that
    /// length, so a neighbouring card the opponent is known to hold rules the window out. Empty = nothing fits (the
    /// declaration is then not explained and nothing is concluded). Capped, sets are distinct.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<Card>> KindAssignments(RuleSet rules, bool noTrump, IReadOnlyList<CombinationKind> kinds,
        IReadOnlySet<Card> used, Func<Card, bool> possible, IReadOnlySet<Card> held, bool strictEnds)
    {
        var fours = noTrump ? rules.FourOfAKindValuesNoTrump : rules.FourOfAKindValues;
        var perKind = new Dictionary<CombinationKind, List<Card[]>>();
        foreach (var kind in kinds.Distinct())
        {
            var list = new List<Card[]>();
            if (kind == CombinationKind.FourOfAKind)
            {
                if (rules.FourOfAKindEnabled)
                    foreach (var rank in Deck.Ranks)
                        if (fours.TryGetValue(rank, out var value) && value > 0)
                            list.Add(Deck.Suits.Select(s => new Card(rank, s)).ToArray());
            }
            else
            {
                var len = kind switch { CombinationKind.Tierce => 3, CombinationKind.Fifty => 4, _ => 5 };
                var exactEnds = strictEnds && (kind == CombinationKind.Tierce || (kind == CombinationKind.Fifty && rules.HundredEnabled));
                foreach (var suit in Deck.Suits)
                    for (var low = 0; low + len <= Deck.Ranks.Count; low++)
                    {
                        if (exactEnds && ((low > 0 && held.Contains(new Card((Rank)(low - 1), suit)))
                                          || (low + len < Deck.Ranks.Count && held.Contains(new Card((Rank)(low + len), suit))))) continue;
                        list.Add(Enumerable.Range(low, len).Select(r => new Card((Rank)r, suit)).ToArray());
                    }
            }
            list.RemoveAll(c => c.Any(x => used.Contains(x) || !possible(x)));
            perKind[kind] = list;
        }

        var order = kinds.OrderByDescending(x => (int)x).ToList();
        var results = new Dictionary<string, Card[]>();
        var taken = new HashSet<Card>();
        void Go(int i)
        {
            if (results.Count >= 4000) return;
            if (i == order.Count)
            {
                var all = taken.OrderBy(c => c.Code, StringComparer.Ordinal).ToArray();
                results[string.Join(",", all.Select(c => c.Code))] = all;
                return;
            }
            foreach (var cand in perKind[order[i]])
            {
                if (cand.Any(taken.Contains)) continue;
                foreach (var c in cand) taken.Add(c);
                Go(i + 1);
                foreach (var c in cand) taken.Remove(c);
            }
        }
        Go(0);
        return [.. results.Values];
    }

    /// <summary>
    /// Belote is announced with the first of K+Q of trump. When the opponent played the first of them without announcing
    /// it, and the other was not played before, it did not hold the other one (bots always announce; people nearly always).
    /// Returns that other card (at most one), or nothing.
    /// </summary>
    public static IReadOnlyList<Card> NotHeldByBelote(PlayerView v)
    {
        if (Trump(v) is not { } t) return [];
        var opp = 1 - v.Seat;
        if (v.BeloteSeat is not null) return []; // someone announced it: the opponent's K / Q tell nothing more
        var king = new Card(Rank.King, t);
        var queen = new Card(Rank.Queen, t);
        // Every card played in this hand, in order, with who played it.
        var plays = new List<(int Seat, Card Card)>();
        foreach (var tr in v.Tricks)
        {
            plays.Add((tr.Leader, Card.Parse(tr.Cards[0])));
            plays.Add((1 - tr.Leader, Card.Parse(tr.Cards[1])));
        }
        for (var i = 0; i < v.CurrentTrick.Count; i++)
            plays.Add((i == 0 ? v.Leader : 1 - v.Leader, Card.Parse(v.CurrentTrick[i])));

        var played = new HashSet<Card>();
        foreach (var (seat, card) in plays)
        {
            if (seat == opp && (card == king || card == queen))
            {
                var other = card == king ? queen : king;
                return played.Contains(other) ? [] : [other];
            }
            played.Add(card);
        }
        return [];
    }

    /// <summary>
    /// How plausible the opponent's past plays are if it holds <paramref name="oppHand"/> now: each time it answered my
    /// lead and gave the trick away, the chance that a typical player throws that card among its losing legal cards
    /// (cheaper cards much more likely: softmax of −points / <paramref name="temperature"/>, mixed with "any" by
    /// <see cref="DiscardFloor"/>). Its hand at that moment = the hand now + everything it played since.
    /// <paramref name="skipNine"/>: the 9 of trump under the jack is judged by <see cref="NineInference"/>, not here again.
    /// </summary>
    public static double PlayLikelihood(PlayerView v, IReadOnlyList<Card> oppHand, Suit? trump, double temperature, bool skipNine = false)
    {
        var me = v.Seat;
        // The opponent's plays in order, with the card it answered (null when it led).
        var plays = new List<(Card Card, Card? Led)>();
        foreach (var t in v.Tricks)
        {
            var lead = Card.Parse(t.Cards[0]);
            plays.Add(t.Leader == me ? (Card.Parse(t.Cards[1]), lead) : (lead, null));
        }
        if (v.CurrentTrick.Count > 0 && v.Leader != me) plays.Add((Card.Parse(v.CurrentTrick[0]), null));

        var hand = new List<Card>(oppHand);
        var w = 1.0;
        for (var i = plays.Count - 1; i >= 0; i--) // walk back: the hand before a play = the hand after it + its card
        {
            var (card, led) = plays[i];
            hand.Add(card);
            if (led is not { } l || CardValues.Beats(card, l, trump)) continue;
            if (skipNine && l.Suit == trump && l.Rank == Rank.Jack && card.Suit == trump && card.Rank == Rank.Nine) continue;
            var losers = BeloteGame.LegalCards(hand, [l], trump).Where(c => !CardValues.Beats(c, l, trump)).ToList();
            if (losers.Count < 2) continue;
            var sum = losers.Sum(c => Math.Exp(-CardValues.Points(c, trump, v.Rules) / temperature));
            var p = Math.Exp(-CardValues.Points(card, trump, v.Rules) / temperature) / sum;
            w *= DiscardFloor / losers.Count + (1 - DiscardFloor) * p;
        }
        return w;
    }

    /// <summary>The offered card of this hand: on the table, or named by the "take" event of whoever took it.</summary>
    private static Card? UpcardOf(PlayerView v)
    {
        if (v.Upcard is not null) return Card.Parse(v.Upcard);
        var taken = v.Events.FirstOrDefault(e => e.TakeUpcard == true && e.Card is not null);
        return taken is null ? null : Card.Parse(taken.Card!);
    }

    /// <summary>One deal of the unseen cards that agrees with the card map: the opponent's certain cards plus unknown ones.</summary>
    private static List<Card> SampleOpponent(Worker wk, CardMap map, IReadOnlyList<IReadOnlyList<Card>>? kindSets = null)
    {
        var hand = map.Cards(CardPlaces.Opponent).ToList();
        var pool = map.Cards(CardPlaces.Unknown).ToList();
        if (kindSets is { Count: > 0 })
        {
            // Its kind-only declarations stand for one of these card sets: start from one (cards already placed or played stay as they are).
            foreach (var c in kindSets[(int)wk.Rng.NextBelow((ulong)kindSets.Count)])
                if (pool.Remove(c)) hand.Add(c);
        }
        var need = map.OpponentCount - hand.Count;
        for (var i = 0; i < need && i < pool.Count; i++)
        {
            var j = i + (int)wk.Rng.NextBelow((ulong)(pool.Count - i));
            (pool[i], pool[j]) = (pool[j], pool[i]);
            hand.Add(pool[i]);
        }
        return hand;
    }

    /// <summary>
    /// How many combinations differ between what the opponent declared and what this imagined starting hand holds.
    /// The declare actions offer exactly the combinations of the hand (a run of four is "50", never a tierce), so:
    /// no declaration + 10 and J of a suit played → Q and 9 of that suit were not both there (no tierce 9-10-J / 10-J-Q);
    /// a tierce 10-J-Q declared → neither 9 nor K of that suit (that would be a fifty); the same for fours.
    /// </summary>
    private int DeclarationMismatch(PlayerView v, int opp, IReadOnlyList<Card> startingHand) =>
        DeclarationMismatch(startingHand, v.Declarations[opp], v.Rules, v.Trump == LegalAction.NoTrumpCode,
            QuietDeclarations ? QuietAllowed(v, opp) : null);

    /// <summary>
    /// Which undeclared combinations the opponent may have kept quiet on purpose: none for the elder (it declares blind);
    /// for the dealer, one that does not beat every combination I declared (it heard my kind and knew it could not count).
    /// </summary>
    private static Func<Combination, bool>? QuietAllowed(PlayerView v, int opp)
    {
        if (v.Elder == opp || v.Declarations[v.Seat].Count == 0) return null;
        var trump = Trump(v);
        var mine = v.Declarations[v.Seat].Where(c => c.Value > 0).Select(FromInfo).ToList();
        if (mine.Count == 0) return null;
        return c => !mine.All(m => Combinations.Compare(c, m, trump) > 0);
    }

    /// <param name="quietAllowed">An undeclared combination for which this is true is not counted as missing (kept quiet on purpose).</param>
    public static int DeclarationMismatch(IReadOnlyList<Card> startingHand, IEnumerable<CombinationInfo> declaredCombos, RuleSet rules, bool noTrump,
        Func<Combination, bool>? quietAllowed = null)
    {
        // Overlapping combinations: the player picks one way to declare — the closest way counts.
        var declaredList = declaredCombos.Where(c => c.Value > 0).ToList();
        if (declaredList.Any(c => c.Hidden))
        {
            // Only the kinds were announced: compare how many of each kind (the id carries no suit / high card).
            var want = declaredList.GroupBy(c => c.Kind).ToDictionary(g => g.Key, g => g.Count());
            var bestKinds = int.MaxValue;
            int KindDiff(IEnumerable<Combination> combos)
            {
                var have = combos.GroupBy(c => c.Kind.ToString()).ToDictionary(g => g.Key, g => g.Count());
                return want.Keys.Concat(have.Keys).Distinct().Sum(k => Math.Abs(want.GetValueOrDefault(k) - have.GetValueOrDefault(k)));
            }
            foreach (var choice in Combinations.Choices(startingHand, rules, noTrump))
            {
                var counted = choice.Where(c => c.Value > 0).ToList();
                bestKinds = Math.Min(bestKinds, KindDiff(counted));
                // Kept quiet: the same set without the combinations it was allowed to leave out.
                if (quietAllowed is not null) bestKinds = Math.Min(bestKinds, KindDiff(counted.Where(c => !quietAllowed(c))));
            }
            return bestKinds;
        }
        var declared = declaredList.Select(c => c.Id).ToHashSet();
        var best = int.MaxValue;
        foreach (var choice in Combinations.Choices(startingHand, rules, noTrump))
        {
            var counted = choice.Where(c => c.Value > 0).ToList();
            var found = counted.Select(c => c.Id).ToHashSet();
            var missing = counted.Count(c => !declared.Contains(c.Id) && !(quietAllowed?.Invoke(c) ?? false));
            best = Math.Min(best, missing + declared.Count(id => !found.Contains(id)));
        }
        return best;
    }

    // ------------------------------------------------------------------ evaluation of a finished hand

    /// <summary>
    /// What a finished hand is worth to me, for given final card points and tricks, using the real scoring formula: my
    /// result-unit advantage (me − opponent), or with <see cref="MatchAware"/> my chance to win the match after it, in
    /// units (see <see cref="Worth"/>). Plus a tiny tie-break on raw points.
    /// </summary>
    private double Utility(PlayerView v, int me, int[] cards, int[] tricks, int[] combos, int[] belote, int contractor)
    {
        var (score, _) = BeloteGame.ComputeScore(cards, tricks, combos, belote, contractor, v.Rules);
        return Worth(v, me, score) + 0.001 * (cards[me] - cards[1 - me]);
    }

    /// <summary>
    /// Worth of a hand result (<paramref name="handScore"/> by seat). Hand mode: my units − the opponent's. Match aware:
    /// the chance to win the match from the scores after this hand (the other player deals next), times
    /// <see cref="MatchOdds.UnitsPerChance"/> so that at the start of a match it is about the same as units, plus the
    /// units × 0.01 as a tie-break where the match is already decided either way. Both only grow with my units and fall
    /// with the opponent's, so the exact solver stays exact (see <see cref="DoubleDummySolver"/>).
    /// </summary>
    private double Worth(PlayerView v, int me, IReadOnlyList<int> handScore)
    {
        var units = handScore[me] - handScore[1 - me];
        if (!MatchAware || !MatchOdds.Supports(v.Rules)) return units;
        var target = v.Rules.TargetScore;
        var iDealNext = v.Rules.RotateDealer ? v.Dealer != me : v.Dealer == me;
        var profile = MatchOdds.ProfileOf(v.Rules);
        var chance = MatchOdds.WinChance(v.Scores[me] + handScore[me], v.Scores[1 - me] + handScore[1 - me], iDealNext, target, profile);
        return chance * MatchOdds.UnitsPerChance(target, profile) + PointsWeight(v, me, iDealNext, target) * units;
    }

    /// <summary>
    /// Weight of hand units next to the match chance: 0.01 (tie-break) while the match is open, up to 1 when it is
    /// decided (chance of the scores before this hand near 0 or 1: <c>4c(1−c)</c> near 0). Constant for one decision, so
    /// <see cref="Worth"/> still grows with my units and falls with the opponent's (the solver stays exact).
    /// </summary>
    private double PointsWeight(PlayerView v, int me, bool iDealNext, int target)
    {
        if (!PointsWhenDecided) return 0.01;
        var c = MatchOdds.WinChance(v.Scores[me], v.Scores[1 - me], iDealNext, target, MatchOdds.ProfileOf(v.Rules));
        var open = 4 * c * (1 - c); // 1 = coin flip, 0 = decided
        var decided = 1 - open;
        return 0.01 + 0.99 * decided * decided * decided * decided;
    }

    /// <summary>
    /// How much one unit of the hand is worth in <see cref="Worth"/> at the current score: 1 in hand mode or without
    /// <see cref="ScaledMargins"/>; else the slope of the win chance between "I win a typical hand (16)" and "the opponent
    /// does" in units, plus the points weight. About 1 at the start of a match, more near the target, less when decided.
    /// </summary>
    private double MarginScale(PlayerView v)
    {
        if (!ScaledMargins || !MatchAware || !MatchOdds.Supports(v.Rules)) return 1;
        const int hand = 16;
        var me = v.Seat;
        var target = v.Rules.TargetScore;
        var iDealNext = v.Rules.RotateDealer ? v.Dealer != me : v.Dealer == me;
        var profile = MatchOdds.ProfileOf(v.Rules);
        var up = MatchOdds.WinChance(v.Scores[me] + hand, v.Scores[1 - me], iDealNext, target, profile);
        var down = MatchOdds.WinChance(v.Scores[me], v.Scores[1 - me] + hand, iDealNext, target, profile);
        return (up - down) / (2 * hand) * MatchOdds.UnitsPerChance(target, profile) + PointsWeight(v, me, iDealNext, target);
    }

    private static int[] CombosNow(PlayerView v, IReadOnlyList<Card> oppHand, IReadOnlyList<Card> myHand)
    {
        var combos = new int[2];
        var me = v.Seat;
        if (v.DeclarationsResolved)
        {
            if (v.DeclarationWinner is { } w) combos[w] = v.Declarations[w].Sum(c => c.Value);
            return combos;
        }
        var trump = Trump(v);
        // Not resolved yet: assume both sides show what they declared (my declarations are known to me).
        IReadOnlyList<Combination>[] decl = [[], []];
        decl[me] = v.Declarations[me].Select(FromInfo).ToList();
        // The opponent's announced-by-kind combinations: take what the imagined hand holds (it matches the kinds).
        decl[1 - me] = v.Declarations[1 - me].Any(c => c.Hidden)
            ? Combinations.Best(oppHand, v.Rules, v.Trump == LegalAction.NoTrumpCode, trump)
            : v.Declarations[1 - me].Select(FromInfo).ToList();
        if (v.Tricks.Count == 0 && v.Phase == nameof(MatchPhase.Playing))
        {
            // Still in the first trick: the opponent may yet declare what it holds.
            var oppSeat = 1 - me;
            var oppMayDeclare = v.Leader == me ? v.CurrentTrick.Count == 1 || v.ToAct == oppSeat : v.CurrentTrick.Count == 0;
            if (oppMayDeclare && decl[oppSeat].Count == 0)
                decl[oppSeat] = Combinations.Best(oppHand, v.Rules, v.Trump == LegalAction.NoTrumpCode, trump);
        }
        if (Combinations.Winner(decl, v.Elder, trump) is { } winner)
            combos[winner] = decl[winner].Sum(c => c.Value);
        return combos;
    }

    private static int[] BeloteNow(PlayerView v, IReadOnlyList<Card> myHand, IReadOnlyList<Card> oppHand)
    {
        var belote = new int[2];
        if (v.BeloteSeat is { } bs)
        {
            belote[bs] = v.Rules.BeloteValue;
            return belote;
        }
        if (Trump(v) is not { } t) return belote;
        var k = new Card(Rank.King, t);
        var q = new Card(Rank.Queen, t);
        if (myHand.Contains(k) && myHand.Contains(q)) belote[v.Seat] = v.Rules.BeloteValue;
        else if (oppHand.Contains(k) && oppHand.Contains(q)) belote[1 - v.Seat] = v.Rules.BeloteValue;
        return belote;
    }

    // ------------------------------------------------------------------ play

    private BotDecision Play(PlayerView v, bool explain)
    {
        var plays = v.LegalActions.Where(a => a.Type == ActionTypes.Play).ToList();
        var candidates = plays.Select(a => Card.Parse(a.Card!)).Distinct().ToList();
        string Id(Card c) => (plays.FirstOrDefault(a => a.Card == c.Code && a.Belote == true) ?? plays.First(a => a.Card == c.Code)).Id;
        if (candidates.Count == 1)
            return new(Id(candidates[0]), explain ? new Explanation(ExplanationKinds.Forced, Cards: MapForReview(v)) : null);

        var me = v.Seat;
        var opp = 1 - me;
        var trump = Trump(v);
        var myHand = v.Hand.Select(Card.Parse).ToList();
        var k = Infer(v, BeloteInference, RunInference, DeclarationInference, KindInference);
        if (NineInference && trump is { } nt && GaveNineUnderJack(v) && !k.KnownOpp.Any(c => c.Suit == nt)) k.HardlyTrumps = nt;
        var led = v.CurrentTrick.Count == 1 ? Card.Parse(v.CurrentTrick[0]) : (Card?)null;
        var contractor = v.Contractor!.Value;
        var upcard = UpcardOf(v);

        if (CheapDiscard && led is { } lc && !candidates.Any(c => CardValues.Beats(c, lc, trump)))
        {
            var cheapest = candidates.OrderBy(c => CardValues.Points(c, trump, v.Rules)).ThenBy(c => (int)c.Rank).ThenBy(c => (int)c.Suit).First();
            return new(Id(cheapest), explain ? new Explanation(ExplanationKinds.Forced, Cards: k.Map.ForReview()) : null);
        }

        var total = new double[candidates.Count];
        var weightSum = 0.0;
        // The declaration window of the opponent is over: its 9 cards at the start of play gave exactly what it declared.
        var oppHadChance = v.Tricks.Count > 0 || (v.Leader == opp && v.CurrentTrick.Count > 0);

        // Endgame: every possible opponent hand searched together (exact). Of the play rules below only "hide" applies to
        // it: the tie and trump rules correct defects of the sampled search that the exact one does not have.
        var (infoValues, worlds) = InfoSetTricks > 0 && myHand.Count <= InfoSetTricks
            ? EndgameByInfoSets(v, k, myHand, led, candidates, upcard, oppHadChance)
            : (null, 0);

        // Validation layer: every imagined deal must agree with the card map; chance of each unknown card being the opponent's.
        var oppChance = new Dictionary<Card, double>();
        var rejected = 0;
        // Few enough possible hands: each of them once, instead of random ones.
        var hands = AllHands && infoValues is null ? PossibleHands(v, k, playSamples) : null;
        var deals = hands?.Count ?? playSamples;
        (double[] Total, double Weight, Dictionary<Card, double> Chance, int Rejected) SamplePlay(Worker wk, int from, int count)
        {
            var sum = new double[candidates.Count];
            var weight = 0.0;
            var chance = new Dictionary<Card, double>();
            var bad = 0;
            var bidWeight = BidWeight(v, upcard);
            for (var s = 0; s < count; s++)
            {
                List<Card> oppHand = [];
                double w;
                if (hands is not null)
                {
                    oppHand = hands[from + s];
                    w = WorldWeight(v, k, oppHand, bidWeight, oppHadChance);
                }
                else
                {
                    List<Card> original = [];
                    var mismatch = int.MaxValue;
                    for (var attempt = 0; attempt < DeclarationRetries && mismatch > 0; attempt++)
                    {
                        var h = SampleOpponent(wk, k.Map, k.KindSets);
                        if (k.HardlyTrumps is { } hardly)
                            for (var i = 0; i < NineRetries && h.Any(c => c.Suit == hardly) && wk.Rng.NextBelow(1_000_000) >= NineTrust * 1_000_000; i++)
                                h = SampleOpponent(wk, k.Map, k.KindSets);
                        var o = h.Concat(k.OppPlayed).ToList();
                        var m = oppHadChance ? DeclarationMismatch(v, opp, o) : 0;
                        if (m >= mismatch) continue;
                        (oppHand, original, mismatch) = (h, o, m);
                    }
                    w = bidWeight(original) * Math.Pow(DeclarationTrust, mismatch);
                    if (PlayInference) w *= PlayLikelihood(v, oppHand, trump, DiscardTemperature, NineInference);
                }
                if (!k.Map.Consistent(oppHand))
                {
                    bad++;
                    continue;
                }
                foreach (var c in oppHand) chance[c] = chance.GetValueOrDefault(c) + w;

                wk.Dd.Setup(myHand, oppHand, trump, v.Rules);
                var inPlay = wk.Dd.PointsInPlay() + (led is { } l ? CardValues.Points(l, trump, v.Rules) : 0);
                var combos = CombosNow(v, oppHand, myHand);
                var belote = BeloteNow(v, myHand, oppHand);
                for (var i = 0; i < candidates.Count; i++)
                {
                    var outcome = led is { } ledCard ? wk.Dd.OutcomeOfResponse(ledCard, candidates[i]) : wk.Dd.OutcomeOfLead(candidates[i]);
                    var mine = DoubleDummySolver.PointsOf(outcome);
                    var myTricks = DoubleDummySolver.TricksOf(outcome);
                    var cards = new int[2];
                    cards[me] = v.CardPointsTaken[me] + mine;
                    cards[opp] = v.CardPointsTaken[opp] + inPlay - mine;
                    var tricks = new[] { v.TricksWon[0], v.TricksWon[1] };
                    tricks[me] += myTricks;
                    tricks[opp] += myHand.Count - myTricks; // one trick per card left in my hand, the current one included
                    sum[i] += w * Utility(v, me, cards, tricks, combos, belote, contractor);
                }
                weight += w;
            }
            return (sum, weight, chance, bad);
        }
        if (infoValues is { } iv)
        {
            Array.Copy(iv, total, total.Length);
            weightSum = 1;
        }
        else
            foreach (var part in Fan(deals, SamplePlay))
            {
                for (var i = 0; i < total.Length; i++) total[i] += part.Total[i];
                weightSum += part.Weight;
                rejected += part.Rejected;
                foreach (var (c, x) in part.Chance) oppChance[c] = oppChance.GetValueOrDefault(c) + x;
            }
        // Margins in hand units, turned into the scale of the values at this score (ScaledMargins).
        var ms = MarginScale(v);

        var best = 0;
        for (var i = 1; i < candidates.Count; i++)
            if (total[i] > total[best] + 1e-9) best = i;
        var div = weightSum > 0 ? weightSum : 1;
        var arithmeticBest = best;
        // What a rule may lose against: the arithmetic best (strict) or the move chosen so far (old chain).
        double Top() => (StrictMargins ? total[arithmeticBest] : total[best]) / div;
        var tied = 0;
        var tieChoice = -1; // the move the tie rule picked (the explanation names it only if no later rule changed it)
        // The tie and trump rules correct the sampled search (its noise, its "strategy fusion"); the endgame search is exact
        // and has neither, so they stay out of it: a tiny difference there is real (game R2L4HQ, hand 2, trick 8: 9 of trump
        // better than the ace by 0.0014, the tie rule played the "cheaper" ace and the opponent's jack took the 9, −3 points).
        var exact = infoValues is not null;
        if (TieMargin > 0 && !exact)
        {
            // Practically equal moves: keep the expensive card (trump, points) for later, play the cheapest.
            var floor = total[best] / div - TieMargin * ms;
            (int Trump, int Points, int Strength) Key(Card c) =>
                (trump is { } t && c.Suit == t ? 1 : 0, CardValues.Points(c, trump, v.Rules), CardValues.Strength(c, trump));
            for (var i = 0; i < candidates.Count; i++)
            {
                if (total[i] / div < floor) continue;
                tied++;
                if (Key(candidates[i]).CompareTo(Key(candidates[best])) < 0 && total[i] / div >= floor) best = i;
            }
            tieChoice = best;
        }
        // Hiding is worth something only while the opponent still has a choice to make (2+ cards after it answers / now).
        if (HideMargin > 0 && v.OpponentCardCount >= 2)
        {
            var known = v.Declarations[me].SelectMany(c => FromInfo(c).Cards).ToHashSet();
            if (!known.Contains(candidates[best]))
            {
                var floor = Top() - HideMargin * ms;
                var alt = -1;
                for (var i = 0; i < candidates.Count; i++)
                    if (known.Contains(candidates[i]) && total[i] / div >= floor && (alt < 0 || total[i] > total[alt])) alt = i;
                if (alt >= 0) best = alt;
            }
        }
        string? trumpRule = null;
        int BestWhere(Func<Card, bool> ok)
        {
            var alt = -1;
            for (var i = 0; i < candidates.Count; i++)
                if (ok(candidates[i]) && (alt < 0 || total[i] > total[alt])) alt = i;
            return alt;
        }
        bool Within(int alt, double margin) => margin > 0 && alt >= 0 && total[alt] / div >= Top() - margin * ms;
        var leading = v.CurrentTrick.Count == 0;
        if (!exact && trump is { } tr && leading && myHand.Count > 1)
        {
            var jack = new Card(Rank.Jack, tr);
            var jackOut = k.Map.PlaceOf(jack) is CardPlaces.Opponent or CardPlaces.Unknown;
            bool Risky(Card c) => jackOut && c.Suit == tr && c.Rank is Rank.Nine or Rank.Ace;
            var oppMayHaveTrumps = Deck.Ranks.Any(r => k.Map.PlaceOf(new Card(r, tr)) is CardPlaces.Opponent or CardPlaces.Unknown);
            // 1. No risky 9 / ace of trump while the jack may be with the opponent and another trump can be led.
            if (Risky(candidates[best]) && myHand.Any(c => c.Suit == tr && !Risky(c)))
            {
                var alt = BestWhere(c => !Risky(c));
                if (Within(alt, SafeTrumpMargin)) (best, trumpRule) = (alt, "safe");
            }
            // 2. My contract: pull the opponent's trumps out with a safe trump while it costs little.
            if (contractor == me && oppMayHaveTrumps && candidates[best].Suit != tr)
            {
                var alt = BestWhere(c => c.Suit == tr && !Risky(c));
                if (Within(alt, DrawTrumpMargin)) (best, trumpRule) = (alt, "draw");
            }
        }
        // The opponent has no trump at all: the card map places none of them in its hand (it did not follow a trump lead,
        // did not trump a suit it lacked, or every unseen trump is certainly in the stock).
        var oppVoidInTrump = VoidTrumpControl && trump is { } vt
            && !Deck.Ranks.Any(r => k.Map.PlaceOf(new Card(r, vt)) is CardPlaces.Opponent or CardPlaces.Unknown);
        if (!exact && TrumpControl(v, myHand, trump, oppVoidInTrump) is { } myTrumps && myHand.Count > 1 && candidates[best].Suit == trump)
        {
            var margin = myTrumps == 1 ? KeepLastTrumpMargin : SpareTrumpMargin;
            var alt = -1;
            for (var i = 0; i < candidates.Count; i++)
                if (candidates[i].Suit != trump && (alt < 0 || total[i] > total[alt])) alt = i;
            if (Within(alt, margin))
            {
                best = alt;
                trumpRule = myTrumps == 1 ? "last" : "spare";
            }
        }
        if (!explain) return new(Id(candidates[best]));
        var options = candidates.Select((c, i) => new ExplainOption(Id(c), total[i] / div, i == best))
            .OrderByDescending(o => o.Value).ToList();
        var weighted = MatchAware && MatchOdds.Supports(v.Rules) ? PointsWeight(v, me, v.Rules.RotateDealer ? v.Dealer != me : v.Dealer == me, v.Rules.TargetScore) : 1.0;
        return new(Id(candidates[best]), new Explanation(ExplanationKinds.Play, infoValues is null ? deals : 0, options, Facts: FactsOf(k, trump),
            PointsWeight: weighted, TieMargin: tied > 1 && best != arithmeticBest && best == tieChoice ? TieMargin : null,
            Cards: k.Map.ForReview(oppChance.ToDictionary(x => x.Key, x => x.Value / div)), Rejected: rejected, TrumpRule: trumpRule,
            Worlds: infoValues is null ? null : worlds));
    }

    /// <summary>
    /// The number of trumps in my hand when every trump of the deck is mine or already played (my trumps + played
    /// trumps = 6: the opponent and the stock have none) or the opponent is known to be void in trumps; null otherwise, in "бой" and without trumps in my hand.
    /// </summary>
    public static int? TrumpControl(PlayerView v, IReadOnlyCollection<Card> myHand, Suit? trump, bool opponentVoid = false)
    {
        if (trump is not { } t) return null;
        var mine = myHand.Count(c => c.Suit == t);
        if (mine == 0) return null;
        if (opponentVoid) return mine; // the opponent has no trump and the rest is in the dead stock
        var played = v.Tricks.SelectMany(x => x.Cards).Concat(v.CurrentTrick).Count(code => Card.Parse(code).Suit == t);
        return mine + played == Deck.Ranks.Count ? mine : null;
    }

    /// <summary>The card map of a play-phase view for the review (null while bidding: nothing is known yet).</summary>
    private IReadOnlyList<ExplainCard>? MapForReview(PlayerView v) =>
        v.Phase == nameof(MatchPhase.Playing) ? Infer(v, BeloteInference, RunInference, DeclarationInference, KindInference).Map.ForReview() : null;

    /// <summary>What the bot knew for sure about the opponent's hand (public information only).</summary>
    private static List<ExplainFact> FactsOf(Knowledge k, Suit? trump)
    {
        var facts = new List<ExplainFact>();
        foreach (var s in Deck.Suits)
            if (k.Void[(int)s]) facts.Add(new ExplainFact("void", Card.SuitCode(s)));
        if (k.NoTrumps) facts.Add(new ExplainFact("no-trumps"));
        else if (k.TrumpCeiling != int.MaxValue) facts.Add(new ExplainFact("no-higher-trump"));
        foreach (var c in k.KnownOpp) facts.Add(new ExplainFact("holds", c.Code));
        foreach (var c in k.NotHeld)
            facts.Add(new ExplainFact(k.NotHeldWhy.GetValueOrDefault(c) switch
            {
                "run-end" => "not-holds-run",
                "no-run" => "not-holds-silent-run",
                "no-fourth" => "not-holds-silent-four",
                _ => "not-holds",
            }, c.Code));
        if (k.HardlyTrumps is not null && !k.NoTrumps) facts.Add(new ExplainFact("hardly-trumps"));
        return facts;
    }

    /// <summary>
    /// Every opponent hand consistent with the hard evidence, weighted like the samples (bidding, declarations, play),
    /// searched together by <see cref="InfoSetSearch"/>. Null when there are too many hands (or none): sample instead.
    /// </summary>
    private (double[]? Values, int Worlds) EndgameByInfoSets(PlayerView v, Knowledge k, List<Card> myHand, Card? led, List<Card> candidates, Card? upcard,
        bool oppHadChance)
    {
        var me = v.Seat;
        var opp = 1 - me;
        var trump = Trump(v);
        if (PossibleHands(v, k, InfoSetMaxWorlds) is not { } hands) return (null, 0);
        var worlds = new List<IReadOnlyList<Card>>();
        var weights = new List<double>();
        var combos = new List<int[]>();
        var belotes = new List<int[]>();
        var bidWeight = BidWeight(v, upcard);
        foreach (var hand in hands)
        {
            var w = WorldWeight(v, k, hand, bidWeight, oppHadChance);
            if (w <= 0) continue;
            worlds.Add(hand);
            weights.Add(w);
            combos.Add(CombosNow(v, hand, myHand));
            belotes.Add(BeloteNow(v, myHand, hand));
        }
        if (worlds.Count == 0) return (null, 0);

        var contractor = v.Contractor!.Value;
        double Leaf(int world, int myPoints, int oppPoints, int myTricks, int oppTricks)
        {
            var cards = new int[2];
            cards[me] = v.CardPointsTaken[me] + myPoints;
            cards[opp] = v.CardPointsTaken[opp] + oppPoints;
            var tricks = new int[2];
            tricks[me] = v.TricksWon[me] + myTricks;
            tricks[opp] = v.TricksWon[opp] + oppTricks;
            return Utility(v, me, cards, tricks, combos[world], belotes[world], contractor);
        }
        var values = _infoSet.Evaluate(myHand, worlds, weights, led, candidates, trump, v.Rules, Leaf);
        return ([.. values], worlds.Count);
    }

    /// <summary>Every opponent hand that agrees with the card map, or null when there are none or more than <paramref name="max"/>.</summary>
    private static List<List<Card>>? PossibleHands(PlayerView v, Knowledge k, int max)
    {
        var known = k.Map.Cards(CardPlaces.Opponent);
        var need = v.OpponentCardCount - known.Count;
        var pool = k.Map.Cards(CardPlaces.Unknown);
        if (need < 0 || pool.Count < need || Binomial(pool.Count, need) > max) return null;
        var hands = new List<List<Card>>();
        var pick = new List<Card>(need);
        void Go(int from)
        {
            if (pick.Count == need)
            {
                hands.Add([.. known, .. pick]);
                return;
            }
            for (var i = from; i <= pool.Count - (need - pick.Count); i++)
            {
                pick.Add(pool[i]);
                Go(i + 1);
                pick.RemoveAt(pick.Count - 1);
            }
        }
        Go(0);
        return hands;
    }

    /// <summary>How plausible one possible opponent hand is: its bidding, declarations and past plays (what the sampler does by weights and redraws).</summary>
    private double WorldWeight(PlayerView v, Knowledge k, IReadOnlyList<Card> hand, Func<IReadOnlyList<Card>, double> bidWeight, bool oppHadChance)
    {
        var original = hand.Concat(k.OppPlayed).ToList();
        var w = bidWeight(original);
        if (oppHadChance) w *= Math.Pow(DeclarationTrust, DeclarationMismatch(v, 1 - v.Seat, original));
        if (PlayInference) w *= PlayLikelihood(v, hand, Trump(v), DiscardTemperature, NineInference);
        if (k.HardlyTrumps is { } hardly && hand.Any(c => c.Suit == hardly)) w *= NineTrust;
        return w;
    }

    private static double Binomial(int n, int k)
    {
        double r = 1;
        for (var i = 1; i <= k; i++) r = r * (n - k + i) / i;
        return r;
    }

    // ------------------------------------------------------------------ bidding

    /// <summary>Who plays which contract: trump suit (null = "бой") and whether the contractor takes the offered card.</summary>
    private readonly record struct Contract(int Contractor, Suit? Trump, bool TakeUpcard);

    /// <summary>
    /// Every option, and "pass", is valued over the same sampled deals (weighted by the opponent's bidding so far), each
    /// solved exactly. "Pass" is worth what follows it: the opponent may take the card (round 1) or name a trump
    /// (round 2) by the opponent model; if it passes too, I choose later in round 2 — knowing then only what I know now
    /// plus its pass, so that choice is the best option on average over the deals where it passed.
    /// </summary>
    private BotDecision Bid(PlayerView v, bool explain)
    {
        var options = v.LegalActions.Where(a => a.Type is ActionTypes.Take or ActionTypes.Choose).ToList();
        var pass = v.LegalActions.FirstOrDefault(a => a.Type == ActionTypes.Pass);
        if (options.Count == 0) return new(pass!.Id, explain ? new Explanation(ExplanationKinds.Forced) : null);

        var rules = v.Rules;
        var me = v.Seat;
        var opp = 1 - me;
        var upcard = Card.Parse(v.Upcard!);
        var my6 = v.Hand.Select(Card.Parse).ToList();
        var unseen = Deck.Standard24.Where(c => !my6.Contains(c) && c != upcard).ToList();
        var round1 = v.LegalActions.Any(a => a.Type == ActionTypes.Take);
        var iAmElder = v.Elder == me;
        var modelPass = ModelPass && pass is not null;

        var now = options.Select(o => new Contract(me, o.Type == ActionTypes.Take ? upcard.Suit : GreedyBot.ParseTrump(o.Suit),
            o.Type == ActionTypes.Take || o.TakeUpcard == true)).ToList();
        // What I could name in round 2 after passing now.
        var later = modelPass && round1 ? SecondRoundContracts(me, upcard.Suit, rules) : [];

        var total = new double[now.Count];
        var myCombos = new double[now.Count];
        var oppCombos = new double[now.Count];
        var laterTotal = new double[later.Count];
        double passNow = 0, laterPass = 0, laterWeight = 0, weightSum = 0;
        BidSums SampleBid(Worker wk, int from, int count)
        {
            var r = new BidSums(now.Count, later.Count);
            var deck = unseen.ToList(); // shuffled in place: every part has its own copy
            for (var s = 0; s < count; s++)
            {
                for (var i = deck.Count - 1; i > 0; i--)
                {
                    var j = (int)wk.Rng.NextBelow((ulong)(i + 1));
                    (deck[i], deck[j]) = (deck[j], deck[i]);
                }
                var opp6 = deck.Take(rules.InitialHandSize).ToList();
                var stock = deck.Skip(rules.InitialHandSize).ToList();
                var w = BiddingLikelihood(v, opp6, upcard, 1.0);
                r.Weight += w;
                double Value(Contract c) => ContractValue(wk, v, my6, opp6, upcard, stock, c);

                for (var i = 0; i < now.Count; i++)
                {
                    r.Total[i] += w * Value(now[i]);
                    r.MyCombos[i] += w * wk.LastCombos[me]; // combination points that count in this imagined deal
                    r.OppCombos[i] += w * wk.LastCombos[opp];
                }
                if (!modelPass) continue;

                if (round1 && iAmElder)
                {
                    // The dealer takes the card (must take a jack), or passes and round 2 starts with me.
                    var p = upcard.Rank == Rank.Jack ? 1.0
                        : HumanOpponent ? Sigmoid(2.0 * (HumanBid.Strength([.. opp6, upcard], upcard.Suit) - (HumanBid.TakeThreshold - 0.5)))
                        : Sigmoid(Strength([.. opp6, upcard], upcard.Suit) - OpponentTakeThreshold);
                    r.PassNow += w * p * Value(new Contract(opp, upcard.Suit, true));
                    r.LaterWeight += w * (1 - p);
                    for (var j = 0; j < later.Count; j++) r.Later[j] += w * (1 - p) * Value(later[j]);
                    r.LaterPass += w * (1 - p) * OpponentChoiceValue(wk, v, my6, opp6, upcard, stock); // I pass again, it must choose
                }
                else if (round1)
                {
                    // I am the dealer, the elder passed: in round 2 it names a trump or passes, then I must choose.
                    var p = HumanOpponent
                        ? Sigmoid(2.0 * ((HumanBid.BestChoice(opp6, upcard, rules.AllowNoTrump)?.Strength ?? 0) - (HumanBid.ChooseThreshold - 0.5)))
                        : Sigmoid(BestChoice(opp6, upcard.Suit, rules).Strength - OpponentChooseThreshold);
                    r.PassNow += w * p * OpponentChoiceValue(wk, v, my6, opp6, upcard, stock);
                    r.LaterWeight += w * (1 - p);
                    for (var j = 0; j < later.Count; j++) r.Later[j] += w * (1 - p) * Value(later[j]);
                }
                else
                {
                    // Round 2, I am the elder: the dealer must choose.
                    r.PassNow += w * OpponentChoiceValue(wk, v, my6, opp6, upcard, stock);
                }
            }
            return r;
        }
        foreach (var part in Fan(bidSamples, SampleBid))
        {
            for (var i = 0; i < now.Count; i++)
            {
                total[i] += part.Total[i];
                myCombos[i] += part.MyCombos[i];
                oppCombos[i] += part.OppCombos[i];
            }
            for (var j = 0; j < later.Count; j++) laterTotal[j] += part.Later[j];
            passNow += part.PassNow;
            laterPass += part.LaterPass;
            laterWeight += part.LaterWeight;
            weightSum += part.Weight;
        }
        if (weightSum <= 0) weightSum = 1;

        var ms = MarginScale(v);
        var ntMargin = NoTrumpFollowerMargin * ms;
        var passValue = Worth(v, me, [0, 0]); // old model: passing changes nothing (0 units)
        if (modelPass)
        {
            // My own round-2 "бой" after this pass gets the same follower margin as one named now (the dealer never leads).
            for (var j = 0; j < later.Count; j++)
                if (later[j].Trump is null && !iAmElder) laterTotal[j] -= ntMargin * laterWeight;
            var laterBest = later.Count == 0 ? 0 : laterTotal.Max();
            if (round1 && iAmElder) laterBest = Math.Max(laterBest, laterPass);
            passValue = (passNow + laterBest) / weightSum;
        }

        var bestId = pass?.Id;
        var bestValue = pass is null ? double.NegativeInfinity : passValue + BidMargin * ms;
        for (var i = 0; i < now.Count; i++)
        {
            var value = total[i] / weightSum;
            if (now[i].Trump is null && !iAmElder) value -= ntMargin;
            if (value > bestValue)
            {
                bestValue = value;
                bestId = options[i].Id;
            }
        }
        var chosen = bestId ?? options[0].Id;
        if (!explain) return new(chosen);
        var shown = options.Select((o, i) => new ExplainOption(o.Id, total[i] / weightSum, o.Id == chosen,
            myCombos[i] / weightSum, oppCombos[i] / weightSum)).ToList();
        if (pass is not null) shown.Add(new ExplainOption(pass.Id, passValue, pass.Id == chosen));
        return new(chosen, new Explanation(ExplanationKinds.Bid, bidSamples, shown.OrderByDescending(o => o.Value).ToList(),
            passValue, pass is null ? null : BidMargin * ms));
    }

    private static List<Contract> SecondRoundContracts(int contractor, Suit upcardSuit, RuleSet rules)
    {
        var list = new List<Contract>();
        foreach (var suit in Deck.Suits.Where(s => s != upcardSuit))
        {
            list.Add(new Contract(contractor, suit, true));
            list.Add(new Contract(contractor, suit, false));
        }
        if (rules.AllowNoTrump)
        {
            list.Add(new Contract(contractor, null, true));
            list.Add(new Contract(contractor, null, false));
        }
        return list;
    }

    /// <summary>Opponent model for round 2: the suit (or "бой", null) that looks strongest in a 6-card hand.</summary>
    private static (Suit? Trump, double Strength) BestChoice(IReadOnlyList<Card> hand, Suit upcardSuit, RuleSet rules)
    {
        IEnumerable<Suit?> choices = Deck.Suits.Where(s => s != upcardSuit).Select(s => (Suit?)s);
        if (rules.AllowNoTrump) choices = choices.Append(null);
        Suit? best = null;
        var bestStrength = double.NegativeInfinity;
        foreach (var c in choices)
        {
            var str = Strength(hand, c);
            if (str > bestStrength)
            {
                bestStrength = str;
                best = c;
            }
        }
        return (best, bestStrength);
    }

    /// <summary>My value when the opponent names its strongest-looking trump, with or without the card, whichever suits it.</summary>
    private double OpponentChoiceValue(Worker wk, PlayerView v, List<Card> my6, List<Card> opp6, Card upcard, List<Card> stock)
    {
        var opp = 1 - v.Seat;
        var trump = HumanOpponent
            ? HumanBid.BestChoice(opp6, upcard, v.Rules.AllowNoTrump)?.Trump
            : BestChoice(opp6, upcard.Suit, v.Rules).Trump;
        return Math.Min(
            ContractValue(wk, v, my6, opp6, upcard, stock, new Contract(opp, trump, true)),
            ContractValue(wk, v, my6, opp6, upcard, stock, new Contract(opp, trump, false)));
    }

    /// <summary>What one part of the sampled bidding deals adds up to.</summary>
    private sealed class BidSums(int now, int later)
    {
        public readonly double[] Total = new double[now], MyCombos = new double[now], OppCombos = new double[now], Later = new double[later];
        public double PassNow, LaterPass, LaterWeight, Weight;
    }

    /// <summary>My result-unit advantage (me − opponent) for a contract in one fully known deal, solved exactly.</summary>
    private double ContractValue(Worker wk, PlayerView v, List<Card> my6, List<Card> opp6, Card upcard, List<Card> stock, Contract contract)
    {
        var rules = v.Rules;
        var me = v.Seat;
        var opp = 1 - me;
        var (contractor, trump, takeUpcard) = contract;

        var hands = new List<Card>[2];
        hands[me] = [.. my6];
        hands[opp] = [.. opp6];
        if (takeUpcard) hands[contractor].Add(upcard);
        var extra = new int[2];
        extra[contractor] = takeUpcard ? rules.TakerExtraCards : rules.ChooserWithoutUpcardExtraCards;
        extra[1 - contractor] = rules.OtherExtraCards;
        var next = 0;
        foreach (var seat in new[] { v.Elder, v.Dealer }) // the engine deals the extra cards elder first
            for (var x = 0; x < extra[seat]; x++)
                hands[seat].Add(stock[next++]);

        IReadOnlyList<Combination>[] decl =
        [
            Combinations.Best(hands[0], rules, trump is null, trump),
            Combinations.Best(hands[1], rules, trump is null, trump),
        ];
        var combos = new int[2];
        if (Combinations.Winner(decl, v.Elder, trump) is { } winner) combos[winner] = decl[winner].Sum(c => c.Value);
        wk.LastCombos = combos;
        var belote = new int[2];
        if (trump is { } t)
            for (var seat = 0; seat < 2; seat++)
                if (hands[seat].Contains(new Card(Rank.King, t)) && hands[seat].Contains(new Card(Rank.Queen, t)))
                    belote[seat] = rules.BeloteValue;

        wk.Dd.Setup(hands[me], hands[opp], trump, rules);
        var inPlay = wk.Dd.PointsInPlay();
        var outcome = wk.Dd.SolveOutcome(wk.Dd.Mine, wk.Dd.Theirs, v.Elder == me);
        var mine = DoubleDummySolver.PointsOf(outcome);
        var cards = new int[2];
        cards[me] = mine;
        cards[opp] = inPlay - mine;
        var tricks = new int[2];
        tricks[me] = DoubleDummySolver.TricksOf(outcome);
        tricks[opp] = hands[me].Count - tricks[me];

        var (score, _) = BeloteGame.ComputeScore(cards, tricks, combos, belote, contractor, rules);
        return Worth(v, me, score);
    }
}
