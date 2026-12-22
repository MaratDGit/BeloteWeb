using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;

namespace Belote.Agent;

public sealed record LatestBuild(string Version, long Size, string Sha256);
public sealed record LiveAnswer(List<string>? Need);

/// <summary>Calls to our site with this computer's key.</summary>
public sealed class SiteClient
{
    private readonly HttpClient _http;

    public SiteClient(AgentConfig cfg)
    {
        _http = new HttpClient { BaseAddress = new Uri(cfg.Server + "/"), Timeout = TimeSpan.FromMinutes(5) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Token);
    }

    public async Task<LatestBuild?> LatestAsync() => await _http.GetFromJsonAsync<LatestBuild>("api/agent/latest");

    /// <summary>
    /// Posts a table snapshot read <paramref name="ageMs"/> ago (<paramref name="late"/>: the table has changed since); the answer
    /// lists the card drawings the site still needs. A site that hangs counts as away after 10 s.
    /// </summary>
    public async Task<List<string>> LiveAsync(string snapshotJson, long ageMs, bool late)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var content = new StringContent($"{{\"ageMs\":{ageMs},\"late\":{(late ? "true" : "false")},\"snapshot\":{snapshotJson}}}", System.Text.Encoding.UTF8, "application/json");
        using var res = await _http.PostAsync("api/agent/live", content, cts.Token);
        res.EnsureSuccessStatusCode();
        var r = await res.Content.ReadFromJsonAsync<LiveAnswer>(cts.Token);
        return r?.Need ?? [];
    }

    /// <summary>The hall's table of created games (<see cref="HallReader"/>).</summary>
    public async Task HallAsync(string tableJson)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var content = new StringContent(tableJson, System.Text.Encoding.UTF8, "application/json");
        using var res = await _http.PostAsync("api/agent/hall", content, cts.Token);
        res.EnsureSuccessStatusCode();
    }

    public async Task SpritesAsync(string spritesJson)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var content = new StringContent("{\"sprites\":" + spritesJson + "}", System.Text.Encoding.UTF8, "application/json");
        using var res = await _http.PostAsync("api/agent/live/sprites", content, cts.Token);
        res.EnsureSuccessStatusCode();
    }

    /// <summary>
    /// The strong bot's hint for the person's game (<c>GET /api/agent/hint</c>). <paramref name="wait"/> false: when the bot is
    /// still thinking the site says so at once (<c>thinking</c>) instead of answering when it is done.
    /// </summary>
    public async Task<string> HintAsync(bool wait)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        return await _http.GetStringAsync(wait ? "api/agent/hint" : "api/agent/hint?wait=false", cts.Token);
    }

    /// <summary>Where the unseen cards are in the person's game (<c>GET /api/agent/cards</c>), or null when the site is older.</summary>
    public async Task<string?> CardsAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var res = await _http.GetAsync("api/agent/cards", cts.Token);
        if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsStringAsync(cts.Token);
    }

    /// <summary>The person's game on the air, recognised (the desktop bot); each call also tells the site that the bot runs.</summary>
    public async Task<string> LiveHandsAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        return await _http.GetStringAsync("api/agent/live/hands", cts.Token);
    }

    public async Task LiveEndAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var res = await _http.PostAsync("api/agent/live/end", null, cts.Token);
    }

    public Task PingAsync(string version) =>
        _http.PostAsJsonAsync("api/agent/ping", new { machine = Environment.MachineName, version });

    /// <summary>Downloads the new exe to <paramref name="target"/> and checks its hash.</summary>
    public async Task DownloadExeAsync(LatestBuild build, string target)
    {
        await using (var s = await _http.GetStreamAsync("api/agent/exe"))
        await using (var f = File.Create(target))
            await s.CopyToAsync(f);
        await using var check = File.OpenRead(target);
        if (!Convert.ToHexString(await SHA256.HashDataAsync(check)).Equals(build.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            check.Close();
            File.Delete(target);
            throw new InvalidOperationException("The downloaded file is damaged.");
        }
    }
}
