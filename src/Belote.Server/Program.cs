using System.Text.Json.Serialization;
using Belote.Server.Endpoints;
using Belote.Server.Games;

var builder = WebApplication.CreateBuilder(args);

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
builder.Services.AddHostedService<GameClockService>();

var app = builder.Build();

app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGameEndpoints();

// SPA: the built web client lives in wwwroot (npm run build in src/Belote.Web).
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
