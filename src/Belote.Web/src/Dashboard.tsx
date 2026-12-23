import { useEffect, useState } from 'react'
import { createPortal } from 'react-dom'
import { api, type ComboCount, type ComboStat, type Dashboard as Data } from './api'
import { botStatLabel } from './cards'
import { DashboardSkeleton } from './Skeleton'

const pct = (w: number, g: number) => (g ? Math.round((w / g) * 100) : 0)

/** A row with a win-rate bar: label, wins of games, bar. */
function RateRow({ name, games, wins, extra }: { name: string; games: number; wins: number; extra?: string }) {
  const p = pct(wins, games)
  return (
    <div className="rate-row">
      <div className="rate-head">
        <b>{name}</b>
        <span className="muted small">
          {wins} из {games} · {p}%{extra ? ` · ${extra}` : ''}
        </span>
      </div>
      <div className="bar">
        <div className="bar-fill" style={{ width: `${p}%` }} />
      </div>
    </div>
  )
}

const dram = (n: number) => `${n.toLocaleString('en-US')} ֏`
const signed = (n: number) => `${n > 0 ? '+' : ''}${dram(n)}`

/** Totogaming: win rate and money by stake. */
function Stakes({ list }: { list: Data['byStake'] }) {
  const paid = list.filter((s) => s.net != null)
  const sum = (f: (s: Data['byStake'][number]) => number) => paid.reduce((n, s) => n + f(s), 0)
  const net = sum((s) => s.net ?? 0)
  return (
    <section className="panel rates stakes">
      <div className="panel-head">
        <h3>По ставкам</h3>
        {paid.length > 0 && (
          <span className="small">
            поставлено {dram(sum((s) => (s.stake ?? 0) * s.games))} · итог <b className={net < 0 ? 'minus' : 'plus'}>{signed(net)}</b>
          </span>
        )}
      </div>
      {list.length === 0 ? (
        <div className="muted">Партий за этот период нет.</div>
      ) : (
        list.map((s) => (
          <RateRow
            key={s.stake ?? 'none'}
            name={s.stake == null ? 'ставка не записана' : dram(s.stake)}
            games={s.games}
            wins={s.wins}
            extra={s.net == null ? undefined : `итог ${signed(s.net)}`}
          />
        ))
      )}
    </section>
  )
}

const COMBOS: [keyof ComboCount, string][] = [
  ['tierce', 'Терц'],
  ['fifty', '50'],
  ['hundred', '100'],
  ['four', '4 карты'],
  ['belote', 'Блот'],
]
const all = (c: ComboCount) => COMBOS.reduce((n, [k]) => n + c[k], 0)

/** Totogaming: how many combinations of the person and of the opponents counted; the popup has them by opponent. */
function Combos({ list }: { list: ComboStat[] }) {
  const [details, setDetails] = useState(false)
  const sum = (side: 'mine' | 'theirs', k: keyof ComboCount) => list.reduce((n, o) => n + o[side][k], 0)
  const total = (side: 'mine' | 'theirs') => list.reduce((n, o) => n + all(o[side]), 0)
  return (
    <section className="panel rates combos">
      <div className="panel-head">
        <h3>Комбинации</h3>
        {list.length > 0 && (
          <button type="button" className="chip" onClick={() => setDetails(true)}>
            По соперникам
          </button>
        )}
      </div>
      {list.length === 0 ? (
        <div className="muted">Партий за этот период нет.</div>
      ) : (
        <>
          <div className="muted small">Только засчитанные в раздачах.</div>
          <table className="combo-table">
            <thead>
              <tr>
                <th />
                <th>Я</th>
                <th>Соперники</th>
              </tr>
            </thead>
            <tbody>
              {COMBOS.map(([k, name]) => (
                <tr key={k}>
                  <td>{name}</td>
                  <td className="me">{sum('mine', k)}</td>
                  <td className="opp">{sum('theirs', k)}</td>
                </tr>
              ))}
              <tr className="sum">
                <td>Всего</td>
                <td className="me">{total('mine')}</td>
                <td className="opp">{total('theirs')}</td>
              </tr>
            </tbody>
          </table>
        </>
      )}
      {details && <CombosModal list={list} onClose={() => setDetails(false)} />}
    </section>
  )
}

