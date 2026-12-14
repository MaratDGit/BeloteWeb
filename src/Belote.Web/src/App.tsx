import { useEffect, useState } from 'react'
import { api, DEFAULT_SETTINGS, loadTicket, saveTicket, type GameSettings, type HistoryItem, type OpenGame, type SeatTicket } from './api'
import { BOT_LABEL, END_REASON, comboLabel, settingsText, timerText } from './cards'
import { GameView } from './GameView'
import { ReviewView } from './ReviewView'

const NAME_KEY = 'belote-name'
const SETTINGS_KEY = 'belote-settings'

function loadSettings(): GameSettings {
  try {
    return { ...DEFAULT_SETTINGS, ...JSON.parse(localStorage.getItem(SETTINGS_KEY) ?? '{}') }
  } catch {
    return DEFAULT_SETTINGS
  }
}

type ComboMode = 'none' | 'noHundred' | 'noFours' | 'all'
const COMBO_MODES: { mode: ComboMode; label: string }[] = [
  { mode: 'none', label: 'Без комбинаций' },
  { mode: 'noHundred', label: 'Без 100 и 4 карт' },
  { mode: 'noFours', label: 'Без 4 карт' },
  { mode: 'all', label: 'Все комбинации' },
]
const comboMode = (s: GameSettings): ComboMode =>
  !s.combinationsEnabled ? 'none' : s.fourOfAKindEnabled ? 'all' : s.hundredEnabled ? 'noFours' : 'noHundred'

/** Limits as on the server (GameEndpoints.CheckSettings). */
const MOVE_MIN = 20
const MOVE_MAX = 60
const RESERVE_MAX = 900
const clamp = (x: number, lo: number, hi: number) => (Number.isFinite(x) ? Math.min(hi, Math.max(lo, Math.round(x))) : lo)

