using System.Security.Cryptography;
using Belote.Engine;

namespace Belote.Server.Games;

public static class SeatKinds
{
    /// <summary>A person in the browser (WebSocket).</summary>
    public const string Human = "human";
    /// <summary>An external program / AI agent (HTTP or WebSocket, later MCP).</summary>
    public const string Agent = "agent";
    /// <summary>A built-in bot driven by the server.</summary>
    public const string Bot = "bot";
}

/// <summary>One of the two places at the table. The token is the seat's secret: whoever has it plays this seat.</summary>
public sealed class Seat
{
    public required int Index { get; init; }
    public string? Name { get; set; }
    public string? Kind { get; set; }
    public string? Token { get; set; }
    public IBot? Bot { get; set; }
    /// <summary>The signed-in account that took this seat (null for bots and agents).</summary>
    public string? UserId { get; set; }
    /// <summary>The built-in bot's name ("expert" …).</summary>
    public string? BotName { get; set; }
    public bool Taken => Kind is not null;
    /// <summary>Open WebSocket connections of this seat.</summary>
    public int Connections { get; set; }
    public DateTimeOffset LastSeen { get; set; }

    private int _botScheduledVersion = -1;

    /// <summary>True for the first call with a given match version: the bot thinks once per position.</summary>
    public bool TryScheduleBot(int version)
    {
        while (true)
        {
            var seen = Volatile.Read(ref _botScheduledVersion);
            if (seen >= version) return false;
            if (Interlocked.CompareExchange(ref _botScheduledVersion, version, seen) == seen) return true;
        }
    }

    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))
        .Replace('+', '-').Replace('/', '_').TrimEnd('=');
}

public enum SessionStatus { Waiting, Playing, Finished }

/// <summary>
/// A server-authoritative match: the only place where <see cref="MatchState"/> lives. Clients never get the state,
/// only <see cref="PlayerView"/>s of their own seat, and send action ids that are validated by the engine.
/// All members are thread-safe (one lock per session).
/// </summary>
public sealed class GameSession
{
    private readonly object _lock = new();
    private readonly TimeProvider _time;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Id { get; }
    public DateTimeOffset CreatedAt { get; }
    public Seat[] Seats { get; } = [new() { Index = 0 }, new() { Index = 1 }];
    public MatchState State { get; private set; }
    public TurnClock? Clock { get; private set; }
    public SessionStatus Status { get; private set; } = SessionStatus.Waiting;
    /// <summary>Bumped on every change (actions, joins, connection changes, end of match). Used for long polling.</summary>
    public int Revision { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }

    /// <summary>
    /// A match with hints: every person at the table (human seats, never agents) sees what the strong bot would do in their
    /// place and why (<see cref="Observation.Hint"/>). Chosen at creation and shown in the lobby, so who joins agrees to it.
    /// </summary>
    public bool Hints { get; init; }
    /// <summary>The bot that works out the hints (the active bot version), decides from the seat's own view only.</summary>
    public IBot? HintBot { get; init; }
    private HintView? _hint;
    private int _hintScheduled = -1;

    private readonly List<JournalStep> _journal = [];
    private readonly List<BotNote> _notes = [];

    /// <summary>Raised (outside the lock) after every change; the bot driver listens to it.</summary>
    public event Action<GameSession>? Changed;

    public GameSession(string id, MatchState state, TimeProvider time)
    {
        Id = id;
        State = state;
        _time = time;
        CreatedAt = time.GetUtcNow();
    }

    public RuleSet Rules => State.Rules;