function CombosModal({ list, onClose }: { list: ComboStat[]; onClose: () => void }) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose()
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])
  // out of the card: it scrolls on its own
  return createPortal(
    <div className="modal-backdrop" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div className="modal combo-modal" role="dialog" aria-modal="true" aria-label="Комбинации по соперникам">
        <div className="modal-head">
          <h2>Комбинации по соперникам</h2>
          <button type="button" className="ghost" onClick={onClose} aria-label="Закрыть">
            ✕
          </button>
        </div>
        <div className="muted small combo-note">
          В каждой клетке: <b className="me">я</b> : <b className="opp">соперник</b>. Только засчитанные: в раздаче — комбинации одной стороны, старшие; Блот — всегда.
        </div>
        <div className="combo-scroll">
          <table className="combo-table">
            <thead>
              <tr>
                <th>Соперник</th>
                <th>Партий</th>
                <th>Раздач</th>
                {COMBOS.map(([k, name]) => (
                  <th key={k}>{name}</th>
                ))}
                <th>Всего</th>
              </tr>
            </thead>
            <tbody>
              {list.map((o) => (
                <tr key={o.opponent}>
                  <td>
                    <b>{o.opponent}</b>
                  </td>
                  <td>{o.games}</td>
                  <td>{o.hands}</td>
                  {COMBOS.map(([k]) => (
                    <Pair key={k} mine={o.mine[k]} theirs={o.theirs[k]} />
                  ))}
                  <Pair mine={all(o.mine)} theirs={all(o.theirs)} />
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </div>,
    document.body,
  )
}

function Pair({ mine, theirs }: { mine: number; theirs: number }) {
  if (mine === 0 && theirs === 0) return <td className="muted">–</td>
  return (
    <td>
      <b className="me">{mine}</b> : <b className="opp">{theirs}</b>
    </td>
  )
}

const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
const ago = (days: number) => {
  const d = new Date()
  d.setDate(d.getDate() - days)
  return iso(d)
}

type Preset = { id: string; label: string; range: () => [string, string] }
const PRESETS: Preset[] = [
  { id: 'all', label: 'Всё время', range: () => ['', ''] },
  { id: 'today', label: 'Сегодня', range: () => [ago(0), ago(0)] },
  { id: 'yesterday', label: 'Вчера', range: () => [ago(1), ago(1)] },
  { id: '7', label: '7 дней', range: () => [ago(6), ago(0)] },
  { id: '30', label: '30 дней', range: () => [ago(29), ago(0)] },
  {
    id: 'month',
    label: 'Этот месяц',
    range: () => {
      const n = new Date()
      return [iso(new Date(n.getFullYear(), n.getMonth(), 1)), ago(0)]
    },
  },
]

type Site = 'ours' | 'toto'
const SITE_KEY = 'belote.dash.site'

export function DashboardPage() {
  const [site, setSite] = useState<Site>(() => (localStorage.getItem(SITE_KEY) === 'toto' ? 'toto' : 'ours'))
  const toto = site === 'toto'
  const [d, setD] = useState<Data>()
  const [error, setError] = useState<string>()
  const [preset, setPreset] = useState('all')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [botsOnly, setBotsOnly] = useState(false)

  useEffect(() => {
    // a late answer of the other tab or period must not replace the chosen one
    let current = true
    api
      .dashboard(from || undefined, to || undefined, !toto && botsOnly, toto)
      .then((x) => {
        if (!current) return
        setD(x)
        setError(undefined)
      })
      .catch((e) => current && setError(String(e.message ?? e)))
    return () => {
      current = false
    }
  }, [from, to, botsOnly, toto])

  const open = (s: Site) => {
    if (s === site) return
    localStorage.setItem(SITE_KEY, s)
    setD(undefined)
    setSite(s)
  }

  const pick = (p: Preset) => {
    const [f, t] = p.range()
    setPreset(p.id)
    setFrom(f)
    setTo(t)
  }
  const filtered = from !== '' || to !== '' || (!toto && botsOnly)

  const body = () => {
    if (error) return <div className="form-error">{error}</div>
    if (!d) return <DashboardSkeleton toto={toto} />
    if (d.total.games === 0 && !filtered)
      return toto ? (
        <div className="panel empty-state">
          <h3>Пока нет ваших партий на Totogaming</h3>
          <p className="muted">Играйте там с включённым агентом: каждая ваша партия запишется и попадёт сюда. Чужие партии и повторы не считаются.</p>
          {d.undecided > 0 && <p className="muted">Записей без ясного исхода: {d.undecided}.</p>}
        </div>
      ) : (
        <div className="panel empty-state">
          <h3>Пока нет сыгранных партий</h3>
          <p className="muted">Сыграйте партию до конца — здесь появятся дашборды по ботам и по вашим играм.</p>
          <a className="primary" href="#/games">
            К играм
          </a>
        </div>
      )

    const rate = pct(d.total.wins, d.total.games)
    const maxDay = Math.max(1, ...d.days.map((x) => x.games))
    // The chart's title follows the filter; the server shows at most 31 days, so say so when games are left out.
    const ddmm = (s: string) => `${s.slice(8, 10)}.${s.slice(5, 7)}`
    const period = !filtered
      ? 'всё время'
      : preset === 'custom'
        ? from && to
          ? from === to ? ddmm(from) : `${ddmm(from)} – ${ddmm(to)}`
          : from ? `с ${ddmm(from)}` : `по ${ddmm(to)}`
        : (PRESETS.find((p) => p.id === preset)?.label ?? '').toLowerCase()
    const shown = d.days.reduce((n, x) => n + x.games, 0)
    const cut = shown < d.total.games && d.days.length > 0 ? ` (на графике последние ${d.days.length} дн.)` : ''

    return (
      <div className="dash-grid">
        <div className="dash-side">
          {!toto && (
          <section className="panel">
            <h3>Последние партии</h3>
            <div className="recent">
              {d.recent.length === 0 && <div className="muted">Партий за этот период нет.</div>}
                {d.recent.slice(0, 6).map((g, i) => (
                <div key={i} className="recent-row">
                  <span className={`badge ${g.won ? 'win' : 'loss'}`}>{g.won ? 'победа' : 'поражение'}</span>
                  <b className="recent-opp">{g.opponent}</b>
                  <span>
                    {g.scores[0]} : {g.scores[1]}
                  </span>
                  <span className="muted small hide-sm">до {g.targetScore}</span>
                  <span className="muted small">
                    {new Date(g.finishedAt).toLocaleString('ru-RU', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })}
                  </span>
                </div>
              ))}
            </div>
          </section>
          )}
          <section className="panel">
            <h3>{toto ? 'По соперникам (ID)' : 'Против людей'}</h3>
            {d.byOpponent.length === 0 ? (
              <div className="muted">{toto ? 'Партий за этот период нет.' : 'Партий с людьми ещё не было.'}</div>
            ) : (
              d.byOpponent.map((t) => <RateRow key={t.name} name={t.name} games={t.games} wins={t.wins} />)
            )}
          </section>
        </div>


        <section className="panel">
          <div className="panel-head">
            <h3>Победы</h3>
            <span className="muted small">партий: {d.total.games}{d.undecided > 0 ? ` · исход неизвестен: ${d.undecided}` : ''}</span>
          </div>
          <div className="ring-wrap">
            <div className="win-ring" style={{ ['--p' as string]: `${rate}%` }}>
              <div className="win-ring-in">
                <b>{rate}%</b>
                <span className="muted small">побед</span>
              </div>
            </div>
            <div className="legend">
              <div>
                <i className="dot win" /> победы: {d.total.wins}
              </div>
              <div>
                <i className="dot loss" /> поражения: {d.total.losses}
              </div>
            </div>
          </div>
        </section>

        {!toto && (
        <section className="panel rates">
          <h3>По ботам</h3>
          {d.byBot.length === 0 ? (
            <div className="muted">Партий с ботами ещё не было.</div>
          ) : (
            d.byBot.map((b) => (
              <RateRow
                key={b.bot}
                name={botStatLabel(b.bot)}
                games={b.games}
                wins={b.wins}
                extra={b.games > 0 ? `разница очков ${b.avgScoreDiff > 0 ? '+' : ''}${b.avgScoreDiff}` : undefined}
              />
            ))
          )}
        </section>
        )}

        <section className="panel rates">
          <h3>По играм: счёт</h3>
          {d.byTarget.map((t) => (
            <RateRow key={t.name} name={t.name} games={t.games} wins={t.wins} />
          ))}
        </section>

        {!toto && (
        <section className="panel rates">
          <h3>По играм: комбинации</h3>
          {d.byCombos.map((t) => (
            <RateRow key={t.name} name={t.name} games={t.games} wins={t.wins} />
          ))}
        </section>
        )}

        {toto && <Stakes list={d.byStake ?? []} />}
        {toto && <Combos list={d.announced ?? []} />}

        <section className="panel wide-panel">
          <h3>
            По дням: {period}
            {cut && <span className="muted small">{cut}</span>}
          </h3>
          <div className="columns">
            {d.days.map((x) => (
              <div key={x.day} className="col" title={`${x.day}: партий ${x.games}, побед ${x.wins}`}>
                <div className="col-bar">
                  <div className="col-games" style={{ height: `${(x.games / maxDay) * 100}%` }}>
                    <div className="col-wins" style={{ height: x.games ? `${(x.wins / x.games) * 100}%` : 0 }} />
                  </div>
                </div>
                <div className="col-label">{x.day.slice(8)}</div>
              </div>
            ))}
          </div>
          <div className="legend row">
            <span>
              <i className="dot win" /> победы
            </span>
            <span>
              <i className="dot loss" /> остальные партии
            </span>
          </div>
        </section>
      </div>
    )
  }

  return (
    <div className="dash">
      <div className="panel filters">
        <div className="chips">
          {PRESETS.map((p) => (
            <button key={p.id} type="button" className={`chip${preset === p.id ? ' on' : ''}`} onClick={() => pick(p)}>
              {p.label}
            </button>
          ))}
          {!toto && (
          <button type="button" className={`chip${botsOnly ? ' on' : ''}`} onClick={() => setBotsOnly(!botsOnly)}>
            Только с ботами
          </button>
          )}
        </div>
        <div className="range">
          <label>
            <span className="muted small">с</span>
            <input
              type="date"
              value={from}
              max={to || undefined}
              onChange={(e) => {
                setPreset('custom')
                setFrom(e.target.value)
              }}
            />
          </label>
          <label>
            <span className="muted small">по</span>
            <input
              type="date"
              value={to}
              min={from || undefined}
              onChange={(e) => {
                setPreset('custom')
                setTo(e.target.value)
              }}
            />
          </label>
        </div>
      </div>
      <div className="chips">
        {(['ours', 'toto'] as Site[]).map((x) => (
          <button key={x} type="button" className={`chip${site === x ? ' on' : ''}`} onClick={() => open(x)}>
            {x === 'toto' ? 'Totogaming' : 'Наши игры'}
          </button>
        ))}
      </div>
      {body()}
    </div>
  )
}
