using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace Belote.Server.Services;

public sealed record TunnelStatus(string State, string? Url, DateTimeOffset? ExpiresAt, string? Error);

/// <summary>
/// A temporary Cloudflare "quick tunnel" (<c>cloudflared tunnel --url http://localhost:PORT</c>): a public
/// https://….trycloudflare.com address for this server, open until stopped or until the time runs out.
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
        Task<string?> wait;
        lock (_lock)
        {
            if (_state is "running" or "starting") return Status;
            _state = "starting";
            _url = _error = null;
            _expires = minutes > 0 ? DateTimeOffset.UtcNow.AddMinutes(minutes) : null;
            _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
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
        var url = await Task.WhenAny(wait, Task.Delay(TimeSpan.FromSeconds(40))) == wait ? await wait : null;
        if (url is null)
        {
            Stop();
            lock (_lock) { _state = "error"; _error ??= "Туннель не ответил за 40 секунд."; }
            return Status;
        }
        lock (_lock)
        {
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
        var m = UrlPattern().Match(line);
        if (!m.Success) return;
        lock (_lock)
        {
            if (_process != p || _state != "starting") return;
            _state = "running";
            _url = m.Value;
            _ready?.TrySetResult(m.Value);
        }
        log.LogInformation("Tunnel open: {Url}", m.Value);
    }

    private void OnExited(Process p)
    {
        lock (_lock)
        {
            if (_process != p) return;
            if (_state is "running" or "starting") { _state = _state == "running" ? "stopped" : "error"; if (_state == "error") _error = "cloudflared завершился."; }
            _url = null;
            _expires = null;
            _process = null;
            _timer?.Cancel();
            _ready?.TrySetResult(null);
        }
    }

    public void Stop()
    {
        Process? p;
        lock (_lock)
        {
            p = _process;
            _process = null;
            _state = "stopped";
            _url = _error = null;
            _expires = null;
            _timer?.Cancel();
            _ready?.TrySetResult(null);
        }
        try { if (p is { HasExited: false }) p.Kill(entireProcessTree: true); } catch { /* already gone */ }
    }

    Task IHostedService.StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    Task IHostedService.StopAsync(CancellationToken cancellationToken)
    {
        Stop();
        return Task.CompletedTask;
    }
}
