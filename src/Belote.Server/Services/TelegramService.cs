using System.Net.Http.Json;
using System.Text.Json;
using Belote.Server.Games;

namespace Belote.Server.Services;

/// <summary>
/// The Telegram bot: sends a short result after every finished match and listens for the keyword that opens the tunnel.
/// The bot token and keyword come from the settings (<see cref="IntegrationSettings"/>); the chat is bound by the keyword.
/// </summary>
public sealed class TelegramService(IntegrationSettings settings, TunnelService tunnel, ILogger<TelegramService> log) : BackgroundService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };
    private long _offset;
    private string _tokenSeen = "";

    private static string Api(string token, string method) => $"https://api.telegram.org/bot{token}/{method}";

    public async Task<string?> SendAsync(string text, string? chatId = null, CancellationToken ct = default)
    {
        var d = settings.Get();
        chatId ??= d.TelegramChatId;
        if (d.TelegramToken.Length == 0 || chatId.Length == 0) return "Бот или чат не настроены.";
        try
        {
            using var res = await Http.PostAsJsonAsync(Api(d.TelegramToken, "sendMessage"), new { chat_id = chatId, text, disable_web_page_preview = true }, ct);
            if (res.IsSuccessStatusCode) return null;
            var body = await res.Content.ReadAsStringAsync(ct);
            log.LogWarning("Telegram sendMessage failed: {Status} {Body}", (int)res.StatusCode, body);
            return $"Telegram ответил {(int)res.StatusCode}.";
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Telegram sendMessage failed");
            return "Не удалось связаться с Telegram.";
        }
    }

    /// <summary>One line about a finished match, sent to the bound chat (if notifications are on).</summary>
    public void NotifyFinished(GameRecord g)
    {
        var d = settings.Get();
        if (!d.TelegramNotify || d.TelegramToken.Length == 0 || d.TelegramChatId.Length == 0) return;
        string Name(int i) => g.Seats[i].Name ?? "игрок";
        var winner = g.Winner is { } w ? $"победил {Name(w)}" : "без победителя";
        var reason = g.EndReason is { } r && r != "score" ? $" ({EndReasonText(r)})" : "";
        var text = $"🏁 {Name(0)} {g.Scores[0]} : {g.Scores[1]} {Name(1)} — {winner}{reason}\nдо {g.TargetScore} · раздач: {g.Hands}";
        _ = SendAsync(text);
    }

    private static string EndReasonText(string r) => r switch
    {
        "timeout" => "вышло время",
        "disconnect" => "игрок не вернулся",
        "resign" => "игрок сдался",
        _ => r,
    };

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var d = settings.Get();
            if (d.TelegramToken.Length == 0)
            {
                await Delay(3, stop);
                continue;
            }
            if (d.TelegramToken != _tokenSeen)
            {
                _tokenSeen = d.TelegramToken;
                _offset = 0;
            }
            try
            {
                using var res = await Http.GetAsync(Api(d.TelegramToken, $"getUpdates?timeout=25&offset={_offset}&allowed_updates=%5B%22message%22%5D"), stop);
                if (!res.IsSuccessStatusCode)
                {
                    await Delay(10, stop);
                    continue;
                }
                using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(stop), cancellationToken: stop);
                foreach (var u in doc.RootElement.GetProperty("result").EnumerateArray())
                {
                    _offset = u.GetProperty("update_id").GetInt64() + 1;
                    if (!u.TryGetProperty("message", out var m) || !m.TryGetProperty("text", out var t)) continue;
                    await OnMessage(m.GetProperty("chat").GetProperty("id").GetInt64().ToString(), t.GetString() ?? "", stop);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                log.LogDebug(ex, "Telegram polling failed");
                await Delay(10, stop);
            }
        }
    }

    private static async Task Delay(int seconds, CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(seconds), ct); } catch (OperationCanceledException) { }
    }

    private async Task OnMessage(string chat, string text, CancellationToken ct)
    {
        var d = settings.Get();
        if (d.TelegramKeyword.Length == 0 || !text.Trim().Equals(d.TelegramKeyword, StringComparison.OrdinalIgnoreCase)) return;
        if (d.TelegramChatId.Length == 0)
        {
            settings.Update(x => x.TelegramChatId = chat);
            await SendAsync("✅ Чат привязан: сюда приходят результаты партий.", chat, ct);
        }
        else if (d.TelegramChatId != chat) return; // somebody else who guessed the word

        await SendAsync("⏳ Открываю туннель…", chat, ct);
        var s = await tunnel.StartAsync(d.TunnelMinutes);
        var expires = s.ExpiresAt is { } at ? $"\nОткрыт до {at.ToLocalTime():HH:mm}." : "";
        await SendAsync(s.Url is { } url ? $"🌐 {url}{expires}" : $"⚠️ {s.Error ?? "Туннель не открылся."}", chat, ct);
    }
}
