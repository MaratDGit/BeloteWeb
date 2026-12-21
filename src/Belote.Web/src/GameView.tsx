import { useEffect, useRef, useState } from 'react'
import type { BotNote, EventView, HandResultView, LegalAction, Observation, PlayerView, SeatTicket, TrickView } from './api'
import { END_REASON, SUIT_NAME, SUIT_SYMBOL, actionLabel, cardLabel, combinationLabel, eventText, isRed, isRedSuit, noteReasonText, settingsText } from './cards'
import { PlayingCard } from './PlayingCard'
import { ReviewView } from './ReviewView'
import { HintBot } from './HintBot'

/** Live game over the seat WebSocket (reconnects automatically; the server keeps the seat for 240 s). */
function useGameSocket(ticket: SeatTicket) {
  const [obs, setObs] = useState<Observation>()
  const [error, setError] = useState<string>()
  const [connected, setConnected] = useState(false)
  const [gone, setGone] = useState(false)
  const wsRef = useRef<WebSocket | null>(null)

  useEffect(() => {
    let stopped = false
    let retry: ReturnType<typeof setTimeout> | undefined
    const connect = () => {
      const proto = location.protocol === 'https:' ? 'wss' : 'ws'
      const ws = new WebSocket(`${proto}://${location.host}/api/games/${ticket.gameId}/ws?token=${encodeURIComponent(ticket.token)}`)
      wsRef.current = ws
      ws.onopen = () => setConnected(true)
      ws.onmessage = (e) => {
        const msg = JSON.parse(e.data)
        if (msg.type === 'state') {
          setObs(msg.state)
          setError(undefined)
        } else if (msg.type === 'error') setError(msg.error)
      }
      ws.onclose = async () => {
        setConnected(false)
        if (stopped) return
        // The game or the seat no longer exists (server restarted, old link): stop retrying.
        const res = await fetch(`/api/games/${ticket.gameId}/state`, { headers: { authorization: `Bearer ${ticket.token}` } }).catch(() => null)
        if (res && (res.status === 401 || res.status === 404)) {
          setGone(true)
          return
        }
        if (!stopped) retry = setTimeout(connect, 2000)
      }
    }
    connect()
    return () => {
      stopped = true
      clearTimeout(retry)
      wsRef.current?.close()
    }
  }, [ticket.gameId, ticket.token])

  const send = (msg: object) => wsRef.current?.send(JSON.stringify(msg))
  return { obs, error, connected, gone, send }
}

function useNow(ms = 250) {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const t = setInterval(() => setNow(Date.now()), ms)
    return () => clearInterval(t)
  }, [ms])
  return now
}

interface Bubble {
  id: number
  event: EventView
}

/** The latest thing each player said; old events (already there when the page opened) are not replayed. */
function useBubbles(v: PlayerView | undefined) {
  const [bubbles, setBubbles] = useState<(Bubble | undefined)[]>([undefined, undefined])
  const seen = useRef<{ hand: number; count: number } | null>(null)
  const counter = useRef(0)
  useEffect(() => {
    if (!v) return
    if (seen.current === null) {
      seen.current = { hand: v.handNumber, count: v.events.length }
      return
    }
    if (seen.current.hand !== v.handNumber) seen.current = { hand: v.handNumber, count: 0 }
    const fresh = v.events.slice(seen.current.count)
    seen.current.count = v.events.length
    if (fresh.length === 0) return
    setBubbles((old) => {
      const next = [...old]
      for (const e of fresh) next[e.seat] = { id: ++counter.current, event: e }
      return next
    })
  }, [v])
  // Bubbles fade out on their own (CSS); drop them after that so they do not come back on re-render.
  useEffect(() => {
    const timers = bubbles.map((b, seat) =>
      b ? setTimeout(() => setBubbles((old) => (old[seat]?.id === b.id ? old.map((x, i) => (i === seat ? undefined : x)) : old)), b.event.type === 'show' ? 6500 : 4200) : undefined,
    )
    return () => timers.forEach((t) => t && clearTimeout(t))
  }, [bubbles])
  return bubbles
}