    public Seat? SeatByToken(string? token) =>
        string.IsNullOrEmpty(token) ? null : Seats.FirstOrDefault(s => s.Token is not null && CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(s.Token), System.Text.Encoding.UTF8.GetBytes(token)));

    /// <summary>Takes a free seat. Returns null when the table is full.</summary>
    public Seat? Claim(string name, string kind, IBot? bot = null, string? userId = null, string? botName = null)
    {
        Seat? seat;
        lock (_lock)
        {
            seat = Seats.FirstOrDefault(s => !s.Taken);
            if (seat is null) return null;
            seat.Name = name;
            seat.Kind = kind;
            seat.Bot = bot;
            seat.UserId = userId;
            seat.BotName = botName;
            seat.Token = Seat.NewToken();
            seat.LastSeen = _time.GetUtcNow();
            if (Seats.All(s => s.Taken))
            {
                Status = SessionStatus.Playing;
                Clock = TurnClock.Start(Rules, State.ToAct, _time.GetUtcNow());
            }
            Touch();
        }
        RaiseChanged();
        return seat;
    }

    public sealed record SubmitResult(bool Ok, string? Error = null, int Status = 200);

    public SubmitResult Submit(Seat seat, string actionId, int? expectedVersion = null, Explanation? explanation = null)
    {
        lock (_lock)
        {
            seat.LastSeen = _time.GetUtcNow();
            if (Status == SessionStatus.Waiting) return new(false, "Ждём второго игрока.", 409);
            if (Status == SessionStatus.Finished) return new(false, "Партия окончена.", 409);
            if (expectedVersion is { } v && v != State.Version)
                return new(false, $"Состояние изменилось (version {State.Version}).", 409);
            try
            {
                var next = BeloteGame.Apply(State, seat.Index, actionId);
                _journal.Add(new JournalStep(seat.Index, actionId, explanation, _time.GetUtcNow()));
                SetState(next);
            }
            catch (RuleViolationException ex)
            {
                return new(false, ex.Message, 400);
            }
        }
        RaiseChanged();
        return new(true);
    }

    /// <summary>
    /// What the expert bot has worked out about the unseen cards (its card map from public information), refreshed after
    /// every change of the match, so it shows up as soon as the bot could know it: every card that is certainly the
    /// opponent's or certainly in the stock and not noted yet in this hand, with the reason.
    /// </summary>
    private void RefreshNotes()
    {
        // The expert, or the expert that plays the cards of the "human style" bot.
        var bot = Seats.FirstOrDefault(s => s.Bot is ExpertBot or HumanBot);
        var expert = bot?.Bot switch { ExpertBot e => e, HumanBot h => h.Expert, _ => null };
        if (bot is null || expert is null || State.Phase != MatchPhase.Playing) return;
        if (ExpertBot.LiveCardMap(PlayerView.For(State, bot.Index), expert.BeloteInference, expert.RunInference, expert.DeclarationInference, expert.KindInference) is not { } cards) return;
        var hand = State.Hand.Number;
        var trick = State.Hand.Tricks.Length + 1;
        foreach (var c in cards)
        {
            // The offered card nobody took (another trump was named without it) is out of play: shown with the stock.
            var why = c.Place == CardPlaces.Out ? "upcard-out" : c.Why;
            if (c.Place is not (CardPlaces.Opponent or CardPlaces.Stock or CardPlaces.Out) || why is null) continue;
            if (_notes.Any(n => n.Hand == hand && n.Card == c.Card && n.Place == c.Place)) continue;
            _notes.Add(new BotNote(hand, trick, c.Card, c.Place, why));
        }
    }

    /// <summary>The seat to act when it gets a hint for this position (true once per position: the hint is worked out once).</summary>
    public Seat? TryScheduleHint()
    {
        lock (_lock)
        {
            if (!Hints || HintBot is null || Status != SessionStatus.Playing || State.ToAct is not { } i) return null;
            var seat = Seats[i];
            if (seat.Kind != SeatKinds.Human || _hintScheduled >= State.Version) return null;
            _hintScheduled = State.Version;
            return seat;
        }
    }

    /// <summary>Keeps the hint worked out for a position (dropped when the match moved on meanwhile).</summary>
    public void SetHint(int seat, int version, BotDecision decision, IReadOnlyList<CombinationInfo>? declares = null)
    {
        lock (_lock)
        {
            if (State.Version != version || State.ToAct != seat) return;
            _hint = new HintView(seat, version, decision.ActionId, decision.Explanation, declares);
            Touch();
        }
        RaiseChanged();
    }

    public void Resign(Seat seat) => Forfeit(seat.Index, "resign");

    private void Forfeit(int loser, string reason)
    {
        lock (_lock)
        {
            if (Status == SessionStatus.Finished) return;
            SetState(BeloteGame.Forfeit(State, loser, reason));
        }
        RaiseChanged();
    }

    /// <summary>Called by a timer: ends the match on a flag fall or an expired reconnect window.</summary>
    public void Tick()
    {
        int? loser = null;
        string? reason = null;
        lock (_lock)
        {
            if (Status != SessionStatus.Playing || Clock is null) return;
            var now = _time.GetUtcNow();
            if (Clock.IsFlagged(Rules, now))
            {
                loser = Clock.Seat;
                reason = "timeout";
            }
            else
            {
                var gone = Seats.FirstOrDefault(s => s.Kind != SeatKinds.Bot && s.Connections == 0
                    && now - s.LastSeen > TimeSpan.FromSeconds(Rules.ReconnectSeconds));
                if (gone is not null)
                {
                    loser = gone.Index;
                    reason = "disconnect";
                }
            }
        }
        if (loser is { } l) Forfeit(l, reason!);
    }

    public void Connected(Seat seat)
    {
        lock (_lock)
        {
            seat.Connections++;
            seat.LastSeen = _time.GetUtcNow();
            Touch();
        }
        RaiseChanged();
    }

    public void Disconnected(Seat seat)
    {
        lock (_lock)
        {
            seat.Connections = Math.Max(0, seat.Connections - 1);
            seat.LastSeen = _time.GetUtcNow();
            Touch();
        }
        RaiseChanged();
    }

    public void Seen(Seat seat)
    {
        lock (_lock) seat.LastSeen = _time.GetUtcNow();
    }

    /// <summary>Waits until <see cref="Revision"/> differs from <paramref name="knownRevision"/> or the timeout passes.</summary>
    public async Task WaitForChangeAsync(int knownRevision, TimeSpan timeout, CancellationToken ct)
    {
        Task wait;
        lock (_lock)
        {
            if (Revision != knownRevision) return;
            wait = _changed.Task;
        }
        try
        {
            await wait.WaitAsync(timeout, _time, ct);
        }
        catch (TimeoutException)
        {
        }
    }

    /// <summary>The observation for one seat: the engine's <see cref="PlayerView"/> plus table / clock information.</summary>
    public Observation Observe(Seat seat)
    {
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            var view = PlayerView.For(State, seat.Index);
            if (Status != SessionStatus.Playing)
                view = view with { LegalActions = [], YourTurn = false };
            ClockView? clock = null;
            if (Clock is not null && Status == SessionStatus.Playing)
            {
                clock = new ClockView(
                    Clock.Seat,
                    (int)Clock.RemainingMove(Rules, now).TotalMilliseconds,
                    [(int)Clock.RemainingReserve(Rules, 0, now).TotalMilliseconds, (int)Clock.RemainingReserve(Rules, 1, now).TotalMilliseconds],
                    Rules.MoveSeconds,
                    now);
            }
            return new Observation(
                Id,
                Revision,
                Status.ToString(),
                Seats.Select(s => new SeatView(s.Index, s.Name, s.Kind, s.Kind == SeatKinds.Bot || s.Connections > 0
                    || now - s.LastSeen < TimeSpan.FromSeconds(30))).ToArray(),
                clock,
                view,
                // Only the admin playing a bot may read the bot's deductions; nobody else (agents included) gets them.
                seat.Kind == SeatKinds.Human && seat.UserId == Belote.Server.Auth.UserStore.AdminId && Seats[1 - seat.Index].Kind == SeatKinds.Bot
                    ? [.. _notes.Where(n => n.Hand == State.Hand?.Number)]
                    : null,
                Hints && seat.Kind == SeatKinds.Human ? true : null,
                // the hint of this seat for the current position only (it never says anything the seat could not know)
                Hints && seat.Kind == SeatKinds.Human && Status == SessionStatus.Playing && _hint is { } h && h.Seat == seat.Index && h.Version == State.Version ? h : null);
        }
    }

    /// <summary>The finished match for storage (null while it is going). Seat names / kinds as they were at the end.</summary>
    public FinishedGame? Snapshot()
    {
        lock (_lock)
        {
            if (Status != SessionStatus.Finished) return null;
            return new FinishedGame(Id, CreatedAt, FinishedAt ?? _time.GetUtcNow(), State.Seed, State.Rules,
                [.. Seats.Select(s => new FinishedSeat(s.Index, s.Name, s.Kind))],
                State.Winner, [State.Scores[0], State.Scores[1]], State.History.Length, State.EndReason, [.. _journal], Hints);
        }
    }

    /// <summary>The finished match for the statistics and notifications (null while it is going).</summary>
    public GameRecord? Record()
    {
        lock (_lock)
        {
            if (Status != SessionStatus.Finished) return null;
            var r = Rules;
            var combos = !r.CombinationsEnabled ? "none" : r.FourOfAKindEnabled ? "all" : r.HundredEnabled ? "noFours" : "noHundred";
            return new GameRecord(Id, FinishedAt ?? _time.GetUtcNow(), r.TargetScore, combos, State.History.Length, State.Winner,
                [State.Scores[0], State.Scores[1]], State.EndReason,
                [.. Seats.Select(s => new GameRecordSeat(s.Name, s.Kind, s.UserId, s.BotName))], Hints);
        }
    }

    /// <summary>
    /// The whole finished match with both hands and the bots' reasons, or null while it is still going (the hidden cards
    /// must not leave the server before the end).
    /// </summary>
    public MatchReview? Review()
    {
        lock (_lock)
        {
            if (Status != SessionStatus.Finished) return null;
            return MatchReplay.Build(State.Seed, State.Rules, _journal, State);
        }
    }

    private void SetState(MatchState next)
    {
        var prevToAct = State.ToAct;
        var prevVersion = State.Version;
        State = next;
        RefreshNotes();
        if (next.Phase == MatchPhase.MatchOver)
        {
            Status = SessionStatus.Finished;
            FinishedAt = _time.GetUtcNow();
        }
        else if (Clock is not null && (next.ToAct != prevToAct || next.Version != prevVersion))
        {
            Clock = Clock.NextTurn(Rules, next.ToAct, _time.GetUtcNow());
        }
        Touch();
    }

    private void Touch()
    {
        Revision++;
        var old = _changed;
        _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        old.TrySetResult();
    }

    private void RaiseChanged() => Changed?.Invoke(this);
}

