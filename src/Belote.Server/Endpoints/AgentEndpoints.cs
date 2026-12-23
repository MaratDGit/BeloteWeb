using System.IO.Compression;
using System.Text.Json;
using Belote.Server.Games;
using Belote.Server.Services;

namespace Belote.Server.Endpoints;

public sealed record AgentPing(string? Machine, string? Version);
/// <param name="AgeMs">how long ago the agent read the table (agent 0.5.6+; an age, so the computers' clocks do not matter)</param>
/// <param name="Late">the table has changed since: a snapshot that waited while the site was away</param>
public sealed record AgentLiveRequest(System.Text.Json.JsonElement Snapshot, long? AgeMs = null, bool Late = false);
public sealed record AgentSpritesRequest(Dictionary<string, string>? Sprites);
public sealed record LabelRequest(string? Fp, string? Code);
public sealed record FinishRequest(bool Save);
public sealed record OwnIdRequest(string? Id);

/// <summary>
/// The desktop agent (tray program, Windows): its download for a signed-in user (a zip with the exe and this computer's key),
/// the calls the agent itself makes with that key (latest version, the exe for the self-update, ping, games it collected).
/// </summary>
public static class AgentEndpoints
{
    private const string Item = "agent-token";

    public static void MapAgentEndpoints(this IEndpointRouteBuilder app)
    {
        // ---- for a signed-in person (the «Агент» tab of the settings)
        var me = app.MapGroup("/api/me/agent").AddEndpointFilter(AuthEndpoints.RequireUser);

        me.MapGet("", (HttpContext http, AgentStore agents) =>
        {
            var u = AuthEndpoints.Current(http)!;
            var build = agents.Build();
            var (keys, devices) = agents.Devices(u.Id);
            return Results.Ok(new { available = build is not null, version = build?.Version, sizeBytes = build?.Size, keys, devices });
        });

        me.MapGet("/download", (HttpContext http, AgentStore agents, TimeProvider time) =>
        {
            var u = AuthEndpoints.Current(http)!;
            if (agents.Build() is null) return Results.NotFound(new { error = "Программа ещё не опубликована на сервере." });
            var server = $"{http.Request.Scheme}://{http.Request.Host}";
            var config = JsonSerializer.Serialize(new { server, token = agents.NewToken(u, time.GetUtcNow()) }, new JsonSerializerOptions { WriteIndented = true });
            var zip = new MemoryStream();
            using (var a = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            {
                a.CreateEntryFromFile(agents.ExePath, "BeloteAgent.exe", CompressionLevel.NoCompression);
                using var w = new StreamWriter(a.CreateEntry("agent.json").Open());
                w.Write(config);
            }
            zip.Position = 0;
            return Results.File(zip, "application/zip", "BeloteAgent.zip");
        });

        // ---- for the agent itself (Authorization: Bearer <key>)
        var agent = app.MapGroup("/api/agent").AddEndpointFilter(RequireAgent);

        agent.MapGet("/latest", (AgentStore agents) =>
            agents.Build() is { } b ? Results.Ok(b) : Results.NotFound(new { error = "No build." }));

        agent.MapGet("/exe", (AgentStore agents) =>
            agents.Build() is null ? Results.NotFound() : Results.File(agents.ExePath, "application/octet-stream", "BeloteAgent.exe"));

        agent.MapPost("/ping", (AgentPing p, HttpContext http, AgentStore agents, TimeProvider time) =>
        {
            agents.Ping((AgentToken)http.Items[Item]!, p.Machine ?? "?", p.Version ?? "?", time.GetUtcNow());
            return Results.Ok(new { ok = true });
        });

        // The live mirror of the game the agent sees: snapshots (a changed one is logged), card drawings the site asks for.
        agent.MapPost("/live", (AgentLiveRequest req, HttpContext http, LiveStore live, LiveHintService hints, Auth.UserStore users, TimeProvider time) =>
        {
            var t = (AgentToken)http.Items[Item]!;
            if (req.Snapshot.ValueKind != JsonValueKind.Object || !req.Snapshot.TryGetProperty("sig", out _))
                return Results.BadRequest(new { error = "Bad snapshot." });
            var need = live.Update(t.UserId, t.UserName, req.Snapshot, time.GetUtcNow(), TimeSpan.FromMilliseconds(Math.Clamp(req.AgeMs ?? 0, 0, 86_400_000)), req.Late);
            // the person's desktop bot runs: its hint for this table starts now, before the agent asks for it
            if (!req.Late && live.DesktopBotOn(t.UserId, time.GetUtcNow()))
                hints.Prime(t.UserId, () => LiveHint(t, live, hints, users, time.GetUtcNow()));
            return Results.Ok(new { need });
        });
        agent.MapPost("/live/sprites", (AgentSpritesRequest req, LiveStore live) =>
        {
            if (req.Sprites is { Count: > 0 and <= 40 }) live.AddSprites(req.Sprites);
            return Results.Ok(new { ok = true });
        });
        agent.MapPost("/live/end", (HttpContext http, LiveStore live) =>
        {
            live.End(((AgentToken)http.Items[Item]!).UserId);
            return Results.Ok(new { ok = true });
        });

        // The table of created games in the other site's hall (agent 0.6.4+): only the latest one is kept, in memory.
        agent.MapPost("/hall", (Belote.Live.HallTable table, HttpContext http, Belote.Live.HallBoard hall, OpponentStore opponents, TimeProvider time) =>
        {
            if (table.Rows?.Count > Belote.Live.HallBoard.MaxRows || table.Popups?.Count > 20 || table.History?.Count > 300 || (table.Rows is null && table.Popups is null && table.Watched is null)) return Results.BadRequest(new { error = "Bad table." });
            var userId = ((AgentToken)http.Items[Item]!).UserId;
            // who joined the person's table: for their own games only, not for the table everybody sees
            opponents.Hall(userId, table, time.GetUtcNow());
            var shown = table with { Popups = null, History = null, Watched = null };
            if (table.Rows is not null) hall.Update(userId, shown, JsonSerializer.Serialize(shown), time.GetUtcNow());
            return Results.Ok(new { ok = true });
        });

        // The desktop bot (the agent's Chrome extension) polls the person's game on the air: recognised hands of the recording
        // being written now. Each call also tells that the desktop bot runs, so the site's own commentators keep quiet.
        agent.MapGet("/live/hands", (HttpContext http, LiveStore live, TimeProvider time) =>
        {
            var t = (AgentToken)http.Items[Item]!;
            var now = time.GetUtcNow();
            live.DesktopBotSeen(t.UserId, now);
            var (isLive, recording) = live.Own(t.UserId, now);
            var g = recording is null ? null : live.Recognize(new Auth.AuthUser(t.UserId, t.UserName, Auth.Roles.User), recording);
            return Results.Ok(new { live = isLive, hands = g is null ? null : LiveHandsDto.From(g) });
        });

        // The desktop bot also gives the strong bot's hints when the person plays on this site in a game with hints
        // (GameSession.Hints): the person's own match that is going now, and its hint once the bot has worked it out. The hint is
        // exactly what the person's own seat gets on the page (Observation.Hint): nothing they could not know.
        // When there is none, the hint is for the person's game on the other site, on the air (LiveHintService): the latest
        // recognised hand rebuilt as the person sees it (own cards, what was said and played), so again nothing more; the rules
        // are the person's own default game settings here (target, combinations, «бой»).
        // wait=false: while the bot thinks, answer { thinking: true } at once (the desktop bot takes the old hint back, then waits).
        agent.MapGet("/hint", async (bool? wait, HttpContext http, GameManager games, LiveStore live, LiveHintService liveHints, Auth.UserStore users, TimeProvider time) =>
        {
            var t = (AgentToken)http.Items[Item]!;
            if (OwnGameWithHints(games, t.UserId) is not { } mine)
            {
                if (!live.Own(t.UserId, time.GetUtcNow()).Live) return Results.Ok(new { playing = false });
                var lh = LiveHint(t, live, liveHints, users, time.GetUtcNow());
                // the bot is still thinking: wait for it (up to 6 s; the agent gives up after 8) rather than answer «not yet» and be asked again a second later
                if (lh is { Hint: null, Pending: { } pending })
                {
                    if (wait == false) return Results.Ok(new { playing = true, live = true, game = lh.Game, thinking = true });
                    await Task.WhenAny(pending, Task.Delay(6000, http.RequestAborted));
                    lh = LiveHint(t, live, liveHints, users, time.GetUtcNow());
                }
                return lh is null
                    ? Results.Ok(new { playing = false, live = true })
                    : Results.Ok(new { playing = true, live = true, game = lh.Game, hint = lh.Hint, action = lh.Action });
            }
            var obs = mine.Game.Observe(mine.Seat);
            var action = obs.Hint is { } h ? obs.View.LegalActions.FirstOrDefault(a => a.Id == h.ActionId) : null;
            return Results.Ok(new { playing = true, game = mine.Game.Id, hint = obs.Hint, action });
        });

        // The desktop bot's cards window: where the unseen cards are (the strong bot's card map, ExpertBot.LiveCardMap) in the same
        // game /hint speaks of, also on the opponent's move. Worked out from the person's own view only, as the hint is.
        agent.MapGet("/cards", (HttpContext http, GameManager games, LiveStore live, BotVersionStore versions, Auth.UserStore users, TimeProvider time) =>
        {
            var t = (AgentToken)http.Items[Item]!;
            Belote.Engine.PlayerView? view = null;
            string? game = null;
            if (OwnGameWithHints(games, t.UserId) is { } mine)
            {
                view = mine.Game.Observe(mine.Seat).View;
                game = $"{mine.Game.Id}-{view.HandNumber}";
            }
            else if (live.Own(t.UserId, time.GetUtcNow()) is (true, { } recording)
                     && live.Recognize(new Auth.AuthUser(t.UserId, t.UserName, Auth.Roles.User), recording) is { Guest: false, Hands.Count: > 0 } g)
            {
                game = $"live-{recording}-{g.Hands[^1].Number}";
                if (Belote.Live.LivePosition.Build(g.Hands[^1], LiveHintService.RulesFor(users.GetSettings(t.UserId))).State is { } state)
                    view = Belote.Live.LivePosition.View(g.Hands[^1], state);
            }
            if (game is null) return Results.Ok(new { playing = false });
            // no view: the table cannot be read at this moment
            if (view is null) return Results.Ok(new { playing = true, game });
            var o = versions.Active;
            var cards = Belote.Engine.ExpertBot.LiveCardMap(view, o.BeloteInference, o.RunInference, o.DeclarationInference, o.KindInference);
            return Results.Ok(new { playing = true, game, phase = view.Phase, trump = view.Trump, opponentCount = view.OpponentCardCount, cards });
        });

        // ---- for a signed-in person: the real-time mirror («Прямой эфир»)
        var view = app.MapGroup("/api/live").AddEndpointFilter(AuthEndpoints.RequireUser);
        view.MapGet("", (HttpContext http, LiveStore live, TimeProvider time) => live.List(AuthEndpoints.Current(http)!, time.GetUtcNow()));
        view.MapGet("/recordings", (HttpContext http, LiveStore live) => live.RecordingRows(AuthEndpoints.Current(http)!));
        // the opponents of the person's own saved games: how strong each is by its decisions, over all the games together
        view.MapGet("/opponents", (HttpContext http, LiveStore live) => live.Opponents(AuthEndpoints.Current(http)!));
        view.MapGet("/recordings/{game}", (string game, HttpContext http, LiveStore live) =>
            live.RecordingJson(AuthEndpoints.Current(http)!, game) is { } json
                ? Results.Text(json, "application/json")
                : Results.NotFound(new { error = "Записи нет." }));
        // delete a game from «Партии»: its recording and the unrecognised items filed for it
        view.MapDelete("/recordings/{game}", (string game, HttpContext http, LiveStore live) =>
            live.DeleteRecording(AuthEndpoints.Current(http)!, game) is { } error
                ? Results.NotFound(new { error })
                : Results.Ok(new { ok = true }));
        view.MapGet("/recordings/{game}/hands", (string game, HttpContext http, LiveStore live) =>
            live.Recognize(AuthEndpoints.Current(http)!, game) is { } g
                ? Results.Ok(LiveHandsDto.From(g))
                : Results.NotFound(new { error = "Записи нет." }));
        // the journal of what the recognition could not handle (filed at every recognition and when a table is left)
        view.MapGet("/issues", (HttpContext http, LiveStore live) => live.Issues(AuthEndpoints.Current(http)!));
        view.MapPost("/issues/check", (HttpContext http, LiveStore live) =>
        {
            var who = AuthEndpoints.Current(http)!;
            if (who.Role != Auth.Roles.Admin) return Results.Json(new { error = "Только для администратора." }, statusCode: 403);
            live.CheckAll();
            return Results.Ok(live.Issues(who));
        });
        // the person's desktop bot runs (it asked the site within 45 s): the game page's hint smiley keeps quiet, the desktop bot says the hints
        view.MapGet("/desktop-bot", (HttpContext http, LiveStore live, TimeProvider time) =>
            Results.Ok(new { on = live.DesktopBotOn(AuthEndpoints.Current(http)!.Id, time.GetUtcNow()) }));
        // «Столы тото»: the hall's table is the same for everybody, so every signed-in person sees it ({} = no agent sent one yet)
        view.MapGet("/hall", (long? since, Belote.Live.HallBoard hall, TimeProvider time) =>
            hall.Current(time.GetUtcNow(), since) is { } h ? Results.Ok(h) : Results.Ok(new { }));
        // the person's own ID on the other site: finds the opponent when the person joins somebody's table
        view.MapGet("/own-id", (HttpContext http, OpponentStore opponents) => Results.Ok(new { id = opponents.OwnId(AuthEndpoints.Current(http)!.Id) }));
        view.MapPut("/own-id", (OwnIdRequest req, HttpContext http, OpponentStore opponents) =>
            opponents.SetOwnId(AuthEndpoints.Current(http)!.Id, req.Id)
                ? Results.Ok(new { id = opponents.OwnId(AuthEndpoints.Current(http)!.Id) })
                : Results.BadRequest(new { error = "ID — это число, например 100123456." }));
        view.MapGet("/{id}", (string id, long? since, HttpContext http, LiveStore live, TimeProvider time) =>
        {
            var g = live.Get(AuthEndpoints.Current(http)!, id, time.GetUtcNow());
            if (g is null) return Results.NotFound(new { error = "Нет такого эфира." });
            var (info, snap) = g.Value;
            // the viewer's own desktop bot comments the game: the page's bots keep quiet
            var desktopBot = live.DesktopBotOn(AuthEndpoints.Current(http)!.Id, time.GetUtcNow());
            return since == info.Rev && info.Live
                ? Results.Ok(new { unchanged = true, info.Rev, info.Live, info.Updated, info.Recording, info.RecordingState, info.SavedHow, desktopBot })
                : Results.Ok(new { info.Rev, info.Live, info.Updated, info.Recording, info.RecordingState, info.SavedHow, desktopBot, snapshot = snap, labels = live.Labels() });
        });
        // finish the game on the air: save = it goes to «Партии» (once), otherwise its recording is put aside and not listed
        view.MapPost("/{id}/finish", (string id, FinishRequest req, HttpContext http, LiveStore live, TimeProvider time) =>
        {
            var (info, error) = live.Finish(AuthEndpoints.Current(http)!, id, req.Save, time.GetUtcNow());
            return info is not null ? Results.Ok(info) : Results.BadRequest(new { error });
        });
        view.MapGet("/sprite/{fp}", (string fp, LiveStore live, HttpContext http) =>
        {
            if (live.Sprite(fp) is not { } svg) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.Text(svg, "image/svg+xml");
        });
        view.MapPut("/labels", (LabelRequest req, HttpContext http, LiveStore live) =>
        {
            if (AuthEndpoints.Current(http)!.Role != Auth.Roles.Admin) return Results.Json(new { error = "Только для администратора." }, statusCode: 403);
            if (string.IsNullOrEmpty(req.Fp) || (req.Code is { Length: > 0 } && !System.Text.RegularExpressions.Regex.IsMatch(req.Code, "^(9|10|J|Q|K|A)[CDHS]$")))
                return Results.BadRequest(new { error = "Код карты: 9H, 10S, JC, QD, KH, AS…" });
            live.SetLabel(req.Fp, req.Code);
            return Results.Ok(new { ok = true });
        });
    }

    /// <summary>The person's own match with hints on this site that is going now (the one looked at last).</summary>
    private static (GameSession Game, Seat Seat)? OwnGameWithHints(GameManager games, string userId) =>
        games.All
            .Where(g => g.Status == SessionStatus.Playing && g.Hints)
            .SelectMany(g => g.Seats.Where(s => s.Kind == SeatKinds.Human && s.UserId == userId).Select(s => (Game: g, Seat: s)))
            .OrderByDescending(x => x.Seat.LastSeen)
            .Select(x => ((GameSession, Seat)?)x)
            .FirstOrDefault();

    /// <summary>The hint for the person's own table on the air now (null: no recording, or no position where the person acts).</summary>
    private static LiveHintService.LiveHint? LiveHint(AgentToken t, LiveStore live, LiveHintService hints, Auth.UserStore users, DateTimeOffset now)
    {
        var (isLive, recording) = live.Own(t.UserId, now);
        if (!isLive || recording is null) return null;
        var g = live.Recognize(new Auth.AuthUser(t.UserId, t.UserName, Auth.Roles.User), recording);
        return g is null ? null : hints.For(t.UserId, recording, g, LiveHintService.RulesFor(users.GetSettings(t.UserId)), out _);
    }

    private static ValueTask<object?> RequireAgent(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var http = ctx.HttpContext;
        var auth = http.Request.Headers.Authorization.FirstOrDefault();
        var token = auth is not null && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..].Trim() : null;
        if (http.RequestServices.GetRequiredService<AgentStore>().Find(token) is not { } t)
            return ValueTask.FromResult<object?>(Results.Json(new { error = "Unknown agent key." }, statusCode: 401));
        http.Items[Item] = t;
        return next(ctx);
    }
}
