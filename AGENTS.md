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
    Bots.cs                      IBot, RandomBot, GreedyBot, Bots.Create — decide from PlayerView only
    ExpertBot.cs                 strong bot: card counting + inference + sampled deals + exact search (see below)
    ExpertOptions.cs             every ExpertBot tunable as plain data (stored per user, written by the settings popup)
    HumanBot.cs                  how people bid, fitted to real decisions (the expert's model of a human opponent)
    DoubleDummySolver.cs         exact minimax over all move sequences of the rest of a hand (both hands known)
    InfoSetSearch.cs             endgame search over all consistent opponent hands (ExpertBot `InfoSetTricks`, off)
    DecisionJudge.cs             how good a decision of any player was (units lost against the best option, from what the player could know)
    CardMap.cs                   the bots' validation layer: all 24 cards placed (mine / played / opponent / stock / unknown)
    Explanation.cs               BotDecision / Explanation: why a bot chose an action (structured, UI turns it into Russian)
    MatchReplay.cs               journal (seed + actions + explanations) -> MatchReview: every hand / step with both hands
    BidFeatures.cs               numbers describing a bidding option (features of a learned evaluator, bidder's knowledge only)
    MatchOdds.cs                 chance to win the match from a score (DP over a measured hand-outcome distribution)
  Belote.Server/                 ASP.NET Core minimal API, serves the built web client from wwwroot
    Games/GameSession.cs         one server-authoritative match: seats, tokens, lock, clock, revision, long-poll wait
    Games/GameManager.cs         in-memory sessions, bot driver, GameClockService (1 s tick)
    Games/IGameStore.cs          stored finished match (seed + rules + actions) and its review; NullGameStore without a DB
    Games/SqlServerGameStore.cs  finished matches in SQL Server (`ConnectionStrings:Belote`; tables Games + Steps)
    Games/StatsStore.cs          per-match records for the dashboards in data/games.jsonl (works without the DB)
    Auth/UserStore.cs            users + their default settings, admin from config, cookie sessions, DataPaths (data/)
    Endpoints/GameEndpoints.cs   /api/* HTTP + WebSocket (same for browsers and agents)
    Endpoints/AuthEndpoints.cs   login, users (admin), personal settings and dashboard, integrations (tunnel, Telegram)
    Endpoints/AgentEndpoints.cs  desktop agent: download (zip + key), self-update, ping, collected games, live snapshots
    Endpoints/LiveHandsDto.cs    recognised hands of a live recording as JSON
    Services/AgentStore.cs       agent keys (hashes) and the agent build the site hands out (data/agent)
    Services/LiveStore.cs        live mirror: the agents' latest snapshots of another site's table, recordings
    Services/IntegrationSettings.cs  admin integration settings (data/integrations.json)
    Services/BotVersionStore.cs  versions of the bot's settings (data/bot-versions.json), one active: new games vs the bot use it
    Services/RatingStore.cs      ratings of the recorded games (data/live-ratings.json) and RatingService, which works them out in the background
    Services/OpponentStore.cs    opponents' IDs of the recorded games (data/live-opponents.json)
    Services/LiveHintService.cs  the strong bot's hint for the person's own table on the air (desktop bot, /api/agent/hint)
    Services/TelegramService.cs  Telegram bot: match results, keyword that opens the tunnel
    Services/TunnelService.cs    temporary Cloudflare quick tunnel (public https address for this server)
    data/                        runtime data (users, tokens, games.jsonl, agent builds, live recordings); git-ignored
  Belote.Web/                    Vite + React 19 + TypeScript (no rules in the client)
    src/api.ts                   types mirroring the server JSON, API calls, seat tickets in localStorage
    src/cards.ts                 Russian labels for cards / actions / combinations / speech bubbles (eventText)
    src/Skeleton.tsx             skeletons: every loading state shows the shape of what comes (no «Загрузка…» texts; data undefined = loading)
    src/PlayingCard.tsx          card face / back, pure CSS
    src/App.tsx                  app shell: sign-in check, menu (mobile too), page switch, settings popup, open game
    src/LoginPage.tsx            sign-in
    src/Dashboard.tsx            personal dashboard (results vs bots / people; tab «Totogaming»: the person's own recorded games there)
    src/LobbyPage.tsx            "Игры": table of open games + create game / play vs bot
    src/GameSettingsForm.tsx     the game settings form (target, combinations, clock, bot) used by the lobby and settings
    src/HistoryPage.tsx          finished matches, opens their review (button «История» on the «Игры» page)
    src/LivePage.tsx             «Прямой эфир»: live mirror of another site's table, recordings with recognised hands
    src/GameRatingPanel.tsx      «Партии»: how both played a saved game (levels, luck, main mistakes with links to the moment)
    src/OpponentCard.tsx         an opponent's card (level, certainty, style, mistakes, games) and its mark next to the ID (rating.ts: words)
    src/HallTable.tsx            «Прямой эфир» → «Столы тото»: Totogaming's table of created games in real time
    src/hintRemark.ts            the strong bot's hint as a line (page smiley and the agent's desktop bot, games «с подсказками»)
    src/HintBot.tsx              the hint smiley at the table: the advice as text and voice, «Почему?»
    src/LiveBot.tsx              «Боты-комментаторы» on the air: two animated smileys (one per player) talk the recognised game (liveCommentary.ts)
    src/desktop/                 the site's commentary for the agent's desktop bot (commentary.ts, `npm run build:desktop`)
    src/UsersPage.tsx            users (admin)
    src/SettingsModal.tsx        settings popup: game defaults, bot, desktop agent, integrations (admin)
    src/BotSettings.tsx          the bot tab of the settings popup: bot versions (one active) and their ExpertOptions
    src/GameView.tsx             table over the seat WebSocket (bubbles, held trick, clocks, the strong bot's hints)
    src/ReviewView.tsx           "Разбор партии": after the match, step by step with both hands and the bots' reasons
    src/index.css                felt table design + all animations (deal-in, fly-from-*, collect-*, bubble-*, flip-in)
    src/ui.css                   app shell, login, dashboards, settings popup
  Belote.Live/                   PURE recognition of the live mirror: snapshots of the other site's table -> hands, bids, tricks,
                                 checked with the engine (LiveRecognizer; see docs/agents/server-features.md, "Live mirror");
                                 HallBoard: the latest table of created games of the other site's hall;
                                 LiveResults: how a recorded match ended (counts the last hand, the page never shows it);
                                 OpponentTracker: the opponent's ID of the person's games, from the hall's popup and table;
                                 WatchTracker: both players' IDs of a game watched as a guest, from the row the person opened;
                                 GameRater: rates both players of a recorded game by their decisions;
                                 OpponentProfile: the rated games with one opponent put together (level ± certainty, style);
                                 LivePosition: the hand going on rebuilt as the person's engine position (hints on the air)
tests/
  Belote.Engine.Tests/           xUnit: cards, bidding, play, combinations, showing, scoring, clocks, solver / infoset
                                 search / play inference, match odds, whole bot matches
tools/
  Belote.Arena/                  console: duplicate games between two bots (seats swapped per seed), stats, CSV
  Belote.Agent/                  Windows tray agent (Chrome launcher, table reader + `LiveSender` queue kept in `PendingFile`, desktop bot window above Chrome, its `CardsWindow` / `HintWindow`, `SplitWindow` + `SplitControl` + `SplitMemory` for the width of Chrome's split panes, self-update); the site hands it out, see docs/agents/server-features.md
  Belote.Rate/                   rates players by their decisions (`control`: bots of known strength; `games`: recorded games of the other site; `show`: one trick), see docs/agents/rating.md
  Belote.Learn/                  self-play data for a learned bidding evaluator (`gen`; run on GitHub: Actions → Bidding data)
.github/workflows/arena.yml      the arena on GitHub's servers (manual run, resumable); input knockout=start: knockout of 100 candidates
scripts/random-agent.mjs         example external agent: plays a full match over HTTP
docs/                            rules-ru.md, architecture.md, agent-protocol.md
```

## Run

Prerequisites: .NET 10 SDK, Node 22+. A database is optional: live games are in memory; with `ConnectionStrings:Belote` (SQL Server, set in `appsettings.Development.json` for the dev machine: database `BeloteWeb`, Windows login) finished matches are also stored (see "Stored matches"). Users, settings and dashboard stats are files in `src/Belote.Server/data/` and need no database.

Dev (two terminals):
```
dotnet run --project src/Belote.Server                # http://localhost:1859
cd src/Belote.Web && npm install && npm run dev        # http://localhost:5173 (proxies /api incl. WebSocket)
```
Single port: `cd src/Belote.Web && npm run build` (outputs to `src/Belote.Server/wwwroot`), run the server, open
http://localhost:1859. Agent smoke test (server running): `node scripts/random-agent.mjs http://localhost:1859 greedy`.

Checks before finishing any change:
```
dotnet build
dotnet test
cd src/Belote.Web && npx tsc -b && npm run build
```
Bot strength (arena, always `-c Release`):
```
dotnet run -c Release --project tools/Belote.Arena -- expert greedy --pairs 500
dotnet run -c Release --project tools/Belote.Arena -- expert "expert:play=100,bid=60,margin=0.3" --mode match --pairs 200
```
Every seed is played twice with the bots' seats swapped (the engine deals hand N from the match seed alone), so the luck
of the cards largely cancels out. Bot settings: `expert:play=N,bid=N,margin=X,pass=0|1,match=0|1`. Modes: `hands`
(one hand per game, default; result in units per hand) `match` (whole matches; win share and Elo) `nine` (only hands where the jack of trump took the opponent's 9) and `split`
(like `hands`, but both bots get the same random numbers for every decision, so deals they play alike count exactly 0: **the mode for comparing
two settings of one bot**, much narrower interval). `--seed`,
`--threads`, `--target`, `--csv`, `--save PATH` (progress file, `*.arena.jsonl`: each finished pair is flushed at once;
the same command again goes on where a crash / power cut stopped it, a larger `--pairs` extends a finished run; another
run in the same file is refused). Long runs: always use `--save` and few `--threads` on the dev machine (it overheats
under long full load); big runs belong on GitHub: **Actions → Arena → Run workflow** (`.github/workflows/arena.yml`; inputs:
bots, mode, pairs, seed, shards: the seeds are split over `shards` parallel jobs, default 4, up to 20, and a final job
merges them; `Belote.Arena --merge a.arena.jsonl b.arena.jsonl` gives the same report as one run; report on the run
page, progress files as an artifact). On branch `claude-agent` the same workflow takes a tournament round: many
matchups `A | B ; C | D` in one run on the same seeds (shards per matchup, also `notrump 0|1`), report = one line per
matchup, a rating per bot fitted to all matchups (`Belote.Arena --league shards/*/progress.arena.jsonl`) and the full
report of each matchup; start it with `gh workflow run arena.yml --ref claude-agent -f matchups=...` (a dispatch uses the
workflow file of the chosen branch). The tuning tournament
and its rounds are logged in `docs/agents/tournament.md`. Each shard's progress file is kept in the
Actions cache per (commit, bots, mode, target, combinations, seed, pairs per shard, shard): a run that stopped (6 h limit, cancel) goes on when started again with the same
inputs. **Accept a bot change only when the arena shows it**: the 95% interval of "A − B, units per hand" above zero
against the previous version.

If you changed rules, add / update tests in `tests/Belote.Engine.Tests` (whole-match simulations in
`MatchSimulationTests` must keep passing: they check invariants for hundreds of bot games).

## Architecture rules (do not break)

1. **The engine is pure and deterministic.** `state + (seat, actionId) → new state`. Randomness only from the seed in
   the state (`SplitMix64`, never `System.Random`), time only passed in (`TurnClock`). No IO, no logging, no DI.
2. **The server is the authority.** Clients send only action ids; `GameSession.Submit` re-validates with
   `BeloteGame.Apply`. Never trust or accept a card / state from a client — nor a seed: the deal follows from the seed,
   so a client seed is ignored unless `Games:AllowClientSeed` (appsettings, off) is set for tests; built-in bots get
   their own random seed (`GameManager.NewSeed`), never one derived from the match seed.
3. **No hidden information leaves the server.** Clients get `PlayerView.For(state, seat)` only (own hand, counts of
   the opponent's hand and stock). Add new fields to `PlayerView` thinking about what the seat may legally know; there is
   a test that the opponent's cards never appear in the JSON.
4. **One API for everybody.** Browser, built-in bot and external agent are just seats (`human | agent | bot`). Every
   decision point offers `legalActions` with stable string ids (`take`, `pass`, `choose:H+take`, `declare:tierce-H-K`,
   `play:QH+belote`). Ids are a public contract — changing them breaks agents (document it in agent-protocol.md).
5. Rules that are ambiguous go into `RuleSet` (with a default and a comment), never as hidden constants.
6. The UI contains no game rules: it renders `legalActions`.

## Detailed sections (read the one you need)

| File | Contents |
|---|---|
| [`docs/agents/rules-implemented.md`](docs/agents/rules-implemented.md) | Rules as implemented (`RuleSet` defaults, scoring, clocks, game settings), announcing declarations, public events |
| [`docs/agents/bot.md`](docs/agents/bot.md) | Built-in bots: ExpertBot (counting, inference, sampling, bidding, match awareness), arena results, bot settings |
| [`docs/agents/server-features.md`](docs/agents/server-features.md) | Match review, live bot notes, hints of the strong bot, stored matches (SQL Server), accounts / dashboards / settings popup, desktop agent and live mirror (menu «Прямой эфир») |
| [`docs/agents/tournament.md`](docs/agents/tournament.md) | Tuning tournament of bot settings per game mode: method, rounds, results |
| [`docs/agents/rating.md`](docs/agents/rating.md) | Rating an opponent by decisions, not results: method, control on bots, the first 13 games, plan |
| [`docs/agents/open-tasks.md`](docs/agents/open-tasks.md) | Open questions, open tasks, settled decisions |

## Conventions

- Code, identifiers, comments, commit messages: **English**. UI text: **Russian** (server error messages shown to the
  user are Russian too; engine exception messages are English).
- C#: nullable enabled, records for state, minimal APIs grouped in `Endpoints/`, camelCase JSON, enums as strings.
- TypeScript strict, `verbatimModuleSyntax` (use `import type`), no enums (`erasableSyntaxOnly`).
- Don't add heavy dependencies without need.
- Git: work on branch `claude-agent`; `main` holds the initial commit. Commit only when asked.
- Desktop agent (`tools/Belote.Agent`): after every change raise `<Version>` and run `scripts/publish-agent.ps1` (owner's rule), so the site and running agents get the new build.
