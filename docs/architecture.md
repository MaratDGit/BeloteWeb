# Architecture

```
            ┌──────────── Belote.Server (ASP.NET Core) ─────────────┐
 browser ──WS──►                                                      │
 agent ──HTTP/WS─► GameEndpoints ─► GameSession (lock, clock, seats) ─┼─► Belote.Engine (pure)
 MCP (planned) ─►        ▲              │ Changed event                │     BeloteGame.Apply / LegalActions
                         │              ▼                              │     PlayerView.For / ScoreHand
                         │        GameManager ─ bot driver (IBot) ─────┘     TurnClock, Combinations
                         └──────── GameClockService (1 s tick: timeouts, reconnect window)
```

## 1. Engine (`src/Belote.Engine`) — pure rules

- `MatchState` (immutable record) = rules + seed + current `HandState` + score table + version. Nothing else exists:
  no IO, no clock, no `Random`. A match is fully reproducible from `(seed, rules, list of (seat, actionId))`.
- `BeloteGame.NewMatch(seed, rules)` → state; `LegalActions(state, seat)` → list of `LegalAction` with string ids;
  `Apply(state, seat, actionId)` → new state or `RuleViolationException`; `Forfeit(state, loser, reason)`.
- Deal: `Deck.Shuffled(SplitMix64.Derive(matchSeed, handNumber))` — own PRNG, stable across .NET versions.
  The first dealer is derived from the seed too.
- Phases: `Bidding` (round First: take / pass; round Second: `choose:<suit|NT>[+take]`; offered jack → the dealer must take)
  → `Playing` (declarations during trick 1, Belote with the card, tricks) → scoring → next hand's `Bidding`, or `MatchOver`.
- Follow rules: `LegalCards` (follow suit; trump led → overtrump if possible; no suit → trump, overtrumping a played trump
  if possible; else any card).
- Declarations: `Combinations.Find` lists all fours and maximal runs (capped at 5). The player declares with
  `declare:<id>` before playing in trick 1, shows them with `show` (cards become visible to the opponent): the senior
  declarer in trick 2; the junior only if the senior did not show (trick 2 or 3, `BeloteGame.ShowTrick`). When nobody
  may show any more, `Combinations.Winner` over the SHOWN declarations decides whose count (that seat scores all of them).
- "Бой" (no trump): `HandState.NoTrump`, `Trump == null`; engine functions take `Suit? trump` where null = no trump.
- Scoring: `BeloteGame.ScoreHand` — see AGENTS.md → "Rules as implemented".
- `PlayerView.For(state, seat)` is the only way information leaves the engine: own hand, counts of hidden cards,
  public table, own declared cards, the opponent's declarations by kind only until resolved, legal actions.
- `TurnClock`: move time + reserve, computed from timestamps passed in (pure, tested).
- `IBot` (`RandomBot`, `GreedyBot`): decides from a `PlayerView` only — the same input an external agent gets.

## 2. Server (`src/Belote.Server`) — authority and transport

- `GameSession` owns one `MatchState` behind a lock. Every action goes through `Submit(seat, actionId, expectedVersion)`
  → `BeloteGame.Apply`. Clients never receive `MatchState`, only `Observation` (= `PlayerView` + seats + clock).
- Seats: `Seat { kind: human | agent | bot, token, connections, lastSeen }`. The transport does not matter to the
  game: a browser and an agent call the same endpoints; a bot seat has an `IBot` driven by `GameManager` (it reacts to
  `GameSession.Changed`, waits `BotDelay`, observes, submits with `expectedVersion`).
- `Revision` (session) bumps on every change, also joins / connections; it drives long polling and WebSocket pushes.
  `Version` (engine) bumps per applied action; clients send it back as `expectedVersion` to avoid acting on a stale view.
- Timers: `GameClockService` ticks `GameManager.Tick()` every second → `GameSession.Tick()` forfeits on a flag fall
  (`timeout`) or on a seat with no WebSocket and no HTTP call for `ReconnectSeconds` (`disconnect`). Bots are exempt.
- Storage: in memory (`GameManager`), finished games dropped after 1 h. See the roadmap for persistence.

## 3. Web (`src/Belote.Web`) — thin client

React + TypeScript, no state library. `App.tsx` = lobby (play with a bot, open a game, join), `GameView.tsx` = table over
the seat WebSocket (auto-reconnect; tickets in localStorage, `/?game=ID` returns to the seat or joins it). The client has
no rules: it shows `legalActions` as clickable cards / buttons.

## 4. AI agents

Every decision point = an observation with `legalActions` (ids). External agents use HTTP long polling or WebSocket
(docs/agent-protocol.md); an MCP server will expose `get_state` / `get_legal_actions` / `play_action` on top of the same
API. Since all validation is in the engine on the server, an agent can never desync or cheat — it only sees its own view.

## Roadmap

1. Open questions on the rules (AGENTS.md) answered → adjust `RuleSet` defaults + tests.
2. Persistence (SQL Server + EF Core, like the user's other project): `Matches` (seed, rules JSON, seats, result) +
   `MatchActions` (seat, actionId, time) — replay = engine re-applying actions; reload running games after restart.
3. Users / login, ratings, match history page with replay.
4. `Belote.Mcp` server (tools above) and an LLM agent example.
5. Better UI: trick animation / pause before the trick is cleared, declaration dialog, sounds, mobile layout.
6. Stronger bots (card counting, Monte-Carlo sampling of the hidden hand).
