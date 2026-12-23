using System.Text.Json.Serialization;
using Belote.Server.Endpoints;
using Belote.Server.Auth;
using Belote.Server.Games;
using Belote.Server.Services;

var builder = WebApplication.CreateBuilder(args);
// Personal overrides (the admin password, ...) that stay out of git.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);
builder.Configuration.AddEnvironmentVariables();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
builder.Services.AddSingleton(TimeProvider.System);
// Finished matches go to SQL Server when ConnectionStrings:Belote is set (see appsettings.Development.json); else memory only.
if (builder.Configuration.GetConnectionString("Belote") is { Length: > 0 } connection)
    builder.Services.AddSingleton<IGameStore>(sp => new SqlServerGameStore(connection, sp.GetRequiredService<ILogger<SqlServerGameStore>>()));
else
    builder.Services.AddSingleton<IGameStore, NullGameStore>();
builder.Services.AddSingleton<GameManager>();
builder.Services.AddSingleton<DataPaths>();
builder.Services.AddSingleton<UserStore>();
builder.Services.AddSingleton<SessionStore>();
builder.Services.AddSingleton<StatsStore>();
builder.Services.AddSingleton<AgentStore>();
builder.Services.AddSingleton<OpponentStore>();
builder.Services.AddSingleton<RatingStore>();
builder.Services.AddSingleton<LiveStore>();
builder.Services.AddHostedService<RatingService>();
builder.Services.AddSingleton<Belote.Live.HallBoard>();
builder.Services.AddSingleton<LiveHintService>();
builder.Services.AddSingleton<IntegrationSettings>();
builder.Services.AddSingleton<BotVersionStore>();
builder.Services.AddSingleton<TunnelService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TunnelService>());
builder.Services.AddSingleton<TelegramService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TelegramService>());
builder.Services.AddHostedService<GameClockService>();

var app = builder.Build();

app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
app.UseDefaultFiles();
app.UseStaticFiles();

// Every finished match: the statistics for the dashboards and a short note to Telegram.
var manager = app.Services.GetRequiredService<GameManager>();
var stats = app.Services.GetRequiredService<StatsStore>();
var telegram = app.Services.GetRequiredService<TelegramService>();
manager.GameFinished += record =>
{
    stats.Add(record);
    telegram.NotifyFinished(record);
};

_ = stats.ImportLegacyAsync(app.Services.GetRequiredService<IGameStore>(), app.Services.GetRequiredService<UserStore>());

app.MapAuthEndpoints();
app.MapGameEndpoints();
app.MapAgentEndpoints();

// SPA: the built web client lives in wwwroot (npm run build in src/Belote.Web).
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
