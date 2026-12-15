import { useEffect, useState } from 'react'
import { api, type Dashboard as Data } from './api'
import { BOT_LABEL } from './cards'

const pct = (w: number, g: number) => (g ? Math.round((w / g) * 100) : 0)

function Tile({ label, value, hint }: { label: string; value: string | number; hint?: string }) {
  return (
    <div className="tile">
      <div className="tile-value">{value}</div>
      <div className="tile-label">{label}</div>
      {hint && <div className="tile-hint">{hint}</div>}
    </div>
  )
}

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

export function DashboardPage({ userId }: { userId?: string }) {
  const [d, setD] = useState<Data>()
  const [error, setError] = useState<string>()

  useEffect(() => {
    api.dashboard(userId).then(setD).catch((e) => setError(String(e.message ?? e)))
  }, [userId])

  if (error) return <div className="form-error">{error}</div>
  if (!d) return <div className="muted">Загрузка…</div>
  if (d.total.games === 0)
    return (
      <div className="panel empty-state">
        <div className="empty-icon">♠</div>
        <h3>Пока нет сыгранных партий</h3>
        <p className="muted">Сыграйте партию до конца — здесь появятся дашборды по ботам и по вашим играм.</p>
        <a className="primary" href="#/games">
          К играм
        </a>
      </div>
    )

  const rate = pct(d.total.wins, d.total.games)
  const maxDay = Math.max(1, ...d.days.map((x) => x.games))

  return (
    <div className="dash">
      <div className="tiles">
        <Tile label="Партий" value={d.total.games} />
        <Tile label="Побед" value={d.total.wins} hint={`поражений: ${d.total.losses}`} />
        <Tile label="Серия побед" value={d.winStreak} hint={`лучшая: ${d.bestStreak}`} />
        <Tile label="Раздач в партии" value={d.avgHands} hint="в среднем" />
      </div>

      <div className="dash-grid">
        <section className="panel">
          <h3>Победы</h3>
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

        <section className="panel">
          <h3>По ботам</h3>
          {d.byBot.length === 0 ? (
            <div className="muted">Партий с ботами ещё не было.</div>
          ) : (
            d.byBot.map((b) => (
              <RateRow
                key={b.bot}
                name={BOT_LABEL[b.bot] ?? b.bot}
                games={b.games}
                wins={b.wins}
                extra={`разница очков ${b.avgScoreDiff > 0 ? '+' : ''}${b.avgScoreDiff}`}
              />
            ))
          )}
        </section>

        <section className="panel">
          <h3>По играм: счёт</h3>
          {d.byTarget.map((t) => (
            <RateRow key={t.name} name={t.name} games={t.games} wins={t.wins} />
          ))}
          <h3 className="sub">По играм: комбинации</h3>
          {d.byCombos.map((t) => (
            <RateRow key={t.name} name={t.name} games={t.games} wins={t.wins} />
          ))}
        </section>

        <section className="panel">
          <h3>Против людей</h3>
          {d.byOpponent.length === 0 ? (
            <div className="muted">Партий с людьми ещё не было.</div>
          ) : (
            d.byOpponent.map((t) => <RateRow key={t.name} name={t.name} games={t.games} wins={t.wins} />)
          )}
        </section>

        <section className="panel wide-panel">
          <h3>Последние 14 дней</h3>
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

        <section className="panel wide-panel">
          <h3>Последние партии</h3>
          <div className="recent">
            {d.recent.map((g, i) => (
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
      </div>
    </div>
  )
}
