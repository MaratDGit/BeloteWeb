using System.Net;

namespace Belote.Agent;

/// <summary>
/// The table of created games in the hall of the other site (who waits, who plays, score, stake): read twice a second by
/// <see cref="LiveReader"/> in the same frames as the card table, and sent here when it changed (or every few seconds, so the
/// site knows it is alive). The person's own history of games on that page
/// gives the opponents' IDs of the past games. Only the newest table matters: nothing is queued, except a popup that names a player (who joined the
/// person's table: the opponent of the next game), which is kept until the site took it. The row whose «watch» button the person
/// pressed is remembered by the page script (a listener that only looks) and sent for a while: it names the players of the watched game. Read only: nothing is clicked in the page.
/// </summary>
public sealed class HallReader(SiteClient site)
{
    private const long ReadEveryMs = 500;
    private const long HeartbeatMs = 4000;

    private string? _sent;
    private long _readAt;
    private long _lastPost;
    private long _retryAt;
    private bool _sending;
    private bool _failed;
    private string? _popup;
    private long _popupAt;
    private string? _logged;

    /// <summary>
    /// The page script: the table as a JSON string, or "null" when it is not on the page. Texts stay as the page has them
    /// (Armenian; our site translates them). <c>filters</c>: the switches that are on, since they hide games from the table.
    /// </summary>
    public const string Script = """
(() => {
  // the person's history of games is a table-lobby too: other columns, so it is read apart
  const table = document.querySelector('table.table-lobby:not(.table-history)');
  const text = (e, n = 60) => e ? e.textContent.replace(/\s+/g, ' ').trim().slice(0, n) : '';
  const rowOf = tr => {
    const c = tr.cells;
    return {
      status: tr.getAttribute('data-status') || '',
      type: text(c[0]), time: text(c[1]), target: text(c[2]),
      player1: text(c[3]), score: text(c[4]), player2: text(c[5]),
      conditions: [...c[6].querySelectorAll('.tooltip-wrapper')].slice(0, 12).map(w => {
        const i = w.querySelector('i');
        return { icon: ((i && i.getAttribute('class')) || '').split(' ').find(x => x.startsWith('icon-')) || '', text: text(w) };
      }),
      stake: text(c[7]),
    };
  };
  // the person presses «watch» in the row of a game being played (status 4): the card table that opens says only P1 and P2
  if (!window.__beloteWatch) {
    window.__beloteWatch = { row: null };
    document.addEventListener('click', e => {
      const b = e.target instanceof Element && e.target.closest('button');
      const tr = b && !b.disabled && b.closest('table.table-lobby:not(.table-history) tbody tr[data-status="4"]');
      if (!tr || tr.cells.length < 8) return;
      const r = rowOf(tr);
      window.__beloteWatch.row = { at: Date.now(), player1: r.player1, player2: r.player2, score: r.score, stake: r.stake };
    }, true);
  }
  const pressed = window.__beloteWatch.row;
  const watched = pressed && Date.now() - pressed.at < 30000 ? { watched: pressed } : {};
  // popups (the one that says who wants to play names a player): text by text node, so a number next to the ID does not stick to it
  const heads = [...document.querySelectorAll('.popup-header')].map(h => h.parentElement);
  const popups = [];
  for (const box of [...(heads.length ? heads : document.querySelectorAll('.popup-draggable-container')), ...document.querySelectorAll('.notification-launcher')]) {
    const parts = [], w = document.createTreeWalker(box, NodeFilter.SHOW_TEXT);
    for (let n; (n = w.nextNode()) && parts.length < 60;) if (n.nodeValue.trim()) parts.push(n.nodeValue.trim());
    const ids = [...new Set(parts.flatMap(p => p.match(/\b(?:\d{6,12}\/\d{1,3}|\d{9,12})\b/g) || []))].slice(0, 6);
    if (popups.length < 5) popups.push({ title: text(box.querySelector('.popup-title, h5')), buttons: box.querySelectorAll('button').length, ids, text: parts.join(' | ').slice(0, 800) });
  }
  // stake («Դրույք») and win («Հաղթանակ», «-» = lost) by their headings, the lucky spin («Հաջողակ պտույտ», «x4/7680») after the win
  const heads2 = [...document.querySelectorAll('table.table-history thead th')].map(h => text(h));
  const col = (name, otherwise) => { const i = heads2.findIndex(h => h.startsWith(name)); return i < 0 ? otherwise : i; };
  const stakeAt = col('Դրույք', 3), winAt = col('Հաղթանակ', 4), spinAt = col('Հաջողակ պտույտ', 5);
  const history = [...document.querySelectorAll('table.table-history tbody tr')].slice(0, 200).map(tr => {
    const cells = [...tr.cells].map(c => text(c));
    return { game: cells.find(c => /^\d{6,12}$/.test(c)), opponent: cells.find(c => /^\d{6,12}\/\d{1,3}$/.test(c)), stake: cells[stakeAt], win: cells[winAt], spin: cells[spinAt] };
  }).filter(h => h.game && h.opponent);
  if (!table && history.length) return JSON.stringify({ history, popups, ...watched });
  if (!table) return popups.length || watched.watched ? JSON.stringify({ popups, ...watched }) : 'null';
  const rows = [];
  for (const tr of table.querySelectorAll('tbody tr')) {
    if (tr.cells.length < 8 || rows.length >= 300) continue;
    rows.push(rowOf(tr));
  }
  const on = [...document.querySelectorAll('.quick-filter button.active')].map(text);
  for (const b of table.querySelectorAll('thead .checkbox-container.checked')) on.push(text(b));
  const n = parseInt(text(document.querySelector('.players-count .count')), 10);
  return JSON.stringify({ tables: Number.isFinite(n) ? n : null, filters: [...new Set(on)].filter(Boolean).slice(0, 30), rows, popups, ...watched });
})()
""";

