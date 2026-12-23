import type { GameRating, RatedMistake, RatingLevel } from './api'
import { actionIdLabel } from './cards'
import { LEVEL, loss, signed, units } from './rating'

/** How the opponent played this game, for the list of games. */
export function LevelMark({ level }: { level?: RatingLevel | null }) {
  if (!level) return null
  return (
    <span className={`rating-mark rating-${level}`} title="Как соперник сыграл эту партию: по его решениям, а не по результату">
      {LEVEL[level]}
    </span>
  )
}

/** The rating of a saved game: how both played by their decisions, what the cards gave, the biggest mistakes (a click opens the moment). */
export function GameRatingPanel({ rating, onOpen }: { rating?: GameRating | null; onOpen: (m: RatedMistake) => void }) {
  if (!rating) return <div className="muted small">Оценка игры считается в фоне и появится здесь сама (не во время игры в эфире).</div>
  const { bottom, top } = rating
  if (!bottom || !top) return <div className="muted small">Эту партию оценить нельзя: нет ни одной раздачи, где видны все карты обоих игроков.</div>
  const rows = [
    { who: 'Соперник', r: top },
    { who: 'Вы', r: bottom },
  ]
  return (
    <div className="stack rating-panel">
      <h3>Оценка игры</h3>
      {rows.map(({ who, r }) => (
        <div key={who} className="small">
          <div>
            <b>{who}</b> {r.level ? <span className={`rating-mark rating-${r.level}`}>{LEVEL[r.level]}</span> : <span className="muted">мало раздач</span>}
          </div>
          <div title="Сколько очков за раздачу игрок теряет из-за своих решений; 0 — как сильный бот">
            потери за раздачу: <b>{loss(r.loss)}</b>{' '}
            <span className="muted" title={who === 'Соперник' ? 'Торговля приблизительно: первые 6 карт соперника не видны' : undefined}>
              (розыгрыш {loss(r.play)}, торговля {who === 'Соперник' ? '≈ ' : ''}
              {loss(r.bid)})
            </span>
          </div>
        </div>
      ))}
      <div className="small">
        {Math.abs(rating.luck) < 1 ? 'Карты: примерно поровну.' : <>Карты помогли {rating.luck > 0 ? 'вам' : 'сопернику'}: <b>{units(rating.luck)}</b> очка за раздачу.</>}{' '}
        Результат для вас: {signed(rating.result)} за раздачу.
      </div>
      <div className="muted small">
        Предварительно: оценено раздач {rating.hands} из {rating.of}, одной партии мало для точной оценки. Розыгрыш и торговля измеряются отдельно и могут немного не сходиться с общей цифрой.
      </div>
      {rating.mistakes.length > 0 && (
        <div className="stack" style={{ gap: 4 }}>
          <b className="small">Главные ошибки</b>
          {rating.mistakes.map((m) => (
            <button key={`${m.side}-${m.hand}-${m.trick ?? 0}-${m.action}`} type="button" className="rating-mistake" title="Открыть этот момент записи" onClick={() => onOpen(m)}>
              <span>
                {m.side === 'Top' ? 'Соперник' : 'Вы'} · раздача {m.hand}, {m.trick ? `взятка ${m.trick}` : 'торговля'}: <b>{actionIdLabel(m.action)}</b>, лучше <b>{actionIdLabel(m.best)}</b>
              </span>
              <span className="rating-cost">−{units(m.loss)}</span>
            </button>
          ))}
        </div>
      )}
    </div>
  )
}
