using System.Collections.Immutable;
using Belote.Engine;
using static Belote.Engine.Tests.T;

namespace Belote.Engine.Tests;

/// <summary>
/// Showing declarations (user's rule, 2026-12-11): the senior declarer shows in the second trick; if it does, the junior
/// may not show; if it does not show before its second-trick card, the junior may — right away when it answers the senior
/// in the second trick, else in the third trick before its card.
/// </summary>
public class ShowTests
{
    // Hearts are trump. Elder: tierce 9-10-J of spades (junior). Dealer: tierce 10-J-Q of clubs (senior).
    private const string ElderCards = "9S 10S JS AD KD 9D 9H 10H AC";
    private const string DealerCards = "10C JC QC KS QS 10D JD QH KH";

    /// <summary>
    /// The position before the second trick: both declared their tierce, the first trick was
    /// <paramref name="elderCard"/> (led by the elder) and <paramref name="dealerCard"/>.
    /// </summary>
    private static MatchState AfterFirstTrick(string elderCards, string dealerCards, string elderCard, string dealerCard,
        Suit? trump = Suit.Hearts, bool declareElder = true, bool declareDealer = true)
    {
        var m = MatchWhere(x => x.Hand.Upcard.Rank != Rank.Jack);
        m = BeloteGame.Apply(m, m.Hand.Elder, "take");
        var elder = m.Hand.Elder;
        var dealer = 1 - elder;
        var noTrump = trump is null;
        var rules = m.Rules;
        IEnumerable<Combination> Tierce(string cards) => Combinations.Find(Cs(cards), rules, noTrump);

        var hands = new ImmutableArray<Card>[2];
        hands[elder] = [.. Cs(elderCards).Where(c => c != Card.Parse(elderCard))];
        hands[dealer] = [.. Cs(dealerCards).Where(c => c != Card.Parse(dealerCard))];
        var declared = new ImmutableArray<Combination>[2];
        declared[elder] = declareElder ? [.. Tierce(elderCards)] : [];
        declared[dealer] = declareDealer ? [.. Tierce(dealerCards)] : [];

        var first = ImmutableArray.Create(Card.Parse(elderCard), Card.Parse(dealerCard));
        var winner = (elder + CardValues.TrickWinner(first, trump)) % 2;
        var points = first.Sum(c => CardValues.Points(c, trump, rules));
        return m with
        {
            Hand = m.Hand with
            {
                Trump = trump,
                NoTrump = noTrump,
                Contractor = elder,
                Hands = [hands[0], hands[1]],
                Declared = [declared[0], declared[1]],
                Shown = [false, false],
                Tricks = [new Trick(elder, first, winner, points)],
                CurrentTrick = [],
                Leader = winner,
                BeloteSeat = null,
            },
        };
    }

    private static bool CanShow(MatchState m, int seat) =>
        m.ToAct == seat && BeloteGame.LegalActions(m, seat).Any(a => a.Type == ActionTypes.Show);

    private static MatchState PlayFirstCard(MatchState m)
    {
        var seat = m.ToAct!.Value;
        return BeloteGame.Apply(m, seat, BeloteGame.LegalActions(m, seat).First(a => a.Type == ActionTypes.Play && a.Belote != true).Id);
    }

    [Fact]
    public void Senior_shows_then_junior_may_not()
    {
        var m = AfterFirstTrick(ElderCards, DealerCards, "9D", "10D"); // the dealer (senior) wins and leads trick 2
        var elder = m.Hand.Elder;
        var dealer = 1 - elder;
        Assert.Equal(dealer, m.ToAct);
        Assert.True(CanShow(m, dealer));

        m = BeloteGame.Apply(m, dealer, "show");
        m = PlayFirstCard(m);
        Assert.False(CanShow(m, elder)); // answering in trick 2: the senior has shown
        m = PlayFirstCard(m);
        Assert.True(m.Hand.DeclarationsResolved);
        Assert.Equal(dealer, m.Hand.DeclarationWinner);
        Assert.False(BeloteGame.ShowTrick(m.Hand, elder).HasValue);
    }

