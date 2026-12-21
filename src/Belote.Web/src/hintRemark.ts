import type { CombinationInfo, HintView, LegalAction } from './api'
import { cardLabel, combinationLabel, combinationName, hintSummary, SUIT_SYMBOL } from './cards'
import { cardWords, SUIT_SAID, type Remark } from './liveCommentary'

/** What the agent's desktop bot gets from GET /api/agent/hint: the person's game with hints on this site, if one is going. */
export interface AgentHint {
  playing: boolean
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
    case 'declare':
      // all that is worth declaring at once, said by kind as a player says it: «Объявите пятьдесят и терц»
      if (declares && declares.length > 0)
        return {
          text: `Объявить: ${declares.map(combinationLabel).join(', ')}`,
          speech: `Объявите ${spokenList(declares.map((c) => combinationName(c).replace(/^4 /, 'четыре ').toLowerCase()))}`,
        }
      return a?.combination
        ? { text: `Объявить: ${combinationLabel(a.combination)}`, speech: 'Объявите комбинацию' }
        : { text: 'Объявить комбинацию', speech: 'Объявите комбинацию' }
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

/**
 * The strong bot's hint as a line of the desktop bot (said once per position: the key is the game and the position), or null
 * (the person's wish: the advice alone, no «Совет:» before it) when there is no hint now (or only one move is possible). The reason is shown in short; aloud only the advice itself.
 */
export function hintRemark(data: AgentHint): Remark | null {
  const h = data.hint
  // only one move possible: nothing to advise
  if (!data.playing || !h || !data.game || h.explanation?.kind === 'forced') return null
  const said = say(data.action, h.actionId, h.declares)
  const up = (x: string) => x.charAt(0).toUpperCase() + x.slice(1)
  const text = up(said.text)
  const speech = up(said.speech)
  const several = (h.declares?.length ?? 0) > 1
  const why = several ? hintSummary(h.explanation)?.replace('Комбинацию стоит', 'Комбинации стоит') : hintSummary(h.explanation)
  return {
    key: `hint-${data.game}-${h.version}`,
    side: 'bottom',
    text: `${text}.${why ? ` ${why}` : ''}`,
    speech: `${speech}.`,
    mood: 'thinking',
  }
}