    /// <summary>Is it time to read the table again? (true twice a second)</summary>
    public bool Due()
    {
        var now = Environment.TickCount64;
        if (now < _readAt) return false;
        _readAt = now + ReadEveryMs;
        return true;
    }

    /// <summary>What popups were seen (each once), to check the reading when an opponent's ID is missing.</summary>
    private void LogPopups(string json)
    {
        if (!json.Contains("\"buttons\":")) return;
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var line = string.Join("; ", doc.RootElement.GetProperty("popups").EnumerateArray().Select(p => $"«{p.GetProperty("title")}» buttons {p.GetProperty("buttons")} ids {p.GetProperty("ids")}"));
        if (line == _logged) return;
        _logged = line;
        Log.Write("hall popup: " + line);
    }

    /// <summary>The table as it is now; sent when it changed or the heartbeat is due.</summary>
    public async void Post(string json)
    {
        var now = Environment.TickCount64;
        if (json.Contains("\"buttons\":"))
        {
            _popup = json;
            _popupAt = now;
        }
        else if (_popup is not null && now - _popupAt < 60_000) json = _popup; // closed before it was sent: it goes first
        if (_sending || now < _retryAt || (json == _sent && now - _lastPost < HeartbeatMs)) return;
        _sending = true;
        try
        {
            await site.HallAsync(json);
            _sent = json;
            LogPopups(json);
            if (_popup == json) _popup = null;
            _lastPost = Environment.TickCount64;
            if (_failed) Log.Write("hall: the site answers again");
            _failed = false;
        }
        catch (Exception ex)
        {
            if (!_failed) Log.Write($"hall: cannot send ({ex.GetType().Name})");
            _failed = true;
            // an older site does not know the hall yet: ask seldom
            _retryAt = Environment.TickCount64 + (ex is HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed } ? 60_000 : 2000);
        }
        finally
        {
            _sending = false;
        }
    }
}
