using Belote.Engine;

namespace Belote.Live;

/// <summary>Take = round 1 «Վերցնում եմ»; TakeWithCard = «… տակի քարտով» (another suit, the offered card taken too); TakeWithoutCard = «… առանց տակի քարտի».</summary>
public enum BidKind { Pass, Take, TakeWithoutCard, TakeWithCard }

/// <summary>A bid seen in the notification bubble («Չեմ ուզում» pass, «Վերցնում եմ» take, «… առանց տակի քարտի» without the card).</summary>
public sealed record LiveBid(Side Side, BidKind Kind, string Text, DateTimeOffset Time);

/// <summary>Any other bubble: a declaration («Թերզ», «50», «100», «Չորս թուղթ»), «Բլոտ» / «Ռե բլոտ», a reply («Իմը ցածր է») …</summary>
public sealed record LiveCall(Side Side, string Text, DateTimeOffset Time);

/// <summary>
/// One trick. <see cref="Leader"/> and <see cref="Winner"/> follow from the elder and the side the page moved the trick to;
/// <see cref="OrderSure"/> is false when both cards appeared in one snapshot (the page was faster than the agent) and their
/// order was guessed (left to right).
/// </summary>
public sealed record LiveTrick(int Number, Side Leader, Card Lead, Card? Answer, Side? Winner, bool OrderSure);

/// <summary>
/// One hand as recognised. <see cref="Partial"/> = the recording started in the middle of it (deal and bidding not seen);
/// <see cref="Cut"/> = it ended before the hand did; <see cref="Conceded"/> = stopped early (cards thrown, surrender, time out).
/// <see cref="Trump"/>: the suit, or null for «бой» when <see cref="TrumpKnown"/>; how it was found in <see cref="TrumpHow"/>.
/// <see cref="Problems"/> (Russian, shown on the page): every place where the recognised hand breaks the rules (checked with the engine): empty = consistent.
/// </summary>
public sealed record LiveHand(
    int Number,
    bool Partial,
    Card? OpenCard,
    Side? Elder,
    IReadOnlyList<LiveBid> Bids,
    Side? Taker,
    bool TrumpKnown,
    Suit? Trump,
    string TrumpHow,
    IReadOnlyList<LiveCall> Calls,
    IReadOnlyList<Card>? BottomCards,
    IReadOnlyList<Card>? TopCards,
    IReadOnlyList<Card> TopShown,
    IReadOnlyList<LiveTrick> Tricks,
    bool Conceded,
    bool Cut,
    int? CardPointsBottom,
    int? CardPointsTop,
    (int Bottom, int Top)? ScoreBefore,
    (int Bottom, int Top)? ScoreAfter,
    DateTimeOffset Start,
    DateTimeOffset End,
    IReadOnlyList<string> Problems)
{
    /// <summary>The person's first 6 cards, seen while the trump was chosen (null: not seen, e.g. a guest or a partial hand).</summary>
    public IReadOnlyList<Card>? BottomDealt { get; init; }

    /// <summary>The drawing of the trump's sign the page showed after the take (null: none seen), and its suit when known (C / D / H / S / NT).</summary>
    public string? TrumpSign { get; init; }
    public string? TrumpSignSuit { get; init; }
}

/// <summary>A recording of the other site turned into hands. <see cref="Guest"/>: watched as a guest (both hands face-down).</summary>
public sealed record LiveGame(string? Game, bool Guest, int Frames, IReadOnlyList<LiveHand> Hands)
{
    /// <summary>The score the match goes to, as the game's info says (null: not seen).</summary>
    public int? Target { get; init; }

    /// <summary>What the winner gets, as the game's info says (null: not seen).</summary>
    public decimal? Prize { get; init; }

    /// <summary>The only side whose match clock shows 00:00 in the last frame.</summary>
    public Side? OutOfTime { get; init; }

    public int Consistent => Hands.Count(h => h.Problems.Count == 0);

    /// <summary>
    /// A complete game: the recording has the first hand from its deal (not <see cref="LiveHand.Partial"/>), starts with the match
    /// (score 0 : 0 on the air; in a history replay the bar shows the final score all the time, so the replay starts at hand 1 by
    /// itself) and its last hand was not cut off. A game joined in the middle (the usual case on the air) is not complete: its
    /// first hand lacks the deal and bidding and the hands before it are missing.
    /// </summary>
    public bool Complete => Hands.Count > 0 && !Hands[0].Partial && !Hands[^1].Cut
        && (Hands[0].ScoreBefore is (0, 0) || Hands.All(h => h.ScoreBefore is { } b && h.ScoreAfter is { } a && b == a));
}