    [Fact]
    public void Senior_leads_without_showing_junior_shows_right_away()
    {
        var m = AfterFirstTrick(ElderCards, DealerCards, "9D", "10D");
        var elder = m.Hand.Elder;
        var dealer = 1 - elder;
        m = PlayFirstCard(m); // the senior plays its second-trick card without showing
        Assert.Equal(elder, m.ToAct);
        Assert.True(CanShow(m, elder));
        m = BeloteGame.Apply(m, elder, "show");
        m = PlayFirstCard(m);
        Assert.True(m.Hand.DeclarationsResolved);
        Assert.Equal(elder, m.Hand.DeclarationWinner);
        Assert.False(m.Hand.Shown[dealer]);
    }

    [Fact]
    public void Junior_leads_trick_two_and_shows_in_trick_three()
    {
        var m = AfterFirstTrick(ElderCards, DealerCards, "AD", "10D"); // the elder (junior) wins and leads trick 2
        var elder = m.Hand.Elder;
        var dealer = 1 - elder;
        Assert.Equal(elder, m.ToAct);
        Assert.False(CanShow(m, elder)); // the senior has not decided yet
        m = PlayFirstCard(m);
        Assert.True(CanShow(m, dealer));
        m = PlayFirstCard(m); // the senior answers without showing
        Assert.Equal(2, m.Hand.Tricks.Length);
        Assert.False(m.Hand.DeclarationsResolved); // the junior may still show in trick 3

        if (m.ToAct == dealer) m = PlayFirstCard(m); // the dealer leads trick 3: the elder shows before answering
        Assert.True(CanShow(m, elder));
        m = BeloteGame.Apply(m, elder, "show");
        m = PlayFirstCard(m);
        if (m.Hand.Tricks.Length < 3) m = PlayFirstCard(m);
        Assert.True(m.Hand.DeclarationsResolved);
        Assert.Equal(elder, m.Hand.DeclarationWinner);
    }

    [Fact]
    public void Junior_that_lets_trick_three_pass_scores_nothing()
    {
        var m = AfterFirstTrick(ElderCards, DealerCards, "AD", "10D");
        m = PlayFirstCard(m);
        m = PlayFirstCard(m);
        m = PlayFirstCard(m);
        m = PlayFirstCard(m); // trick 3 over, nobody showed
        Assert.Equal(3, m.Hand.Tricks.Length);
        Assert.True(m.Hand.DeclarationsResolved);
        Assert.Null(m.Hand.DeclarationWinner);
        Assert.False(CanShow(m, m.ToAct!.Value));
    }

    [Fact]
    public void Only_declarer_needs_no_show_and_counts_by_itself()
    {
        var m = AfterFirstTrick(ElderCards, DealerCards, "AD", "10D", declareDealer: false);
        var elder = m.Hand.Elder;
        Assert.False(CanShow(m, elder));
        m = PlayFirstCard(m);
        m = PlayFirstCard(m);
        Assert.True(m.Hand.DeclarationsResolved);
        Assert.Equal(elder, m.Hand.DeclarationWinner);
        Assert.False(CanShow(m, elder));
    }

    [Fact]
    public void Equal_combinations_trump_run_is_senior_else_the_player_on_move()
    {
        // Both hold a tierce up to the jack: spades (elder) and hearts (dealer).
        const string elder9 = "9S 10S JS AD KD 9D AC KC 9C";
        const string dealer9 = "9H 10H JH QS KS 10D JD KH 10C";
        var trumpHearts = AfterFirstTrick(elder9, dealer9, "AD", "10D", trump: Suit.Hearts);
        var e = trumpHearts.Hand.Elder;
        Assert.Equal(2, BeloteGame.ShowTrick(trumpHearts.Hand, e)); // the dealer's trump run is senior
        Assert.Equal(1, BeloteGame.ShowTrick(trumpHearts.Hand, 1 - e));

        var noTrump = AfterFirstTrick(elder9, dealer9, "AD", "10D", trump: null);
        Assert.Equal(1, BeloteGame.ShowTrick(noTrump.Hand, e)); // "бой": the player on move (the elder) is senior
        Assert.Equal(1, BeloteGame.ShowTrick(noTrump.Hand, 1 - e)); // the junior answers the elder's lead in trick 2
    }
}
