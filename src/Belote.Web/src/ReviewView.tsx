import { useEffect, useState } from 'react'
import { fetchHistoryReview, fetchReview, type Explanation, type ReviewHand, type ReviewResponse, type ReviewStep, type SeatTicket } from './api'
import { END_REASON, SUIT_SYMBOL, actionIdLabel, cardLabel, explanationText, factText, isRed, isRedSuit, stepText } from './cards'
import { PlayingCard } from './PlayingCard'
import { ReviewSkeleton, Sk } from './Skeleton'

/**
 * The finished match, hand by hand and step by step: both hands, the table and, for a bot's move, why it chose it.
 * Opens after the match only (the server does not give hidden cards earlier). Either of a seat (`ticket`, just played)
 * or of a stored match (`historyKey`, from the lobby history).
 */
export function ReviewView({ ticket, historyKey, onClose }: { ticket?: SeatTicket; historyKey?: number; onClose: () => void }) {
  const [data, setData] = useState<ReviewResponse>()
  const [error, setError] = useState<string>()
  const [handIx, setHandIx] = useState(0)
  const [stepIx, setStepIx] = useState(0)

  useEffect(() => {
    const load = ticket ? fetchReview(ticket) : historyKey != null ? fetchHistoryReview(historyKey) : Promise.reject(new Error('Нет партии'))
    load.then(setData).catch((e) => setError(String(e.message ?? e)))
  }, [ticket, historyKey])

  const hand = data?.review.hands[handIx]
  const steps = hand?.steps ?? []

  const goStep = (i: number) => setStepIx(Math.max(0, Math.min(steps.length + (hand?.result ? 1 : 0), i)))
  const goHand = (i: number) => {
    setHandIx(i)
    setStepIx(0)
  }

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'ArrowRight' || e.key === 'ArrowDown') {
        e.preventDefault()
        goStep(stepIx + 1)
      } else if (e.key === 'ArrowLeft' || e.key === 'ArrowUp') {
        e.preventDefault()
        goStep(stepIx - 1)
      } else if (e.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  })

  const name = (s: number) => {
    const n = data?.seats[s]?.name ?? (ticket ? (s === ticket.seat ? 'Вы' : 'Соперник') : `Игрок ${s + 1}`)
    return ticket && s === ticket.seat ? `${n} (вы)` : n
  }

  return (
    <div className="modal-backdrop review-backdrop" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
    <div className="modal review-modal" role="dialog" aria-modal="true" aria-label="Разбор партии">
    <div className="review">
      <header className="review-top">
        <div className="brand">Разбор партии</div>
        {!data && !error && (
          <div className="review-sub">
            <Sk w={260} />
          </div>
        )}
        {data && (
          <div className="review-sub">
            {name(0)} {data.review.scores[0]} : {data.review.scores[1]} {name(1)} · до {data.review.targetScore}
            {data.review.winner != null && ` · победил ${name(data.review.winner)}`}
            {data.review.endReason && data.review.endReason !== 'score' && ` (${END_REASON[data.review.endReason] ?? data.review.endReason})`}
          </div>
        )}
        <button className="ghost" onClick={onClose} aria-label="Закрыть" title="Закрыть">
          ✕
        </button>
      </header>

      {error && <div className="review-msg">{error}</div>}
      {!data && !error && <ReviewSkeleton />}

      {data && hand && (
        <>
          <nav className="review-hands">
            {data.review.hands.map((h, i) => (
              <button key={h.number} className={`rh-tab ${i === handIx ? 'on' : ''}`} onClick={() => goHand(i)}>
                Раздача {h.number}
                {h.result && (
                  <span className="muted">
                    {' '}
                    {h.result.handScore[0]}:{h.result.handScore[1]}
                  </span>
                )}
              </button>
            ))}
          </nav>

          <div className="review-body">
            <ol className="review-steps">
              <li className={`rs ${stepIx === 0 ? 'on' : ''}`}>
                <button onClick={() => goStep(0)}>
                  <span className="rs-n">·</span>
                  <span className="rs-t">Раздача: {name(hand.dealer)} сдаёт, предложена {cardCode(hand.upcard)}</span>
                </button>
              </li>
              {steps.map((s, i) => (
                <li key={i} className={`rs ${stepIx === i + 1 ? 'on' : ''} ${s.explanation ? 'has-why' : ''}`}>
                  <button onClick={() => goStep(i + 1)}>
                    <span className="rs-n">{i + 1}</span>
                    <span className="rs-who">{name(s.seat)}</span>
                    <span className="rs-t">{stepText(s)}</span>
                    {s.explanation && <span className="rs-why" title="есть объяснение бота">?</span>}
                  </button>
                </li>
              ))}
              {hand.result && (
                <li className={`rs end ${stepIx === steps.length + 1 ? 'on' : ''}`}>
                  <button onClick={() => goStep(steps.length + 1)}>
                    <span className="rs-n">=</span>
                    <span className="rs-t">Итог раздачи</span>
                  </button>
                </li>
              )}
            </ol>

            <section className="review-detail">
              <StepDetail hand={hand} stepIx={stepIx} name={name} />
              <div className="review-nav">
                <button className="ghost" onClick={() => goStep(stepIx - 1)} disabled={stepIx === 0}>
                  ← Назад
                </button>
                <span className="muted small">стрелки ← → на клавиатуре</span>
                <button className="ghost" onClick={() => goStep(stepIx + 1)} disabled={stepIx >= steps.length + (hand.result ? 1 : 0)}>
                  Вперёд →
                </button>
              </div>
            </section>
          </div>
        </>
      )}
    </div>
    </div>
    </div>
  )
}

