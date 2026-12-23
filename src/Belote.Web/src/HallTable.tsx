import { useEffect, useState } from 'react'
import { api, type HallRow, type HallState, type OpponentProfile } from './api'
import { OpponentMark } from './OpponentCard'
import { TableSkeleton } from './Skeleton'

/** The other site's words (Armenian) in Russian; anything unknown is shown as it is there. */
const WORDS: Record<string, string> = {
  'Դասական': 'Классический',
  'Բաց': 'Открытый',
  'Բոյ': 'Бой',
  'Առանց 4 թղթի և 100-ի': 'Без 4 карт и 100',
  'Միայն թերզ': 'Только терц',
  'Առանց կոմբինացիաների': 'Без комбинаций',
  '«Կապուտ»–ը՝ 2 միավոր': 'Капут — 2 очка',
  'conventionDoubleScoreForBoy': 'Бой — двойной счёт',
  'Թաքցնել ID': 'Скрытый ID',
  'Մասնավոր խաղ': 'Частная игра',
  'Քուանշ Սուր': 'Куанш сур',
}
const say = (s: string) => WORDS[s] ?? s.replace(/վրկ\.?/g, 'сек').replace(/ր(?=\s|$)/g, 'мин')

const seated = (p: string) => p !== '' && p !== '-'
// the page keeps status 3 for a moment after the second player sat down
const waits = (r: HallRow) => r.status === '3' && !seated(r.player2)
const plays = (r: HallRow) => r.status === '4' || seated(r.player2)

/** The rows carry no id: the players, the stake and the settings name a game (a repeated one gets a number). */
function keyed(rows: HallRow[]) {
  const seen = new Map<string, number>()
  return rows.map((r) => {
    const k = [r.player1, r.player2, r.stake, r.target, r.time, r.type].join('|')
    const n = (seen.get(k) ?? 0) + 1
    seen.set(k, n)
    return { key: `${k}#${n}`, r }
  })
}

/** What the person wants to see; '' = everything. Kept in this browser. */
const NO_FILTERS = { type: '', state: '', target: '', time: '', condition: '', from: '', to: '', player: '', played: false }
type Filters = typeof NO_FILTERS
const FILTERS_KEY = 'belote.hall.filters'

function loadFilters(): Filters {
  try {
    return { ...NO_FILTERS, ...(JSON.parse(localStorage.getItem(FILTERS_KEY) ?? '{}') as Partial<Filters>) }
  } catch {
    return NO_FILTERS
  }
}

/** «100382776/1» in the table is the player 100382776. */
const idOf = (player: string) => player.split('/')[0].trim()
/** The stake itself: «300/ 600» is 300, doubled up to 600. */
const stakeOf = (r: HallRow) => Number(r.stake.split('/')[0].replace(/\D/g, ''))
const conditionsOf = (r: HallRow) => r.conditions.map((c) => say(c.text || c.icon))

function matches(r: HallRow, f: Filters, played: Map<string, number>) {
  return (
    (!f.type || r.type === f.type) &&
    (!f.state || (f.state === 'waits' ? waits(r) : plays(r))) &&
    (!f.target || r.target === f.target) &&
    (!f.time || r.time === f.time) &&
    (!f.condition || conditionsOf(r).includes(f.condition)) &&
    (!f.from || stakeOf(r) >= Number(f.from)) &&
    (!f.to || stakeOf(r) <= Number(f.to)) &&
    (!f.player || r.player1.includes(f.player) || r.player2.includes(f.player)) &&
    (!f.played || played.has(idOf(r.player1)) || played.has(idOf(r.player2)))
  )
}

/** The values the table has now, and the chosen one also when it is not there at the moment. */
function options(values: string[], chosen: string) {
  return [...new Set([...values, chosen])].filter(Boolean).sort((a, b) => a.localeCompare(b, 'ru', { numeric: true }))
}

