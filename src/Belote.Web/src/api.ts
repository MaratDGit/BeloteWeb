// Types mirror the server JSON (Belote.Engine.PlayerView, Belote.Server.Games.Observation). See docs/agent-protocol.md.

export interface CombinationInfo {
  id: string
  kind: 'Tierce' | 'Fifty' | 'Hundred' | 'FourOfAKind'
  suit?: string
  highRank: string
  length: number
  value: number
  cards?: string[]
  /** Only the kind was announced: suit and high card are not known to this observer yet. */
  hidden?: boolean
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
  /** Declaration only: the answer to the same kind ("Пятьдесят до Т"); false = the kind alone ("Пятьдесят"). */
  full?: boolean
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
  /** What the bot worked out about the unseen cards in this hand (only for a person playing a bot). */
  botNotes?: BotNote[]
  /** This seat gets the strong bot's hints in this match (a game created with «Подсказки»). */
  hints?: boolean
  /** The hint for the current position, once the bot has worked it out (only for this seat, only while it is its turn). */
  hint?: HintView
}

/** What the strong bot would do in the seat's place now (an id of view.legalActions) and why. */
export interface HintView {
  seat: number
  version: number
  actionId: string
  explanation?: Explanation
  /** when the advice is to declare: every combination the bot would declare now, strongest first */
  declares?: CombinationInfo[]
}

export interface BotNote {
  hand: number
  trick: number
  card: string
  /** opponent = a card in the viewer's hand, stock = a card in the stock, out = the offered card nobody took. */
  place: 'opponent' | 'stock' | 'out'
  why: string
}

/** Why a bot chose its action (Belote.Engine.Explanation). Values: higher = better for the bot. */
export interface ExplainOption {
  actionId: string
  value: number
  chosen: boolean
  /** Bidding: expected counted combination points of the bot / of its opponent over the imagined deals. */
  myCombos?: number
  oppCombos?: number
}

export interface ExplainFact {
  /** void (arg = suit) | no-trumps | hardly-trumps | no-higher-trump | holds (arg = card) | not-holds (arg = card) */
  code: string
  arg?: string
}

export interface Explanation {
  kind: 'forced' | 'declare' | 'show' | 'concede' | 'bid' | 'play' | 'heuristic' | 'humanbid' | 'random'
  samples: number
  options?: ExplainOption[]
  passValue?: number
  margin?: number
  facts?: ExplainFact[]
  /** Weight of hand points next to the match chance: ~0.01 while the match is open, up to 1 when it is decided. */
  pointsWeight?: number
  /** Set when several cards were practically equal and the cheapest one was played. */
  tieMargin?: number
  /** The bot's card map before the move (unseen cards only, Belote.Engine.CardMap). */
  cards?: ExplainCard[]
  /** Imagined deals that disagreed with the card map and were not used. */
  rejected?: number
  /** A trump rule changed the card: last / spare (the opponent has no trumps), safe (no 9 / A of trump led while the
   *  jack may be with the opponent), draw (own contract: a trump led to pull the opponent's trumps). */
  trumpRule?: 'last' | 'spare' | 'safe' | 'draw'
  /** The endgame was searched exactly over this many possible opponent hands (samples is then 0). */
  worlds?: number
}

/** One card of the bot's card map. */
export interface ExplainCard {
  card: string
  place: 'opponent' | 'stock' | 'unknown' | 'out'
  /** Unknown cards: chance that the opponent holds it, over the sampled deals (0..1). */
  oppChance?: number
  /** Why the place is certain (took-upcard, declared, belote, void:S, no-trumps, no-higher-trump, not-belote, count-*). */
  why?: string
}

export interface ReviewStep {
  seat: number
  actionId: string
  type: LegalAction['type']
  card?: string
  suit?: string
  takeUpcard?: boolean
  belote?: boolean
  combination?: CombinationInfo
  phase: 'Bidding' | 'Playing'
  /** Both hands just before the action. */
  hands: string[][]
  trick: string[]
  trickLeader: number
  trump?: string
  contractor?: number
  tricksWon: number[]
  cardPoints: number[]
  completedTrick?: TrickView
  explanation?: Explanation
  at?: string
}

export interface ReviewHand {
  number: number
  dealer: number
  upcard: string
  startingHands: string[][]
  scoresBefore: number[]
  steps: ReviewStep[]
  result?: HandResultView
}

export interface MatchReview {
  targetScore: number
  scores: number[]
  winner?: number
  endReason?: string
  hands: ReviewHand[]
}

