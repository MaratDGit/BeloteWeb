import { useEffect, useState } from 'react'
import { api, type Dashboard as Data } from './api'
import { botStatLabel } from './cards'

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
    if (!d) return <div className="muted">Загрузка…</div>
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
            {toto && d.recent.length > 0 && (
              <p className="muted small">Totogaming закрывает стол раньше, чем покажет итог, поэтому последнюю раздачу сайт считает сам: счёт может отличаться на 1–2 очка.</p>
            )}
          </section>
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
