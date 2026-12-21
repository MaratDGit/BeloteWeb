import type { HintView, LegalAction } from './api'
import { cardLabel, combinationLabel, hintSummary, SUIT_SYMBOL } from './cards'
import { cardWords, type Remark } from './liveCommentary'

/** What the agent's desktop bot gets from GET /api/agent/hint: the person's game with hints on this site, if one is going. */
export interface AgentHint {
  playing: boolean
  game?: string
  hint?: HintView
  action?: LegalAction
}

const SUIT_WORD: Record<string, string> = { C: 'трефы', D: 'бубны', H: 'черви', S: 'пики' }

/** The advised action: shown (cards as «Д♠») and said aloud (cards as words). */
function say(a: LegalAction | undefined, id: string): { text: string; speech: string } {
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
        speech: `${suit === 'NT' ? 'Бой' : `Козырь ${SUIT_WORD[suit] ?? ''}`}, ${card ? 'с картой' : 'без карты'}`,
      }
    }
    case 'declare':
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
  const said = say(data.action, h.actionId)
  const up = (x: string) => x.charAt(0).toUpperCase() + x.slice(1)
  const text = up(said.text)
  const speech = up(said.speech)
  const why = hintSummary(h.explanation)
  return {
    key: `hint-${data.game}-${h.version}`,
    side: 'bottom',
    text: `${text}.${why ? ` ${why}` : ''}`,
    speech: `${speech}.`,
    mood: 'thinking',
  }
}
