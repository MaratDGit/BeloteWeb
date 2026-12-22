import type { CombinationInfo, Explanation, HintView, LegalAction } from './api'
import { cardLabel, combinationLabel, combinationName, SUIT_SYMBOL } from './cards'
import { cardWords, SUIT_SAID, type Remark } from './liveCommentary'

/** What the agent's desktop bot gets from GET /api/agent/hint: the person's game with hints on this site, if one is going. */
export interface AgentHint {
  playing: boolean
  /** the game is on another site, on the air (not a game «с подсказками» here) */
  live?: boolean
  game?: string
  hint?: HintView
  action?: LegalAction
}


/** «пятьдесят и терц», «сто, пятьдесят и терц». */
const spokenList = (xs: string[]) => (xs.length < 2 ? xs.join('') : `${xs.slice(0, -1).join(', ')} и ${xs[xs.length - 1]}`)

/** The advised action: shown (cards as «Д♠») and said aloud (cards as words). */
function say(a: LegalAction | undefined, id: string, declares?: CombinationInfo[]): { text: string; speech: string } {
  switch (a?.type ?? id.split(':')[0]) {
    case 'take':
      return { text: 'Беру', speech: 'Берите' }
    case 'pass':
      return { text: 'Пас', speech: 'Пас' }
    case 'choose': {
      const suit = a?.suit ?? id.slice(7, id.indexOf('+') > 0 ? id.indexOf('+') : undefined)
      const card = a ? a.takeUpcard : id.endsWith('+take')
      const name = suit === 'NT' ? 'Бой' : `козырь ${SUIT_SYMBOL[suit]}`
      return {
        text: `${name}${card ? ' с картой' : ' без карты'}`,
        speech: `${suit === 'NT' ? 'Бой' : `Козырь ${SUIT_SAID[suit] ?? ''}`}, ${card ? 'с картой' : 'без карты'}`,
      }
    }
    case 'declare': {
      // what the person holds, by kind as a player says it, and to declare it all: «У вас пятьдесят и терц. Объявите.»
      const list = declares && declares.length > 0 ? declares : a?.combination ? [a.combination] : []
      if (list.length === 0) return { text: 'Объявить комбинацию', speech: 'Объявите комбинацию' }
      const names = spokenList(list.map((c) => combinationName(c).replace(/^4 /, 'четыре ').toLowerCase()))
      return { text: `Объявить: ${list.map(combinationLabel).join(', ')}`, speech: `У вас ${names}. Объявите` }
    }
    case 'show':
      return { text: 'Показать комбинации', speech: 'Покажите комбинации' }
    case 'concede':
      return { text: 'Сбросить карты', speech: 'Сбросьте карты' }
    case 'play': {
      const card = a?.card ?? id.slice(5).split('+')[0]
      const belote = a ? a.belote : id.endsWith('+belote')
      return { text: `${cardLabel(card)}${belote ? ' + Блот' : ''}`, speech: `${cardWords(card)}${belote ? ', и скажите Блот' : ''}` }
    }
    default:
      return { text: id, speech: '' }
  }
}

const OPP_SUIT: Record<string, string> = { C: 'треф', D: 'бубен', H: 'червей', S: 'пик' }

/** A fact about the opponent the bot used, in a few words (public information only). */
function factWords(e: Explanation): string {
  const f = e.facts?.[0]
  if (!f) return ''
  switch (f.code) {
    case 'void':
      return f.arg && OPP_SUIT[f.arg] ? `У соперника нет ${OPP_SUIT[f.arg]}.` : ''
    case 'no-trumps':
      return 'У соперника нет козырей.'
    case 'no-higher-trump':
      return 'У соперника нет старших козырей.'
    case 'holds':
      return f.arg ? `У соперника точно есть ${cardLabel(f.arg)}.` : ''
    default:
      return ''
  }
}

/**
 * Why, in one short sentence a player understands (the person's wish: the action and a short reason, no numbers): made from
 * the bot's explanation only, so the page shows no rules of its own.
 */