export function App() {
  const [ticket, setTicket] = useState<SeatTicket>()
  const [name, setName] = useState(() => localStorage.getItem(NAME_KEY) ?? '')
  const [bots, setBots] = useState<string[]>([])
  const [bot, setBot] = useState('expert')
  const [open, setOpen] = useState<OpenGame[]>([])
  const [error, setError] = useState<string>()
  const [settings, setSettings] = useState<GameSettings>(loadSettings)
  const [past, setPast] = useState<HistoryItem[]>([])
  const [reviewKey, setReviewKey] = useState<number>()

  function change(patch: Partial<GameSettings>) {
    const next = { ...settings, ...patch }
    setSettings(next)
    localStorage.setItem(SETTINGS_KEY, JSON.stringify(next))
  }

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
    api.history().then(setPast).catch(() => {})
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
  const rules: GameSettings = {
    ...settings,
    moveSeconds: clamp(settings.moveSeconds, MOVE_MIN, MOVE_MAX),
    reserveSeconds: clamp(settings.reserveSeconds, 0, RESERVE_MAX),
  }
  return (
    <div className="lobby-page">
      <div className="lobby wide-lobby">
        <header className="lobby-header">
          <div className="logo">
            <span className="red">♥</span>♠<span className="red">♦</span>♣
          </div>
          <h1>Блот</h1>
          <p className="subtitle">карточная игра на двоих · 24 карты</p>
        </header>

        <div className="lobby-columns">
          <section className="card-block games-block">
            <div className="block-title">Созданные игры</div>
            {open.length === 0 ? (
              <div className="muted empty-games">Пока никто не ждёт соперника. Создайте игру — она появится здесь.</div>
            ) : (
              <div className="games-table-wrap">
                <table className="games-table">
                  <thead>
                    <tr>
                      <th>Игрок</th>
                      <th className="hide-sm">Код</th>
                      <th>Счёт</th>
                      <th>Комбинации</th>
                      <th>Таймер</th>
                      <th />
                    </tr>
                  </thead>
                  <tbody>
                    {open.map((g) => (
                      <tr key={g.gameId}>
                        <td>
                          <b>{g.host ?? 'игрок'}</b>
                        </td>
                        <td className="muted hide-sm">{g.gameId}</td>
                        <td>до {g.targetScore}</td>
                        <td>{comboLabel(g)}</td>
                        <td>{timerText(g)}</td>
                        <td>
                          <button className="secondary" onClick={() => run(() => api.join(g.gameId, playerName))}>
                            Играть
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
            <p className="muted small">ИИ-агенты подключаются через тот же API — docs/agent-protocol.md</p>
          </section>

          <section className="card-block settings-block">
            <label className="field">
              <span>Ваше имя</span>
              <input value={name} onChange={(e) => setName(e.target.value)} placeholder="Игрок" maxLength={40} />
            </label>

            <div className="block-title">Настройки игры</div>
            <div className="setting">
              <span className="muted">Счёт</span>
              <div className="bot-choice">
                {[51, 101].map((t) => (
                  <button key={t} className={`chip ${settings.targetScore === t ? 'on' : ''}`} onClick={() => change({ targetScore: t })}>
                    до {t}
                  </button>
                ))}
              </div>
            </div>
            <div className="setting">
              <span className="muted">Комбинации</span>
              <div className="bot-choice">
                {COMBO_MODES.map(({ mode, label }) => (
                  <button
                    key={mode}
                    className={`chip ${comboMode(settings) === mode ? 'on' : ''}`}
                    onClick={() =>
                      change({
                        combinationsEnabled: mode !== 'none',
                        fourOfAKindEnabled: mode === 'all',
                        hundredEnabled: mode === 'all' || mode === 'noFours',
                      })
                    }
                  >
                    {label}
                  </button>
                ))}
              </div>
            </div>
            <div className="setting">
              <span className="muted">Таймер</span>
              <div className="timer-fields">
                <label>
                  <input
                    type="number"
                    min={MOVE_MIN}
                    max={MOVE_MAX}
                    value={settings.moveSeconds}
                    onChange={(e) => change({ moveSeconds: Number(e.target.value) })}
                    onBlur={() => change({ moveSeconds: clamp(settings.moveSeconds, MOVE_MIN, MOVE_MAX) })}
                  />
                  <span className="muted small">сек на ход</span>
                </label>
                <label>
                  <input
                    type="number"
                    min={0}
                    max={RESERVE_MAX / 60}
                    value={settings.reserveSeconds / 60}
                    onChange={(e) => change({ reserveSeconds: Math.round(Number(e.target.value) * 60) })}
                    onBlur={() => change({ reserveSeconds: clamp(settings.reserveSeconds, 0, RESERVE_MAX) })}
                  />
                  <span className="muted small">мин запаса</span>
                </label>
                <button
                  className="ghost small"
                  onClick={() => change({ moveSeconds: DEFAULT_SETTINGS.moveSeconds, reserveSeconds: DEFAULT_SETTINGS.reserveSeconds })}
                >
                  по умолчанию
                </button>
              </div>
            </div>
            <div className="setting">
              <span className="muted">Бот (для игры с ботом)</span>
              <div className="bot-choice">
                {(bots.length ? bots : ['expert']).map((b) => (
                  <button key={b} className={`chip ${bot === b ? 'on' : ''}`} onClick={() => setBot(b)}>
                    {BOT_LABEL[b] ?? b}
                  </button>
                ))}
              </div>
            </div>
            <div className="muted small">{settingsText(rules)}</div>

            <div className="create-buttons">
              <button className="secondary wide" onClick={() => run(() => api.create(playerName, 'open', rules))}>
                Создать игру
              </button>
              <button className="primary wide" onClick={() => run(() => api.create(playerName, 'bot', rules, bot))}>
                Играть с ботом
              </button>
            </div>
            <div className="muted small">Настройки действуют и для созданной игры, и для игры с ботом.</div>
          </section>
        </div>

        <section className="card-block history-block">
          <div className="block-title">История партий</div>
          {past.length === 0 ? (
            <div className="muted empty-games">Пока нет сохранённых партий (они появляются после окончания матча, если подключена база).</div>
          ) : (
            <div className="games-table-wrap">
              <table className="games-table">
                <thead>
                  <tr>
                    <th>Когда</th>
                    <th>Игроки</th>
                    <th>Счёт</th>
                    <th className="hide-sm">Раздач</th>
                    <th className="hide-sm">Итог</th>
                    <th />
                  </tr>
                </thead>
                <tbody>
                  {past.map((h) => {
                    const [a, b] = [h.seats[0], h.seats[1]]
                    const nm = (s?: { name?: string }) => s?.name ?? 'игрок'
                    return (
                      <tr key={h.key}>
                        <td className="muted">{new Date(h.finishedAt).toLocaleString('ru-RU', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })}</td>
                        <td>
                          <b className={h.winner === 0 ? 'won' : ''}>{nm(a)}</b> — <b className={h.winner === 1 ? 'won' : ''}>{nm(b)}</b>
                        </td>
                        <td>
                          {h.scores[0]} : {h.scores[1]} <span className="muted small">до {h.targetScore}</span>
                        </td>
                        <td className="muted hide-sm">{h.hands}</td>
                        <td className="muted hide-sm">{h.endReason && h.endReason !== 'score' ? (END_REASON[h.endReason] ?? h.endReason) : ''}</td>
                        <td>
                          <button className="secondary" onClick={() => setReviewKey(h.key)}>
                            Разбор
                          </button>
                        </td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
          )}
        </section>

        {error && <div className="error-toast static">{error}</div>}
      </div>
      {reviewKey != null && <ReviewView historyKey={reviewKey} onClose={() => setReviewKey(undefined)} />}
    </div>
  )
}
