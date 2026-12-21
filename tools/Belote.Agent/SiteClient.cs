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

    /// <summary>Posts a table snapshot; the answer lists the card drawings the site still needs.</summary>
    public async Task<List<string>> LiveAsync(string snapshotJson)
    {
        using var content = new StringContent("{\"snapshot\":" + snapshotJson + "}", System.Text.Encoding.UTF8, "application/json");
        using var res = await _http.PostAsync("api/agent/live", content);
        res.EnsureSuccessStatusCode();
        var r = await res.Content.ReadFromJsonAsync<LiveAnswer>();
        return r?.Need ?? [];
    }

    public async Task SpritesAsync(string spritesJson)
    {
        using var content = new StringContent("{\"sprites\":" + spritesJson + "}", System.Text.Encoding.UTF8, "application/json");
        using var res = await _http.PostAsync("api/agent/live/sprites", content);
        res.EnsureSuccessStatusCode();
    }

    /// <summary>The person's game on the air, recognised (the desktop bot); each call also tells the site that the bot runs.</summary>
    /// <summary>The strong bot's hint when the person plays on the site in a game with hints (<c>GET /api/agent/hint</c>).</summary>
    public async Task<string> HintAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        return await _http.GetStringAsync("api/agent/hint", cts.Token);
    }

    public async Task<string> LiveHandsAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        return await _http.GetStringAsync("api/agent/live/hands", cts.Token);
    }

    public Task LiveEndAsync() => _http.PostAsync("api/agent/live/end", null);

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
