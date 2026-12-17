import { useEffect, useRef, useState } from 'react'
import { api, type LiveFrame, type LiveInfo, type LiveRecording, type LiveRecordingData, type LiveSnapshot } from './api'

const RANKS = ['9', '10', 'J', 'Q', 'K', 'A']
const SUITS: [string, string][] = [['C', '♣'], ['D', '♦'], ['H', '♥'], ['S', '♠']]
const prettyCode = (c: string) => c.slice(0, -1) + (SUITS.find(([k]) => k === c.slice(-1))?.[1] ?? '')
const isRed = (c: string) => c.endsWith('D') || c.endsWith('H')

type Tab = 'live' | 'games'

/**
 * «Прямой эфир» has two tabs. «Прямой эфир» (the default): the table of the game on the air now, read by the desktop agent in its
 * Chrome and drawn at the same places. «Партии»: the saved games, the list on the left and the selected game replayed on the right.
 * Cards the site has not been told the name of yet are marked: the admin clicks one and says which card it is (once per card).
 */
export function LivePage({ isAdmin }: { isAdmin: boolean }) {
  const [tab, setTab] = useState<Tab>('live')
  const [sessions, setSessions] = useState<LiveInfo[]>([])
  const [recordings, setRecordings] = useState<LiveRecording[]>([])
  const [liveId, setLiveId] = useState<string>()
  const [game, setGame] = useState<string>()
  const [labels, setLabels] = useState<Record<string, string>>({})
  const [pick, setPick] = useState<string>() // fingerprint being named
  const [error, setError] = useState<string>()

  // who is on the air, and the saved games
  useEffect(() => {
    let stop = false
    const tick = () => {
      api
        .liveList()
        .then((l) => {
          if (stop) return
          setSessions(l)
          setLiveId((cur) => (cur && l.some((s) => s.id === cur) ? cur : (l.find((s) => s.live) ?? l[0])?.id))
        })
        .catch((e) => setError(String(e.message ?? e)))
      api.liveRecordings().then((r) => !stop && setRecordings(r)).catch(() => {})
    }
    tick()
    const t = setInterval(tick, 3000)
    return () => {
      stop = true
      clearInterval(t)
    }
  }, [])

  async function name(code: string | null) {
    if (!pick) return
    try {
      await api.liveLabel(pick, code)
      setLabels((l) => {
        const n = { ...l }
        if (code) n[pick] = code
        else delete n[pick]
        return n
      })
    } catch (e) {
      setError(String((e as Error).message ?? e))
    }
    setPick(undefined)
  }

  const onPick = isAdmin ? setPick : undefined

  return (
    <div className="stack">
      <div className="bot-choice">
        <button type="button" className={`chip ${tab === 'live' ? 'on' : ''}`} onClick={() => setTab('live')}>
          Прямой эфир{sessions.some((s) => s.live) ? ' ●' : ''}
        </button>
        <button type="button" className={`chip ${tab === 'games' ? 'on' : ''}`} onClick={() => setTab('games')}>
          Партии ({recordings.length})
        </button>
      </div>
      {error && (
        <div className="form-error" onClick={() => setError(undefined)}>
          {error}
        </div>
      )}

      {tab === 'live' && (
        <section className="panel">
          {sessions.length === 0 ? (
            <div className="muted">Пока никто не в эфире. Запустите агента, откройте в его Chrome Totogaming и сядьте за стол (или смотрите игру).</div>
          ) : (
            <div className="stack">
              {sessions.length > 1 && (
                <div className="bot-choice">
                  {sessions.map((s) => (
                    <button key={s.id} type="button" className={`chip ${liveId === s.id ? 'on' : ''}`} onClick={() => setLiveId(s.id)}>
                      {s.user} {s.live ? '● в эфире' : '○ не в эфире'}
                    </button>
                  ))}
                </div>
              )}
              {liveId && <LiveView key={liveId} id={liveId} labels={labels} setLabels={setLabels} onPick={onPick} isAdmin={isAdmin} />}
            </div>
          )}
        </section>
      )}

      {tab === 'games' && (
        <div className="live-layout">
          <section className="panel live-list">
            <h3>Партии</h3>
            {recordings.length === 0 && <div className="muted small">Записей пока нет: партия сохраняется, пока агент видит стол.</div>}
            {recordings.map((r) => (
              <button key={r.game} type="button" className={`live-item ${game === r.game ? 'on' : ''}`} onClick={() => setGame(r.game)}>
                <b>{r.game}</b>
                <span className="muted small">
                  {r.user} · {new Date(r.first).toLocaleString('ru-RU', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })} · {r.frames} кадров
                </span>
              </button>
            ))}
          </section>
          <section className="panel live-game">
            {game ? <Replay key={game} game={game} labels={labels} onPick={onPick} isAdmin={isAdmin} /> : <div className="muted">Выберите партию слева.</div>}
          </section>
        </div>
      )}

      {pick && (
        <div className="modal-backdrop" onMouseDown={(e) => e.target === e.currentTarget && setPick(undefined)}>
          <div className="modal" role="dialog" aria-label="Какая это карта">
            <div className="modal-head">
              <h2>Какая это карта?</h2>
              <button className="ghost" onClick={() => setPick(undefined)} aria-label="Закрыть">
                ✕
              </button>
            </div>
            <div className="modal-body">
              <img src={`/api/live/sprite/${pick}`} alt="" style={{ height: 150 }} />
              {SUITS.map(([s, sym]) => (
                <div key={s} className="bot-choice">
                  {RANKS.map((r) => (
                    <button key={r} type="button" className="chip" style={{ color: isRed(r + s) ? '#c0392b' : undefined }} onClick={() => name(r + s)}>
                      {r}
                      {sym}
                    </button>
                  ))}
                </div>
              ))}
              {labels[pick] && (
                <button type="button" className="ghost small" onClick={() => name(null)}>
                  убрать подпись ({prettyCode(labels[pick])})
                </button>
              )}
            </div>
          </div>
        </div>
      )}
    </div>
  )
}

