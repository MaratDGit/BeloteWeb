using Belote.Agent;

namespace Belote.Engine.Tests;

/// <summary>The desktop agent's recognition of the card site from Chrome's tab list (SiteDetect.cs is linked in).</summary>
public class AgentSiteDetectTests
{
    private static string Tabs(params (string type, string url)[] t) =>
        "[" + string.Join(",", t.Select(x => $"{{\"type\":\"{x.type}\",\"url\":\"{x.url}\"}}")) + "]";

    [Fact]
    public void Nothing_known_is_open()
    {
        Assert.Null(SiteDetect.Detect(Tabs(("page", "chrome://newtab/"), ("page", "https://www.google.com/"))));
        Assert.Null(SiteDetect.Detect("[]"));
        Assert.Null(SiteDetect.Detect("not json"));
    }

    [Fact]
    public void The_site_without_the_game()
    {
        var s = SiteDetect.Detect(Tabs(("page", "https://playin.totogaming.am/hy/lobby/skillgames/main")));
        Assert.Equal(new SiteStatus("Totogaming", false), s);
    }

    [Fact]
    public void The_blot_game_frame_means_the_game_is_open()
    {
        var s = SiteDetect.Detect(Tabs(
            ("page", "https://playin.totogaming.am/play/real/sgblotclassic_desktop-skillgames"),
            ("iframe", "https://sg-game-hallv1-client.skillgames-p2p.bet/?PartnerId=X&token=SECRET&gameKindId=15&lang=hy"),
            ("service_worker", "https://playin.totogaming.am/sw.js")));
        Assert.Equal(new SiteStatus("Totogaming", true), s);
        Assert.DoesNotContain("SECRET", s!.Text);
    }

    [Fact]
    public void A_lookalike_host_is_not_the_site()
    {
        Assert.Null(SiteDetect.Detect(Tabs(("page", "https://totogaming.am.evil.example/"), ("page", "https://nottotogaming.am/"))));
    }

    [Fact]
    public void The_game_hall_path_of_blot_counts_too()
    {
        var s = SiteDetect.Detect(Tabs(("iframe", "https://sg-game-hallv1-client.skillgames-p2p.bet/game-hall/game/15")));
        Assert.Equal(new SiteStatus("Totogaming", true), s);
    }
}