/** Keeps a just-completed trick on the table for a moment (also the last trick of a hand). */
function useHeldTrick(v: PlayerView | undefined) {
  const [held, setHeld] = useState<{ trick: TrickView; result?: HandResultView } | null>(null)
  const prev = useRef<{ hand: number; tricks: number } | null>(null)
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined)
  useEffect(() => () => clearTimeout(timer.current), [])
  useEffect(() => {
    if (!v) return
    const p = prev.current
    prev.current = { hand: v.handNumber, tricks: v.tricks.length }
    if (!p) return
    let next: { trick: TrickView; result?: HandResultView } | null = null
    if (v.handNumber === p.hand && v.tricks.length > p.tricks && v.lastTrick) next = { trick: v.lastTrick }
    else if (v.handNumber !== p.hand && v.history.length > 0) {
      const result = v.history[v.history.length - 1]
      // A conceded hand ends without a last trick on the table: show only the result.
      if (result.concededBy != null) next = { trick: { leader: 0, cards: [], winner: -1, points: 0 }, result }
      else if (result.lastTrick) next = { trick: result.lastTrick, result }
    }
    if (!next) return
    setHeld(next)
    clearTimeout(timer.current)
    timer.current = setTimeout(() => setHeld(null), next.result ? 3200 : 1400)
  }, [v])
  return held
}

