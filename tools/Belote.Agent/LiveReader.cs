using System.Text.Json;

namespace Belote.Agent;

/// <summary>
/// Reads the card table of the game in the agent's Chrome and posts it to the site (the real-time mirror). Every tick:
/// find the frames of the games provider (from Chrome's tab list), run <see cref="SnapshotScript"/> in each, take the one that
/// shows cards, and give its snapshot to <see cref="LiveSender"/> when it changed (which sends it, keeps it while the site is
/// away, and repeats the last one every few seconds, so the site knows it is alive).
/// The snapshot is the cards (a fingerprint of the drawn corner symbols, position, face-down or not) and the visible texts;
/// a face-down card is reported without any fingerprint. The drawing of a card is sent once, when the site asks for it.
/// Nothing is clicked or changed in the page.
/// </summary>
public sealed class LiveReader(SiteClient site)
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMilliseconds(900) };
    private readonly Dictionary<string, CdpClient> _conns = [];
    private readonly Dictionary<string, int> _contexts = []; // "target/frame" -> execution context of our isolated world
    private string _lastSig = "";
    private bool _live;
    private readonly LiveSender _sender = new(site);
    private readonly HallReader _hall = new(site);

    public bool Live => _live;
    /// <summary>A changed table was sent to the site (on the UI thread): the desktop bot asks for the hands at once.</summary>
    public event Action? Sent
    {
        add => _sender.Sent += value;
        remove => _sender.Sent -= value;
    }
    /// <summary>Changed tables the site does not have yet (the link is lost or slow).</summary>
    public int Waiting => _sender.Waiting;

    /// <summary>The page script: the snapshot as a JSON string, or "null" when no card is on the page.</summary>
    public const string SnapshotScript = """
(() => {
  const els = [...document.querySelectorAll('.card-wrapper')];
  if (!els.length) return 'null';
  const H = s => { let h = 5381; for (let i = 0; i < s.length; i++) h = ((h << 5) + h + s.charCodeAt(i)) | 0; return (h >>> 0).toString(16); };
  const shown = e => { const cs = getComputedStyle(e); return cs.display !== 'none' && cs.visibility !== 'hidden' && +cs.opacity > 0.02; };
  window.__sprites = window.__sprites || {};
  const cards = [];
  for (const el of els) {
    const r = el.getBoundingClientRect();
    if (r.width < 4 || r.height < 4) continue;
    const svg = el.querySelector('svg');
    // the page draws no face for a hidden card (class "flipped", no svg), so the face-down test is the page's own
    const faceDown = !svg || el.classList.contains('flipped');
    let fp = null;
    if (!faceDown && svg) {
      const corner = [...svg.querySelectorAll('path')].filter(p => (p.getAttribute('fill') || '').startsWith('url(')).map(p => p.getAttribute('d')).join('|');
      fp = H(corner);
      if (!window.__sprites[fp]) window.__sprites[fp] = svg.outerHTML;
    }
    let p = el.parentElement; const cls = [];
    for (let i = 0; i < 5 && p; i++, p = p.parentElement) cls.push(typeof p.className === 'string' ? p.className.split(' ').filter(Boolean).slice(0, 4).join('.') : '');
    cards.push({ fp, x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height), back: faceDown, cls: cls.join('<') });
  }
  const texts = [];
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  let n;
  while ((n = walker.nextNode()) && texts.length < 80) {
    const s = n.nodeValue.replace(/\s+/g, ' ').trim();
    const e = n.parentElement;
    if (!s || !e || !shown(e) || e.closest('svg,script,style')) continue;
    const r = e.getBoundingClientRect();
    if (r.width < 2 || r.height < 2 || r.bottom < 0 || r.right < 0 || r.x > innerWidth || r.y > innerHeight) continue;
    texts.push({ s: s.slice(0, 60), x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height), cls: typeof e.className === 'string' ? e.className.split(' ').filter(Boolean).slice(0, 3).join('.') : '' });
  }
  // the match score bar on the left: a number per side and the name above / below it (e.g. Armenian "Ես" = I, "Դուք" = you, or P1 / P2)
  const bar = cls => {
    const t = texts.find(x => x.cls.split('.').includes(cls) && /^\d+$/.test(x.s));
    if (!t) return null;
    const near = texts.filter(x => x !== t && !/^\d+$/.test(x.s) && !x.cls && Math.abs(x.y - t.y) <= 60 && Math.abs((x.x + x.w / 2) - (t.x + t.w / 2)) <= 40)
      .sort((a, b) => Math.abs(a.y - t.y) - Math.abs(b.y - t.y))[0];
    return { n: +t.s, name: near ? near.s : null };
  };
  const score = { bottom: bar('scoreBar_player-score'), top: bar('scoreBar_opponent-score') };
  // Pictures that are not cards: the trump suit chosen in round 2 is not in any text, so every element whose class speaks of a
  // trump / suit and every picture in a bubble's box is kept (class, place, picture file or svg fingerprint; the svg is sent
  // like a card's drawing), to learn which one shows the trump.
  const marks = [];
  const markEls = new Set([...document.querySelectorAll('[class*="trump" i],[class*="suit" i],[class*="koz" i],[class*="ghoz" i]')]);
  for (const t of document.querySelectorAll('.notification-text')) {
    const box = t.parentElement && t.parentElement.parentElement;
    if (box) for (const e of box.querySelectorAll('img,svg,[style*="background-image"]')) markEls.add(e);
  }
  for (const e of markEls) {
    if (marks.length >= 20) break;
    if (e.closest('.card-wrapper') || e.querySelector('.card-wrapper') || (e.closest('svg') && e.closest('svg') !== e) || !shown(e)) continue;
    const r = e.getBoundingClientRect();
    if (r.width < 2 || r.height < 2) continue;
    const bg = getComputedStyle(e).backgroundImage;
    const url = e.tagName === 'IMG' ? e.currentSrc || e.src : bg && bg !== 'none' ? bg : '';
    const u = url.replace(/^url\(["']?/, '').replace(/["']?\)$/, '');
    const src = u.startsWith('data:') ? 'data:' + H(u) : u.split(/[?#]/)[0].split('/').filter(Boolean).pop() || '';
    const svg = e.tagName.toLowerCase() === 'svg' ? e : e.querySelector('svg');
    let fp = null;
    if (svg) { fp = H(svg.outerHTML); if (!window.__sprites[fp]) window.__sprites[fp] = svg.outerHTML; }
    const cn = e.getAttribute('class') || '';
    const pc = e.parentElement ? (e.parentElement.getAttribute('class') || '') : '';
    marks.push({ cls: cn.split(' ').filter(Boolean).slice(0, 4).join('.') + '<' + pc.split(' ').filter(Boolean).slice(0, 3).join('.'), x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height), src: src.slice(0, 80), fp });
  }
  const game = new URLSearchParams(location.search).get('gameId');
  const guest = !!document.querySelector('.guest-mode');
  const body = JSON.stringify({ vw: innerWidth, vh: innerHeight, cards, texts, marks });
  return JSON.stringify({ sig: H(body.replace(/"x":\d+,"y":\d+/g, m => m.replace(/\d+/g, v => Math.round(v / 8)))), game, guest, score, vw: innerWidth, vh: innerHeight, cards, texts, marks });
})()
""";

    private static string SpriteScript(IEnumerable<string> fps) =>
        $"JSON.stringify(Object.fromEntries({JsonSerializer.Serialize(fps)}.map(f => [f, (window.__sprites || {{}})[f]]).filter(x => x[1])))";

    public async Task TickAsync()
    {
        _sender.Pump();
        var targets = await FrameTargetsAsync();
        if (targets is null) return;

        // forget closed targets
        foreach (var gone in _conns.Keys.Except(targets.Select(t => t.Id)).ToList())
        {
            _conns[gone].Dispose();
            _conns.Remove(gone);
        }

        string? best = null;
        CdpClient? bestConn = null;
        int? bestCtx = null;
        var bestCards = 0;
        var hallDue = _hall.Due();
        string? hall = null;
        foreach (var t in targets)
        {
            try
            {
                if (!_conns.TryGetValue(t.Id, out var c) || !c.Open)
                {
                    c?.Dispose();
                    using var cts = new CancellationTokenSource(2000);
                    _conns[t.Id] = c = await CdpClient.ConnectAsync(t.Ws, cts.Token);
                    foreach (var k in _contexts.Keys.Where(k => k.StartsWith(t.Id + "/")).ToList()) _contexts.Remove(k);
                }
                // The table is a frame of its own inside the hall page (same process, so no target of its own): every frame of the
                // games provider in this target is read through an isolated world of that frame.
                foreach (var frameId in await FrameIdsAsync(c))
                {
                    var key = t.Id + "/" + frameId;
                    if (!_contexts.TryGetValue(key, out var ctx))
                    {
                        var w = await c.CallAsync("Page.createIsolatedWorld", new { frameId, worldName = "belote-agent", grantUniveralAccess = true }, TimeSpan.FromSeconds(2));
                        if (w is not { } wr || !wr.TryGetProperty("executionContextId", out var cid)) continue;
                        _contexts[key] = ctx = cid.GetInt32();
                    }
                    var json = await c.EvaluateStringAsync(SnapshotScript, TimeSpan.FromSeconds(2), ctx);
                    if (json is null)
                    {
                        _contexts.Remove(key); // the frame navigated: a new world next time
                        continue;
                    }
                    // the hall's table of created games is on the page around the card table
                    if (hallDue && hall is null && await c.EvaluateStringAsync(HallReader.Script, TimeSpan.FromSeconds(2), ctx) is { } h && h != "null") hall = h;
                    if (json == "null") continue;
                    var n = Count(json);
                    if (n > bestCards)
                    {
                        best = json;
                        bestConn = c;
                        bestCtx = ctx;
                        bestCards = n;
                    }
                }
            }
            catch
            {
                if (_conns.Remove(t.Id, out var dead)) dead.Dispose();
            }
        }

        if (hall is not null) _hall.Post(hall);
        if (best is null)
        {
            Closed();
            return;
        }

        using var doc = JsonDocument.Parse(best);
        var sig = doc.RootElement.GetProperty("sig").GetString() ?? "";
        if (!_live) Log.Write($"live: table seen, {bestCards} cards");
        _live = true;
        if (sig != _lastSig)
        {
            _lastSig = sig;
            _sender.Add(best);
        }
        // the drawings are read here, not by the sender: a CDP connection takes one request at a time
        if (_sender.TakeNeeded() is { Count: > 0 } need && bestConn is not null)
        {
            var sprites = await bestConn.EvaluateStringAsync(SpriteScript(need), TimeSpan.FromSeconds(3), bestCtx);
            if (sprites is { Length: > 2 })
            {
                try { await site.SpritesAsync(sprites); }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { /* the site asks again */ }
            }
        }
    }

    /// <summary>The agent is closing.</summary>
    public void Save() => _sender.Save();

    /// <summary>No game frame is open: the table is closed, but snapshots may still wait for the site.</summary>
    public void Idle()
    {
        Closed();
        _sender.Pump();
    }

    private void Closed()
    {
        if (!_live) return;
        _live = false;
        _lastSig = "";
        _sender.Close();
        Log.Write("live: table closed");
    }

    private static int Count(string json)
    {
        using var d = JsonDocument.Parse(json);
        return d.RootElement.GetProperty("cards").GetArrayLength();
    }

    /// <summary>Ids of the frames of the games provider in this target's frame tree (the target's own page and its child frames).</summary>
    private static async Task<List<string>> FrameIdsAsync(CdpClient c)
    {
        var ids = new List<string>();
        if (await c.CallAsync("Page.getFrameTree", new { }, TimeSpan.FromSeconds(2)) is not { } r || !r.TryGetProperty("frameTree", out var tree)) return ids;
        void Walk(JsonElement n)
        {
            var f = n.GetProperty("frame");
            if (Uri.TryCreate(f.GetProperty("url").GetString(), UriKind.Absolute, out var u) && u.Host.EndsWith("skillgames-p2p.bet")) ids.Add(f.GetProperty("id").GetString()!);
            if (n.TryGetProperty("childFrames", out var kids)) foreach (var k in kids.EnumerateArray()) Walk(k);
        }
        Walk(tree);
        return ids;
    }

    private sealed record Target(string Id, string Ws);

    /// <summary>Frames and tabs of the games provider in the agent's Chrome (the table may be a nested frame).</summary>
    private async Task<List<Target>?> FrameTargetsAsync()
    {
        try
        {
            using var doc = JsonDocument.Parse(await _http.GetStringAsync($"http://127.0.0.1:{ChromeLauncher.DebugPort}/json"));
            var list = new List<Target>();
            foreach (var t in doc.RootElement.EnumerateArray())
            {
                var type = t.TryGetProperty("type", out var ty) ? ty.GetString() : null;
                if (type is not ("page" or "iframe")) continue;
                if (!Uri.TryCreate(t.GetProperty("url").GetString(), UriKind.Absolute, out var u) || !u.Host.EndsWith("skillgames-p2p.bet")) continue;
                if (t.TryGetProperty("webSocketDebuggerUrl", out var ws) && ws.GetString() is { Length: > 0 } w) list.Add(new Target(t.GetProperty("id").GetString()!, w));
            }
            return list;
        }
        catch
        {
            return null; // Chrome of the agent is not running
        }
    }
}
