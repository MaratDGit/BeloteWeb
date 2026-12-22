using Belote.Server.Auth;
using Belote.Server.Games;
using Belote.Server.Services;

namespace Belote.Server.Endpoints;

public sealed record LoginRequest(string? Username, string? Password);
public sealed record NewUserRequest(string? Username, string? Password);
public sealed record PasswordRequest(string? Password);
public sealed record DisabledRequest(bool Disabled);
public sealed record TunnelRequest(int? Minutes);
public sealed record BotVersionRequest(string? Name, string? Description, Belote.Engine.ExpertOptions? Options);
public sealed record TelegramRequest(string? Token, string? ChatId, bool? Notify, string? Keyword, int? TunnelMinutes);

/// <summary>Login, users (admin), personal settings and dashboard, integrations (admin: tunnel, Telegram).</summary>
public static class AuthEndpoints
{
    public const string Cookie = "belote_session";

    /// <summary>The signed-in user of this request (cookie), or null.</summary>
    public static AuthUser? Current(HttpContext http)
    {
        var sessions = http.RequestServices.GetRequiredService<SessionStore>();
        var id = sessions.UserId(http.Request.Cookies[Cookie]);
        return id is null ? null : http.RequestServices.GetRequiredService<UserStore>().Find(id);
    }

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapPost("/auth/login", (LoginRequest req, HttpContext http, UserStore users, SessionStore sessions) =>
        {
            var name = (req.Username ?? "").Trim();
            if (name.Length == 0 || string.IsNullOrEmpty(req.Password)) return Results.BadRequest(new { error = "Введите имя и пароль." });
            var key = $"{name.ToLowerInvariant()}|{http.Connection.RemoteIpAddress}";
            if (sessions.LockedSeconds(key) is > 0 and var wait)
                return Results.Json(new { error = $"Слишком много попыток. Подождите {wait} с." }, statusCode: 429);
            var (user, error) = users.Check(name, req.Password);
            if (user is null)
            {
                sessions.Failed(key);
                return Results.Json(new { error }, statusCode: 401);
            }
            sessions.Succeeded(key);
            var token = sessions.Create(user.Id);
            http.Response.Cookies.Append(Cookie, token, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = http.Request.IsHttps || http.Request.Headers["X-Forwarded-Proto"] == "https",
                MaxAge = SessionStore.Lifetime,
                Path = "/",
            });
            return Results.Ok(Me(user, users));
        });

        api.MapPost("/auth/logout", (HttpContext http, SessionStore sessions) =>
        {
            sessions.Remove(http.Request.Cookies[Cookie]);
            http.Response.Cookies.Delete(Cookie, new CookieOptions { Path = "/" });
            return Results.Ok(new { ok = true });
        });

        api.MapGet("/auth/me", (HttpContext http, UserStore users) =>
            Current(http) is { } u ? Results.Ok(Me(u, users)) : Results.Json(new { error = "Нужен вход." }, statusCode: 401));

        // ---- personal
        var me = api.MapGroup("/me").AddEndpointFilter(RequireUser);
        me.MapGet("/settings", (HttpContext http, UserStore users) => users.GetSettings(Current(http)!.Id));
        me.MapPut("/settings", (UserGameSettings s, HttpContext http, UserStore users) =>
            users.SetSettings(Current(http)!.Id, s) is { } e ? Results.BadRequest(new { error = e }) : Results.Ok(users.GetSettings(Current(http)!.Id)));
        me.MapGet("/dashboard", (string? from, string? to, bool? botsOnly, string? site, HttpContext http, StatsStore stats, LiveStore live) =>
        {
            var u = Current(http)!;
            DateTime? Day(string? v) => DateTime.TryParseExact(v, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var d) ? d : null;
            // Everybody (the admin too) sees only their own games.
            if (site == "toto") return Results.Ok(StatsStore.BuildOther(live.OwnMatches(u), u.Id, Day(from), Day(to)));
            return Results.Ok(stats.Build(u.Id, Day(from), Day(to), botsOnly == true));
        });

        // ---- admin: users
        var admin = api.MapGroup("/admin").AddEndpointFilter(RequireAdmin);
        admin.MapGet("/users", (UserStore users) => users.List());
        admin.MapPost("/users", (NewUserRequest req, UserStore users) =>
        {
            var (u, e) = users.Add(req.Username, req.Password);
            return u is null ? Results.BadRequest(new { error = e }) : Results.Ok(u);
        });
        admin.MapDelete("/users/{id}", (string id, UserStore users, SessionStore sessions) =>
        {
            if (users.Remove(id) is { } e) return Results.BadRequest(new { error = e });
            sessions.RemoveUser(id);
            return Results.Ok(new { ok = true });
        });
        admin.MapPost("/users/{id}/password", (string id, PasswordRequest req, UserStore users, SessionStore sessions) =>
        {
            if (users.SetPassword(id, req.Password) is { } e) return Results.BadRequest(new { error = e });
            sessions.RemoveUser(id);
            return Results.Ok(new { ok = true });
        });
        admin.MapPost("/users/{id}/disabled", (string id, DisabledRequest req, UserStore users, SessionStore sessions) =>
        {
            if (users.SetDisabled(id, req.Disabled) is { } e) return Results.BadRequest(new { error = e });
            if (req.Disabled) sessions.RemoveUser(id);
            return Results.Ok(new { ok = true });
        });

        // ---- admin: versions of the built-in bot's settings (one is active: new games against the bot use it)
        admin.MapGet("/bot-versions", (BotVersionStore v) => v.List());
        admin.MapPost("/bot-versions", (BotVersionRequest req, BotVersionStore v) =>
            v.Create(req.Name, req.Description, req.Options) is { Error: { } e } ? Results.BadRequest(new { error = e }) : Results.Ok(v.List()));
        admin.MapPut("/bot-versions/{id}", (string id, BotVersionRequest req, BotVersionStore v) =>
            v.Update(id, req.Name, req.Description, req.Options) is { } e ? Results.BadRequest(new { error = e }) : Results.Ok(v.List()));
        admin.MapPost("/bot-versions/{id}/activate", (string id, BotVersionStore v) =>
            v.Activate(id) is { } e ? Results.BadRequest(new { error = e }) : Results.Ok(v.List()));
        admin.MapDelete("/bot-versions/{id}", (string id, BotVersionStore v) =>
            v.Delete(id) is { } e ? Results.BadRequest(new { error = e }) : Results.Ok(v.List()));

        // ---- admin: integrations
        admin.MapGet("/integrations", (IntegrationSettings s, TunnelService tunnel) => Integrations(s, tunnel));
        admin.MapPut("/telegram", (TelegramRequest req, IntegrationSettings s, TunnelService tunnel) =>
        {
            if (req.Keyword is { Length: > 100 } || req.ChatId is { Length: > 40 } || req.Token is { Length: > 100 })
                return Results.BadRequest(new { error = "Слишком длинное значение." });
            if (req.TunnelMinutes is < 0 or > 1440) return Results.BadRequest(new { error = "Время туннеля: от 0 до 1440 минут." });
            s.Update(d =>
            {
                if (req.Token is not null && req.Token.Trim() is var t && t != "") d.TelegramToken = t; // empty = keep
                if (req.ChatId is not null) d.TelegramChatId = req.ChatId.Trim();
                if (req.Notify is { } n) d.TelegramNotify = n;
                if (req.Keyword is not null) d.TelegramKeyword = req.Keyword.Trim();
                if (req.TunnelMinutes is { } m) d.TunnelMinutes = m;
            });
            return Results.Ok(Integrations(s, tunnel));
        });
        admin.MapDelete("/telegram", (IntegrationSettings s, TunnelService tunnel) =>
        {
            s.Update(d => { d.TelegramToken = ""; d.TelegramChatId = ""; });
            return Results.Ok(Integrations(s, tunnel));
        });
        admin.MapPost("/telegram/test", async (TelegramService tg) =>
            await tg.SendAsync("✅ Блот: проверка связи.") is { } e ? Results.BadRequest(new { error = e }) : Results.Ok(new { ok = true }));
        admin.MapPost("/tunnel/start", async (TunnelRequest req, IntegrationSettings s, TunnelService tunnel) =>
        {
            var minutes = req.Minutes ?? s.Get().TunnelMinutes;
            if (minutes is < 0 or > 1440) return Results.BadRequest(new { error = "Время туннеля: от 0 до 1440 минут." });
            await tunnel.StartAsync(minutes);
            return Results.Ok(Integrations(s, tunnel));
        });
        admin.MapPost("/tunnel/stop", (HttpContext http, IntegrationSettings s, TunnelService tunnel) =>
        {
            // Pressed on a page opened through the tunnel: answer first, close the tunnel a moment later.
            var viaTunnel = http.Request.Host.Host.EndsWith(".trycloudflare.com", StringComparison.OrdinalIgnoreCase);
            tunnel.Stop(killAfter: viaTunnel ? TimeSpan.FromSeconds(2) : null);
            return Results.Ok(Integrations(s, tunnel));
        });
    }

    private static object Me(AuthUser u, UserStore users) => new { u.Id, u.Username, u.Role, settings = users.GetSettings(u.Id) };

    private static object Integrations(IntegrationSettings s, TunnelService tunnel)
    {
        var d = s.Get();
        return new
        {
            tunnel = tunnel.Status,
            tunnelMinutes = d.TunnelMinutes,
            telegram = new
            {
                hasToken = d.TelegramToken.Length > 0,
                tokenHint = d.TelegramToken.Length > 4 ? "…" + d.TelegramToken[^4..] : "",
                chatId = d.TelegramChatId,
                notify = d.TelegramNotify,
                keyword = d.TelegramKeyword,
            },
        };
    }

    internal static ValueTask<object?> RequireUser(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next) =>
        Current(ctx.HttpContext) is null
            ? ValueTask.FromResult<object?>(Results.Json(new { error = "Нужен вход." }, statusCode: 401))
            : next(ctx);

    internal static ValueTask<object?> RequireAdmin(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next) =>
        Current(ctx.HttpContext) is not { } u
            ? ValueTask.FromResult<object?>(Results.Json(new { error = "Нужен вход." }, statusCode: 401))
            : u.Role != Roles.Admin
                ? ValueTask.FromResult<object?>(Results.Json(new { error = "Только для администратора." }, statusCode: 403))
                : next(ctx);
}
