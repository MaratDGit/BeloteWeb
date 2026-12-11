import { useEffect, useState } from 'react'
import { api, loadTicket, saveTicket, type OpenGame, type SeatTicket } from './api'
import { GameView } from './GameView'

const NAME_KEY = 'belote-name'

export function App() {
  const [ticket, setTicket] = useState<SeatTicket>()
  const [name, setName] = useState(() => localStorage.getItem(NAME_KEY) ?? '')
  const [bots, setBots] = useState<string[]>([])
  const [bot, setBot] = useState('greedy')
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
    <div className="lobby">
      <h1>Блот на двоих</h1>
      <label>
        Ваше имя <input value={name} onChange={(e) => setName(e.target.value)} placeholder="Игрок" />
      </label>
      <div className="row">
        <button className="primary" onClick={() => run(() => api.create(playerName, 'bot', bot))}>
          Играть с ботом
        </button>
        <select value={bot} onChange={(e) => setBot(e.target.value)}>
          {(bots.length ? bots : ['greedy']).map((b) => (
            <option key={b} value={b}>
              {b === 'greedy' ? 'жадный бот' : b === 'random' ? 'случайный бот' : b}
            </option>
          ))}
        </select>
      </div>
      <div className="row">
        <button onClick={() => run(() => api.create(playerName, 'open'))}>Создать игру для соперника</button>
      </div>
      <h2>Открытые игры</h2>
      {open.length === 0 && <div className="muted">Нет игр, ожидающих соперника.</div>}
      {open.map((g) => (
        <div key={g.gameId} className="row">
          <span>
            {g.gameId} — {g.host ?? 'игрок'} (до {g.targetScore})
          </span>
          <button onClick={() => run(() => api.join(g.gameId, playerName))}>Присоединиться</button>
        </div>
      ))}
      {error && <div className="warn">{error}</div>}
      <p className="muted">
        ИИ-агенты подключаются через тот же API: <code>docs/agent-protocol.md</code>.
      </p>
    </div>
  )
}