export interface ReviewResponse {
  review: MatchReview
  seats: SeatView[]
}

/** One finished match kept in the database (GET /api/history). */
export interface HistoryItem {
  key: number
  code: string
  finishedAt: string
  seats: { index: number; name?: string; kind?: string }[]
  winner?: number
  scores: number[]
  hands: number
  targetScore: number
  endReason?: string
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
  /** the people at the table get the strong bot's hints (who joins agrees to it) */
  hints: boolean
}

/** Settings chosen when a game is created: sent as a partial RuleSet (the rest keeps the server defaults). */
export interface GameSettings {
  targetScore: number
  combinationsEnabled: boolean
  fourOfAKindEnabled: boolean
  hundredEnabled: boolean
  /** «Бой» (no trump) may be named in the second bidding round. */
  allowNoTrump: boolean
  moveSeconds: number
  reserveSeconds: number
}

export const DEFAULT_SETTINGS: GameSettings = {
  targetScore: 51,
  combinationsEnabled: true,
  fourOfAKindEnabled: true,
  hundredEnabled: true,
  allowNoTrump: true,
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
  // The login session ended (restart, user stopped): back to the login page.
  if (res.status === 401 && !url.startsWith('/api/auth/')) window.dispatchEvent(new Event('belote-unauthorized'))
  if (!res.ok) throw new Error(data?.error ?? `HTTP ${res.status}`)
  return data as T
}

// ------------------------------------------------------------------ accounts

/** Every option of the expert bot (mirrors Belote.Engine ExpertOptions). A margin of 0 = that rule is off. */
export interface ExpertOptions {
  playSamples: number
  bidSamples: number
  modelPass: boolean
  bidMargin: number
  opponentTakeThreshold: number
  opponentChooseThreshold: number
  humanOpponent: boolean
  forcedBidInference: boolean
  thresholdsInInference: boolean
  noTrumpPassInference: boolean
  matchAware: boolean
  pointsWhenDecided: boolean
  tieMargin: number
  beloteInference: boolean
  runInference: boolean
  declarationInference: boolean
  kindInference: boolean
  nineInference: boolean
  playInference: boolean
  discardTemperature: number
  quietDeclarations: boolean
  exactBidReading: boolean
  allHands: boolean
  keepLastTrumpMargin: number
  spareTrumpMargin: number
  voidTrumpControl: boolean
  noTrumpFollowerMargin: number
  safeTrumpMargin: number
  drawTrumpMargin: number
  hideMargin: number
  strictMargins: boolean
  scaledMargins: boolean
  smartDeclare: boolean
  cheapDiscard: boolean
  infoSetTricks: number
  infoSetMaxWorlds: number
}

/** A saved set of the expert bot's settings; exactly one is active (new games against the bot use it). */
export interface BotVersion {
  id: string
  name: string
  description: string
  createdAt: string
  options: ExpertOptions
}
export interface BotVersions {
  activeId: string
  versions: BotVersion[]
}

export interface UserGameSettings extends GameSettings {
  bot: string
  expert: ExpertOptions
}

export interface Me {
  id: string
  username: string
  role: 'admin' | 'user'
  settings: UserGameSettings
}

export interface AdminUser {
  id: string
  username: string
  disabled: boolean
  createdAt: string
  isAdmin: boolean
}

export interface TunnelStatus {
  state: 'stopped' | 'starting' | 'running' | 'error'
  url?: string
  expiresAt?: string
  error?: string
}

export interface Integrations {
  tunnel: TunnelStatus
  tunnelMinutes: number
  telegram: { hasToken: boolean; tokenHint: string; chatId: string; notify: boolean; keyword: string }
}

export interface Tally {
  games: number
  wins: number
  losses: number
}
export interface NamedTally {
  name: string
  games: number
  wins: number
}
export interface ComboCount {
  tierce: number
  fifty: number
  hundred: number
  four: number
  belote: number
}

/** Totogaming: the combinations that counted in the games against one opponent */
export interface ComboStat {
  opponent: string
  games: number
  hands: number
  mine: ComboCount
  theirs: ComboCount
}

export interface Dashboard {
  total: Tally
  avgHands: number
  winStreak: number
  bestStreak: number
  byBot: { bot: string; games: number; wins: number; avgScoreDiff: number }[]
  byTarget: NamedTally[]
  byCombos: NamedTally[]
  byOpponent: NamedTally[]
  days: { day: string; games: number; wins: number }[]
  recent: { finishedAt: string; opponent: string; scores: number[]; won?: boolean; targetScore: number; hands: number }[]
  /** Totogaming only: recorded matches whose result is not known (not counted anywhere above) */
  undecided: number
  /** Totogaming only; net = wins − stakes; null = not known */
  byStake: { stake?: number | null; games: number; wins: number; net?: number | null }[]
  announced: ComboStat[]
}