/** The table on the air, polled about twice a second. */
function LiveView({ id, labels, setLabels, onPick, isAdmin }: { id: string; labels: Record<string, string>; setLabels: (l: Record<string, string>) => void; onPick?: (fp: string) => void; isAdmin: boolean }) {
  const [frame, setFrame] = useState<LiveFrame>()
  const [snap, setSnap] = useState<LiveSnapshot>()
  const [error, setError] = useState<string>()
  const rev = useRef<number | undefined>(undefined)

  useEffect(() => {
    let stop = false
    const tick = async () => {
      try {
        const f = await api.liveGet(id, rev.current)
        if (stop) return
        setFrame(f)
        if (!f.unchanged && f.snapshot) {
          setSnap(f.snapshot)
          if (f.labels) setLabels(f.labels)
          rev.current = f.rev
        }
      } catch (e) {
        if (!stop) setError(String((e as Error).message ?? e))
      }
    }
    tick()
    const t = setInterval(tick, 600)
    return () => {
      stop = true
      clearInterval(t)
    }
  }, [id, setLabels])

  const unnamed = new Set(snap?.cards.filter((c) => c.fp && !labels[c.fp]).map((c) => c.fp))
  return (
    <div className="stack">
      <div className="muted small">
        {frame?.live ? '● в эфире' : '○ не в эфире'} · карт на столе: {snap?.cards.length ?? 0} · обновлено {frame ? new Date(frame.updated).toLocaleTimeString('ru-RU') : '—'}
        {unnamed.size > 0 && isAdmin ? ` · не подписано карт: ${unnamed.size} (нажмите на карту с пунктирной рамкой)` : ''}
      </div>
      {error && (
        <div className="form-error" onClick={() => setError(undefined)}>
          {error}
        </div>
      )}
      {snap ? <Mirror snap={snap} labels={labels} onPick={onPick} dim={!frame?.live} /> : <div className="muted">Ждём кадр…</div>}
    </div>
  )
}

