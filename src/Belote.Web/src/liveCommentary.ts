import type { LiveHand, LiveHands, LiveSide } from './api'
import { cardLabel, SUIT_NAME } from './cards'

/** The face a bot makes. */
export type Mood = 'idle' | 'talk' | 'happy' | 'sad' | 'surprised' | 'thinking' | 'confused'

/**
 * One line of the two bots' dialogue. Each player has a bot at its side of the table that speaks for it in the first person;
 * `side` = the bot that says the line, `other` = how the listening bot reacts (its face only). `key` is stable, so a line already
 * said is not said again when the hands are fetched anew. `text` is shown, `speech` is read aloud (cards as words).
 */
export interface Remark {
  key: string
  side: LiveSide
  text: string
  speech: string
  mood: Mood
  other?: Mood
  /** speech rate of this line (the points and the score at the end of a hand: 2) */
  rate?: number
}

const RANK_WORD: Record<string, string> = { '9': 'девятка', '10': 'десятка', J: 'валет', Q: 'дама', K: 'король', A: 'туз' }
/** The suits as said aloud (the owner's words, the Armenian names: «дама сирт», «козырь хач»); the text keeps the symbols. */
export const SUIT_SAID: Record<string, string> = { C: 'хач', D: 'карпич', H: 'сирт', S: 'пика', NT: 'без козыря' }
const SUIT_GEN = SUIT_SAID
export const cardWords = (code: string) => `${RANK_WORD[code.slice(0, -1)] ?? code.slice(0, -1)} ${SUIT_GEN[code.slice(-1)] ?? ''}`.trim()

/** A line whose cards are written as [QS]: shown as «Д♠», read aloud as «дама пик». */
function line(key: string, side: LiveSide, tpl: string, mood: Mood, other?: Mood, speech?: string): Remark {
  return {
    key,
    side,
    text: tpl.replace(/\[([0-9JQKA]+[CDHS])\]/g, (_, c: string) => cardLabel(c)),
    speech: (speech ?? tpl).replace(/\[([0-9JQKA]+[CDHS])\]/g, (_, c: string) => cardWords(c)),
    mood,
    other,
  }
}

/** Whole numbers in Russian with the right noun form: 1 козырь, 2 козыря, 5 козырей. */
function plural(n: number, one: string, few: string, many: string) {
  const a = n % 100
  const b = n % 10
  return a >= 11 && a <= 14 ? many : b === 1 ? one : b >= 2 && b <= 4 ? few : many
}

const opp = (s: LiveSide): LiveSide => (s === 'bottom' ? 'top' : 'bottom')

/**
 * Everything that happened in the recognised game as the two bots' dialogue: the deal, every bid, the trump, declarations and
 * other calls, each card played and who took the trick, the points of the hand, the score and where the recognition doubts.
 * Only describes what the server recognised (the trick winner and the trump come from it); it decides nothing by the rules.
 */
export function commentary(data: LiveHands): Remark[] {
  const out: Remark[] = []
  for (const h of data.hands) out.push(...handRemarks(h, data.guest))
  return out
}

