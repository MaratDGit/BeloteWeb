using System.Reflection;
using Belote.Engine;
using Xunit;

namespace Belote.Engine.Tests;

/// <summary>
/// Places where one setting met another (or a rule) without being accounted for (audit 2026-12-19): mandatory Belote,
/// match odds for other score settings, quiet declarations, every bot option reaching the bot.
/// </summary>
public class SettingsInteractionTests
{
    /// <summary>Plays greedy moves from seed 1 on until the player to act holds K+Q of trump with Belote not yet said.</summary>
    private static MatchState WhereHoldingBelote(RuleSet rules, Func<MatchState, bool>? extra = null)
    {
        var bot = new GreedyBot();
        for (ulong seed = 1; seed < 2000; seed++)
        {
            var m = BeloteGame.NewMatch(seed, rules);
            for (var step = 0; step < 60 && m.Phase != MatchPhase.MatchOver && m.Hand.Number == 1; step++)
            {
                var seat = m.ToAct!.Value;
                var h = m.Hand;
                if (m.Phase == MatchPhase.Playing && h.Trump is { } t && h.BeloteSeat is null
                    && h.Hands[seat].Contains(new Card(Rank.King, t)) && h.Hands[seat].Contains(new Card(Rank.Queen, t))
                    && BeloteGame.LegalCards(h.Hands[seat], h.CurrentTrick, t).Any(c => c.Suit == t && c.Rank is Rank.King or Rank.Queen)
                    && (extra?.Invoke(m) ?? true))
                    return m;
                var view = PlayerView.For(m, seat);
                view = view with { LegalActions = [.. view.LegalActions.Where(a => a.Type != ActionTypes.Concede)] };
                m = BeloteGame.Apply(m, seat, bot.ChooseAction(view));
            }
        }
        throw new InvalidOperationException("No position found.");
    }

