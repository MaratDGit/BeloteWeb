import { useEffect } from 'react'
import { createPortal } from 'react-dom'
import type { OpponentProfile, TakingStyle } from './api'
import { actionIdLabel } from './cards'
import { LevelMark } from './GameRatingPanel'
import { loss, OPPONENT_LEVEL, plural, units } from './rating'

const CERTAINTY = { low: 'предварительно', medium: 'средняя точность', high: 'надёжно' }

/** How strong an opponent is over all the games with it; «?» = too few hands to be sure. */
export function OpponentMark({ p }: { p?: OpponentProfile }) {
  if (!p?.level) return null
  const unsure = p.certainty === 'low'
  return (
    <span
      className={`rating-mark rating-${p.level}${unsure ? ' rating-unsure' : ''}`}
      title={`По решениям в ${p.hands} разд.: потери ${loss(p.loss ?? 0)} ± ${units(p.margin ?? 0)} очка за раздачу${unsure ? '. Раздач мало, это предварительно' : ''}`}
    >
      {OPPONENT_LEVEL[p.level]}
      {unsure && '?'}
    </span>
  )
}

/** The opponent's ID as a button that opens the card (plain text when there are no saved games with it). */
export function OpponentId({ id, p, onOpen }: { id: string; p?: OpponentProfile; onOpen: (id: string) => void }) {
  if (!p) return <b className="live-opponent">{id}</b>
  return (
    <>
      <button type="button" className="opponent-id" title="Карточка соперника" onClick={() => onOpen(p.id)}>
        {id}
      </button>
      <OpponentMark p={p} />
    </>
  )
}

const percent = (s: TakingStyle) => (s.hands ? `${Math.round((100 * s.took) / s.hands)}%` : '—')

/** Everything known about an opponent: level and how sure it is, results, style, the biggest mistakes, the games. */
export function OpponentCard({ p, onClose, onGame }: { p: OpponentProfile; onClose: () => void; onGame: (game: string) => void }) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose()
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])
  const waiting = p.history.filter((g) => g.hands === 0).length
  return createPortal(
    <div className="modal-backdrop" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div className="modal opponent-modal" role="dialog" aria-modal="true" aria-label={`Соперник ${p.id}`}>
        <div className="modal-head">
          <h2>
            {p.id} <OpponentMark p={p} />
          </h2>
          <button type="button" className="ghost" onClick={onClose} aria-label="Закрыть">
            ✕
          </button>
        </div>
        <div className="modal-body stack">
          {p.loss == null || p.margin == null ? (
            <div className="muted">Оценки пока нет: партии ещё считаются, или в них нет раздач, где видны все карты.</div>
          ) : (
            <div>
              <div>
                Теряет за раздачу: <b>{loss(p.loss)}</b> ± {units(p.margin)} <span className="muted">(0 — как сильный бот)</span>
              </div>
              <div className="small">
                Розыгрыш {loss(p.play ?? 0)}, торговля ≈ {loss(p.bid ?? 0)}
              </div>
              <div className="muted small">
                {p.certainty && CERTAINTY[p.certainty]}: оценено {p.hands} {plural(p.hands, 'раздача', 'раздачи', 'раздач')}
                {!p.level && ', для уровня нужно хотя бы 3'}
              </div>
            </div>
          )}
          <div>
            Партий с вами: <b>{p.games}</b> · вы выиграли <b>{p.won}</b>, проиграли <b>{p.lost}</b>
            {p.luck != null && (
              <div className="small">
                {Math.abs(p.luck) < 1 ? 'Карты: примерно поровну.' : `Карты помогали ${p.luck > 0 ? 'вам' : 'сопернику'}: ${units(p.luck)} очка за раздачу.`}
              </div>
            )}
          </div>
          {p.opponent.hands > 0 && (
            <div>
              <b className="small">Торговля</b>
              <div className="small">
                Берёт игру в {percent(p.opponent)} раздач ({p.opponent.took} из {p.opponent.hands}), вы — в {percent(p.me)}.
              </div>
              {p.opponent.scored > 0 && (
                <div className="small">
                  Когда берёт, набирает больше вас в {p.opponent.won} из {p.opponent.scored}.
                </div>
              )}
            </div>
          )}
          {p.mistakes.length > 0 && (
            <div className="stack" style={{ gap: 4 }}>
              <b className="small">Самые дорогие ошибки</b>
              {p.mistakes.map(({ game, mistake: m }) => (
                <button key={`${game}-${m.hand}-${m.trick ?? 0}`} type="button" className="rating-mistake" title="Открыть партию" onClick={() => onGame(game)}>
                  <span>
                    {game} · раздача {m.hand}, {m.trick ? `взятка ${m.trick}` : 'торговля'}: <b>{actionIdLabel(m.action)}</b>, лучше <b>{actionIdLabel(m.best)}</b>
                  </span>
                  <span className="rating-cost">−{units(m.loss)}</span>
                </button>
              ))}
            </div>
          )}
          <div className="stack" style={{ gap: 4 }}>
            <b className="small">Партии</b>
            {p.history.map((g) => (
              <button key={g.game} type="button" className="rating-mistake" title="Открыть партию" onClick={() => onGame(g.game)}>
                <span>
                  {new Date(g.at).toLocaleDateString('ru-RU', { day: '2-digit', month: '2-digit', year: '2-digit' })} · {g.game} ·{' '}
                  {g.won == null ? 'итог не виден' : g.won ? 'вы выиграли' : 'вы проиграли'}
                  <LevelMark level={g.level} />
                </span>
                <span className="muted">{g.loss == null ? '—' : loss(g.loss)}</span>
              </button>
            ))}
            {waiting > 0 && p.loss != null && <div className="muted small">Без оценки партий: {waiting}.</div>}
          </div>
        </div>
      </div>
    </div>,
    document.body,
  )
}
