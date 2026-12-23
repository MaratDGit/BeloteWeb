import type { RatingLevel } from './api'

export const LEVEL: Record<RatingLevel, string> = { strong: 'сильная игра', medium: 'средняя игра', weak: 'слабая игра' }
export const OPPONENT_LEVEL: Record<RatingLevel, string> = { strong: 'сильный', medium: 'средний', weak: 'слабый' }
export const units = (n: number) => Math.abs(n).toLocaleString('ru-RU', { maximumFractionDigits: 1 })
export const signed = (n: number) => `${n > 0.05 ? '+' : n < -0.05 ? '−' : ''}${units(n)}`
/** A loss slightly below zero is noise of the measure. */
export const loss = (n: number) => units(Math.max(0, n))

export function plural(n: number, one: string, few: string, many: string) {
  const [d, h] = [n % 10, n % 100]
  return d === 1 && h !== 11 ? one : d >= 2 && d <= 4 && (h < 12 || h > 14) ? few : many
}
