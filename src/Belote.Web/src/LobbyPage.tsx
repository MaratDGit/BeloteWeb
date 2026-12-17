import { useEffect, useState } from 'react'
import { api, type GameSettings, type Me, type OpenGame, type SeatTicket } from './api'
import { comboLabel, settingsText, timerText } from './cards'
import { GameSettingsForm, MOVE_MAX, MOVE_MIN, RESERVE_MAX, clamp } from './GameSettingsForm'

/** "Игры": waiting games to join, and the form to create one (starts from the user's defaults from the settings popup). */
export function LobbyPage({ me, onEnter }: { me: Me; onEnter: (t: SeatTicket) => void }) {
  const [open, setOpen] = useState<OpenGame[]>([])
  const [bots, setBots] = useState<string[]>([])
  const [settings, setSettings] = useState<GameSettings>(me.settings)
  const [bot, setBot] = useState(me.settings.bot)
  const [error, setError] = useState<string>()

  // Defaults changed in the settings popup → the form follows.
  useEffect(() => {
    setSettings(me.settings)
    setBot(me.settings.bot)
  }, [me.settings])

  useEffect(() => {
    api.bots().then(setBots).catch(() => {})
    const load = () => api.openGames().then(setOpen).catch(() => {})
    load()
    const t = setInterval(load, 3000)
    return () => clearInterval(t)
  }, [])

  async function run(f: () => Promise<SeatTicket>) {
    setError(undefined)
    try {
      onEnter(await f())
    } catch (e) {
      setError(String((e as Error).message ?? e))
    }
  }

  const rules: GameSettings = {
    targetScore: settings.targetScore,
    combinationsEnabled: settings.combinationsEnabled,
    fourOfAKindEnabled: settings.fourOfAKindEnabled,
    hundredEnabled: settings.hundredEnabled,
    allowNoTrump: settings.allowNoTrump !== false,
    moveSeconds: clamp(settings.moveSeconds, MOVE_MIN, MOVE_MAX),
    reserveSeconds: clamp(settings.reserveSeconds, 0, RESERVE_MAX),
  }

  return (
    <div className="two-cols">
      <section className="panel">
        <h3>Созданные игры</h3>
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
                  <th className="hide-sm">Таймер</th>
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
                    <td>{comboLabel(g)}{g.allowNoTrump === false ? " · без боя" : ""}</td>
                    <td className="hide-sm">{timerText(g)}</td>
                    <td>
                      <button className="secondary" onClick={() => run(() => api.join(g.gameId, me.username))}>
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

      <section className="panel">
        <h3>Новая игра</h3>
        <GameSettingsForm settings={settings} bot={bot} bots={bots} onChange={(p) => setSettings({ ...settings, ...p })} onBot={setBot} />
        <div className="muted small">{settingsText(rules)}</div>
        <div className="create-buttons">
          <button className="secondary wide" onClick={() => run(() => api.create(me.username, 'open', rules))}>
            Создать игру
          </button>
          <button className="primary wide" onClick={() => run(() => api.create(me.username, 'bot', rules, bot))}>
            Играть с ботом
          </button>
        </div>
        <div className="muted small">Изменения здесь — только для этой игры. Значения по умолчанию — в «Настройках».</div>
        {error && <div className="form-error">{error}</div>}
      </section>
    </div>
  )
}