const cardCode = (c: string) => `${c.slice(0, -1)}${SUIT_SYMBOL[c.slice(-1)]}`

function Hand({ cards, played, trump }: { cards: string[]; played?: string; trump?: string }) {
  return (
    <div className="rv-hand">
      {cards.map((c) => (
        <PlayingCard key={c} code={c} size="sm" trump={!!trump && trump !== 'NT' && c.endsWith(trump)} className={c === played ? 'rv-played' : ''} />
      ))}
    </div>
  )
}

function StepDetail({ hand, stepIx, name }: { hand: ReviewHand; stepIx: number; name: (s: number) => string }) {
  const steps = hand.steps
  // Step 0 = the deal; 1..n = the actions; n+1 = the hand result.
  if (stepIx === 0) {
    return (
      <div className="rv-card">
        <h3>
          Раздача {hand.number}: {name(hand.dealer)} сдаёт
        </h3>
        <p className="muted">Счёт до раздачи: {hand.scoresBefore[0]} : {hand.scoresBefore[1]}. Каждому раздали по 6 карт, и открыли карту для козыря:</p>
        <div className="rv-row">
          <PlayingCard code={hand.upcard} size="md" />
        </div>
        {[0, 1].map((s) => (
          <div key={s} className="rv-player">
            <div className="rv-name">{name(s)}</div>
            <Hand cards={hand.startingHands[s]} />
          </div>
        ))}
      </div>
    )
  }
  if (stepIx > steps.length) return <HandResultCard hand={hand} name={name} />

  const s = steps[stepIx - 1]
  return (
    <div className="rv-card">
      <h3>
        Шаг {stepIx}. {name(s.seat)}: {stepText(s)}
      </h3>
      <TableState s={s} name={name} />
      {s.completedTrick && (
        <p className="rv-trick">
          Взятка закрыта: {s.completedTrick.cards.map(cardCode).join(' · ')}. Берёт {name(s.completedTrick.winner)} (+{s.completedTrick.points}).
        </p>
      )}
      {s.explanation ? <Why s={s} /> : <p className="muted small">Решение принял человек (или внешний агент) — объяснения нет.</p>}
    </div>
  )
}

function TableState({ s, name }: { s: ReviewStep; name: (s: number) => string }) {
  const played = s.type === 'play' ? s.card : undefined
  return (
    <div className="rv-table">
      <div className="rv-meta">
        {s.trump ? (
          <span className={`rv-trump ${isRedSuit(s.trump) ? 'red' : ''}`}>
            {s.trump === 'NT' ? 'Бой (без козыря)' : `Козырь ${SUIT_SYMBOL[s.trump]}`}
            {s.contractor != null && <span className="muted"> · взял {name(s.contractor)}</span>}
          </span>
        ) : (
          <span className="muted">Козырь ещё не выбран</span>
        )}
        {s.phase === 'Playing' && (
          <span className="muted">
            {' '}
            · взятки {s.tricksWon[0]}:{s.tricksWon[1]} · очки {s.cardPoints[0]}:{s.cardPoints[1]}
          </span>
        )}
      </div>
      {[0, 1].map((seat) => (
        <div key={seat} className={`rv-player ${seat === s.seat ? 'mover' : ''}`}>
          <div className="rv-name">
            {name(seat)}
            {seat === s.seat && <span className="badge gold"> ходит</span>}
          </div>
          <Hand cards={s.hands[seat]} played={seat === s.seat ? played : undefined} trump={s.trump} />
        </div>
      ))}
      {s.trick.length > 0 && (
        <div className="rv-onTable">
          На столе:
          {s.trick.map((c, i) => (
            <span key={c} className="rv-tc">
              {name((s.trickLeader + i) % 2)} <PlayingCard code={c} size="sm" trump={!!s.trump && s.trump !== 'NT' && c.endsWith(s.trump)} />
            </span>
          ))}
        </div>
      )}
    </div>
  )
}

