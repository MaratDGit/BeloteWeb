import { DEFAULT_SETTINGS, type GameSettings } from './api'
import { BOT_LABEL } from './cards'

type ComboMode = 'none' | 'noHundred' | 'all'
const COMBO_MODES: { mode: ComboMode; label: string }[] = [
  { mode: 'none', label: 'Без комбинаций' },
  { mode: 'noHundred', label: 'Без 100 и 4 карт' },
  { mode: 'all', label: 'Все комбинации' },
]
const comboMode = (s: GameSettings): ComboMode =>
  !s.combinationsEnabled ? 'none' : s.fourOfAKindEnabled ? 'all' : 'noHundred'

/** Limits as on the server (GameEndpoints.CheckSettings). */
export const MOVE_MIN = 10
export const MOVE_MAX = 60
export const RESERVE_MAX = 900
export const clamp = (x: number, lo: number, hi: number) => (Number.isFinite(x) ? Math.min(hi, Math.max(lo, Math.round(x))) : lo)

/** The game form: score, combinations, timer, bot. Used by the lobby (this game) and by the settings popup (defaults). */
export function GameSettingsForm({
  settings,
  bot,
  bots,
  onChange,
  onBot,
  part,
}: {
  settings: GameSettings
  bot: string
  bots: string[]
  onChange: (patch: Partial<GameSettings>) => void
  onBot: (bot: string) => void
  /** Only the game rules or only the bot choice (the lobby shows them in separate sections); all when omitted. */
  part?: 'rules' | 'bot'
}) {
  const rules = part !== 'bot'
  const botPart = part !== 'rules'
  return (
    <div className="settings-form">
      {rules && (<>
      <div className="setting">
        <span className="muted">Счёт</span>
        <div className="bot-choice">
          {[51, 101, 201].map((t) => (
            <button key={t} type="button" className={`chip ${settings.targetScore === t ? 'on' : ''}`} onClick={() => onChange({ targetScore: t })}>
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
              type="button"
              className={`chip ${comboMode(settings) === mode ? 'on' : ''}`}
              onClick={() =>
                onChange({
                  combinationsEnabled: mode !== 'none',
                  fourOfAKindEnabled: mode === 'all',
                  hundredEnabled: mode === 'all',
                })
              }
            >
              {label}
            </button>
          ))}
        </div>
      </div>
      <div className="setting">
        <span className="muted">Бой (без козыря)</span>
        <div className="bot-choice">
          {[true, false].map((on) => (
            <button
              key={String(on)}
              type="button"
              className={`chip ${(settings.allowNoTrump !== false) === on ? 'on' : ''}`}
              onClick={() => onChange({ allowNoTrump: on })}
            >
              {on ? 'С боем' : 'Без боя'}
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
              onChange={(e) => onChange({ moveSeconds: Number(e.target.value) })}
              onBlur={() => onChange({ moveSeconds: clamp(settings.moveSeconds, MOVE_MIN, MOVE_MAX) })}
            />
            <span className="muted small">сек на ход</span>
          </label>
          <label>
            <input
              type="number"
              min={0}
              max={RESERVE_MAX / 60}
              value={settings.reserveSeconds / 60}
              onChange={(e) => onChange({ reserveSeconds: Math.round(Number(e.target.value) * 60) })}
              onBlur={() => onChange({ reserveSeconds: clamp(settings.reserveSeconds, 0, RESERVE_MAX) })}
            />
            <span className="muted small">мин запаса</span>
          </label>
          <button
            type="button"
            className="ghost small"
            onClick={() => onChange({ moveSeconds: DEFAULT_SETTINGS.moveSeconds, reserveSeconds: DEFAULT_SETTINGS.reserveSeconds })}
          >
            по умолчанию
          </button>
        </div>
      </div>
      </>)}
      {botPart && (
      <div className="setting">
        <span className="muted">Бот (для игры с ботом)</span>
        <div className="bot-choice">
          {(bots.length ? bots : ['expert']).filter((b) => b !== 'random').map((b) => (
            <button key={b} type="button" className={`chip ${bot === b ? 'on' : ''}`} onClick={() => onBot(b)}>
              {BOT_LABEL[b] ?? b}
            </button>
          ))}
        </div>
      </div>
      )}
    </div>
  )
}
