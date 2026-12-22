using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Belote.Agent;

/// <summary>One changed table waiting for the site.</summary>
public sealed class PendingFrame(string json, DateTimeOffset at)
{
    public string Json { get; } = json;
    /// <summary>when it was read (the computer's clock: it must hold over a restart)</summary>
    public DateTimeOffset At { get; } = at;
}

/// <summary>
/// The queue of <see cref="LiveSender"/> on the disk (<c>pending.log</c> in the agent's folder), so a closed agent or a power cut
/// while the site is away loses nothing that was read. A journal that is only appended to: "+time TAB snapshot" = one more waits,
/// "-" = the first one is gone (the site took it). It exists only while the site is away; an unfinished last line is ignored.
/// A disk error never disturbs the sending: the queue then lives in memory only, until the next <see cref="Start"/>.
/// </summary>
public sealed class PendingFile
{
    private static string PathName => Path.Combine(AgentConfig.Folder, "pending.log");
    private FileStream? _file;
    private int _removed;
    private bool _failed;

    /// <summary>The queue is being kept on the disk.</summary>
    public bool Active => _file is not null;

    /// <summary>What an earlier run left (the file stays until <see cref="Start"/> or <see cref="Clear"/>).</summary>
    public static List<PendingFrame> Load()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.Exists(PathName) ? Read() : [];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // held for a moment by a virus scanner or the run before: an empty answer would lose the queue
                if (attempt < 10)
                {
                    Thread.Sleep(200);
                    continue;
                }
                Log.Write("live: the waiting snapshots cannot be read: " + e.Message);
                return [];
            }
        }
    }

    private static List<PendingFrame> Read()
    {
        var list = new List<PendingFrame>();
        var gone = 0;
        using var reader = new StreamReader(new FileStream(PathName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        while (reader.ReadLine() is { } line)
        {
            if (line == "-")
            {
                gone++;
                continue;
            }
            // a line cut by the power failure: nothing after it can be trusted
            if (Parse(line) is not { } f) break;
            list.Add(f);
        }
        return list.Skip(gone).ToList();
    }

    private static PendingFrame? Parse(string line)
    {
        var tab = line.IndexOf('\t');
        if (tab < 2 || line[0] != '+' || !long.TryParse(line.AsSpan(1, tab - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var ms)) return null;
        try
        {
            var json = line[(tab + 1)..];
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("sig", out _)
                ? new PendingFrame(json, DateTimeOffset.FromUnixTimeMilliseconds(ms))
                : null;
        }
        catch (Exception e) when (e is JsonException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Writes the whole queue anew (beside, then swapped in: a failure in the middle leaves the old file) and goes on with it.</summary>
    public void Start(IReadOnlyList<PendingFrame> queue) => Try(() =>
    {
        Close();
        Directory.CreateDirectory(AgentConfig.Folder);
        var next = PathName + ".new";
        using (var f = new FileStream(next, FileMode.Create, FileAccess.Write))
        {
            foreach (var q in queue) f.Write(Line(q));
            f.Flush(true);
        }
        File.Move(next, PathName, overwrite: true);
        _file = new FileStream(PathName, FileMode.Append, FileAccess.Write, FileShare.Read);
        _removed = 0;
        _failed = false;
    });

    public void Added(PendingFrame frame)
    {
        if (Active) Try(() => Append(Line(frame)));
    }

    /// <summary>The first one left the queue; <paramref name="queue"/> is what still waits.</summary>
    public void RemovedFirst(IReadOnlyList<PendingFrame> queue)
    {
        if (!Active) return;
        if (queue.Count == 0) Clear();
        else if (++_removed > LiveSender.Max) Start(queue); // a long outage: do not let the journal grow for ever
        else Try(() => Append("-\n"u8.ToArray()));
    }

    /// <summary>Nothing waits any more.</summary>
    public void Clear() => Try(() =>
    {
        Close();
        File.Delete(PathName);
    });

    private static byte[] Line(PendingFrame f) =>
        Encoding.UTF8.GetBytes($"+{f.At.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)}\t{f.Json.ReplaceLineEndings(" ")}\n");

    private void Append(byte[] line)
    {
        _file!.Write(line);
        _file.Flush(true); // on the disk itself: it is there for power cuts
    }

    private void Close()
    {
        var f = _file;
        _file = null;
        f?.Dispose();
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!_failed) Log.Write("live: the waiting snapshots are not kept on the disk: " + e.Message); // (tried again every second)
            _failed = true;
            // a journal that misses a line would bring back tables the site has already
            try { Close(); } catch (IOException) { /* the disk is full */ }
            try { File.Delete(PathName); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { /* locked */ }
        }
    }
}