function handRemarks(h: LiveHand, guest: boolean): Remark[] {
  const r: Remark[] = []
  const k = (s: string) => `h${h.number}-${s}`

  r.push(
    line(
      k('start'),
      h.elder ?? 'bottom',
      `Раздача ${h.number}.` + (h.openCard ? ` Открыта: [${h.openCard}].` : '') + (h.elder ? ' Я говорю первым.' : '') + (h.partial ? ' Мы подключились посреди раздачи.' : ''),
      'talk',
      undefined,
      // aloud without «Раздача N»
      ((h.openCard ? `Открыта: [${h.openCard}].` : '') + (h.elder ? ' Я говорю первым.' : '') + (h.partial ? ' Мы подключились посреди раздачи.' : '')).trim(),
    ),
  )

  h.bids.forEach((b, i) =>
    r.push(
      b.kind === 'pass'
        ? line(k(`b${i}`), b.side, 'Пас.', 'thinking')
        : line(k(`b${i}`), b.side, b.kind === 'takewithcard' ? 'Беру с картой!' : b.kind === 'takewithoutcard' ? 'Беру без карты!' : 'Беру!', 'happy', 'surprised'),
    ),
  )

  const trump = h.trumpKnown ? h.trump : null
  if (h.trumpKnown) {
    const who = h.taker ?? 'bottom'
    r.push(
      trump === 'NT' || trump == null
        ? line(k('trump'), who, 'Играем бой — без козыря.', 'talk')
        : line(k('trump'), who, `Козырь — ${SUIT_NAME[trump]}${h.taker ? ', я заказал' : ''}.`, 'talk', 'thinking', `Козырь — ${SUIT_SAID[trump]}.`),
    )
    // the person's own hand under this trump (known once bidding is over); the bottom bot says it
    if (!guest && trump && trump !== 'NT' && h.bottomCards && h.bottomCards.length === 9) {
      const trumps = h.bottomCards.filter((c) => c.endsWith(trump))
      const aces = h.bottomCards.filter((c) => c.startsWith('A') && !c.endsWith(trump)).length
      const blot = trumps.includes('K' + trump) && trumps.includes('Q' + trump)
      const parts = [`${trumps.length} ${plural(trumps.length, 'козырь', 'козыря', 'козырей')}`]
      if (trumps.includes('J' + trump)) parts.push('козырный валет')
      if (trumps.includes('9' + trump)) parts.push('козырная девятка')
      if (aces) parts.push(`${aces} ${plural(aces, 'туз', 'туза', 'тузов')} в других мастях`)
      r.push(
        line(
          k('myhand'),
          'bottom',
          `У меня ${parts.join(', ')}.${blot ? ' И король с дамой козыря — блот!' : ''}`,
          trumps.length >= 3 || blot ? 'happy' : trumps.length === 0 ? 'sad' : 'thinking',
        ),
      )
    }
  }

  const FIRST_PERSON: Record<string, string> = { Сдался: 'Сдаюсь.', 'Сбросил карты': 'Бросаю карты.', 'Время вышло': 'Ой, моё время вышло.' }
  h.calls.forEach((c, i) => {
    if (c.meaning == null) {
      r.push(line(k(`c${i}`), c.side, `«${c.text}» — не знаю, что это значит.`, 'confused', undefined, 'Не знаю, что это значит.'))
      return
    }
    const big = /Терц|Пятьдесят|Сто|Четыре|Блот|Ребелот/.test(c.meaning)
    const fp = FIRST_PERSON[c.meaning]
    r.push(fp ? line(k(`c${i}`), c.side, fp, 'sad', 'happy') : line(k(`c${i}`), c.side, `${c.meaning}${big ? '!' : '.'}`, big ? 'happy' : 'talk', big ? 'surprised' : undefined))
  })

  let trumpsOut = 0
  for (const t of h.tricks) {
    const ans = opp(t.leader)
    r.push(line(k(`t${t.number}-lead`), t.leader, `${t.number === 1 ? 'Первый ход: ' : ''}[${t.lead}].`, 'talk', 'thinking', `[${t.lead}].`))
    if (!t.answer) continue
    const mine = t.winner === ans
    r.push(
      line(
        k(`t${t.number}-ans`),
        ans,
        `[${t.answer}]${t.winner && mine ? ' — взятка моя!' : '.'}`,
        t.winner ? (mine ? 'happy' : 'sad') : 'talk',
        t.winner ? (mine ? 'sad' : 'happy') : undefined,
        `[${t.answer}].`, // aloud only the card
      ),
    )
    // the trumps of a 24-card deck: 6; say when the last one fell
    if (trump && trump !== 'NT') {
      const before = trumpsOut
      trumpsOut += [t.lead, t.answer].filter((c) => c.endsWith(trump)).length
      if (before < 6 && trumpsOut === 6) r.push(line(k('notrumps'), t.winner ?? 'bottom', 'Все шесть козырей вышли.', 'surprised', 'surprised'))
    }
  }

  if (!h.cut && h.pointsBottom != null && h.pointsTop != null) {
    const lead: LiveSide = h.pointsTop > h.pointsBottom ? 'top' : 'bottom'
    const my = lead === 'bottom' ? h.pointsBottom : h.pointsTop
    const their = lead === 'bottom' ? h.pointsTop : h.pointsBottom
    const tie = my === their
    r.push({ ...line(k('end'), lead, `Раздача ${h.number} сыграна: за взятки у меня ${my}, у тебя ${their}.`, tie ? 'talk' : 'happy', tie ? 'talk' : 'sad', `За взятки у меня ${my}, у тебя ${their}.`), rate: 2 })
  }
  if (h.scoreBefore && h.scoreAfter && (h.scoreAfter.bottom !== h.scoreBefore.bottom || h.scoreAfter.top !== h.scoreBefore.top)) {
    const db = h.scoreAfter.bottom - h.scoreBefore.bottom
    const dt = h.scoreAfter.top - h.scoreBefore.top
    const s: LiveSide = dt > db ? 'top' : 'bottom'
    const my = s === 'bottom' ? h.scoreAfter.bottom : h.scoreAfter.top
    const their = s === 'bottom' ? h.scoreAfter.top : h.scoreAfter.bottom
    const dm = s === 'bottom' ? db : dt
    const dth = s === 'bottom' ? dt : db
    r.push({ ...line(k('score'), s, `Счёт ${my} : ${their} (мне +${dm}, тебе +${dth}).`, db === dt ? 'talk' : 'happy', db === dt ? 'talk' : 'sad', `Счёт ${my} на ${their}.`), rate: 2 })
  }

  h.problems.forEach((p, i) => r.push(line(k(`p${i}`), 'bottom', `Хм, тут не сходится: ${p}`, 'confused', 'confused', 'Хм, тут что-то не сходится.')))
  return r
}
