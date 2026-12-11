import { useEffect, useState } from 'react'
import { api, loadTicket, saveTicket, type OpenGame, type SeatTicket } from './api'
import { BOT_LABEL } from './cards'
import { GameView } from './GameView'

const NAME_KEY = 'belote-name'

export function App() {
  const [ticket, setTicket] = useState<SeatTicket>()
  const [name, setName] = useState(() => localStorage.getItem(NAME_KEY) ?? '')
  const [bots, setBots] = useState<string[]>([])
  const [bot, setBot] = useState('expert')
  const [open, setOpen] = useState<OpenGame[]>([])
  const [error, setError] = useState<string>()

  // ?game=ID: return to my seat (token saved) or join as the second player.
  useEffect(() => {
    const id = new URLSearchParams(location.search).get('game')
    if (!id) return
    const saved = loadTicket(id)
    if (saved) setTicket(saved)
    else
      api
        .join(id, localStorage.getItem(NAME_KEY) || 'Игрок')
        .then(enter)
        .catch((e) => setError(String(e.message ?? e)))
  }, [])

  useEffect(() => {
    if (ticket) return
    api.bots().then(setBots).catch(() => {})
    const load = () => api.openGames().then(setOpen).catch(() => {})
    load()
    const t = setInterval(load, 3000)
    return () => clearInterval(t)
  }, [ticket])

  function enter(t: SeatTicket) {
    saveTicket(t)
    history.replaceState(null, '', `/?game=${t.gameId}`)
    setTicket(t)
  }

  async function run(f: () => Promise<SeatTicket>) {
    localStorage.setItem(NAME_KEY, name)
    setError(undefined)
    try {
      enter(await f())
    } catch (e) {
      setError(String((e as Error).message ?? e))
    }
  }

  if (ticket)
    return (
      <GameView
        ticket={ticket}
        onLeave={() => {
          history.replaceState(null, '', '/')
          setTicket(undefined)
        }}
      />
    )

  const playerName = name.trim() || 'Игрок'
  return (
    <div className="lobby-page">
      <div className="lobby">
        <div className="logo">
          <span className="red">♥</span>♠<span className="red">♦</span>♣
        </div>
        <h1>Блот</h1>
        <p className="subtitle">карточная игра на двоих · 24 карты · до 51</p>

        <label className="field">
          <span>Ваше имя</span>
          <input value={name} onChange={(e) => setName(e.target.value)} placeholder="Игрок" maxLength={40} />
        </label>

        <div className="card-block">
          <div className="block-title">Игра с ботом</div>
          <div className="bot-choice">
            {(bots.length ? bots : ['expert']).map((b) => (
              <button key={b} className={`chip ${bot === b ? 'on' : ''}`} onClick={() => setBot(b)}>
                {BOT_LABEL[b] ?? b}
              </button>
            ))}
          </div>
          <button className="primary wide" onClick={() => run(() => api.create(playerName, 'bot', bot))}>
            Играть с ботом
          </button>
        </div>

        <div className="card-block">
          <div className="block-title">Игра с человеком</div>
          <button className="secondary wide" onClick={() => run(() => api.create(playerName, 'open'))}>
            Создать игру и пригласить
          </button>
          {open.length > 0 && <div className="block-title small">Ждут соперника</div>}
          {open.map((g) => (
            <div key={g.gameId} className="open-game">
              <span>
                <b>{g.host ?? 'игрок'}</b> <span className="muted">· {g.gameId}</span>
              </span>
              <button className="secondary" onClick={() => run(() => api.join(g.gameId, playerName))}>
                Играть
              </button>
            </div>
          ))}
        </div>

        {error && <div className="error-toast static">{error}</div>}
        <p className="muted small">ИИ-агенты подключаются через тот же API — docs/agent-protocol.md</p>
      </div>
    </div>
  )
}
