using System.Net;

namespace Belote.Agent;

/// <summary>
/// Sends the table's snapshots to the site in order, apart from the reading, so a slow or lost link never stops the reading.
/// Every CHANGED snapshot waits here until the site took it (at most <see cref="Max"/>, the oldest go first; while the site is
/// away also on the disk, <see cref="PendingFile"/>, and an agent started again sends what an earlier run left); it
/// carries its age, so the site records it at its real time. Snapshots with newer ones behind them are sent as "late": they go
/// to the recording, but no hint is made for them. All on the UI thread.
/// </summary>
public sealed class LiveSender
{
    public const int Max = 5000;
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(1);

    private readonly SiteClient _site;
    private readonly PendingFile _disk = new();
    private readonly List<PendingFrame> _queue;
    private readonly HashSet<string> _needed = [];
    private string? _latest;
    private bool _endDue;
    private bool _sending;
    private bool _dropping;
    private int _errors;
    private long _lastPost;
    private long _retryAt;

    public LiveSender(SiteClient site)
    {
        _site = site;
        _queue = PendingFile.Load();
        if (_queue.Count == 0) return;
        Log.Write($"live: {_queue.Count} snapshots of an earlier run wait");
        // that table is not on the screen now: the site is told so after them, unless one is seen before
        _endDue = true;
        _disk.Start(_queue);
    }

    /// <summary>The agent is closing: what waits goes to the disk (also when the site was not known to be away).</summary>
    public void Save()
    {
        if (_queue.Count > 0 && !_disk.Active) _disk.Start(_queue);
    }

    /// <summary>Changed snapshots the site does not have yet.</summary>
    public int Waiting => _queue.Count;
    /// <summary>The table as it is now reached the site (a changed one, not a heartbeat).</summary>
    public event Action? Sent;

    /// <summary>A changed table.</summary>
    public void Add(string json)
    {
        _latest = json;
        _endDue = false;
        var frame = new PendingFrame(json, DateTimeOffset.UtcNow);
        _queue.Add(frame);
        _disk.Added(frame);
        if (_queue.Count > Max)
        {
            if (!_dropping) Log.Write($"live: more than {Max} snapshots wait, the oldest are dropped");
            _dropping = true;
            RemoveFirst();
        }
        Pump();
    }

    private void RemoveFirst()
    {
        _queue.RemoveAt(0);
        _disk.RemovedFirst(_queue);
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
                        await PostAsync(f.Json, Math.Max(0, (long)(DateTimeOffset.UtcNow - f.At).TotalMilliseconds), late);
                    }
                    catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge)
                    {
                        // the site will never take this one: do not hold the others
                        Log.Write($"live: a snapshot was refused ({(int)e.StatusCode})");
                        late = true;
                    }
                    // (a full queue may have dropped it meanwhile)
                    if (_queue.Count > 0 && ReferenceEquals(_queue[0], f)) RemoveFirst();
                    if (!late) Sent?.Invoke();
                }
                else if (_endDue)
                {
                    await _site.LiveEndAsync();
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
            Save();
            _retryAt = Environment.TickCount64 + (long)RetryAfter.TotalMilliseconds;
        }
        finally
        {
            _sending = false;
        }
    }

    private async Task PostAsync(string json, long ageMs, bool late)
    {
        _needed.UnionWith(await _site.LiveAsync(json, ageMs, late));
        _lastPost = Environment.TickCount64;
    }
}