function Pick({ label, value, values, name = (v) => v, onChange }: { label: string; value: string; values: string[]; name?: (v: string) => string; onChange: (v: string) => void }) {
  return (
    <label>
      <span>{label}</span>
      <select value={value} className={value ? 'on' : undefined} onChange={(e) => onChange(e.target.value)}>
        <option value="">все</option>
        {values.map((v) => (
          <option key={v} value={v}>
            {name(v)}
          </option>
        ))}
      </select>
    </label>
  )
}

function FilterBar({ rows, f, set, played }: { rows: HallRow[]; f: Filters; set: (f: Filters) => void; played: Map<string, number> }) {
  const put = (p: Partial<Filters>) => set({ ...f, ...p })
  const digits = (v: string) => v.replace(/\D/g, '').slice(0, 9)
  return (
    <div className="hall-filters">
      <Pick label="Тип" value={f.type} values={options(rows.map((r) => r.type), f.type)} name={say} onChange={(type) => put({ type })} />
      <Pick label="Состояние" value={f.state} values={['waits', 'plays']} name={(v) => (v === 'waits' ? 'ждёт соперника' : 'играют')} onChange={(state) => put({ state })} />
      <label>
        <span>Ставка от</span>
        <input value={f.from} className={f.from ? 'on' : undefined} inputMode="numeric" placeholder="0" onChange={(e) => put({ from: digits(e.target.value) })} />
      </label>
      <label>
        <span>до</span>
        <input value={f.to} className={f.to ? 'on' : undefined} inputMode="numeric" placeholder="∞" onChange={(e) => put({ to: digits(e.target.value) })} />
      </label>
      <Pick label="Игра до" value={f.target} values={options(rows.map((r) => r.target), f.target)} onChange={(target) => put({ target })} />
      <Pick label="Время" value={f.time} values={options(rows.map((r) => r.time), f.time)} name={say} onChange={(time) => put({ time })} />
      <Pick label="Условие" value={f.condition} values={options(rows.flatMap(conditionsOf), f.condition)} onChange={(condition) => put({ condition })} />
      <label>
        <span>ID игрока</span>
        <input value={f.player} className={`hall-player${f.player ? ' on' : ''}`} inputMode="numeric" placeholder="любой" onChange={(e) => put({ player: digits(e.target.value) })} />
      </label>
      <button
        type="button"
        className={`chip ${f.played ? 'on' : ''}`}
        title="Столы, где сидит кто-то из соперников ваших сохранённых партий"
        onClick={() => put({ played: !f.played })}
      >
        С кем я играл ({played.size})
      </button>
      {JSON.stringify(f) !== JSON.stringify(NO_FILTERS) && (
        <button type="button" className="chip" onClick={() => set(NO_FILTERS)}>
          Сбросить
        </button>
      )}
    </div>
  )
}

