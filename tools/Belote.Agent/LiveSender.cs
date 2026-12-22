using System.Net;

namespace Belote.Agent;

/// <summary>
/// Sends the table's snapshots to the site in order, apart from the reading, so a slow or lost link never stops the reading.
/// Every CHANGED snapshot waits here until the site took it (in memory, at most <see cref="Max"/>, the oldest go first); it
/// carries its age, so the site records it at its real time. Snapshots with newer ones behind them are sent as "late": they go
/// to the recording, but no hint is made for them. All on the UI thread.
/// </summary>
public sealed class LiveSender(SiteClient site)
{
    private sealed record Frame(string Json, long At);

    public const int Max = 5000;
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(1);

    private readonly List<Frame> _queue = [];
    private readonly HashSet<string> _needed = [];
    private string? _latest;
    private bool _endDue;
    private bool _sending;
    private bool _dropping;
    private int _errors;
    private long _lastPost;
    private long _retryAt;

    /// <summary>Changed snapshots the site does not have yet.</summary>
    public int Waiting => _queue.Count;
    /// <summary>The table as it is now reached the site (a changed one, not a heartbeat).</summary>
    public event Action? Sent;

    /// <summary>A changed table.</summary>
    public void Add(string json)
    {
        _latest = json;
        _endDue = false;
        _queue.Add(new Frame(json, Environment.TickCount64));
        if (_queue.Count > Max)
        {
            if (!_dropping) Log.Write($"live: more than {Max} snapshots wait, the oldest are dropped");
            _dropping = true;
            _queue.RemoveAt(0);
        }
        Pump();
    }

    /// <summary>The table is closed: the site is told after the waiting snapshots.</summary>
    public void Close()
    {
        if (_latest is null) return;
        _latest = null;
        _endDue = true;
        Pump();
    }

    /// <summary>The card drawings the site asked for since the last call.</summary>
    public List<string> TakeNeeded()
    {
        var list = _needed.ToList();
        _needed.Clear();
        return list;
    }

    /// <summary>Sends what is due (called every tick; does nothing while a request is on its way or right after a failure).</summary>
    public async void Pump()
    {
        if (_sending || Environment.TickCount64 < _retryAt) return;
        _sending = true;
        try
        {
            while (true)
            {
                if (_queue.Count > 0)
                {
                    var f = _queue[0];
                    var late = _queue.Count > 1 || _latest is null;
                    try
                    {
                        await PostAsync(f.Json, Environment.TickCount64 - f.At, late);
                    }
                    catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge)
                    {
                        // the site will never take this one: do not hold the others
                        Log.Write($"live: a snapshot was refused ({(int)e.StatusCode})");
                        late = true;
                    }
                    _queue.Remove(f);
                    if (!late) Sent?.Invoke();
                }
                else if (_endDue)
                {
                    await site.LiveEndAsync();
                    _endDue = false;
                }
                else if (_latest is { } now && Environment.TickCount64 - _lastPost >= Heartbeat.TotalMilliseconds) await PostAsync(now, 0, late: false);
                else break;
                if (_errors > 0) Log.Write($"live: the site answers again, {_queue.Count} snapshots wait");
                _errors = 0;
                _dropping = false;
            }
        }
        catch (Exception ex)
        {
            if (_errors++ % 30 == 0) Log.Write($"live: cannot send ({ex.GetType().Name}), {_queue.Count} snapshots wait");
            _retryAt = Environment.TickCount64 + (long)RetryAfter.TotalMilliseconds;
        }
        finally
        {
            _sending = false;
        }
    }

    private async Task PostAsync(string json, long ageMs, bool late)
    {
        _needed.UnionWith(await site.LiveAsync(json, ageMs, late));
        _lastPost = Environment.TickCount64;
    }
}
