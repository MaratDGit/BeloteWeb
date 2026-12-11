# AGENTS.md — Belote (Блот) for two players

Instructions for AI agents (Claude Code, Codex, etc.) and developers working in this repository.

## What this is

A website for the card game **Блот** (simple Belote, 2 players, 24 cards). People play in the browser against each other
or against a built-in bot; **AI agents must be able to play too**, through the same server API (later also MCP).
Rules source of truth: [`docs/rules-ru.md`](docs/rules-ru.md) (user's text, Russian). Architecture:
[`docs/architecture.md`](docs/architecture.md). Agent API: [`docs/agent-protocol.md`](docs/agent-protocol.md).
Improve step by step — keep changes small and incremental.

## Layout

```
BeloteWeb.sln
global.json                      .NET 10 SDK
src/
  Belote.Engine/                 PURE rules engine: no IO, no clock, no Random, no ASP.NET. Everything is testable.
    Cards.cs                     Card / Suit / Rank, card codes ("10H"), Deck.Shuffled(seed), SplitMix64
    RuleSet.cs                   every tunable rule + defaults (open questions marked)
    CardValues.cs                points, trick strength, trick winner
    Combinations.cs              tierce / 50 / 100 / four of a kind: find, compare, whose declarations count
    GameState.cs                 MatchState, HandState, Trick, HandResult (immutable records)
    GameAction.cs                LegalAction (string ids), CombinationInfo, RuleViolationException
    BeloteGame.cs                NewMatch, Deal, LegalActions, LegalCards, Apply, Forfeit, ScoreHand
    PlayerView.cs                the observation of one seat (hidden info removed) + legal actions
    TurnClock.cs                 move time + reserve, pure (time passed in)
    Bots.cs                      IBot, RandomBot, GreedyBot — decide from PlayerView only
  Belote.Server/                 ASP.NET Core minimal API, serves the built web client from wwwroot
    Games/GameSession.cs         one server-authoritative match: seats, tokens, lock, clock, revision, long-poll wait
    Games/GameManager.cs         in-memory sessions, bot driver, GameClockService (1 s tick)
    Endpoints/GameEndpoints.cs   /api/* HTTP + WebSocket (same for browsers and agents)
  Belote.Web/                    Vite + React 19 + TypeScript (no rules in the client)
    src/api.ts                   types mirroring the server JSON, API calls, seat tickets in localStorage
    src/cards.ts                 Russian labels for cards / actions / combinations
    src/App.tsx                  lobby;  src/GameView.tsx  table over the seat WebSocket
tests/
  Belote.Engine.Tests/           xUnit: cards, bidding, play, combinations, scoring, clocks, whole bot matches
scripts/random-agent.mjs         example external agent: plays a full match over HTTP
docs/                            rules-ru.md, architecture.md, agent-protocol.md
```

## Run

Prerequisites: .NET 10 SDK, Node 22+. No database yet (games live in memory).

Dev (two terminals):
```
dotnet run --project src/Belote.Server                # http://localhost:5301
cd src/Belote.Web && npm install && npm run dev        # http://localhost:5173 (proxies /api incl. WebSocket)
```
Single port: `cd src/Belote.Web && npm run build` (outputs to `src/Belote.Server/wwwroot`), run the server, open
http://localhost:5301. Agent smoke test (server running): `node scripts/random-agent.mjs http://localhost:5301 greedy`.

Checks before finishing any change:
```
dotnet build
dotnet test
cd src/Belote.Web && npx tsc -b && npm run build
```
If you changed rules, add / update tests in `tests/Belote.Engine.Tests` (whole-match simulations in
`MatchSimulationTests` must keep passing: they check invariants for hundreds of bot games).

## Architecture rules (do not break)

1. **The engine is pure and deterministic.** `state + (seat, actionId) → new state`. Randomness only from the seed in
   the state (`SplitMix64`, never `System.Random`), time only passed in (`TurnClock`). No IO, no logging, no DI.
2. **The server is the authority.** Clients send only action ids; `GameSession.Submit` re-validates with
   `BeloteGame.Apply`. Never trust or accept a card / state from a client.
3. **No hidden information leaves the server.** Clients get `PlayerView.For(state, seat)` only (own hand, counts of
   the opponent's hand and stock). Add new fields to `PlayerView` thinking about what the seat may legally know; there is
   a test that the opponent's cards never appear in the JSON.
4. **One API for everybody.** Browser, built-in bot and external agent are just seats (`human | agent | bot`). Every
   decision point offers `legalActions` with stable string ids (`take`, `pass`, `choose:H+take`, `declare:tierce-H-K`,
   `play:QH+belote`). Ids are a public contract — changing them breaks agents (document it in agent-protocol.md).
5. Rules that are ambiguous go into `RuleSet` (with a default and a comment), never as hidden constants.
6. The UI contains no game rules: it renders `legalActions`.

## Rules as implemented (defaults in `RuleSet`)

- Deck 24 cards (9..A). First dealer from the seed; the dealer alternates every hand (`RotateDealer`).
- Deal 6 + 6 (elder first), then one face-up card is offered. The elder (dealer's opponent) acts first and leads trick 1.
- Round 1: elder `take` / `pass`, then dealer `take` / `pass`. Taker gets the card + 2, the other 3 (9 cards each,
  6 stay in the stock and are not played). Offered jack: if the elder passes the dealer must take.
- Round 2 (both passed): elder `choose:<other suit>` with or without the offered card, or `pass`; then the dealer must
  choose. Without the offered card: chooser gets 3, the other 3, the offered card is out of play.
- Card values: trump J20 9 14 A11 10 10 K4 Q3; plain A11 10 10 K4 Q3 J2 9 0. Last trick +10.
- Follow suit; trump led → must beat if possible; no suit → must trump (beat if possible); else any card.
- Declarations only during trick 1 before playing your card. Four of a kind > any run; runs by length (max 5), then high
  card, then trump run; full tie → the elder (declared first). The winner scores **all** of their declared combinations,
  the other none. Resolved automatically when trick 1 is complete.
- Belote (K+Q of trump): announced with the first of the two cards (`play:KH+belote`), +20, always kept by the announcer;
  it also counts in the comparison below.
- Hand scoring: contractor = who took / named the trump. If contractor's cards + combinations + belote > the opponent's:
  contractor gets `HandTotal (162) − opponent's card points + own combinations`, the opponent keeps own cards + combinations.
  Otherwise (tie included) the contractor gets 0 and the opponent gets both players' cards + combinations. Belote always
  stays. A player with no tricks → opponent +21 (Capot). `ScoreUnit = 10` divides by 10, rounding half up.
- Match: first to `TargetScore` (501) after a hand; equal scores over the target → another hand.
- Clocks: 30 s per move (20–60 allowed), then a 240 s reserve per match; reserve gone → loss. No contact for 240 s → loss.

## Open questions (ask the user; defaults chosen for now)

1. Non-trump ace: 11 (table) or 19 (note "A - 19")? → `NonTrumpAceValue = 11`.
2. Four-of-a-kind values: J200 9 140 A110 10/K/Q 100, or A190 10/K/Q/J 100 9 0? → first list (`FourOfAKindValues`).
3. "162 (16)", "501 (51)": full points or tens? → full points, `ScoreUnit = 1`, target 501.
4. Only 18 of 24 cards are played (9 each), yet the hand total is 162 (= all 24 cards + last trick). Is the contractor's
   win really `162 − opponent's cards`, or the points actually played? → 162 (`HandTotal`; `null` = actually played).
   Or is the deal different (e.g. all 24 cards dealt)?
5. Round 2 without taking the offered card: how many cards does each get and what happens to the offered card? → 3 + 3,
   the card is out of play.
6. Declaration winner scores all their combinations or only the best one? → all.
7. "Показать во второй руке": should showing be an explicit action, and can a player choose not to show? → automatic.
8. Capot = no tricks or no points? → no tricks (`CapotMeansNoTricks`). Is +21 in full points or in tens?
9. Does Belote count when comparing contractor vs. opponent? → yes, and it always stays with the announcer.
10. Who deals the next hand — alternate, or the loser / winner of the hand? → alternate.
11. What happens on move timeout: loss of the match, or an automatic move while the reserve lasts? → reserve, then loss.

## Conventions

- Code, identifiers, comments, commit messages: **English**. UI text: **Russian** (server error messages shown to the
  user are Russian too; engine exception messages are English).
- C#: nullable enabled, records for state, minimal APIs grouped in `Endpoints/`, camelCase JSON, enums as strings.
- TypeScript strict, `verbatimModuleSyntax` (use `import type`), no enums (`erasableSyntaxOnly`).
- Don't add heavy dependencies without need.
- Git: work on branch `claude-agent`; `main` holds the initial commit. Commit only when asked.
