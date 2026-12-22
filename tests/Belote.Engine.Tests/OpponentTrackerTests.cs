using Belote.Live;

namespace Belote.Engine.Tests;

public class OpponentTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private const string Me = "100000001/1", X = "100000002/1", Y = "100000003/1", Z = "100000004/1";

    private static string Id(string shown) => shown.Replace("/1", "");
    private static HallRow Row(string status, string p1, string p2) => new(status, "", "", "101", p1, "-", p2, [], "100");
    private static HallTable Hall(HallPopup? popup, params HallRow[] rows) => new(rows.Length, [], rows, popup is null ? [] : [popup]);
    private static HallPopup Offer(params string[] ids) => new("", 2, ids, "");
    private static DateTimeOffset At(double s) => T0.AddSeconds(s);

    /// <summary>A tracker that has seen two offers, so it knows the person's own ID.</summary>
    private static OpponentTracker Knowing()
    {
        var t = new OpponentTracker();
        t.Hall(Hall(Offer(Y), Row("3", Me, Y)), At(-2000));
        t.Hall(Hall(Offer(Z), Row("3", Me, Z)), At(-1000));
        return t;
    }

    [Fact]
    public void ThePlayerWhoJoinedIsTheOpponent()
    {
        var t = new OpponentTracker();
        t.Hall(Hall(Offer(X), Row("3", Me, X), Row("4", Y, Z)), At(0));
        Assert.Equal(new FoundOpponent(Id(X), "offer") { Stake = 100 }, t.GameStarted("1", At(10)));
        Assert.Null(t.GameStarted("2", At(60))); // one offer = one game
    }

    [Fact]
    public void TheLastOneWhoJoinedCounts()
    {
        var t = new OpponentTracker();
        t.Hall(Hall(Offer(Y)), At(0));
        t.Hall(Hall(Offer(X)), At(20));
        Assert.Equal(Id(X), t.GameStarted("1", At(25))!.Id);
    }

    [Fact]
    public void AnOldOfferOrAMessageIsNoOpponent()
    {
        var t = new OpponentTracker();
        t.Hall(Hall(Offer(X)), At(0));
        Assert.Null(t.GameStarted("1", At(200)));
        t.Hall(Hall(new HallPopup("jackpot", 1, [Y], "")), At(300));
        t.Hall(Hall(Offer(Y, Z)), At(301));
        Assert.Null(t.GameStarted("2", At(305)));
    }

    [Fact]
    public void OneOfferSeenManyTimesIsOneVoteForTheOwnId()
    {
        var t = new OpponentTracker();
        for (var i = 0; i < 20; i++) t.Hall(Hall(Offer(X), Row("3", Me, X)), At(i));
        Assert.Null(t.Me);
        Assert.Equal("100000001", Knowing().Me);
    }

    [Fact]
    public void TheTableThePersonJoinedIsRememberedBeforeTheGame()
    {
        var t = new OpponentTracker { OwnId = "100000001" };
        t.Hall(Hall(null, Row("3", X, Me), Row("4", Y, Z)), At(0));
        Assert.Equal(Id(X), t.GameStarted("1", At(5))!.Id); // the hall is gone from here on
        t.Hall(Hall(null, Row("3", Y, Me)), At(600));
        Assert.Equal(Id(Y), t.GameStarted("2", At(605))!.Id);
    }

    [Fact]
    public void TheRowOfTheGameGoingOnIsNotTheNextOpponent()
    {
        var t = new OpponentTracker { OwnId = Me };
        t.Hall(Hall(null, Row("3", X, Me)), At(0));
        t.GameStarted("1", At(5));
        t.Hall(Hall(null, Row("4", X, Me)), At(20));
        Assert.Null(t.GameStarted("2", At(30)));
    }

    [Fact]
    public void WhenTheHallStaysTheRowNamesTheOwner()
    {
        var t = Knowing();
        Assert.Null(t.GameStarted("1", At(0)));
        Assert.Null(t.Hall(Hall(null, Row("4", X, Me)), At(3))); // may still be the previous game's row
        Assert.Equal(("1", new FoundOpponent(Id(X), "table") { Stake = 100 }), t.Hall(Hall(null, Row("4", X, Me), Row("4", Y, Z)), At(9)));
        Assert.Null(t.Hall(Hall(null, Row("4", X, Me)), At(10))); // told once
    }

    [Fact]
    public void TheRowCorrectsARefusedOffer()
    {
        var t = Knowing();
        t.Hall(Hall(Offer(X), Row("3", Me, X)), At(0));
        Assert.Equal(Id(X), t.GameStarted("1", At(30))!.Id);
        Assert.Equal(Id(Y), t.Hall(Hall(null, Row("4", Y, Me)), At(40))!.Value.Opponent.Id);
    }

    [Fact]
    public void SeveralOwnTablesAreNotGuessed()
    {
        var t = Knowing();
        t.GameStarted("1", At(0));
        Assert.Null(t.Hall(Hall(null, Row("4", X, Me), Row("4", Me, Y)), At(20)));
    }

    [Fact]
    public void HistoryNamesTheOpponentsOfRecordedGames()
    {
        var hall = new HallTable(null, null, null, [], [new("49000001", "100000001/1", "1,000", "1,920", "x4/7680"), new("49000002", "100000002/1"), new("49000003", "100000003/1"), new("../x", "100000004/1"), new("49000005", "-")]);
        var found = OpponentTracker.FromHistory(hall, g => g != "49000003", g => g == "49000002" ? new FoundOpponent("100000002", "offer") { Stake = 500 } : null);
        Assert.Equal([("49000001", new FoundOpponent("100000001", "history") { Stake = 1000, Win = 1920, Spin = 7680 })], found);

        var lost = OpponentTracker.FromHistory(new HallTable(null, null, null, [], [new("49000002", "100000002/1", "1,000", "-", "-")]), _ => true,
            _ => new FoundOpponent("100000002", "offer") { Stake = 500 });
        Assert.Equal([("49000002", new FoundOpponent("100000002", "history") { Stake = 1000, Win = 0 })], lost);
    }

    [Fact]
    public void TheStakeIsReadFromTheOffer()
    {
        const string text = "Խաղի առաջարկ | Մրցակցի ID | : | 100000002/1 | Հնարավոր հաղթանակ | : | 2880 | Դրույք | : | 1500 | Մաքս. դրույք | : | 3000";
        var t = new OpponentTracker();
        t.Hall(new HallTable(null, null, null, [new HallPopup("", 3, [X], text)]), At(0));
        t.Hall(new HallTable(null, null, null, [new HallPopup("", 3, [X], "")]), At(1)); // read again without its text: the stake stays
        Assert.Equal(1500, t.GameStarted("1", At(10))!.Stake);
        Assert.Equal(1000, OpponentTracker.StakeIn("Խաղի առաջարկ Բլոտ | Օգտատեր: 100000002/1 | Դրույք: 1,000"));
        Assert.Null(OpponentTracker.StakeIn("Մաքս. դրույք | : | 3000"));
        Assert.Equal(300, OpponentTracker.Money("300/ 600"));
    }
}
