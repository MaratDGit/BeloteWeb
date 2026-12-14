using System.Text.Json;
using Belote.Engine;

namespace Belote.Arena;

/// <summary>
/// Progress file of a run (<c>--save PATH</c>): a header line describing the run, then one JSON line per finished pair,
/// written and flushed as soon as the pair ends. Started again with the same file and the same settings, the run skips
/// the pairs already in it, so a crash or power cut loses at most the pairs that were being played. A half-written last
/// line (power cut mid-write) is ignored. The number of pairs is not part of the run: a finished run can be extended by
/// starting it again with a larger <c>--pairs</c>.
/// </summary>
public sealed class Checkpoint : IDisposable
{
    private sealed record Header(string A, string B, string Mode, ulong FirstSeed, RuleSet Rules);
    private sealed record PairLine(int Index, GameRecord First, GameRecord Second);

    private static readonly JsonSerializerOptions Json = new();

    private readonly StreamWriter _writer;
    private readonly Lock _lock = new();

    /// <summary>Pairs already played (index = seed − first seed).</summary>
    public IReadOnlyDictionary<int, (GameRecord First, GameRecord Second)> Done { get; }

    private Checkpoint(StreamWriter writer, Dictionary<int, (GameRecord, GameRecord)> done)
    {
        _writer = writer;
        Done = done;
    }

    public static Checkpoint Open(string path, BotSpec a, BotSpec b, ArenaMode mode, ulong firstSeed, RuleSet rules)
    {
        var header = new Header(a.Label, b.Label, mode.ToString(), firstSeed, rules);
        var headerJson = JsonSerializer.Serialize(header, Json);
        var done = new Dictionary<int, (GameRecord, GameRecord)>();

        if (File.Exists(path) && new FileInfo(path).Length > 0)
        {
            var lines = File.ReadAllLines(path);
            var saved = JsonSerializer.Deserialize<Header>(lines[0], Json);
            if (saved is null || JsonSerializer.Serialize(saved, Json) != headerJson)
                throw new ArgumentException(saved is null
                    ? $"{path} is not an arena progress file."
                    : $"{path} belongs to another run ({saved.A} vs {saved.B}, mode {saved.Mode}, seed {saved.FirstSeed}, " +
                      $"target {saved.Rules.TargetScore}). Use the same bots and options, or another --save file.");
            var validLength = lines[0].Length + Environment.NewLine.Length;
            foreach (var line in lines.Skip(1))
            {
                PairLine? p;
                try { p = JsonSerializer.Deserialize<PairLine>(line, Json); }
                catch (JsonException) { break; } // the last line was cut off by a power cut: drop it and what follows
                if (p is null) break;
                done[p.Index] = (p.First, p.Second);
                validLength += line.Length + Environment.NewLine.Length;
            }
            // Cut a broken tail, and make sure the next line starts on a line of its own.
            bool endsWithNewLine;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite))
            {
                fs.SetLength(Math.Min(fs.Length, validLength));
                fs.Seek(-1, SeekOrigin.End);
                endsWithNewLine = fs.ReadByte() == '\n';
            }
            var writer = new StreamWriter(path, append: true);
            if (!endsWithNewLine) writer.WriteLine();
            return new Checkpoint(writer, done);
        }

        var fresh = new StreamWriter(path, append: false);
        fresh.WriteLine(headerJson);
        fresh.Flush();
        return new Checkpoint(fresh, done);
    }

    /// <summary>
    /// Reads a progress file without touching it (for <c>--merge</c>): the two bots, the mode and every finished pair.
    /// A half-written last line is ignored.
    /// </summary>
    public static (string A, string B, ArenaMode Mode, List<(GameRecord First, GameRecord Second)> Pairs) Load(string path)
    {
        var lines = File.ReadAllLines(path);
        var header = lines.Length > 0 ? JsonSerializer.Deserialize<Header>(lines[0], Json) : null;
        if (header is null) throw new ArgumentException($"{path} is not an arena progress file.");
        var pairs = new List<(GameRecord, GameRecord)>();
        foreach (var line in lines.Skip(1))
        {
            PairLine? p;
            try { p = JsonSerializer.Deserialize<PairLine>(line, Json); }
            catch (JsonException) { break; }
            if (p is null) break;
            pairs.Add((p.First, p.Second));
        }
        return (header.A, header.B, Enum.Parse<ArenaMode>(header.Mode), pairs);
    }

    /// <summary>Records a finished pair; safe to call from parallel games.</summary>
    public void Add(int index, GameRecord first, GameRecord second)
    {
        var line = JsonSerializer.Serialize(new PairLine(index, first, second), Json);
        lock (_lock)
        {
            _writer.WriteLine(line);
            _writer.Flush();
        }
    }

    public void Dispose() => _writer.Dispose();
}