function Why({ s }: { s: ReviewStep }) {
  const e = s.explanation!
  const options = e.options ?? []
  // Bars show the spread between options (values are close in absolute terms): the worst is a stub, the best is full.
  const lo = Math.min(...options.map((o) => o.value))
  const hi = Math.max(...options.map((o) => o.value))
  const barWidth = (v: number) => (hi - lo < 1e-9 ? 100 : 6 + ((v - lo) / (hi - lo)) * 94)
  return (
    <div className="rv-why">
      <div className="rv-why-title">Почему так</div>
      <p>{explanationText(e)}</p>
      {options.length > 0 && (
        <table className="rv-options">
          <thead>
            <tr>
              <th>Вариант</th>
              <th>Оценка</th>
              {e.kind === 'bid' && <th title="ожидаемые очки за комбинации: бота / соперника">Комбинации (бот / соперник)</th>}
              <th />
            </tr>
          </thead>
          <tbody>
            {options.map((o) => (
              <tr key={o.actionId} className={o.chosen ? 'chosen' : ''}>
                <td>
                  {actionIdLabel(o.actionId)} {o.chosen && '✓'}
                </td>
                <td>{(o.value >= 0 ? '+' : '−') + Math.abs(o.value).toFixed(2)}</td>
                {e.kind === 'bid' && (
                  <td>
                    {o.myCombos != null && o.oppCombos != null ? `${o.myCombos.toFixed(0)} / ${o.oppCombos.toFixed(0)}` : '—'}
                  </td>
                )}
                <td className="bar-cell">
                  <div className={`bar ${o.chosen ? '' : 'dim'}`} style={{ width: `${barWidth(o.value)}%` }} />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {options.length > 0 && (
        <p className="muted small">
          Оценка — средний итог раздачи для бота в условных единицах (чем больше, тем лучше); у бота она учитывает и шанс выиграть всю партию.
        </p>
      )}
      {e.facts && e.facts.length > 0 && (
        <div className="rv-facts">
          <b>Что бот знал о картах соперника:</b>
          <ul>
            {e.facts.map((f, i) => (
              <li key={i}>{factText(f)}</li>
            ))}
          </ul>
        </div>
      )}
      {e.cards && e.cards.length > 0 && <CardMapView e={e} />}
    </div>
  )
}

/** The bot's card map before the move: where every unseen card is, as far as it could tell. */
function CardMapView({ e }: { e: Explanation }) {
  const cards = e.cards!
  const of = (place: string) => cards.filter((c) => c.place === place)
  const unknown = of('unknown').sort((a, b) => (b.oppChance ?? 0) - (a.oppChance ?? 0))
  const row = (title: string, list: typeof cards) =>
    list.length > 0 && (
      <div className="rv-map-row">
        <span className="rv-map-title">{title}</span>
        <span className="rv-map-cards">
          {list.map((c) => (
            <span key={c.card} className={`rv-map-card ${isRed(c.card) ? 'red' : ''}`}>
              {cardLabel(c.card)}
              {c.oppChance != null && <small> {Math.round(c.oppChance * 100)}%</small>}
            </span>
          ))}
        </span>
      </div>
    )
  return (
    <div className="rv-map">
      <b>Карта карт бота перед ходом:</b>
      {row('Точно у соперника', of('opponent'))}
      {row('Точно в колоде', of('stock'))}
      {row('Неизвестно (шанс, что у соперника)', unknown)}
      {row('Не в игре', of('out'))}
      {e.rejected != null && e.samples > 0 && (
        <p className="muted small">
          Проверено раскладов: {e.samples - e.rejected} из {e.samples} согласны с картой
          {e.rejected > 0 ? `, ${e.rejected} отброшено` : ''}.
        </p>
      )}
    </div>
  )
}

function HandResultCard({ hand, name }: { hand: ReviewHand; name: (s: number) => string }) {
  const r = hand.result!
  return (
    <div className="rv-card">
      <h3>Итог раздачи {hand.number}</h3>
      <p>
        {name(r.contractor)} {r.contractorWon ? 'выполнил контракт' : 'не выполнил контракт'} ({r.trump === 'NT' ? 'бой' : SUIT_SYMBOL[r.trump]})
        {r.concededBy != null && ` · ${name(r.concededBy)} сбросил карты`}
      </p>
      <table className="history">
        <thead>
          <tr>
            <th />
            <th>{name(0)}</th>
            <th>{name(1)}</th>
          </tr>
        </thead>
        <tbody>
          <tr>
            <td>Взятки</td>
            <td>{r.tricksWon[0]}</td>
            <td>{r.tricksWon[1]}</td>
          </tr>
          <tr>
            <td>Очки за карты</td>
            <td>{r.cardPoints[0]}</td>
            <td>{r.cardPoints[1]}</td>
          </tr>
          <tr>
            <td>Комбинации</td>
            <td>{r.combinationPoints[0]}</td>
            <td>{r.combinationPoints[1]}</td>
          </tr>
          <tr>
            <td>Блот</td>
            <td>{r.belotePoints[0]}</td>
            <td>{r.belotePoints[1]}</td>
          </tr>
          <tr>
            <td>
              <b>За раздачу</b>
            </td>
            <td>
              <b>+{r.handScore[0]}</b>
            </td>
            <td>
              <b>+{r.handScore[1]}</b>
            </td>
          </tr>
          <tr>
            <td>Всего</td>
            <td>{r.totalAfter[0]}</td>
            <td>{r.totalAfter[1]}</td>
          </tr>
        </tbody>
      </table>
    </div>
  )
}
