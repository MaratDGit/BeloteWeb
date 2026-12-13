// Types mirror the server JSON (Belote.Engine.PlayerView, Belote.Server.Games.Observation). See docs/agent-protocol.md.

export interface CombinationInfo {
  id: string
  kind: 'Tierce' | 'Fifty' | 'Hundred' | 'FourOfAKind'
  suit?: string
  highRank: string
  length: number
  value: number
  cards?: string[]
}

export interface LegalAction {
  id: string
  type: 'take' | 'pass' | 'choose' | 'declare' | 'show' | 'play' | 'concede'
  card?: string
  suit?: string
  takeUpcard?: boolean
  belote?: boolean
  combination?: CombinationInfo
}

export interface TrickView {
  leader: number
  cards: string[]
  winner: number
  points: number
}

export interface EventView {
  seat: number
  type: 'take' | 'pass' | 'choose' | 'declare' | 'show' | 'belote' | 'rebelote' | 'concede'
  suit?: string
  takeUpcard?: boolean
  combinations?: CombinationInfo[]
  card?: string
}

export interface HandResultView {
  number: number
  dealer: number
  contractor: number
  trump: string
  contractorWon: boolean
  cardPoints: number[]
  combinationPoints: number[]
  belotePoints: number[]
  tricksWon: number[]
  handScore: number[]
  totalAfter: number[]
  scoredCombinations: CombinationInfo[]
  lastTrick?: TrickView
  /** Seat that gave up the rest of the hand ("concede"): the cards left in play went to the other seat. */
  concededBy?: number | null
}

export interface PlayerView {
  seat: number
  version: number
  phase: 'Bidding' | 'Playing' | 'MatchOver'
  biddingRound?: 'First' | 'Second'
  toAct?: number
  yourTurn: boolean
  handNumber: number
  dealer: number
  elder: number
  hand: string[]
  opponentCardCount: number
  stockCount: number
  upcard?: string
  upcardTaken: boolean
  /** Suit code, 'NT' = «бой» (no trump). */
  trump?: string
  contractor?: number
  leader: number
  currentTrick: string[]
  lastTrick?: TrickView
  tricksWon: number[]
  cardPointsTaken: number[]
  declarations: CombinationInfo[][]
  shown: boolean[]
  declarationWinner?: number
  declarationsResolved: boolean
  beloteSeat?: number
  scores: number[]
  targetScore: number
  /** The match rules (RuleSet); the UI reads only the game settings from it. */
  rules: GameSettings
  history: HandResultView[]
  winner?: number
  endReason?: string
  tricks: TrickView[]
  events: EventView[]
  legalActions: LegalAction[]
}

export interface SeatView {
  seat: number
  name?: string
  kind?: string
  online: boolean
}

export interface ClockView {
  seat?: number
  moveLeftMs: number
  reserveLeftMs: number[]
  moveSeconds: number
  serverNow: string
}

export interface Observation {
  gameId: string
  revision: number
  status: 'Waiting' | 'Playing' | 'Finished'
  seats: SeatView[]
  clock?: ClockView
  view: PlayerView
}

export interface SeatTicket {
  gameId: string
  seat: number
  token: string
}

export interface OpenGame extends GameSettings {
  gameId: string
  host?: string
  createdAt: string
}

/** Settings chosen when a game is created: sent as a partial RuleSet (the rest keeps the server defaults). */
export interface GameSettings {
  targetScore: number
  combinationsEnabled: boolean
  fourOfAKindEnabled: boolean
  moveSeconds: number
  reserveSeconds: number
}

export const DEFAULT_SETTINGS: GameSettings = {
  targetScore: 51,
  combinationsEnabled: true,
  fourOfAKindEnabled: true,
  moveSeconds: 30,
  reserveSeconds: 240,
}

async function request<T>(method: string, url: string, body?: unknown): Promise<T> {
  const res = await fetch(url, {
    method,
    headers: { 'content-type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  const data = await res.json().catch(() => null)
  if (!res.ok) throw new Error(data?.error ?? `HTTP ${res.status}`)
  return data as T
}

export const api = {
  bots: () => request<string[]>('GET', '/api/bots'),
  openGames: () => request<OpenGame[]>('GET', '/api/games'),
  create: (name: string, opponent: 'bot' | 'open', rules: GameSettings, bot?: string) =>
    request<SeatTicket>('POST', '/api/games', { name, opponent, bot, rules }),
  join: (gameId: string, name: string) => request<SeatTicket>('POST', `/api/games/${gameId}/join`, { name }),
}

const TICKETS = 'belote-tickets'

/** Seat tokens are kept in localStorage so a reload / reconnect returns to the same seat. */
export function saveTicket(t: SeatTicket) {
  const all = JSON.parse(localStorage.getItem(TICKETS) ?? '{}') as Record<string, SeatTicket>
  all[t.gameId] = t
  localStorage.setItem(TICKETS, JSON.stringify(all))
}

export function loadTicket(gameId: string): SeatTicket | undefined {
  const all = JSON.parse(localStorage.getItem(TICKETS) ?? '{}') as Record<string, SeatTicket>
  return all[gameId]
}
