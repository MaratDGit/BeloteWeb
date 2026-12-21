using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Belote.Engine;
using Belote.Server.Auth;
using Belote.Server.Games;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Belote.Server.Endpoints;

/// <summary><see cref="Hints"/>: the people at the table get the strong bot's hints (a person's seat only; shown in the lobby).</summary>
public sealed record CreateGameRequest(string? Name, string? Opponent, string? Bot, string? Kind, RuleSet? Rules, ulong? Seed, bool? Hints = null);
public sealed record JoinRequest(string? Name, string? Kind);
public sealed record SeatTicket(string GameId, int Seat, string Token);
public sealed record ActionRequest(string ActionId, int? ExpectedVersion);
public sealed record OpenGameDto(string GameId, string? Host, DateTimeOffset CreatedAt, int TargetScore,
    bool CombinationsEnabled, bool FourOfAKindEnabled, bool HundredEnabled, int MoveSeconds, int ReserveSeconds, bool AllowNoTrump, bool Hints);

/// <summary>
/// Game API — the same for browsers, built-in bots and external AI agents (docs/agent-protocol.md).
/// A seat is identified by its token: <c>Authorization: Bearer &lt;token&gt;</c> (or <c>?token=</c> for WebSocket).
/// </summary>
public static class GameEndpoints
{
    /// <summary>Threads one built-in bot decision may use (the sampled deals are split between them; same strength, less waiting).</summary>
    private static readonly int BotWorkers = Math.Clamp(Environment.ProcessorCount / 2, 1, 6);

    /// <summary>True when a human seat of the match carries this person's name.</summary>
    private static bool PlayedBy(IReadOnlyList<FinishedSeat> seats, Auth.AuthUser who, Auth.UserStore users) =>
        seats.Any(s => s.Kind == SeatKinds.Human && users.IdByName(s.Name) == who.Id);

    public static void MapGameEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", () => Results.Ok(new { ok = true }));
        api.MapGet("/bots", () => Bots.Names);
        api.MapGet("/bots/expert/defaults", (HttpContext http) =>
            AuthEndpoints.Current(http)?.Role == Auth.Roles.Admin ? Results.Ok(ExpertOptions.Default) : Results.Json(new { error = "Только для администратора." }, statusCode: 403));
        api.MapGet("/rules/default", () => RuleSet.Default);

        // Lobby: games waiting for a second player.
        api.MapGet("/games", (GameManager games) => games.All
            .Where(g => g.Status == SessionStatus.Waiting)
            .OrderByDescending(g => g.CreatedAt)
            .Select(g => new OpenGameDto(g.Id, g.Seats.FirstOrDefault(s => s.Taken)?.Name, g.CreatedAt, g.Rules.TargetScore,
                g.Rules.CombinationsEnabled, g.Rules.FourOfAKindEnabled, g.Rules.HundredEnabled, g.Rules.MoveSeconds, g.Rules.ReserveSeconds, g.Rules.AllowNoTrump, g.Hints)));