export function shortReason(e: Explanation | undefined, declares?: CombinationInfo[]): string {
  if (!e) return ''
  const opts = e.options ?? []
  const best = opts.find((o) => o.chosen)
  const next = [...opts].filter((o) => !o.chosen).sort((a, b) => b.value - a.value)[0]
  switch (e.kind) {
    case 'forced':
      return 'Другого хода нет.'
    case 'declare': {
      const sum = (declares ?? []).reduce((s, c) => s + c.value, 0)
      return sum > 0 ? `Это +${sum} очков.` : 'Комбинация даёт очки.'
    }
    case 'show':
      return 'Так комбинации засчитаются.'
    case 'concede':
      return 'Раздача проиграна наверняка.'
    case 'bid': {
      if (!best) return ''
      const round2 = opts.some((o) => o.actionId.startsWith('choose:'))
      if (best.actionId === 'pass') return round2 ? 'Ни один козырь не выгоднее паса.' : 'Рука слабая для этого козыря: пас выгоднее.'
      const combos = (best.myCombos ?? 0) >= 15 ? ' Есть комбинации.' : ''
      if (best.actionId === 'take') return `Рука сильная: брать выгоднее, чем пас.${combos}`
      return `Для вашей руки это лучший козырь.${combos}`
    }
    case 'play': {
      const rule =
        e.trumpRule === 'last' ? 'У соперника нет козырей: последний козырь берегите на последнюю взятку.'
        : e.trumpRule === 'spare' ? 'У соперника нет козырей: козырь пригодится позже.'
        : e.trumpRule === 'safe' ? 'Козырной валет может быть у соперника: не рискуйте.'
        : e.trumpRule === 'draw' ? 'Выбиваем козыри соперника.'
        : e.tieMargin ? 'Ходы почти равны: эта карта самая дешёвая.'
        : ''
      if (rule) return rule
      const fact = factWords(e)
      const gap = best && next ? best.value - next.value : 0
      const better = !best || !next ? '' : gap >= 10 ? 'Заметно лучше других ходов.' : 'Чуть лучше других ходов.'
      return [fact, better].filter(Boolean).join(' ')
    }
    default:
      return ''
  }
}

/** Another card the person may look at instead of the advised one. */
export interface HintLine {
  text: string
  speech: string
}

export interface HintRemark extends Remark {
  others?: HintLine[]
}

const up = (x: string) => x.charAt(0).toUpperCase() + x.slice(1)

/**
 * The other cards the strong bot compared, best first: the person may change the hint to them. Only in a game «с подсказками» of
 * this site, where the opponent agreed to hints; never for a game on the air on another site.
 */
function otherCards(data: AgentHint): HintLine[] {
  const e = data.hint?.explanation
  if (data.live || e?.kind !== 'play') return []
  const opts = e.options ?? []
  const best = opts.find((o) => o.chosen)
  const rest = opts.filter((o) => !o.chosen && o.actionId.startsWith('play:')).sort((a, b) => b.value - a.value)
  return rest.map((o, i) => {
    const said = say(undefined, o.actionId)
    const gap = best ? best.value - o.value : 0
    const how = gap >= 10 ? 'Заметно слабее совета.' : gap > 0 ? 'Чуть слабее совета.' : 'Почти то же, что совет.'
    return { text: `${up(said.text)}. Вариант ${i + 2} из ${rest.length + 1}. ${how}`, speech: `${up(said.speech)}.` }
  })
}

/**
 * The strong bot's hint as a line of the desktop bot (said once per position: the key is the game and the position), or null
 * when there is no hint now. The person's wish: nothing extra; aloud only what to do (take or not, the combinations held and
 * to declare them, every card, forced moves too); the text is the action and a short reason.
 */
export function hintRemark(data: AgentHint): HintRemark | null {
  const h = data.hint
  if (!data.playing || !h || !data.game) return null
  const said = say(data.action, h.actionId, h.declares)
  const why = shortReason(h.explanation, h.declares)
  const others = otherCards(data)
  return {
    key: `hint-${data.game}-${h.version}`,
    side: 'bottom',
    text: `${up(said.text)}.${why ? ` ${why}` : ''}`,
    speech: `${up(said.speech)}.`,
    mood: 'thinking',
    ...(others.length > 0 ? { others } : {}),
  }
}
