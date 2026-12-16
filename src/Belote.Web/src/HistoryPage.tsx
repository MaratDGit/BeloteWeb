import { useEffect, useState } from 'react'
import { api, type HistoryItem } from './api'
import { END_REASON } from './cards'
import { ReviewView } from './ReviewView'

interface Filter {
  player: string
  target: string
  result: string
  reason: string
  from: string
  to: string
}
const NO_FILTER: Filter = { player: '', target: '', result: '', reason: '', from: '', to: '' }

function matches(h: HistoryItem, f: Filter) {
  const names = h.seats.map((s) => (s.name ?? '').toLowerCase())
  if (f.player && !names.some((n) => n.includes(f.player.trim().toLowerCase()))) return false
  if (f.target && String(h.targetScore) !== f.target) return false
  if (f.result === 'first' && h.winner !== 0) return false
  if (f.result === 'second' && h.winner !== 1) return false
  const reason = h.endReason ?? 'score'
  if (f.reason === 'score' && reason !== 'score') return false
  if (f.reason === 'other' && reason === 'score') return false
  const t = new Date(h.finishedAt).getTime()
  if (f.from && t < new Date(f.from).getTime()) return false
  if (f.to && t >= new Date(f.to).getTime() + 86400000) return false
  return true
}

function FilterModal({ value, onApply, onClose }: { value: Filter; onApply: (f: Filter) => void; onClose: () => void }) {
  const [f, setF] = useState(value)
  const set = (p: Partial<Filter>) => setF({ ...f, ...p })
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose()
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])
  return (
    <div className="modal-backdrop" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div className="modal small-modal" role="dialog" aria-modal="true" aria-label="Фильтр">
        <div className="modal-head">
          <h2>Фильтр</h2>
          <button className="ghost" onClick={onClose} aria-label="Закрыть">
            ✕
          </button>
        </div>
        <div className="modal-body stack">
          <label className="field">
            <span>Игрок</span>
            <input value={f.player} onChange={(e) => set({ player: e.target.value })} placeholder="имя" autoComplete="off" />
          </label>
          <label className="field">
            <span>Победил</span>
            <select value={f.result} onChange={(e) => set({ result: e.target.value })}>
              <option value="">Любой</option>
              <option value="first">Первый игрок</option>
              <option value="second">Второй игрок</option>
            </select>
          </label>
          <label className="field">
            <span>Играли до</span>
            <select value={f.target} onChange={(e) => set({ target: e.target.value })}>
              <option value="">Любой счёт</option>
              <option value="51">51</option>
              <option value="101">101</option>
              <option value="201">201</option>
            </select>
          </label>
          <label className="field">
            <span>Итог</span>
            <select value={f.reason} onChange={(e) => set({ reason: e.target.value })}>
              <option value="">Любой</option>
              <option value="score">Набраны очки</option>
              <option value="other">Время, выход, сдача</option>
            </select>
          </label>
          <div className="date-pair">
            <label className="field">
              <span>С даты</span>
              <input type="date" value={f.from} onChange={(e) => set({ from: e.target.value })} />
            </label>
            <label className="field">
              <span>По дату</span>
              <input type="date" value={f.to} onChange={(e) => set({ to: e.target.value })} />
            </label>
          </div>
          <div className="row-buttons">
            <button className="primary" onClick={() => onApply(f)}>
              Применить
            </button>
            <button className="secondary" onClick={() => onApply(NO_FILTER)}>
              Сбросить
            </button>
          </div>
        </div>
      </div>
    </div>
  )
}

export function HistoryPage({ isAdmin }: { isAdmin: boolean }) {
  const [error, setError] = useState<string>()
  const [past, setPast] = useState<HistoryItem[]>()
  const [reviewKey, setReviewKey] = useState<number>()
  const [filter, setFilter] = useState<Filter>(NO_FILTER)
  const [filterOpen, setFilterOpen] = useState(false)
  async function remove(h: HistoryItem) {
    if (!confirm(`Удалить партию ${h.seats[0]?.name ?? 'игрок'} — ${h.seats[1]?.name ?? 'игрок'} (${h.scores[0]} : ${h.scores[1]})? Это нельзя отменить.`)) return
    setError(undefined)
    try {
      await api.deleteHistory(h.key)
      setPast((p) => p?.filter((x) => x.key !== h.key))
    } catch (e) {
      setError(String((e as Error).message ?? e))
    }
  }
  const active = Object.values(filter).filter(Boolean).length
  const shown = past?.filter((h) => matches(h, filter))

  useEffect(() => {
    api.history().then(setPast).catch(() => setPast([]))
  }, [])

  return (
    <section className="panel">
      <div className="panel-head">
        <h3>История партий</h3>
        <button className="secondary small" onClick={() => setFilterOpen(true)}>
          Фильтр{active > 0 ? ` (${active})` : ''}
        </button>
      </div>
      {error && <div className="form-error">{error}</div>}
      {!past || !shown ? (
        <div className="muted">Загрузка…</div>
      ) : past.length === 0 ? (
        <div className="muted empty-games">Пока нет сохранённых партий (они появляются после окончания матча, если подключена база).</div>
      ) : shown.length === 0 ? (
        <div className="muted empty-games">Ничего не найдено по фильтру.</div>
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
              {shown.map((h) => {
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
                      <button className="secondary small" onClick={() => setReviewKey(h.key)}>
                        Разбор
                      </button>
                      {isAdmin && (
                        <button className="danger small" onClick={() => remove(h)}>
                          Удалить
                        </button>
                      )}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
      {filterOpen && (
        <FilterModal
          value={filter}
          onApply={(f) => {
            setFilter(f)
            setFilterOpen(false)
          }}
          onClose={() => setFilterOpen(false)}
        />
      )}
      {reviewKey != null && <ReviewView historyKey={reviewKey} onClose={() => setReviewKey(undefined)} />}
    </section>
  )
}