        // Create a game and take the first seat. opponent: "bot" (default) or "open" (wait for someone to join).
        api.MapPost("/games", (CreateGameRequest req, HttpContext http, GameManager games, Services.BotVersionStore versions) =>
        {
            // People play from the browser after signing in; external agents stay open (docs/agent-protocol.md).
            var user = AuthEndpoints.Current(http);
            if (user is null && Kind(req.Kind) == SeatKinds.Human)
                return Results.Json(new { error = "Нужен вход." }, statusCode: 401);
            RuleSet? rules = req.Rules;
            try
            {
                if (rules is not null) BeloteGame.Validate(rules);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            if (rules is not null && CheckSettings(rules) is { } bad) return Results.BadRequest(new { error = bad });
            var opponent = (req.Opponent ?? "bot").ToLowerInvariant();
            var botName = req.Bot ?? "expert";
            if (opponent == "bot" && !Bots.Names.Contains(botName))
                return Results.BadRequest(new { error = $"Unknown bot '{botName}'." });

            // hints are for people only: an agent's game never has them
            var hintBot = req.Hints == true && Kind(req.Kind) == SeatKinds.Human
                ? Bots.Create("expert", GameManager.NewSeed(), versions.Active, BotWorkers) : null;
            var session = games.Create(rules, req.Seed, hintBot);
            var seat = session.Claim(user?.Username ?? Clean(req.Name) ?? "Игрок", Kind(req.Kind), userId: user?.Id)!;
            if (opponent == "bot")
                session.Claim($"Бот ({botName})", SeatKinds.Bot, Bots.Create(botName, GameManager.NewSeed() /* not derived from the match seed */, versions.Active /* the active bot version (settings → «Бот») */, BotWorkers), botName: botName);
            return Results.Ok(new SeatTicket(session.Id, seat.Index, seat.Token!));
        });

        api.MapPost("/games/{id}/join", (string id, JoinRequest req, HttpContext http, GameManager games) =>
        {
            var user = AuthEndpoints.Current(http);
            if (user is null && Kind(req.Kind) == SeatKinds.Human)
                return Results.Json(new { error = "Нужен вход." }, statusCode: 401);
            var session = games.Get(id);
            if (session is null) return Results.NotFound(new { error = "Игра не найдена." });
            var seat = session.Claim(user?.Username ?? Clean(req.Name) ?? "Игрок", Kind(req.Kind), userId: user?.Id);
            return seat is null
                ? Results.Conflict(new { error = "Мест нет." })
                : Results.Ok(new SeatTicket(session.Id, seat.Index, seat.Token!));
        });

        // Observation of the caller's seat. Long poll: ?since=<revision>&waitMs=<= 30000 returns when something changes.
        api.MapGet("/games/{id}/state", async (string id, int? since, int? waitMs, HttpContext http, GameManager games, CancellationToken ct) =>
        {
            if (Resolve(id, http, games) is not var (session, seat)) return Results.Unauthorized();
            session.Seen(seat);
            if (since is { } known && waitMs is > 0)
                await session.WaitForChangeAsync(known, TimeSpan.FromMilliseconds(Math.Min(waitMs.Value, 30_000)), ct);
            session.Seen(seat);
            return Results.Ok(session.Observe(seat));
        });

        api.MapPost("/games/{id}/actions", (string id, ActionRequest req, HttpContext http, GameManager games) =>
        {
            if (Resolve(id, http, games) is not var (session, seat)) return Results.Unauthorized();
            var r = session.Submit(seat, req.ActionId, req.ExpectedVersion);
            return r.Ok
                ? Results.Ok(session.Observe(seat))
                : Results.Json(new { error = r.Error, state = session.Observe(seat) }, statusCode: r.Status);
        });

        // The whole finished match (both hands, bots' reasons) for the review window. Players only, after the end.
        api.MapGet("/games/{id}/review", (string id, HttpContext http, GameManager games) =>
        {
            if (Resolve(id, http, games) is not var (session, _)) return Results.Unauthorized();
            return session.Review() is { } review
                ? Results.Ok(new { review, seats = session.Seats.Select(s => new SeatView(s.Index, s.Name, s.Kind, true)) })
                : Results.Json(new { error = "Партия ещё идёт." }, statusCode: 409);
        });

        // History: finished matches kept in the database (empty without one). They are over, so their hidden cards may be
        // shown; the list carries names and scores only.
        // Each person sees only the matches they played (a human seat under their name); the admin sees all.
        api.MapGet("/history", async (int? limit, HttpContext http, IGameStore store, Auth.UserStore users, CancellationToken ct) =>
        {
            if (AuthEndpoints.Current(http) is not { } who) return Results.Json(new { error = "Нужен вход." }, statusCode: 401);
            var want = Math.Clamp(limit ?? 50, 1, 5000);
            if (who.Role == Auth.Roles.Admin) return Results.Ok(await store.ListAsync(want, ct));
            var all = await store.ListAsync(5000, ct);
            return Results.Ok(all.Where(g => PlayedBy(g.Seats, who, users)).Take(want).ToList());
        });
        // Training examples: every decision of the stored matches by seats of one kind (default people): what the seat saw
        // (its own view, legal actions included) and the action it chose. For an opponent model (AGENTS.md, open task 3).
        api.MapGet("/history/decisions", async (string? kind, int? games, bool? forced, HttpContext http, IGameStore store, CancellationToken ct) =>
        {
            if (AuthEndpoints.Current(http)?.Role != Auth.Roles.Admin) return Results.Json(new { error = "Только для администратора." }, statusCode: 403);
            var wanted = kind ?? SeatKinds.Human;
            var rows = new List<object>();
            foreach (var summary in await store.ListAsync(games ?? 50, ct))
            {
                // a match with hints: the people's decisions were the bot's advice as much as theirs
                if (summary.Hints || !summary.Seats.Any(s => s.Kind == wanted) || await store.LoadAsync(summary.Key, ct) is not { } g) continue;
                foreach (var d in MatchReplay.Decisions(g.Seed, g.Rules, g.Steps))
                {
                    var seat = g.Seats[d.Seat];
                    if (seat.Kind != wanted || (d.Forced && forced != true)) continue;
                    rows.Add(new { gameKey = summary.Key, code = g.Code, seatName = seat.Name, seatKind = seat.Kind, step = d.Step,
                                   hand = d.HandNumber, seat = d.Seat, chosen = d.ActionId, forced = d.Forced, view = d.View });
                }
            }
            return Results.Ok(rows);
        });
        api.MapGet("/history/{key:long}", async (long key, HttpContext http, IGameStore store, Auth.UserStore users, CancellationToken ct) =>
            AuthEndpoints.Current(http) is not { } who ? Results.Json(new { error = "Нужен вход." }, statusCode: 401)
            : await store.LoadAsync(key, ct) is { } g && (who.Role == Auth.Roles.Admin || PlayedBy(g.Seats, who, users))
                ? Results.Ok(new { review = g.Review(), seats = g.Seats, code = g.Code, finishedAt = g.FinishedAt })
                : Results.NotFound(new { error = "Партия не найдена." }));

        // Admin only: forget a stored match (database and statistics).
        api.MapDelete("/history/{key:long}", async (long key, HttpContext http, IGameStore store, StatsStore stats, CancellationToken ct) =>
        {
            if (AuthEndpoints.Current(http)?.Role != Auth.Roles.Admin) return Results.Json(new { error = "Только для администратора." }, statusCode: 403);
            if (await store.LoadAsync(key, ct) is not { } g) return Results.NotFound(new { error = "Партия не найдена." });
            if (!await store.DeleteAsync(key, ct)) return Results.Json(new { error = "Не удалось удалить партию." }, statusCode: 500);
            stats.Remove(g.Code);
            return Results.Ok(new { deleted = key });
        });

        api.MapPost("/games/{id}/resign", (string id, HttpContext http, GameManager games) =>
        {
            if (Resolve(id, http, games) is not var (session, seat)) return Results.Unauthorized();
            session.Resign(seat);
            return Results.Ok(session.Observe(seat));
        });

        // WebSocket: the server sends {"type":"state","state":Observation} on every change;
        // the client sends {"type":"action","actionId":"...","expectedVersion":N} or {"type":"resign"}.
        api.Map("/games/{id}/ws", async (string id, HttpContext http, GameManager games, IOptions<JsonOptions> json) =>
        {
            if (!http.WebSockets.IsWebSocketRequest) return Results.BadRequest(new { error = "WebSocket expected." });
            if (Resolve(id, http, games) is not var (session, seat)) return Results.Unauthorized();
            using var ws = await http.WebSockets.AcceptWebSocketAsync();
            await RunSocket(ws, session, seat, json.Value.SerializerOptions, http.RequestAborted);
            return Results.Empty;
        });
    }