/** A saved game replayed frame by frame. */
function Replay({ game, labels, onPick, isAdmin }: { game: string; labels: Record<string, string>; onPick?: (fp: string) => void; isAdmin: boolean }) {
  const [data, setData] = useState<LiveRecordingData>()
  const [i, setI] = useState(0)
  const [playing, setPlaying] = useState(false)
  const [error, setError] = useState<string>()

  useEffect(() => {
    api
      .liveRecording(game)
      .then((d) => {
        setData(d)
        setI(0)
      })
      .catch((e) => setError(String(e.message ?? e)))
  }, [game])

  useEffect(() => {
    if (!playing || !data) return
    const t = setInterval(() => {
      setI((x) => {
        if (x + 1 >= data.frames.length) {
          setPlaying(false)
          return x
        }
        return x + 1
      })
    }, 120)
    return () => clearInterval(t)
  }, [playing, data])

  if (error) return <div className="form-error">{error}</div>
  if (!data) return <div className="muted">Загрузка записи…</div>
  const frame = data.frames[i]
  if (!frame) return <div className="muted">В записи нет кадров.</div>
  const all = { ...data.labels, ...labels }
  void isAdmin

  return (
    <div className="stack">
      <div className="inline-form">
        <button className="secondary small" onClick={() => (i + 1 >= data.frames.length ? (setI(0), setPlaying(true)) : setPlaying((p) => !p))}>
          {playing ? 'Пауза' : i + 1 >= data.frames.length ? 'Сначала' : 'Играть'}
        </button>
        <input
          type="range"
          min={0}
          max={data.frames.length - 1}
          value={i}
          onChange={(e) => {
            setPlaying(false)
            setI(Number(e.target.value))
          }}
          style={{ flex: 1 }}
        />
      </div>
      <div className="muted small">
        партия {game} · кадр {i + 1} / {data.frames.length} · {new Date(frame.t).toLocaleTimeString('ru-RU')}
      </div>
      <Mirror snap={frame.snapshot} labels={all} onPick={onPick} dim={false} />
    </div>
  )
}

/** The table drawn where the page of the other site drew it (same proportions, scaled to the width). */
function Mirror({ snap, labels, onPick, dim }: { snap: LiveSnapshot; labels: Record<string, string>; onPick?: (fp: string) => void; dim: boolean }) {
  const box = useRef<HTMLDivElement>(null)
  const [scale, setScale] = useState(0.5)
  useEffect(() => {
    const el = box.current
    if (!el) return
    const on = () => setScale(el.clientWidth / snap.vw)
    on()
    const ro = new ResizeObserver(on)
    ro.observe(el)
    return () => ro.disconnect()
  }, [snap.vw])

  const at = (x: number, y: number, w: number, h: number) => ({ left: x * scale, top: y * scale, width: w * scale, height: h * scale })

  return (
    <div
      ref={box}
      className="live-table"
      style={{ position: 'relative', width: '100%', height: snap.vh * scale, background: '#0d3b30', borderRadius: 8, overflow: 'hidden', opacity: dim ? 0.55 : 1 }}
    >
      {snap.cards.map((c, i) =>
        c.back || !c.fp ? (
          <div key={i} style={{ position: 'absolute', ...at(c.x, c.y, c.w, c.h), background: 'repeating-linear-gradient(45deg,#2a4d8f,#2a4d8f 4px,#1f3a6e 4px,#1f3a6e 8px)', border: '1px solid #fff8', borderRadius: 5 }} />
        ) : (
          <div
            key={i}
            title={labels[c.fp] ? prettyCode(labels[c.fp]) : 'не подписана'}
            onClick={() => onPick?.(c.fp!)}
            style={{ position: 'absolute', ...at(c.x, c.y, c.w, c.h), cursor: onPick ? 'pointer' : undefined, outline: labels[c.fp] ? undefined : '2px dashed #f5c542', borderRadius: 5 }}
          >
            <img src={`/api/live/sprite/${c.fp}`} alt="" style={{ width: '100%', height: '100%', display: 'block' }} />
            {labels[c.fp] && (
              <span style={{ position: 'absolute', right: 2, bottom: 2, background: '#fffe', color: isRed(labels[c.fp]) ? '#c0392b' : '#111', borderRadius: 3, padding: '0 3px', fontSize: Math.max(10, c.h * scale * 0.16), fontWeight: 700 }}>
                {prettyCode(labels[c.fp])}
              </span>
            )}
          </div>
        ),
      )}
      {snap.texts.map((t, i) => (
        <span key={i} style={{ position: 'absolute', ...at(t.x, t.y, t.w, t.h), color: '#fff', fontSize: Math.max(8, t.h * scale * 0.8), lineHeight: 1, whiteSpace: 'nowrap', textShadow: '0 0 3px #000', pointerEvents: 'none' }}>
          {t.s}
        </span>
      ))}
    </div>
  )
}
