import { useEffect, useState } from 'react'
import { api, type HistoryItem } from './api'
import { END_REASON } from './cards'
import { ReviewView } from './ReviewView'

export function HistoryPage() {
  const [past, setPast] = useState<HistoryItem[]>()
  const [reviewKey, setReviewKey] = useState<number>()

  useEffect(() => {
    api.history().then(setPast).catch(() => setPast([]))
  }, [])

  return (
    <section className="panel">
      <h3>История партий</h3>
      {!past ? (
        <div className="muted">Загрузка…</div>
      ) : past.length === 0 ? (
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
                const nm = (s?: { name?: string }) => s?.name ?? 'игрок'
                return (
                  <tr key={h.key}>
                    <td className="muted">{new Date(h.finishedAt).toLocaleString('ru-RU', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })}</td>
                    <td>
                      <b className={h.winner === 0 ? 'won' : ''}>{nm(h.seats[0])}</b> — <b className={h.winner === 1 ? 'won' : ''}>{nm(h.seats[1])}</b>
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
      {reviewKey != null && <ReviewView historyKey={reviewKey} onClose={() => setReviewKey(undefined)} />}
    </section>
  )
}
