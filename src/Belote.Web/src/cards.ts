import type { CombinationInfo, EventView, GameSettings, LegalAction } from './api'

export const SUIT_SYMBOL: Record<string, string> = { C: '♣', D: '♦', H: '♥', S: '♠', NT: 'Бой' }
export const SUIT_NAME: Record<string, string> = { C: 'трефы', D: 'бубны', H: 'черви', S: 'пики', NT: 'без козыря' }
export const RANK_LABEL: Record<string, string> = { '9': '9', '10': '10', J: 'В', Q: 'Д', K: 'К', A: 'Т' }
const RANK_PLURAL: Record<string, string> = { '9': 'девятки', '10': 'десятки', J: 'валета', Q: 'дамы', K: 'короля', A: 'туза' }

export function parseCard(code: string) {
  return { rank: code.slice(0, -1), suit: code.slice(-1) }
}

export function cardLabel(code: string) {
  const { rank, suit } = parseCard(code)
  return `${RANK_LABEL[rank] ?? rank}${SUIT_SYMBOL[suit] ?? suit}`
}

export function isRedSuit(suit?: string) {
  return suit === 'H' || suit === 'D'
}

export function isRed(code: string) {
  return isRedSuit(code.slice(-1))
}

export function combinationName(c: CombinationInfo) {
  switch (c.kind) {
    case 'FourOfAKind':
      return `4 ${RANK_PLURAL[c.highRank] ?? c.highRank}`
    case 'Hundred':
      return 'Сто'
    case 'Fifty':
      return 'Пятьдесят'
    default:
      return 'Терц'
  }
}

export function combinationLabel(c: CombinationInfo) {
  if (c.kind === 'FourOfAKind') return `${combinationName(c)} — ${c.value}`
  return `${combinationName(c)} ${c.suit ? SUIT_SYMBOL[c.suit] : ''} до ${RANK_LABEL[c.highRank]} — ${c.value}`
}

export function actionLabel(a: LegalAction) {
  switch (a.type) {
    case 'take':
      return 'Беру'
    case 'pass':
      return 'Пас'
    case 'choose':
      return `${a.suit === 'NT' ? 'Бой' : SUIT_SYMBOL[a.suit!]}${a.takeUpcard ? ' + карта' : ''}`
    case 'show':
      return 'Показать комбинации'
    case 'declare':
      return `Объявить: ${combinationLabel(a.combination!)}`
    case 'play':
      return `${cardLabel(a.card!)}${a.belote ? ' + Блот' : ''}`
    case 'concede':
      return 'Сбросить карты'
  }
}

/** What a player "says" — the text of the speech bubble above their seat. */
export function eventText(e: EventView): string {
  switch (e.type) {
    case 'take':
      return `Беру${e.card ? ` ${cardLabel(e.card)}` : ''}!`
    case 'pass':
      return 'Пас'
    case 'choose':
      return e.suit === 'NT'
        ? `Бой!${e.takeUpcard ? ' Беру карту' : ''}`
        : `Козырь ${SUIT_SYMBOL[e.suit!]}${e.takeUpcard ? ', беру карту' : ''}`
    case 'declare':
      return (e.combinations ?? []).map((c) => (c.kind === 'FourOfAKind' ? combinationName(c) : `${combinationName(c)} до ${RANK_LABEL[c.highRank]}`)).join(', ') + '!'
    case 'show':
      return 'Показываю:'
    case 'belote':
      return 'Блот!'
    case 'rebelote':
      return 'Реблот!'
    case 'concede':
      return 'Сбрасываю карты'
  }
}

export const END_REASON: Record<string, string> = {
  score: 'набраны очки',
  timeout: 'вышло время',
  disconnect: 'игрок не вернулся',
  resign: 'игрок сдался',
}

export const BOT_LABEL: Record<string, string> = {
  expert: 'Сильный бот',
  greedy: 'Простой бот',
  random: 'Случайный бот',
}

export const comboLabel = (s: GameSettings) =>
  !s.combinationsEnabled ? 'без комбинаций' : s.fourOfAKindEnabled ? 'все' : 'без 4 карт'

/** «30 с + 4:00»: seconds per move + the match reserve. */
export function timerText(s: GameSettings): string {
  return `${s.moveSeconds} с + ${Math.floor(s.reserveSeconds / 60)}:${String(s.reserveSeconds % 60).padStart(2, '0')}`
}

/** Short Russian description of game settings: «до 51 · все комбинации · 30 с + 4:00». */
export function settingsText(s: GameSettings): string {
  const combos = !s.combinationsEnabled ? 'без комбинаций' : s.fourOfAKindEnabled ? 'все комбинации' : 'комбинации без 4 карт'
  return `до ${s.targetScore} · ${combos} · ${timerText(s)}`
}
