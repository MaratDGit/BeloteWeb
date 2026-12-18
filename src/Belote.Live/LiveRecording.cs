using System.Text.Json;

namespace Belote.Live;

/// <summary>Reads a recording (<c>data/live/&lt;game&gt;.jsonl</c>: one <c>{t, user, snapshot}</c> per line) into frames. Pure: the lines are passed in.</summary>
public static class LiveRecording
{
    public static IReadOnlyList<TableFrame> Frames(IEnumerable<string> lines, IReadOnlyDictionary<string, string> labels)
    {
        var frames = new List<TableFrame>();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (!root.TryGetProperty("snapshot", out var snap) || snap.ValueKind != JsonValueKind.Object) continue;
                var time = root.TryGetProperty("t", out var t) && t.TryGetDateTimeOffset(out var dt) ? dt : DateTimeOffset.MinValue;
                frames.Add(TableFrame.Parse(snap, time, labels));
            }
            catch (JsonException)
            {
                // a torn last line (the server stopped while writing): skip it
            }
        }
        return frames;
    }

    public static LiveGame Recognize(IEnumerable<string> lines, IReadOnlyDictionary<string, string> labels) =>
        LiveRecognizer.Recognize(Frames(lines, labels));

    /// <summary>The recording recognised, and every place the recognition could not handle (<see cref="LiveIssues"/>).</summary>
    public static (LiveGame Game, IReadOnlyList<LiveIssue> Issues) Analyze(IEnumerable<string> lines, IReadOnlyDictionary<string, string> labels)
    {
        var frames = Frames(lines, labels);
        var game = LiveRecognizer.Recognize(frames);
        return (game, LiveIssues.Find(game, frames));
    }
}