public sealed record SeatView(int Seat, string? Name, string? Kind, bool Online);

/// <summary>Remaining move time and reserves at <see cref="ServerNow"/>; clients count down locally.</summary>
public sealed record ClockView(int? Seat, int MoveLeftMs, int[] ReserveLeftMs, int MoveSeconds, DateTimeOffset ServerNow);

/// <summary>What a client (browser, bot, AI agent) receives. <see cref="View"/> holds the legal actions.</summary>
/// <summary>
/// What a client (browser, bot, AI agent) receives. <see cref="View"/> holds the legal actions. <see cref="Hints"/>: this seat
/// gets hints in this match; <see cref="Hint"/>: the hint for the current position, once the bot has worked it out.
/// </summary>
public sealed record Observation(string GameId, int Revision, string Status, SeatView[] Seats, ClockView? Clock, PlayerView View,
    IReadOnlyList<BotNote>? BotNotes = null, bool? Hints = null, HintView? Hint = null);

/// <summary>What the strong bot would do at <see cref="Version"/> in the place of <see cref="Seat"/>, with its reason.</summary>
/// <summary>The strong bot's advice to a seat; <c>Declares</c>: when it advises to declare, every combination it would declare
/// now (the seat's own cards only), so the hint says them all: «объявите пятьдесят и терц».</summary>
public sealed record HintView(int Seat, int Version, string ActionId, Explanation? Explanation, IReadOnlyList<CombinationInfo>? Declares = null);

/// <summary>A deduction of a bot: <see cref="Place"/> is "opponent" (a card in the viewer's hand) or "stock"; <see cref="Why"/> is a reason code (<c>CardReasons</c>).</summary>
public sealed record BotNote(int Hand, int Trick, string Card, string Place, string Why);
