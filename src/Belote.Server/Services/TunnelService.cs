using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace Belote.Server.Services;

public sealed record TunnelStatus(string State, string? Url, DateTimeOffset? ExpiresAt, string? Error);

/// <summary>
/// A temporary Cloudflare "quick tunnel" (<c>cloudflared tunnel --url http://localhost:PORT</c>): a public
/// https://….trycloudflare.com address for this server, open until stopped or until the time runs out.
/// The address is given out once cloudflared reports a registered connection (as in Partnerly); it is not checked
/// further, so if Cloudflare publishes no DNS record for it (error 1016) the link will not open: try again later.
/// </summary>
public sealed partial class TunnelService(IConfiguration config, IServer server, ILogger<TunnelService> log) : IHostedService
{
    private readonly object _lock = new();
    private Process? _process;
    private CancellationTokenSource? _timer;
    private string _state = "stopped";
    private string? _url, _error;
    private DateTimeOffset? _expires;
    private TaskCompletionSource<string?>? _ready;
    private TaskCompletionSource? _registered;
    private string? _lastLine;

    [GeneratedRegex(@"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.IgnoreCase)]
    private static partial Regex UrlPattern();

    public TunnelStatus Status
    {
        get { lock (_lock) return new(_state, _url, _expires, _error); }
    }

    /// <summary>Where cloudflared is: <c>Tunnel:Executable</c>, then the usual install folders, then PATH.</summary>
    private string Executable()
    {
        if (config["Tunnel:Executable"] is { Length: > 0 } c) return c;
        foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
        {
            var p = Path.Combine(dir, "cloudflared", "cloudflared.exe");
            if (File.Exists(p)) return p;
        }
        return "cloudflared";
    }

    private string LocalUrl()
    {
        var address = server.Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault() ?? "http://localhost:1859";
        var uri = new Uri(address.Replace("://*", "://localhost").Replace("://+", "://localhost").Replace("://0.0.0.0", "://localhost").Replace("://[::]", "://localhost"));
        return $"http://localhost:{uri.Port}";
    }

    /// <summary>Opens the tunnel (or returns the running one) and waits for its address. <paramref name="minutes"/> 0 = no limit.</summary>
    public async Task<TunnelStatus> StartAsync(int minutes)
    {
        lock (_lock)
        {
            if (_state is "running" or "starting") return Status;
            _state = "starting";
            _url = _error = _lastLine = null;
            _expires = minutes > 0 ? DateTimeOffset.UtcNow.AddMinutes(minutes) : null;
        }
        // Cloudflare's quick-tunnel API is sometimes slower than cloudflared's own 10 s limit ("failed to request quick
        // Tunnel ... Client.Timeout exceeded") and cloudflared then exits: try again a few times.
        string? url = null;
        for (var attempt = 1; attempt <= 4 && url is null; attempt++)
        {
            Task<string?> wait;
            lock (_lock)
            {
                if (_state != "starting") return Status; // stopped meanwhile
                _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _registered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                wait = _ready.Task;
                try
                {
                    var psi = new ProcessStartInfo(Executable())
                    {
                        RedirectStandardError = true,
                        RedirectStandardOutput = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    foreach (var a in new[] { "tunnel", "--no-autoupdate", "--url", LocalUrl() }) psi.ArgumentList.Add(a);
                    var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                    p.OutputDataReceived += (_, e) => OnLine(p, e.Data);
                    p.ErrorDataReceived += (_, e) => OnLine(p, e.Data);
                    p.Exited += (_, _) => OnExited(p);
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    _process = p;
                }
                catch (Exception ex)
                {
                    log.LogError(ex, "cloudflared did not start");
                    _state = "error";
                    _error = "Не удалось запустить cloudflared (установлен ли он? путь можно задать в Tunnel:Executable).";
                    _expires = null;
                    return Status;
                }
            }
            var finished = await Task.WhenAny(wait, Task.Delay(TimeSpan.FromSeconds(40))) == wait;
            url = finished ? await wait : null;
            if (url is not null) break;
            bool stopped;
            lock (_lock) stopped = _state == "stopped";
            if (stopped) return Status;
            log.LogWarning("Tunnel attempt {Attempt} failed: {Line}", attempt, _lastLine);
            Stop(keepStarting: attempt < 4);
            if (attempt < 4) await Task.Delay(TimeSpan.FromSeconds(2));
        }
        if (url is null)
        {
            lock (_lock)
            {
                _state = "error";
                _error = _lastLine is { Length: > 0 } l
                    ? $"Cloudflare не открыл туннель после 4 попыток: {l}"
                    : "Туннель не ответил (4 попытки).";
            }
            return Status;
        }
        // The address is printed a little before the tunnel works: wait for the connection, but not for long.
        Task? registered;
        Process? process;
        lock (_lock) { process = _process; registered = _registered?.Task; }
        if (registered is not null) await Task.WhenAny(registered, Task.Delay(TimeSpan.FromSeconds(15)));
        lock (_lock)
        {
            if (_process != process || _state != "starting") return Status; // stopped meanwhile
            _state = "running";
            _url = url;
            if (_expires is { } at)
            {
                _timer = new CancellationTokenSource();
                var token = _timer.Token;
                _ = Task.Delay(at - DateTimeOffset.UtcNow, token).ContinueWith(t => { if (!t.IsCanceled) Stop(); }, TaskScheduler.Default);
            }
        }
        return Status;
    }

    private void OnLine(Process p, string? line)
    {
        if (line is null) return;
        log.LogDebug("cloudflared: {Line}", line);
        if (line.Length > 0 && !line.Contains("Thank you for trying")) lock (_lock) if (_process == p) _lastLine = line.Length > 200 ? line[..200] : line;
        if (line.Contains("Registered tunnel connection", StringComparison.OrdinalIgnoreCase)) lock (_lock) if (_process == p) _registered?.TrySetResult();
        var m = UrlPattern().Match(line);
        if (!m.Success) return;
        lock (_lock)
        {
            if (_process != p || _state != "starting") return;
            _ready?.TrySetResult(m.Value);
        }
        log.LogInformation("Tunnel address: {Url}, checking that it answers", m.Value);
    }

    private void OnExited(Process p)
    {
        lock (_lock)
        {
            if (_process != p) return;
            if (_state == "running") _state = "stopped"; // while starting the retry loop in StartAsync decides
            _url = null;
            _expires = null;
            _process = null;
            _timer?.Cancel();
            _ready?.TrySetResult(null);
        }
    }

    /// <summary>
    /// Stops the tunnel. <paramref name="killAfter"/>: the status says "stopped" at once, but cloudflared is killed only
    /// after this delay — for a request that came through the tunnel itself, so its answer still reaches the browser.
    /// </summary>
    public void Stop(bool keepStarting = false, TimeSpan? killAfter = null)
    {
        Process? p;
        lock (_lock)
        {
            p = _process;
            _process = null;
            if (!keepStarting)
            {
                _state = "stopped";
                _url = _error = null;
                _expires = null;
            }
            _timer?.Cancel();
            _ready?.TrySetResult(null);
        }
        if (killAfter is { } delay && p is not null) _ = Task.Delay(delay).ContinueWith(_ => Kill(p), TaskScheduler.Default);
        else Kill(p);
    }

    private void Kill(Process? p)
    {
        try
        {
            if (p is { HasExited: false }) p.Kill(entireProcessTree: true);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "cloudflared did not stop");
        }
    }

    Task IHostedService.StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    Task IHostedService.StopAsync(CancellationToken cancellationToken)
    {
        Stop();
        return Task.CompletedTask;
    }
}