export const api = {
  bots: () => request<string[]>('GET', '/api/bots'),
  expertDefaults: () => request<ExpertOptions>('GET', '/api/bots/expert/defaults'),
  openGames: () => request<OpenGame[]>('GET', '/api/games'),
  create: (name: string, opponent: 'bot' | 'open', rules: GameSettings, bot?: string, hints?: boolean) =>
    request<SeatTicket>('POST', '/api/games', { name, opponent, bot, rules, hints }),
  history: () => request<HistoryItem[]>('GET', '/api/history?limit=1000'),
  deleteHistory: (key: number) => request<unknown>('DELETE', `/api/history/${key}`),
  join: (gameId: string, name: string) => request<SeatTicket>('POST', `/api/games/${gameId}/join`, { name }),

  me: () => request<Me>('GET', '/api/auth/me'),
  login: (username: string, password: string) => request<Me>('POST', '/api/auth/login', { username, password }),
  logout: () => request<unknown>('POST', '/api/auth/logout'),
  saveSettings: (s: UserGameSettings) => request<UserGameSettings>('PUT', '/api/me/settings', s),
  dashboard: (from?: string, to?: string, botsOnly?: boolean, toto?: boolean) => {
    const q = new URLSearchParams()
    if (toto) q.set('site', 'toto')
    if (botsOnly) q.set('botsOnly', 'true')
    if (from) q.set('from', from)
    if (to) q.set('to', to)
    const qs = q.toString()
    return request<Dashboard>('GET', `/api/me/dashboard${qs ? `?${qs}` : ''}`)
  },

  users: () => request<AdminUser[]>('GET', '/api/admin/users'),
  addUser: (username: string, password: string) => request<AdminUser>('POST', '/api/admin/users', { username, password }),
  removeUser: (id: string) => request<unknown>('DELETE', `/api/admin/users/${id}`),
  setUserPassword: (id: string, password: string) => request<unknown>('POST', `/api/admin/users/${id}/password`, { password }),
  setUserDisabled: (id: string, disabled: boolean) => request<unknown>('POST', `/api/admin/users/${id}/disabled`, { disabled }),

  liveList: () => request<LiveInfo[]>('GET', '/api/live'),
  /** the hall's table of created games; {} = no agent has sent one yet */
  liveHall: (since?: number) => request<Partial<HallState>>('GET', `/api/live/hall${since === undefined ? '' : `?since=${since}`}`),
  /** the person's own ID on the other site (typed in or learned) */
  liveOwnId: () => request<{ id?: string | null }>('GET', '/api/live/own-id'),
  liveSetOwnId: (id: string) => request<{ id?: string | null }>('PUT', '/api/live/own-id', { id }),
  liveGet: (id: string, since?: number) => request<LiveFrame>('GET', `/api/live/${encodeURIComponent(id)}${since === undefined ? '' : `?since=${since}`}`),
  liveRecordings: () => request<LiveRecording[]>('GET', '/api/live/recordings'),
  liveOpponents: () => request<OpponentProfile[]>('GET', '/api/live/opponents'),
  liveRecording: (game: string) => request<LiveRecordingData>('GET', `/api/live/recordings/${encodeURIComponent(game)}`),
  /** delete a game from «Партии» with the unrecognised items filed for it */
  liveDeleteRecording: (game: string) => request<unknown>('DELETE', `/api/live/recordings/${encodeURIComponent(game)}`),
  liveHands: (game: string) => request<LiveHands>('GET', `/api/live/recordings/${encodeURIComponent(game)}/hands`),
  /** finish the game on the air: save = put it in «Партии» (once), otherwise its recording is put aside */
  liveFinish: (id: string, save: boolean) => request<LiveInfo>('POST', `/api/live/${encodeURIComponent(id)}/finish`, { save }),
  liveIssues: () => request<LiveGameIssues[]>('GET', '/api/live/issues'),
  liveIssuesCheck: () => request<LiveGameIssues[]>('POST', '/api/live/issues/check'),
  liveLabel: (fp: string, code: string | null) => request<unknown>('PUT', '/api/live/labels', { fp, code }),

  agentInfo: () => request<AgentInfo>('GET', '/api/me/agent'),

  botVersions: () => request<BotVersions>('GET', '/api/admin/bot-versions'),
  createBotVersion: (name: string, description: string, options: ExpertOptions) =>
    request<BotVersions>('POST', '/api/admin/bot-versions', { name, description, options }),
  updateBotVersion: (id: string, name: string, description: string, options: ExpertOptions) =>
    request<BotVersions>('PUT', `/api/admin/bot-versions/${id}`, { name, description, options }),
  activateBotVersion: (id: string) => request<BotVersions>('POST', `/api/admin/bot-versions/${id}/activate`),
  deleteBotVersion: (id: string) => request<BotVersions>('DELETE', `/api/admin/bot-versions/${id}`),
  integrations: () => request<Integrations>('GET', '/api/admin/integrations'),
  saveTelegram: (p: { token?: string; chatId?: string; notify?: boolean; keyword?: string; tunnelMinutes?: number }) =>
    request<Integrations>('PUT', '/api/admin/telegram', p),
  unbindTelegram: () => request<Integrations>('DELETE', '/api/admin/telegram'),
  testTelegram: () => request<unknown>('POST', '/api/admin/telegram/test'),
  startTunnel: (minutes: number) => request<Integrations>('POST', '/api/admin/tunnel/start', { minutes }),
  stopTunnel: () => request<Integrations>('POST', '/api/admin/tunnel/stop'),
}