/** «Столы тото»: the table of created games in Totogaming's hall as the desktop agent reads it, asked for every second. */
export function HallTable({ opponents, onOpponent }: { opponents: Map<string, OpponentProfile>; onOpponent: (id: string) => void }) {
  const [f, setF] = useState(loadFilters)
  const setFilters = (n: Filters) => {
    setF(n)
    localStorage.setItem(FILTERS_KEY, JSON.stringify(n))
  }
  // the opponents of the person's saved games: ID → how many games
  const played = new Map([...opponents].map(([id, p]) => [id, p.games]))
  const [hall, setHall] = useState<HallState | null>()
  const [error, setError] = useState<string>()

  useEffect(() => {
    let stop = false
    let timer: ReturnType<typeof setTimeout> | undefined
    let rev: number | undefined
    const tick = async () => {
      try {
        const h = await api.liveHall(rev)
        if (stop) return
        setError(undefined)
        if (h.rev === undefined) setHall(null)
        else {
          const state = h as HallState
          rev = state.rev
          // no table in the answer = the same as before
          setHall((old) => ({ ...state, table: state.table ?? old?.table }))
        }
      } catch (e) {
        if (stop) return
        setError(String((e as Error).message ?? e))
      }
      if (!stop) timer = setTimeout(tick, 1000)
    }
    void tick()
    return () => {
      stop = true
      clearTimeout(timer)
    }
  }, [])

  const rows = hall?.table?.rows ?? []
  const filters = hall?.table?.filters ?? []
  const live = !!hall?.live && !error
  const shown = rows.filter((r) => matches(r, f, played))
  const player = (p: string) => {
    const known = opponents.get(idOf(p))
    if (!known) return <td>{p}</td>
    return (
      <td>
        <button type="button" className="opponent-id" title="Карточка соперника" onClick={() => onOpponent(known.id)}>
          {p}
        </button>
        <span className="hall-played" title={`Партий с этим игроком: ${known.games}`}>
          ×{known.games}
        </span>
        <OpponentMark p={known} />
      </td>
    )
  }

  return (
    <section className="panel hall-panel">
      <div className="hall-head">
        <h3>Столы Totogaming</h3>
        {hall && (
          <>
            <span className={live ? 'hall-live' : 'muted'}>{live ? '● в реальном времени' : `○ не обновляется с ${new Date(hall.updated).toLocaleTimeString('ru-RU')}`}</span>
            <span className="muted">
              ждут соперника: <b>{rows.filter(waits).length}</b> · играют: <b>{rows.filter(plays).length}</b>
              {shown.length !== rows.length && (
                <>
                  {' '}
                  · показано: <b>{shown.length}</b> из {rows.length}
                </>
              )}
            </span>
          </>
        )}
      </div>
      {error && <div className="form-error">Нет связи с сервером: {error}</div>}
      {hall === undefined && !error && <TableSkeleton rows={8} cols={7} />}
      {(hall === null || (hall && !live && !error)) && (
        <div className="muted">Таблицу читает агент: откройте в его Chrome Totogaming → Блот, страницу со списком столов.</div>
      )}
      {filters.length > 0 && (
        <div className="muted small">На Totogaming включён фильтр: {filters.map(say).join(', ')}. Остальные столы там скрыты, поэтому их нет и здесь.</div>
      )}
      {hall && <FilterBar rows={rows} f={f} set={setFilters} played={played} />}
      {hall && rows.length === 0 && <div className="muted">В таблице нет столов.</div>}
      {rows.length > 0 && shown.length === 0 && (
        <div className="muted">
          {f.played && played.size === 0
            ? 'Пока нет сохранённых партий с ID соперника: он записывается с каждой новой партией.'
            : 'Под фильтры сейчас не подходит ни один стол.'}
        </div>
      )}
      {shown.length > 0 && (
        <div className={`games-table-wrap${live ? '' : ' hall-old'}`}>
          <table className="games-table hall-table">
            <thead>
              <tr>
                <th>Тип</th>
                <th title="Время партии / хода">Время</th>
                <th>До</th>
                <th>Игрок 1</th>
                <th>Счёт</th>
                <th>Игрок 2</th>
                <th>Условия</th>
                <th>Ставка / макс.</th>
                <th>Состояние</th>
              </tr>
            </thead>
            <tbody>
              {keyed(shown).map(({ key, r }) => (
                <tr key={key} className={waits(r) ? 'hall-waits' : undefined}>
                  <td>{say(r.type)}</td>
                  <td>{say(r.time)}</td>
                  <td>{r.target}</td>
                  {player(r.player1)}
                  <td>
                    <b key={r.score} className="hall-score">
                      {r.score}
                    </b>
                  </td>
                  {player(r.player2)}
                  <td>
                    {r.conditions.map((c, i) => (
                      <span key={i} className="hall-cond">
                        {say(c.text || c.icon)}
                      </span>
                    ))}
                  </td>
                  <td className="hall-stake">{r.stake.replace(/\s*\/\s*/g, ' / ')} ֏</td>
                  <td>{waits(r) ? 'ждёт' : plays(r) ? 'играют' : '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}