    [Fact]
    public void Mandatory_belote_offers_only_the_announcing_play()
    {
        var m = WhereHoldingBelote(RuleSet.Default);
        var seat = m.ToAct!.Value;
        var t = m.Hand.Trump!.Value;
        var actions = BeloteGame.LegalActions(m, seat);
        foreach (var r in new[] { Rank.King, Rank.Queen })
        {
            var code = new Card(r, t).Code;
            var plays = actions.Where(a => a.Type == ActionTypes.Play && a.Card == code).ToList();
            if (plays.Count == 0) continue; // not a legal card right now
            Assert.All(plays, a => Assert.True(a.Belote));
        }
        // The older rule keeps the quiet variant.
        var quiet = m with { Rules = m.Rules with { BeloteMandatory = false } };
        Assert.Contains(BeloteGame.LegalActions(quiet, seat), a => a.Type == ActionTypes.Play && a.Card is { } c && Card.Parse(c).Suit == t && a.Belote != true
            && Card.Parse(c).Rank is Rank.King or Rank.Queen);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Conceding_announces_an_unsaid_belote_when_it_is_mandatory(bool mandatory)
    {
        var rules = RuleSet.Default with { BeloteMandatory = mandatory };
        var m = WhereHoldingBelote(rules, x => BeloteGame.LegalActions(x, x.ToAct!.Value).Any(a => a.Type == ActionTypes.Concede));
        var quitter = m.ToAct!.Value;
        var r = BeloteGame.Apply(m, quitter, ActionTypes.Concede).History[^1];
        Assert.Equal(mandatory ? rules.BeloteValue : 0, r.BelotePoints[quitter]);
        Assert.Equal(0, r.BelotePoints[1 - quitter]);
    }

    [Fact]
    public void Match_odds_only_for_tens_and_sane_targets()
    {
        Assert.True(MatchOdds.Supports(RuleSet.Default));
        Assert.True(MatchOdds.Supports(RuleSet.Default with { TargetScore = 201 }));
        Assert.False(MatchOdds.Supports(RuleSet.FullPoints));
        Assert.False(MatchOdds.Supports(RuleSet.Default with { TargetScore = 100_000 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => MatchOdds.WinChance(0, 0, true, 100_000));
    }

    [Fact]
    public void Match_aware_bot_plays_full_points_by_hand_units()
    {
        var m = BeloteGame.NewMatch(5, RuleSet.FullPoints);
        var bot = new ExpertBot(1, playSamples: 20, bidSamples: 10);
        for (var i = 0; i < 6 && m.Phase != MatchPhase.MatchOver; i++)
        {
            var seat = m.ToAct!.Value;
            m = BeloteGame.Apply(m, seat, bot.ChooseAction(PlayerView.For(m, seat)));
        }
    }

    [Fact]
    public void An_outranked_combination_may_be_kept_quiet()
    {
        var hand = T.Cs("10H JH QH 9C KD 10S 9D AD KC");
        Assert.Equal(1, ExpertBot.DeclarationMismatch(hand, [], RuleSet.Default, false));
        Assert.Equal(0, ExpertBot.DeclarationMismatch(hand, [], RuleSet.Default, false, quietAllowed: _ => true));
    }

    [Fact]
    public void Every_option_reaches_the_bot()
    {
        // A non-default value for every option, then the bot's property of the same name must carry it.
        var o = ExpertOptions.Default;
        foreach (var p in typeof(ExpertOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            object v;
            if (p.PropertyType == typeof(bool)) v = !(bool)p.GetValue(o)!;
            else if (p.PropertyType == typeof(int)) v = (int)p.GetValue(o)! + 3;
            else v = (double)p.GetValue(o)! + 0.25;
            var copy = o with { };
            p.SetValue(copy, v);
            o = copy;
        }
        var bot = o.ToBot(1);
        foreach (var p in typeof(ExpertOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.Name is nameof(ExpertOptions.PlaySamples) or nameof(ExpertOptions.BidSamples)) continue; // constructor arguments
            var bp = typeof(ExpertBot).GetProperty(p.Name);
            Assert.True(bp is not null, $"ExpertBot has no property {p.Name}");
            Assert.Equal(p.GetValue(o), bp!.GetValue(bot));
        }
        // The "human style" bot plays with the same expert.
        Assert.Equal(o.TieMargin, o.ToHumanBot(1).Expert.TieMargin);
    }

    [Fact]
    public void Exact_endgame_is_not_overridden_by_the_tie_or_hide_rule()
    {
        // Game R2L4HQ (2026-12-19), hand 2, trick 8: trump diamonds, the bot holds 9D AD, the person leads JC and holds JD.
        // 9D first keeps 3 points (the jack then takes the ace, not the nine); the exact endgame sees it, the tie rule
        // ("cheapest card") and the hide rule (AD was in the declared tierce) used to turn it into AD.
        const string actions = "take play:AD play:9D play:QD play:10D play:AH play:KH play:10H play:AC play:JD play:QC play:9H play:9C play:10S play:9S play:QS play:JS play:10C play:JC pass pass choose:D declare:tierce-D-A play:QS play:AS play:10S show play:KD+belote play:9C play:KC play:10H play:AH play:QC play:AC play:JH play:KH play:QD play:10D play:JC";
        var m = BeloteGame.NewMatch(unchecked((ulong)-2412595381123038117L), RuleSet.Default);
        foreach (var id in actions.Split(' ')) m = BeloteGame.Apply(m, m.ToAct!.Value, id);
        Assert.Equal(1, m.ToAct);
        var bot = new ExpertOptions { PlaySamples = 50, BidSamples = 20, TieMargin = 0.02, HideMargin = 0.3, InfoSetTricks = 3, InfoSetMaxWorlds = 1500 }.ToBot(7);
        Assert.Equal("play:9D", bot.ChooseAction(PlayerView.For(m, 1)));
    }
}
