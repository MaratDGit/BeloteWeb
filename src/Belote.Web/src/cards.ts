import type { CombinationInfo, LegalAction } from './api'

export const SUIT_SYMBOL: Record<string, string> = { C: '♣', D: '♦', H: '♥', S: '♠' }
export const SUIT_NAME: Record<string, string> = { C: 'трефы', D: 'бубны', H: 'черви', S: 'пики' }
const RANK_LABEL: Record<string, string> = { '9': '9', '10': '10', J: 'В', Q: 'Д', K: 'К', A: 'Т' }

export function parseCard(code: string) {
  return { rank: code.slice(0, -1), suit: code.slice(-1) }
}

export function cardLabel(code: string) {
  const { rank, suit } = parseCard(code)
  return `${RANK_LABEL[rank] ?? rank}${SUIT_SYMBOL[suit] ?? suit}`
}

export function isRed(code: string) {
  const suit = code.slice(-1)
  return suit === 'H' || suit === 'D'
}

export function combinationLabel(c: CombinationInfo) {
  switch (c.kind) {
    case 'FourOfAKind':
      return `4 карты (${RANK_LABEL[c.highRank] ?? c.highRank}) — ${c.value}`
    case 'Hundred':
      return `«100» ${c.suit ? SUIT_SYMBOL[c.suit] : ''} до ${RANK_LABEL[c.highRank]} — ${c.value}`
    case 'Fifty':
      return `«50» ${c.suit ? SUIT_SYMBOL[c.suit] : ''} до ${RANK_LABEL[c.highRank]} — ${c.value}`
    default:
      return `Терц ${c.suit ? SUIT_SYMBOL[c.suit] : ''} до ${RANK_LABEL[c.highRank]} — ${c.value}`
  }
}

export function actionLabel(a: LegalAction) {
  switch (a.type) {
    case 'take':
      return 'Беру'
    case 'pass':
      return 'Пас'
    case 'choose':
      return `Козырь ${SUIT_SYMBOL[a.suit!]} ${a.takeUpcard ? '+ беру карту' : 'без карты'}`
    case 'declare':
      return `Объявить: ${combinationLabel(a.combination!)}`
    case 'play':
      return `${cardLabel(a.card!)}${a.belote ? ' + Блот' : ''}`
  }
}

export const END_REASON: Record<string, string> = {
  score: 'набраны очки',
  timeout: 'вышло время',
  disconnect: 'игрок не вернулся',
  resign: 'игрок сдался',
}
