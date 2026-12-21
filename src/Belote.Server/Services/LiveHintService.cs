using Belote.Engine;
using Belote.Live;
using Belote.Server.Games;

namespace Belote.Server.Services;

/// <summary>
/// The strong bot's hint for the person's game on the other site, on the air (the desktop bot says it): the latest recognised
/// hand is rebuilt as an engine position seen by the person (<see cref="LivePosition"/>, seat 0 = the bottom player) and the
/// active bot version decides from that seat's <see cref="PlayerView"/> only, as in a game «с подсказками» on this site.
/// Worked out once per position, in the background; the agent asks again every second.
/// </summary>
public sealed class LiveHintService(BotVersionStore versions, ILogger<LiveHintService> log)
{
    public static readonly int Workers = Math.Clamp(Environment.ProcessorCount / 2, 1, 6);

    /// <summary>
    /// <see cref="Game"/>: the hand's key (a new hand = a new game for the desktop bot); <see cref="Hint"/>: null while the bot
    /// thinks, and <see cref="Pending"/> then ends when it is done (the agent's request waits for it).
    /// </summary>
    public sealed record LiveHint(string Game, HintView? Hint, LegalAction? Action, Task? Pending = null);

    private sealed class Entry
    {
        public string Key = "";
        public HintView? Hint;
        public LegalAction? Action;
        public Task? Work;
    }

    /// <summary>Per person: a priming run is going (1) and another table came meanwhile (2).</summary>
    private readonly Dictionary<string, int> _priming = [];

    /// <summary>
    /// Starts the hint as soon as a changed table arrives (<c>POST /api/agent/live</c>), not only when the agent asks: the bot is
    /// thinking while the agent's request is on its way. One run per person at a time; a table that comes meanwhile runs once more.
    /// </summary>
    public void Prime(string userId, Action work)
    {
        lock (_lock)
        {
            if (_priming.TryGetValue(userId, out var p) && p > 0)
            {
                _priming[userId] = 2;
                return;
            }
            _priming[userId] = 1;
        }
        _ = Task.Run(() =>
        {
            while (true)
            {
                try { work(); }
                catch (Exception ex) { log.LogError(ex, "Live hint priming failed"); }
                lock (_lock)
                {
                    if (_priming[userId] == 2) _priming[userId] = 1;
                    else
                    {
                        _priming[userId] = 0;
                        return;
                    }
                }
            }
        });
    }

    private readonly Dictionary<string, Entry> _users = [];
    private readonly Lock _lock = new();

    /// <summary>
    /// The rules of the person's games on the other site: the person's own default game settings on this site (settings →
    /// game: target, combinations, «бой»), so the strong bot plays by them in full (the other site's rules are not read).
    /// </summary>
    public static RuleSet RulesFor(Auth.UserGameSettings s) => RuleSet.Default with
    {
        TargetScore = s.TargetScore is 51 or 101 or 201 ? s.TargetScore : 51,
        CombinationsEnabled = s.CombinationsEnabled,
        FourOfAKindEnabled = s.FourOfAKindEnabled,
        HundredEnabled = s.HundredEnabled,
        AllowNoTrump = s.AllowNoTrump,
    };

    /// <summary>
    /// The hint for the person in the latest hand of <paramref name="game"/> (the recording on the air now), or null when the
    /// person is not to act there or the position cannot be rebuilt (<paramref name="why"/>).
    /// </summary>
    public LiveHint? For(string userId, string recording, LiveGame game, RuleSet rules, out string? why)
    {
        why = null;
        if (game.Guest || game.Hands.Count == 0)
        {
            why = "нет своей раздачи";
            return null;
        }
        var hand = game.Hands[^1];
        var r = LivePosition.Build(hand, rules);
        if (!r.PersonToAct)
        {
            why = r.Why ?? "ходит соперник";
            return null;
        }
        var view = PlayerView.For(r.State!, LivePosition.Bottom);
        var gameKey = $"live-{recording}-{hand.Number}";
        var key = $"{gameKey}|{rules.GetHashCode()}|{view.Version}|{string.Join(",", view.Hand)}|{string.Join(",", view.CurrentTrick)}|{view.Phase}";
        Entry entry;
        lock (_lock)
        {
            if (!_users.TryGetValue(userId, out entry!)) _users[userId] = entry = new Entry();
            if (entry.Key == key) return new LiveHint(gameKey, entry.Hint, entry.Action, entry.Hint is null ? entry.Work : null);
            entry.Key = key;
            entry.Hint = null;
            entry.Action = null;
        }
        var options = versions.Active;
        var work = Task.Run(() =>
        {
            try
            {
                var bot = Bots.Create("expert", GameManager.NewSeed(), options, Workers);
                var decision = bot.Decide(view);
                var declares = decision.ActionId.StartsWith(ActionTypes.Declare + ":", StringComparison.Ordinal)
                    ? Bots.BestDeclareSet(view).Select(a => a.Combination!).ToList()
                    : null;
                var hint = new HintView(LivePosition.Bottom, view.Version, decision.ActionId, decision.Explanation, declares is { Count: > 0 } ? declares : null);
                var action = view.LegalActions.FirstOrDefault(a => a.Id == decision.ActionId);
                lock (_lock)
                    if (entry.Key == key)
                    {
                        entry.Hint = hint;
                        entry.Action = action;
                    }
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Live hint failed for {Recording}", recording);
            }
        });
        lock (_lock)
            if (entry.Key == key) entry.Work = work;
        return new LiveHint(gameKey, null, null, work);
    }
}
