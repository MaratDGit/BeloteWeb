using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Belote.Agent;

/// <summary>
/// A minimal Chrome DevTools Protocol client: one request at a time over the target's WebSocket (no events are subscribed).
/// Only <c>Runtime.evaluate</c> is needed to read the game frame's page (cards, texts); nothing is clicked or typed.
/// </summary>
public sealed class CdpClient : IDisposable
{
    private readonly ClientWebSocket _ws = new();
    private int _id;

    public bool Open => _ws.State == WebSocketState.Open;

    public static async Task<CdpClient> ConnectAsync(string url, CancellationToken ct)
    {
        var c = new CdpClient();
        await c._ws.ConnectAsync(new Uri(url), ct);
        return c;
    }

    /// <summary>Runs a JavaScript expression (in the page, or in the execution context given) and returns its string value (null on an error).</summary>
    public async Task<string?> EvaluateStringAsync(string expression, TimeSpan timeout, int? contextId = null)
    {
        var res = await CallAsync("Runtime.evaluate", contextId is { } c ? new { expression, returnByValue = true, contextId = c } : new { expression, returnByValue = true }, timeout);
        return res is { } r && r.TryGetProperty("result", out var inner) && inner.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    /// <summary>One protocol call; returns its <c>result</c> object, or null when the browser answered with an error.</summary>
    /// <param name="sessionId">A target session on the browser connection (<c>Target.attachToTarget</c> with flatten), or null.</param>
    public async Task<JsonElement?> CallAsync(string method, object parameters, TimeSpan timeout, string? sessionId = null)
    {
        using var cts = new CancellationTokenSource(timeout);
        var id = ++_id;
        var req = sessionId is null
            ? JsonSerializer.SerializeToUtf8Bytes(new { id, method, @params = parameters })
            : JsonSerializer.SerializeToUtf8Bytes(new { id, method, @params = parameters, sessionId });
        await _ws.SendAsync(req, WebSocketMessageType.Text, true, cts.Token);
        var buffer = new byte[64 * 1024];
        while (true)
        {
            using var ms = new MemoryStream();
            WebSocketReceiveResult r;
            do
            {
                r = await _ws.ReceiveAsync(buffer, cts.Token);
                if (r.MessageType == WebSocketMessageType.Close) throw new WebSocketException("closed");
                ms.Write(buffer, 0, r.Count);
            } while (!r.EndOfMessage);
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
            if (!doc.RootElement.TryGetProperty("id", out var rid) || rid.GetInt32() != id) continue; // an event, not our answer
            if (doc.RootElement.TryGetProperty("error", out var err)) Log.Write($"cdp: {method} failed: {err}");
            return doc.RootElement.TryGetProperty("result", out var res) ? res.Clone() : null;
        }
    }

    public void Dispose() => _ws.Dispose();
}
