import { useEffect, useRef, useState } from 'react'
import type { LegalAction, Observation, SeatTicket } from './api'
import { END_REASON, SUIT_NAME, SUIT_SYMBOL, actionLabel, cardLabel, combinationLabel, isRed } from './cards'

/** Live game over the seat WebSocket (reconnects automatically; the server keeps the seat for 240 s). */
function useGameSocket(ticket: SeatTicket) {
  const [obs, setObs] = useState<Observation>()
  const [error, setError] = useState<string>()
  const [connected, setConnected] = useState(false)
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
      ws.onclose = () => {
        setConnected(false)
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
  return { obs, error, connected, send }
}

function useNow(ms = 250) {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const t = setInterval(() => setNow(Date.now()), ms)
    return () => clearInterval(t)
  }, [ms])
  return now
}

function Card({ code, onClick, enabled, small }: { code: string; onClick?: () => void; enabled?: boolean; small?: boolean }) {
  return (
    <button
      className={`card ${isRed(code) ? 'red' : ''} ${enabled ? 'playable' : ''} ${small ? 'small' : ''}`}
      disabled={!enabled}
      onClick={onClick}
      title={code}
    >
      {cardLabel(code)}
    </button>
  )
}

function seconds(ms: number) {
  const s = Math.max(0, Math.ceil(ms / 1000))
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`
}

export function GameView({ ticket, onLeave }: { ticket: SeatTicket; onLeave: () => void }) {
  const { obs, error, connected, send } = useGameSocket(ticket)
  const now = useNow()
  const receivedAt = useRef(0)
  const lastRevision = useRef(-1)
  if (obs && obs.revision !== lastRevision.current) {
    lastRevision.current = obs.revision
    receivedAt.current = Date.now()
  }

  if (!obs) return <div className="panel">Подключение… {error}</div>

  const v = obs.view
  const me = v.seat
  const opp = 1 - me
  const name = (s: number) => obs.seats[s]?.name ?? (s === me ? 'Вы' : 'Соперник')
  const act = (a: LegalAction) => send({ type: 'action', actionId: a.id, expectedVersion: v.version })
  const plays = v.legalActions.filter((a) => a.type === 'play')
  const others = v.legalActions.filter((a) => a.type !== 'play')
  const playableCards = new Set(plays.filter((a) => !a.belote).map((a) => a.card))

  const elapsed = now - receivedAt.current
  const clock = obs.clock
  const moveLeft = clock ? clock.moveLeftMs - elapsed : 0
  const reserve = (s: number) => {
    if (!clock) return 0
    const r = clock.reserveLeftMs[s]
    return clock.seat === s && moveLeft < 0 ? r + moveLeft : r
  }
  const shareUrl = `${location.origin}/?game=${obs.gameId}`

  return (
    <div className="game">
      <div className="topbar">
        <span>
          Игра <b>{obs.gameId}</b> · раздача {v.handNumber} · до {v.targetScore}
        </span>
        <span className={connected ? 'ok' : 'warn'}>{connected ? 'онлайн' : 'переподключение…'}</span>
        <button onClick={() => send({ type: 'resign' })} disabled={obs.status !== 'Playing'}>
          Сдаться
        </button>
        <button onClick={onLeave}>В лобби</button>
      </div>

      {obs.status === 'Waiting' && (
        <div className="panel">
          Ждём второго игрока. Ссылка для соперника: <code>{shareUrl}</code>
        </div>
      )}

      {obs.status === 'Finished' && (
        <div className="panel result">
          {v.winner === me ? 'Вы победили!' : 'Победил соперник.'} ({END_REASON[v.endReason ?? ''] ?? v.endReason}) — {v.scores[me]} :{' '}
          {v.scores[opp]}
        </div>
      )}

      <div className="table">
        <div className="side">
          <div className="player">
            <b>{name(opp)}</b> {v.dealer === opp && <span className="tag">сдаёт</span>}
            {v.contractor === opp && <span className="tag">взял козырь</span>}
            <div>Счёт: {v.scores[opp]}</div>
            {clock && <div className={clock.seat === opp ? 'clock active' : 'clock'}>резерв {seconds(reserve(opp))}</div>}
          </div>
          <div className="backs">
            {Array.from({ length: v.opponentCardCount }, (_, i) => (
              <span key={i} className="back" />
            ))}
          </div>
        </div>

        <div className="center">
          <div className="info">
            {v.trump ? (
              <span>
                Козырь: <b className={v.trump === 'H' || v.trump === 'D' ? 'red' : ''}>{SUIT_SYMBOL[v.trump]}</b> ({SUIT_NAME[v.trump]})
              </span>
            ) : (
              <span>Козырь не выбран</span>
            )}
            {v.upcard && (
              <span>
                Предложена: <Card code={v.upcard} small />
              </span>
            )}
            <span>Колода: {v.stockCount}</span>
          </div>
          <div className="trick">
            {v.currentTrick.length === 0 && <span className="muted">{v.lastTrick ? 'Последняя взятка:' : 'Ход…'}</span>}
            {(v.currentTrick.length > 0 ? v.currentTrick : (v.lastTrick?.cards ?? [])).map((c, i) => (
              <Card key={i} code={c} />
            ))}
          </div>
          <div className="info">
            Взятки: вы {v.tricksWon[me]} ({v.cardPointsTaken[me]} оч.) · соперник {v.tricksWon[opp]} ({v.cardPointsTaken[opp]} оч.)
            {v.beloteSeat !== undefined && <span> · Блот: {name(v.beloteSeat)}</span>}
          </div>
          {[me, opp].map((s) =>
            v.declarations[s].length > 0 ? (
              <div key={s} className="info">
                {name(s)} объявил: {v.declarations[s].map(combinationLabel).join(', ')}
                {v.declarationsResolved && (v.declarationWinner === s ? ' — засчитано' : ' — не засчитано')}
              </div>
            ) : null,
          )}
          {clock && obs.status === 'Playing' && (
            <div className="info">
              Ход: <b>{clock.seat === me ? 'ваш' : name(opp)}</b> ·{' '}
              {moveLeft > 0 ? `осталось ${seconds(moveLeft)}` : `идёт резерв`}
            </div>
          )}
        </div>
      </div>

      <div className="me">
        <div className="player">
          <b>{name(me)} (вы)</b> {v.dealer === me && <span className="tag">сдаёте</span>}
          {v.contractor === me && <span className="tag">взяли козырь</span>}
          <span> · Счёт: {v.scores[me]}</span>
          {clock && <span className={clock.seat === me ? 'clock active' : 'clock'}> · резерв {seconds(reserve(me))}</span>}
        </div>
        <div className="hand">
          {v.hand.map((c) => (
            <Card
              key={c}
              code={c}
              enabled={playableCards.has(c)}
              onClick={() => {
                const a = plays.find((p) => p.card === c && !p.belote)
                if (a) act(a)
              }}
            />
          ))}
        </div>
        <div className="actions">
          {others.map((a) => (
            <button key={a.id} className="primary" onClick={() => act(a)}>
              {actionLabel(a)}
            </button>
          ))}
          {plays
            .filter((a) => a.belote)
            .map((a) => (
              <button key={a.id} className="primary" onClick={() => act(a)}>
                Сыграть {actionLabel(a)}
              </button>
            ))}
        </div>
        {error && <div className="warn">{error}</div>}
      </div>

      {v.history.length > 0 && (
        <table className="scores">
          <thead>
            <tr>
              <th>Раздача</th>
              <th>Козырь</th>
              <th>Взял</th>
              <th>{name(me)}</th>
              <th>{name(opp)}</th>
              <th>Итого</th>
            </tr>
          </thead>
          <tbody>
            {v.history.map((h) => (
              <tr key={h.number}>
                <td>{h.number}</td>
                <td>{SUIT_SYMBOL[h.trump]}</td>
                <td>
                  {name(h.contractor)} {h.contractorWon ? '✓' : '✗'}
                </td>
                <td>{h.handScore[me]}</td>
                <td>{h.handScore[opp]}</td>
                <td>
                  {h.totalAfter[me]} : {h.totalAfter[opp]}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  )
}
