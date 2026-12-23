import { useEffect, useState } from 'react'
import { api, type GameSettings, type Me, type OpenGame, type SeatTicket } from './api'
import { comboLabel, settingsText, timerText } from './cards'
import { Icon } from './Icon'
import { GameSettingsForm, MOVE_MAX, MOVE_MIN, RESERVE_MAX, clamp } from './GameSettingsForm'
import { TableSkeleton } from './Skeleton'

/** "Игры": waiting games to join, and the form to create one (starts from the user's defaults from the settings popup). */
export function LobbyPage({ me, onEnter, onHistory }: { me: Me; onEnter: (t: SeatTicket) => void; onHistory: () => void }) {
  const [open, setOpen] = useState<OpenGame[]>()
  const [bots, setBots] = useState<string[]>([])
  const [settings, setSettings] = useState<GameSettings>(me.settings)
  const [bot, setBot] = useState(me.settings.bot)
  const [error, setError] = useState<string>()
  const [dialog, setDialog] = useState<'open' | 'bot'>()
  // the strong bot's hints during the game (remembered on this device)
  const [hints, setHints] = useState(() => localStorage.getItem('belote.hints') === '1')
  const chooseHints = (on: boolean) => {
    setHints(on)
    localStorage.setItem('belote.hints', on ? '1' : '0')
  }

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

  // A dialog always starts from the defaults of the user's settings.
  const show = (d: 'open' | 'bot') => {
    setSettings(me.settings)
    setBot(me.settings.bot)
    setError(undefined)
    setDialog(d)
  }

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
    <div className="lobby-col">
      <div className="lobby-actions">
        <button className="secondary lobby-history" onClick={onHistory}>
          <Icon name="history" />
          История
        </button>
        <button className="secondary" onClick={() => show('open')}>
          Создать игру
        </button>
        <button className="primary" onClick={() => show('bot')}>
          Играть с ботом
        </button>
      </div>

      <section className="panel lobby-games">
        <h3>Созданные игры</h3>
        {!open ? (
          <TableSkeleton rows={4} />
        ) : open.length === 0 ? (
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
                    <td>
                      {comboLabel(g)}
                      {g.allowNoTrump === false ? ' · без боя' : ''}
                      {g.hints && <span className="hint-tag" title="Оба игрока видят подсказки сильного бота"> · с подсказками</span>}
                    </td>
                    <td className="hide-sm">{timerText(g)}</td>
                    <td>
                      {g.host === me.username ? (
                        <span className="muted small">ваша игра</span>
                      ) : (
                        <button className="secondary" onClick={() => run(() => api.join(g.gameId, me.username))}>
                          Играть
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        <p className="muted small">ИИ-агенты подключаются через тот же API — docs/agent-protocol.md</p>
      </section>

      {dialog && (
        <div className="modal-backdrop" onMouseDown={(e) => e.target === e.currentTarget && setDialog(undefined)}>
          <div className="modal small-modal" role="dialog" aria-modal="true" aria-label={dialog === 'bot' ? 'Игра с ботом' : 'Новая игра'}>
            <div className="modal-head">
              <h2>{dialog === 'bot' ? 'Игра с ботом' : 'Новая игра'}</h2>
              <button className="ghost" onClick={() => setDialog(undefined)} aria-label="Закрыть">
                ✕
              </button>
            </div>
            <div className="modal-body stack">
              <GameSettingsForm
                part={dialog === 'bot' ? undefined : 'rules'}
                settings={settings}
                bot={bot}
                bots={bots}
                onChange={(p) => setSettings({ ...settings, ...p })}
                onBot={setBot}
              />
              <div className="setting">
                <span className="muted">Подсказки сильного бота</span>
                <div className="bot-choice">
                  {[false, true].map((on) => (
                    <button key={String(on)} type="button" className={`chip ${hints === on ? 'on' : ''}`} onClick={() => chooseHints(on)}>
                      {on ? 'С подсказками' : 'Без подсказок'}
                    </button>
                  ))}
                </div>
              </div>
              {hints && (
                <div className="muted small">
                  {dialog === 'bot'
                    ? 'На каждом вашем ходу сильный бот подскажет, что бы он сделал на вашем месте и почему. Партия считается в статистике отдельно.'
                    : 'Подсказки увидят оба игрока: кто присоединится, увидит в списке игр «с подсказками». Партия считается в статистике отдельно.'}
                </div>
              )}
              <div className="muted small">{settingsText(rules)}</div>
              {error && <div className="form-error">{error}</div>}
              <button
                className="primary wide"
                onClick={() => run(() => (dialog === 'bot' ? api.create(me.username, 'bot', rules, bot, hints) : api.create(me.username, 'open', rules, undefined, hints)))}
              >
                {dialog === 'bot' ? 'Играть' : 'Создать'}
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  )
}