    private static async Task RunSocket(WebSocket ws, GameSession session, Seat seat, JsonSerializerOptions opts, CancellationToken aborted)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var sendLock = new SemaphoreSlim(1, 1);

        async Task Send(object message)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(message, opts);
            await sendLock.WaitAsync(cts.Token);
            try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, cts.Token); }
            finally { sendLock.Release(); }
        }

        session.Connected(seat);
        var push = Task.Run(async () =>
        {
            var known = -1;
            while (!cts.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                await session.WaitForChangeAsync(known, TimeSpan.FromSeconds(15), cts.Token);
                var obs = session.Observe(seat);
                known = obs.Revision;
                await Send(new { type = "state", state = obs });
            }
        }, cts.Token);

        try
        {
            var buffer = new byte[16 * 1024];
            while (ws.State == WebSocketState.Open)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(buffer, cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    ms.Write(buffer, 0, r.Count);
                } while (!r.EndOfMessage && ms.Length < 64 * 1024);
                if (r.MessageType == WebSocketMessageType.Close) break;

                ClientMessage? msg;
                try { msg = JsonSerializer.Deserialize<ClientMessage>(Encoding.UTF8.GetString(ms.ToArray()), opts); }
                catch (JsonException) { msg = null; }

                switch (msg?.Type)
                {
                    case "action" when msg.ActionId is not null:
                        var result = session.Submit(seat, msg.ActionId, msg.ExpectedVersion);
                        if (!result.Ok) await Send(new { type = "error", error = result.Error });
                        break;
                    case "resign":
                        session.Resign(seat);
                        break;
                    case "ping":
                        session.Seen(seat);
                        break;
                    default:
                        await Send(new { type = "error", error = "Unknown message." });
                        break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            cts.Cancel();
            session.Disconnected(seat);
            try { await push; } catch { /* closing */ }
            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
                await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        }
    }

    private sealed record ClientMessage(string? Type, string? ActionId, int? ExpectedVersion);

    private static (GameSession, Seat)? Resolve(string id, HttpContext http, GameManager games)
    {
        var session = games.Get(id);
        if (session is null) return null;
        var token = http.Request.Query["token"].FirstOrDefault();
        var auth = http.Request.Headers.Authorization.FirstOrDefault();
        if (auth is not null && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) token = auth[7..].Trim();
        var seat = session.SeatByToken(token);
        return seat is null ? null : (session, seat);
    }

    /// <summary>Game settings chosen at creation (lobby form): limits for the values a player may pick. Russian: shown to the user.</summary>
    public static string? CheckSettings(RuleSet r)
    {
        // Only the table in tens to 51 / 101 / 201: the bots' match-odds table is "target x target" and measured in tens,
        // so another unit or a huge target would be wrong for them or exhaust the server's memory.
        if (r.ScoreUnit != 10) return "Счёт ведётся только в десятках.";
        if (r.TargetScore is not (51 or 101 or 201)) return "Счёт: игра до 51, 101 или 201.";
        if (r.MoveSeconds is < MinMoveSeconds or > MaxMoveSeconds)
            return $"Время на ход: от {MinMoveSeconds} до {MaxMoveSeconds} секунд.";
        if (r.ReserveSeconds is < 0 or > MaxReserveSeconds) return $"Запас времени: от 0 до {MaxReserveSeconds} секунд.";
        return null;
    }

    public const int MinMoveSeconds = 10, MaxMoveSeconds = 60, MaxReserveSeconds = 900;

    private static string? Clean(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : name.Trim()[..Math.Min(name.Trim().Length, 40)];

    private static string Kind(string? kind) => kind?.ToLowerInvariant() == SeatKinds.Agent ? SeatKinds.Agent : SeatKinds.Human;
}