function seconds(ms: number) {
  const s = Math.max(0, Math.ceil(ms / 1000))
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`
}

function SpeechBubble({ bubble, side, trump }: { bubble?: Bubble; side: 'top' | 'bottom'; trump?: string }) {
  if (!bubble) return <div className={`speech-slot ${side}`} />
  const e = bubble.event
  const special = e.type === 'belote' || e.type === 'rebelote' || e.type === 'take' || e.type === 'choose'
  return (
    <div className={`speech-slot ${side}`}>
      <div key={bubble.id} className={`speech ${special ? 'loud' : ''} ${e.type === 'show' ? 'long' : ''}`}>
        <div className="speech-text">{eventText(e, trump)}</div>
        {e.type === 'show' && (
          <div className="reveal">
            {(e.combinations ?? []).flatMap((c) =>
              (c.cards ?? []).map((card, i) => (
                <PlayingCard key={c.id + card} code={card} size="sm" className="flip-in" style={{ animationDelay: `${i * 90}ms` }} />
              )),
            )}
          </div>
        )}
      </div>
    </div>
  )
}

function Avatar({ name, active, moveLeft, moveSeconds, reserve, online }: {
  name: string
  active: boolean
  moveLeft: number
  moveSeconds: number
  reserve: number
  online: boolean
}) {
  const fraction = active ? Math.max(0, Math.min(1, moveLeft / (moveSeconds * 1000))) : 1
  const inReserve = active && moveLeft <= 0
  return (
    <div className={`avatar ${active ? 'active' : ''} ${inReserve ? 'reserve' : ''}`}>
      <div className="ring" style={{ ['--p' as string]: `${fraction * 360}deg` }}>
        <div className="face-circle">{name.slice(0, 1).toUpperCase()}</div>
      </div>
      <div className="avatar-info">
        <div className="avatar-name">
          {name} {!online && <span className="offline">не в сети</span>}
        </div>
        <div className="avatar-clock">
          {active ? (inReserve ? `запас ${seconds(reserve)}` : `ход ${seconds(moveLeft)}`) : `запас ${seconds(reserve)}`}
        </div>
      </div>
    </div>
  )
}

export function GameView({ ticket, onLeave }: { ticket: SeatTicket; onLeave: () => void }) {
  const { obs, error, connected, gone, send } = useGameSocket(ticket)
  const now = useNow()
  const receivedAt = useRef(0)
  const lastRevision = useRef(-1)
  if (obs && obs.revision !== lastRevision.current) {
    lastRevision.current = obs.revision
    receivedAt.current = Date.now()
  }
  const v = obs?.view
  const bubbles = useBubbles(v)
  const held = useHeldTrick(v)
  const [showHistory, setShowHistory] = useState(false)
  const [showReview, setShowReview] = useState(false)
  const [showHints, setShowHints] = useState(() => localStorage.getItem('belote.hints.show') !== '0')
  // the person's desktop bot (agent) says the hints itself: the page's smiley keeps quiet meanwhile
  const desktopBot = useDesktopBot(!!obs?.hints && obs.status === 'Playing')
  // one hint smiley only (its face's gradient has a fixed id): side panel on wide screens, over the table on narrow ones
  const narrow = useNarrow()
  const toggleHints = () => {
    localStorage.setItem('belote.hints.show', showHints ? '0' : '1')
    setShowHints(!showHints)
  }

  // The game is gone (server restarted / stale link): back to the lobby instead of connecting forever.
  useEffect(() => {
    if (gone) onLeave()
  }, [gone, onLeave])

  if (!obs || !v)
    return (
      <div className="loading">
        {gone ? 'Игра не найдена — возможно, сервер перезапускался.' : <>Подключение… {error}</>}
        <div>
          <button className="secondary" style={{ marginTop: 16 }} onClick={onLeave}>
            К играм
          </button>
        </div>
      </div>
    )

  const me = v.seat
  const opp = 1 - me
  const name = (s: number) => obs.seats[s]?.name ?? (s === me ? 'Вы' : 'Соперник')
  const act = (a: LegalAction) => send({ type: 'action', actionId: a.id, expectedVersion: v.version })
  const plays = v.legalActions.filter((a) => a.type === 'play')
  const bidding = v.legalActions.filter((a) => a.type === 'take' || a.type === 'pass' || a.type === 'choose')
  const extras = v.legalActions.filter((a) => a.type === 'declare' || a.type === 'show')
  const concede = v.legalActions.find((a) => a.type === 'concede')
  const confirmConcede = (a: LegalAction) => {
    if (window.confirm('Сбросить карты? Ваши взятки останутся у вас, все остальные карты раздачи получит соперник.')) act(a)
  }
  // Belote is always worth announcing: clicking K/Q of trump plays the "+belote" variant when it exists.
  const playFor = (code: string) => plays.find((p) => p.card === code && p.belote) ?? plays.find((p) => p.card === code)
  const playable = new Set(plays.map((a) => a.card))

  const clock = obs.clock
  const elapsed = now - receivedAt.current
  const moveLeft = clock ? clock.moveLeftMs - elapsed : 0
  const reserve = (s: number) => {
    if (!clock) return 0
    const r = clock.reserveLeftMs[s]
    return clock.seat === s && moveLeft < 0 ? Math.max(0, r + moveLeft) : r
  }

  const trumpSuit = v.trump && v.trump !== 'NT' ? v.trump : undefined
  const trick = held ? held.trick : { leader: v.leader, cards: v.currentTrick, winner: -1, points: 0 }
  const trickBySeat: (string | undefined)[] = [undefined, undefined]
  trick.cards.forEach((c, i) => (trickBySeat[(trick.leader + i) % 2] = c))
  const shareUrl = `${location.origin}/?game=${obs.gameId}`
  const myTurn = v.yourTurn && obs.status === 'Playing'
  const n = v.hand.length
  // the strong bot's hint for this very position (a game with hints), unless the person hid the hints
  const hint = obs.hints && showHints && myTurn && obs.hint?.version === v.version ? obs.hint : undefined
  const hintedAction = hint ? v.legalActions.find((a) => a.id === hint.actionId) : undefined
  // wide screens: at the top of the side panel; narrow ones (side panel folded): over the top of the table
  const hintBox =
    obs.hints &&
    obs.status === 'Playing' &&
    (showHints ? (
      <HintBot game={obs.gameId} hint={hint} action={hintedAction} myTurn={myTurn} desktopBot={desktopBot} onHide={toggleHints} />
    ) : (
      <div className="hint-bot off">
        <button className="ghost small" onClick={toggleHints}>
          🙂 Показать подсказки
        </button>
      </div>
    ))

  return (
    <div className="game-page">
      <header className="topbar">
        <div className="brand">BH</div>
        <div className="match-info">
          <span className="mi-game">
            Игра <b>{obs.gameId}</b> ·{' '}
          </span>
          раздача {v.handNumber}
          <span className="mi-rules"> · {settingsText(v.rules)}</span>
        </div>
        <span className="mobile-score" title="счёт: вы : соперник">
          {v.scores[me]} : {v.scores[opp]}
        </span>
        <span className={`net ${connected ? 'ok' : 'warn'}`} title={connected ? 'онлайн' : 'переподключение…'}>
          ●<span className="net-text"> {connected ? 'онлайн' : 'переподключение…'}</span>
        </span>
        <button className="ghost" onClick={() => setShowHistory((x) => !x)}>
          Таблица
        </button>
        {obs.status === 'Finished' && (
          <button className="ghost" onClick={() => setShowReview(true)}>
            Разбор
          </button>
        )}
        <button className="ghost" onClick={() => send({ type: 'resign' })} disabled={obs.status !== 'Playing'}>
          Сдаться
        </button>
        <button className="ghost" onClick={onLeave}>
          В лобби
        </button>
      </header>

      <div className="layout">
        <main className="table">
          {/* Opponent */}
          <section className="seat opp">
            <Avatar
              name={name(opp)}
              active={clock?.seat === opp}
              moveLeft={moveLeft}
              moveSeconds={clock?.moveSeconds ?? 30}
              reserve={reserve(opp)}
              online={obs.seats[opp]?.online ?? false}
            />
            <div className="badges">
              {v.dealer === opp && <span className="badge">сдаёт</span>}
              {v.contractor === opp && <span className="badge gold">взял козырь</span>}
            </div>
            <div className="opp-hand">
              {Array.from({ length: v.opponentCardCount }, (_, i) => (
                <PlayingCard
                  key={`${v.handNumber}-${i}`}
                  back
                  size="sm"
                  className="deal-in"
                  style={{
                    animationDelay: `${i * 50}ms`,
                    transform: `rotate(${(i - (v.opponentCardCount - 1) / 2) * -4}deg)`,
                  }}
                />
              ))}
            </div>
            <SpeechBubble bubble={bubbles[opp]} side="top" trump={v.trump} />
          </section>

          {/* Center */}
          <section className="center">
            <div className="pile">
              <div className="stock">
                {v.stockCount > 0 && <PlayingCard back size="sm" />}
                <span className="stock-count">{v.stockCount}</span>
              </div>
              {v.upcard && (
                <div className={`upcard ${v.phase === 'Bidding' ? 'offered' : 'out'}`}>
                  <PlayingCard code={v.upcard} size="md" />
                  <span>{v.phase === 'Bidding' ? 'предложена' : 'не в игре'}</span>
                </div>
              )}
            </div>

            <div className="trick-zone">
              {/* As on the big sites: the card led lies lower left, the answer lies on it, up and to the right (both stay readable). */}
              <div className="trick-pair">
                {[0, 1].map((p) => {
                  const s = (trick.leader + p) % 2
                  return trickBySeat[s] ? (
                    <PlayingCard
                      key={`${v.handNumber}-${s}-${trickBySeat[s]}`}
                      code={trickBySeat[s]}
                      size="lg"
                      trump={trickBySeat[s]!.endsWith(trumpSuit ?? '#')}
                      className={`trick-card pos-${p} ${s === me ? 'from-me' : 'from-opp'} ${held && held.trick.winner === s ? 'winner' : ''} ${held ? (held.trick.winner === me ? 'collect-me' : 'collect-opp') : ''}`}
                    />
                  ) : null
                })}
              </div>
              {/* The last taken trick, small, in the corner of the player who took it. */}
              {!held && v.lastTrick && v.lastTrick.winner >= 0 && v.lastTrick.cards.length > 0 && (
                <div className={`last-trick ${v.lastTrick.winner === me ? 'mine' : 'theirs'}`} title="Последняя взятка">
                  {v.lastTrick.cards.map((c) => (
                    <PlayingCard key={c} code={c} size="sm" className="mini" trump={c.endsWith(trumpSuit ?? '#')} />
                  ))}
                </div>
              )}
              {held?.result && (
                <div className="hand-result">
                  <div className="hr-title">Раздача {held.result.number}</div>
                  {held.result.concededBy != null && (
                    <div className="hr-line">{held.result.concededBy === me ? 'Вы сбросили карты' : `${name(held.result.concededBy)} сбросил карты`}</div>
                  )}
                  <div className="hr-line">
                    {name(held.result.contractor)} {held.result.contractorWon ? 'выиграл' : 'проиграл'} ({SUIT_SYMBOL[held.result.trump]})
                  </div>
                  <div className="hr-score">
                    +{held.result.handScore[me]} : +{held.result.handScore[opp]}
                  </div>
                </div>
              )}
            </div>

            <div className="trump-box">
              {v.trump ? (
                <>
                  <div className={`trump-symbol ${isRedSuit(v.trump) ? 'red' : ''} ${v.trump === 'NT' ? 'nt' : ''}`}>
                    {SUIT_SYMBOL[v.trump]}
                  </div>
                  <div className="trump-label">{v.trump === 'NT' ? 'без козыря' : `козырь: ${SUIT_NAME[v.trump]}`}</div>
                </>
              ) : (
                <div className="trump-label">козырь
                  <br />
                  выбирается
                </div>
              )}
              <div className="tricks-count">
                взятки {v.tricksWon[me]} : {v.tricksWon[opp]}
              </div>
              <div className="tricks-count">
                очки {v.cardPointsTaken[me]} : {v.cardPointsTaken[opp]}
              </div>
            </div>
          </section>

          {/* Me */}
          <section className="seat me">
            <SpeechBubble bubble={bubbles[me]} side="bottom" trump={v.trump} />
            <div className={`my-hand ${myTurn ? 'turn' : ''}`}>
              {v.hand.map((c, i) => {
                const canPlay = playable.has(c)
                const p = playFor(c)
                return (
                  <PlayingCard
                    key={`${v.handNumber}-${c}`}
                    code={c}
                    size="lg"
                    playable={canPlay}
                    dimmed={plays.length > 0 && !canPlay}
                    trump={c.endsWith(trumpSuit ?? '#')}
                    tag={p?.belote ? 'Блот' : undefined}
                    className={`deal-in hand-card ${hintedAction?.type === 'play' && hintedAction.card === c ? 'hinted' : ''}`}
                    style={{
                      animationDelay: `${i * 70}ms`,
                      ['--rot' as string]: `${(i - (n - 1) / 2) * 3.5}deg`,
                      ['--lift' as string]: `${Math.abs(i - (n - 1) / 2) * 3}px`,
                    }}
                    onClick={() => p && act(p)}
                  />
                )
              })}
            </div>
            <div className="seat-bottom">
              <Avatar
                name={`${name(me)} (вы)`}
                active={clock?.seat === me}
                moveLeft={moveLeft}
                moveSeconds={clock?.moveSeconds ?? 30}
                reserve={reserve(me)}
                online
              />
              <div className="badges">
                {v.dealer === me && <span className="badge">вы сдаёте</span>}
                {v.contractor === me && <span className="badge gold">вы взяли козырь</span>}
              </div>
              <div className="actions">
                {bidding.length > 0 && <BiddingBar actions={bidding} onAct={act} hinted={hintedAction?.id} />}
                {extras.map((a) => (
                  <button key={a.id} className={`action ${a.type === 'show' ? 'gold' : ''} ${hintedAction?.id === a.id ? 'hinted' : ''}`} onClick={() => act(a)}>
                    {actionLabel(a)}
                  </button>
                ))}
                {concede && (
                  <button className="action quiet" onClick={() => confirmConcede(concede)} title="Остаток раздачи уходит сопернику">
                    {actionLabel(concede)}
                  </button>
                )}
                {myTurn && plays.length > 0 && <span className="hint">Ваш ход — выберите карту</span>}
                {!myTurn && obs.status === 'Playing' && <span className="hint muted">Ход соперника…</span>}
              </div>
            </div>
            {error && <div className="error-toast">{error}</div>}
          </section>
          {hintBox && narrow && <div className="hint-float">{hintBox}</div>}
        </main>

        {showHistory && <div className="side-backdrop" onClick={() => setShowHistory(false)} />}
        <aside className={`side ${showHistory ? 'open' : ''}`}>
          <button className="ghost side-close" onClick={() => setShowHistory(false)}>
            ✕ Закрыть
          </button>
          {hintBox && !narrow && <div className="hint-side">{hintBox}</div>}
          <div className="scoreboard">
            <div className="sb-row">
              <span>{name(me)}</span>
              <b>{v.scores[me]}</b>
            </div>
            <div className="sb-row">
              <span>{name(opp)}</span>
              <b>{v.scores[opp]}</b>
            </div>
            <div className="sb-bar">
              <div style={{ width: `${Math.min(100, (v.scores[me] / v.targetScore) * 100)}%` }} className="me" />
            </div>
            <div className="sb-bar">
              <div style={{ width: `${Math.min(100, (v.scores[opp] / v.targetScore) * 100)}%` }} className="opp" />
            </div>
            <div className="sb-target">игра до {v.targetScore}</div>
          </div>

          {[me, opp].map((s) =>
            v.declarations[s].length > 0 ? (
              <div key={s} className="decl">
                <div className="decl-title">{s === me ? 'Ваши комбинации' : `Комбинации: ${name(s)}`}</div>
                {v.declarations[s].map((c, i) => (
                  <div key={c.id + i} className="decl-line">
                    {combinationLabel(c)}
                  </div>
                ))}
                <div className="decl-status">
                  {v.declarationsResolved
                    ? v.declarationWinner === s
                      ? '✓ засчитано'
                      : '✗ не засчитано'
                    : v.shown[s]
                      ? 'показано'
                      : 'объявлено — покажите во 2-й взятке'}
                </div>
              </div>
            ) : null,
          )}

          {obs.botNotes && (
            <>
              <NotesSection title="Бот знает про ваши карты" places={['opponent']} notes={obs.botNotes} />
              <NotesSection title="Бот знает про колоду" places={['stock', 'out']} notes={obs.botNotes} />
            </>
          )}

          <table className="history">
            <thead>
              <tr>
                <th>#</th>
                <th>Коз.</th>
                <th>{name(me)}</th>
                <th>{name(opp)}</th>
              </tr>
            </thead>
            <tbody>
              {v.history.length === 0 && (
                <tr>
                  <td colSpan={4} className="muted">
                    раздач ещё не было
                  </td>
                </tr>
              )}
              {v.history.map((h) => (
                <tr key={h.number}>
                  <td>{h.number}</td>
                  <td className={isRedSuit(h.trump) ? 'red' : ''}>
                    {SUIT_SYMBOL[h.trump]}
                    {h.contractor === me ? '·' : ''}
                    {h.concededBy != null && <span className="muted" title={`${name(h.concededBy)}: сброс карт`}> ✕</span>}
                  </td>
                  <td>
                    +{h.handScore[me]} <span className="muted">({h.totalAfter[me]})</span>
                  </td>
                  <td>
                    +{h.handScore[opp]} <span className="muted">({h.totalAfter[opp]})</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {(v.history.some((h) => h.contractor === me) || v.history.some((h) => h.concededBy != null)) && (
            <div className="muted small">
              {[
                v.history.some((h) => h.contractor === me) && '· — козырь брали вы',
                v.history.some((h) => h.concededBy != null) && '✕ — раздача закончена сбросом карт',
              ]
                .filter(Boolean)
                .join(' · ')}
            </div>
          )}
        </aside>
      </div>

      {obs.status === 'Waiting' && (
        <div className="overlay">
          <div className="modal">
            <h2>Ждём соперника</h2>
            <p>Отправьте ссылку второму игроку:</p>
            <code className="share">{shareUrl}</code>
            <button className="primary" onClick={() => navigator.clipboard?.writeText(shareUrl)}>
              Скопировать ссылку
            </button>
          </div>
        </div>
      )}

      {showReview && <ReviewView ticket={ticket} onClose={() => setShowReview(false)} />}

      {obs.status === 'Finished' && !held && !showReview && (
        <div className="overlay">
          <div className={`modal result ${v.winner === me ? 'win' : 'lose'}`}>
            <div className="result-icon">{v.winner === me ? '🏆' : '♠'}</div>
            <h2>{v.winner === me ? 'Вы победили!' : 'Победил соперник'}</h2>
            <p className="big-score">
              {v.scores[me]} : {v.scores[opp]}
            </p>
            <p className="muted">{END_REASON[v.endReason ?? ''] ?? v.endReason}</p>
            <button className="action gold big" onClick={() => setShowReview(true)}>
              Разбор партии
            </button>
            <button className="primary" onClick={onLeave}>
              Новая игра
            </button>
          </div>
        </div>
      )}
    </div>
  )
}

/** Bidding choices: take / pass, or a grid of suits (with / without the offered card) in the second round. */
function BiddingBar({ actions, onAct, hinted }: { actions: LegalAction[]; onAct: (a: LegalAction) => void; hinted?: string }) {
  const [withCard, setWithCard] = useState(true)
  const hintedChoose = actions.find((a) => a.id === hinted && a.type === 'choose')
  const take = actions.find((a) => a.type === 'take')
  const pass = actions.find((a) => a.type === 'pass')
  const choose = actions.filter((a) => a.type === 'choose')
  const suits = [...new Set(choose.map((a) => a.suit!))]
  const canChooseCard = choose.some((a) => a.takeUpcard) && choose.some((a) => !a.takeUpcard)
  return (
    <div className="bidding">
      {take && (
        <button className={`action gold big ${take.id === hinted ? 'hinted' : ''}`} onClick={() => onAct(take)}>
          Беру
        </button>
      )}
      {suits.length > 0 && (
        <div className="choose-panel">
          {canChooseCard && (
            <div className="seg" role="group" aria-label="Предложенная карта">
              <button className={`seg-btn ${withCard ? 'on' : ''} ${hintedChoose?.takeUpcard === true ? 'hinted' : ''}`} onClick={() => setWithCard(true)}>
                С картой
              </button>
              <button className={`seg-btn ${!withCard ? 'on' : ''} ${hintedChoose && !hintedChoose.takeUpcard ? 'hinted' : ''}`} onClick={() => setWithCard(false)}>
                Без карты
              </button>
            </div>
          )}
          <div className="suit-buttons">
            {suits.map((s) => {
              const a = choose.find((x) => x.suit === s && (canChooseCard ? !!x.takeUpcard === withCard : true))
              return (
                a && (
                  <button key={s} className={`action suit-btn ${isRedSuit(s) ? 'red' : ''} ${hintedChoose?.suit === s ? 'hinted' : ''}`} onClick={() => onAct(a)}>
                    {s === 'NT' ? 'Бой' : SUIT_SYMBOL[s]}
                  </button>
                )
              )
            })}
          </div>
        </div>
      )}
      {pass && (
        <button className={`action big ${pass.id === hinted ? 'hinted' : ''}`} onClick={() => onAct(pass)}>
          Пас
        </button>
      )}
    </div>
  )
}


/** Live list of what the bot worked out (newest first): the card and how it found out. */
function NotesSection({ title, places, notes }: { title: string; places: BotNote['place'][]; notes: BotNote[] }) {
  const list = notes.filter((n) => places.includes(n.place)).reverse()
  return (
    <div className="decl bot-notes">
      <div className="decl-title">{title}</div>
      {list.length === 0 && <div className="muted small">пока ничего</div>}
      {list.map((n) => (
        <div key={n.card + n.place} className="decl-line note-line">
          <b className={isRed(n.card) ? 'red' : ''}>{cardLabel(n.card)}</b>
          <span className="muted small">
            {' '}
            — {noteReasonText(n.why)} <span className="note-when">(взятка {n.trick})</span>
          </span>
        </div>
      ))}
    </div>
  )
}

/** True while the person's desktop bot (the agent) runs: asked every 15 s while a game with hints is going. */
function useDesktopBot(active: boolean) {
  const [on, setOn] = useState(false)
  useEffect(() => {
    if (!active) return
    let gone = false
    const ask = () =>
      fetch('/api/live/desktop-bot')
        .then((r) => (r.ok ? r.json() : { on: false }))
        .then((d: { on: boolean }) => !gone && setOn(!!d.on))
        .catch(() => {})
    ask()
    const t = setInterval(ask, 15000)
    return () => {
      gone = true
      clearInterval(t)
    }
  }, [active])
  return on
}

/** True on screens where the side panel is folded (the same width as the CSS: 1000 px). */
function useNarrow() {
  const query = '(max-width: 1000px)'
  const [narrow, setNarrow] = useState(() => matchMedia(query).matches)
  useEffect(() => {
    const m = matchMedia(query)
    const on = () => setNarrow(m.matches)
    m.addEventListener('change', on)
    return () => m.removeEventListener('change', on)
  }, [])
  return narrow
}