/** The real-time mirror of a game on another site (menu «Прямой эфир»). */
export interface LiveInfo {
  id: string
  user: string
  rev: number
  updated: string
  live: boolean
  cards: number
  /** the recording the table is being written to (the game on the air), for the hands recognised so far */
  recording: string | null
  /** live = the game on the air is being recorded (not among the games yet), saved = it is in «Партии», null = no game */
  recordingState: 'live' | 'saved' | null
  /** why a saved game was saved: button, surrender (a player surrendered / the time ran out), left (no frames for a minute) */
  savedHow?: SavedHow | null
  /** the opponent's ID on the other site, when it was found */
  opponent?: string | null
  /** a game watched as a guest: the players' IDs (missing = not found) */
  players?: WatchedPlayers | null
}
/** Both players of a game watched on the other site: the one below and the one above. */
export interface WatchedPlayers {
  bottom: string
  top: string
  stake?: number | null
}
export type SavedHow = 'button' | 'surrender' | 'left'
/** One created game in the other site's hall, texts as that site shows them; status 3 = waits for an opponent, 4 = being played. */
export interface HallRow {
  status: string
  type: string
  time: string
  target: string
  player1: string
  score: string
  player2: string
  conditions: { icon: string; text: string }[]
  stake: string
}
export interface HallState {
  rev: number
  live: boolean
  updated: string
  /** missing = the same as at the revision asked with */
  table?: { tables?: number | null; filters: string[]; rows: HallRow[] }
}
export interface LiveCard {
  fp: string | null
  x: number
  y: number
  w: number
  h: number
  back: boolean
  cls: string
}
export interface LiveText {
  s: string
  x: number
  y: number
  w: number
  h: number
  cls: string
}
export interface LiveScoreSide {
  n: number
  name: string | null
}
export interface LiveSnapshot {
  /** The match score bar of the table: bottom = the seat at the bottom of the screen, top = the other one; name = the label next to it. */
  score?: { bottom: LiveScoreSide | null; top: LiveScoreSide | null }
  vw: number
  vh: number
  cards: LiveCard[]
  texts: LiveText[]
}
/** A saved game of the live mirror: every changed snapshot of the table, in order. */
export interface LiveRecording {
  game: string
  user: string
  first: string
  last: string
  frames: number
  /** from the first deal of the match to the end (a game joined in the middle is not) */
  complete: boolean
  hands: number
  /** played by the signed-in person (not a watched table, not a history replay) */
  own: boolean
  /** the opponent's ID on the other site (the person's own games only; missing = not found) */
  opponent?: string | null
  /** a game watched as a guest: the players' IDs (missing = not found) */
  players?: WatchedPlayers | null
  /** how both played it, by their decisions (own games; missing = not worked out yet) */
  rating?: GameRating | null
}
export type RatingLevel = 'strong' | 'medium' | 'weak'
/** Per hand: units given away by the decisions (0 = the strong bot), by the cards played and by the bids. */
export interface SideRating {
  loss: number
  play: number
  bid: number
  /** missing = too few hands */
  level?: RatingLevel | null
}
export interface RatedMistake {
  side: 'Bottom' | 'Top'
  hand: number
  /** missing = the bidding */
  trick?: number | null
  /** action ids of the engine */
  action: string
  best: string
  loss: number
}
/** hands judged of `of`; result = units per hand for the person, luck = the part of it the cards gave */
export interface GameRating {
  hands: number
  of: number
  bottom?: SideRating | null
  top?: SideRating | null
  result: number
  luck: number
  mistakes: RatedMistake[]
}
/** How often a side took the contract (of hands with a known taker) and won it by points (of scored). */
export interface TakingStyle {
  hands: number
  took: number
  scored: number
  won: number
}
/** An opponent of the person over all the saved games with it, by its decisions; won / lost = the person's results. */
export interface OpponentProfile {
  id: string
  games: number
  won: number
  lost: number
  /** judged hands; loss ± margin per hand */
  hands: number
  loss?: number | null
  play?: number | null
  bid?: number | null
  margin?: number | null
  level?: RatingLevel | null
  certainty?: 'low' | 'medium' | 'high' | null
  luck?: number | null
  opponent: TakingStyle
  me: TakingStyle
  mistakes: { game: string; mistake: RatedMistake }[]
  history: { game: string; at: string; won?: boolean | null; hands: number; loss?: number | null; level?: RatingLevel | null }[]
}
/** A recording turned into hands by the server (deal, bids, tricks), checked against the rules: problems = where it does not fit. */
export type LiveSide = 'bottom' | 'top'
export interface LiveHand {
  number: number
  partial: boolean
  cut: boolean
  conceded: boolean
  openCard: string | null
  elder: LiveSide | null
  taker: LiveSide | null
  trumpKnown: boolean
  /** suit letter, 'NT' for «бой», null when unknown */
  trump: string | null
  trumpHow: string
  bids: { side: LiveSide; kind: 'pass' | 'take' | 'takewithoutcard' | 'takewithcard'; text: string }[]
  calls: { side: LiveSide; text: string; meaning?: string | null }[]
  bottomCards: string[] | null
  topCards: string[] | null
  tricks: { number: number; leader: LiveSide; lead: string; answer: string | null; winner: LiveSide | null; orderSure: boolean }[]
  pointsBottom: number | null
  pointsTop: number | null
  scoreBefore: { bottom: number; top: number } | null
  scoreAfter: { bottom: number; top: number } | null
  start: string
  end: string
  problems: string[]
}
export interface LiveHands {
  game: string | null
  guest: boolean
  frames: number
  consistent: number
  hands: LiveHand[]
}
/** The journal of what the recognition could not handle, per recording (as of its last check). */
export interface LiveIssue {
  kind: 'Problem' | 'UnknownText' | 'UnnamedCard' | 'TrumpUnknown'
  hand: number | null
  text: string
  /** the raw value: the bubble text, the card's fingerprint */
  key: string
  time: string
}
export interface LiveGameIssues {
  game: string
  user: string
  checked: string
  hands: number
  issues: LiveIssue[]
}
export interface LiveRecordingData {
  labels: Record<string, string>
  frames: { t: string; user: string; snapshot: LiveSnapshot }[]
}
export interface LiveFrame {
  unchanged?: boolean
  rev: number
  live: boolean
  updated: string
  recording?: string | null
  recordingState?: 'live' | 'saved' | null
  savedHow?: SavedHow | null
  /** the viewer's desktop bot (the agent's Chrome) comments the game: the page's bots keep quiet */
  desktopBot?: boolean
  snapshot?: LiveSnapshot
  labels?: Record<string, string>
}

/** The desktop agent: the published version and this user's computers that reported in. */
export interface AgentInfo {
  available: boolean
  version?: string
  sizeBytes?: number
  keys: number
  devices: { machine: string; version: string; lastSeen: string }[]
}

/** The finished match with both hands and the bots' reasons (players only, after the end). */
export async function fetchReview(t: SeatTicket): Promise<ReviewResponse> {
  const res = await fetch(`/api/games/${t.gameId}/review`, { headers: { authorization: `Bearer ${t.token}` } })
  const data = await res.json().catch(() => null)
  if (!res.ok) throw new Error(data?.error ?? `HTTP ${res.status}`)
  return data as ReviewResponse
}

/** A stored match replayed from the database (no seat token: it is over, its cards may be shown). */
export const fetchHistoryReview = (key: number) => request<ReviewResponse>('GET', `/api/history/${key}`)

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
