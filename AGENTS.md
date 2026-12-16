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
    DoubleDummySolver.cs         exact minimax over all move sequences of the rest of a hand (both hands known)
    InfoSetSearch.cs             endgame search over all consistent opponent hands (ExpertBot `InfoSetTricks`, off)
    CardMap.cs                   the bots' validation layer: all 24 cards placed (mine / played / opponent / stock / unknown)
    Explanation.cs               BotDecision / Explanation: why a bot chose an action (structured, UI turns it into Russian)
    MatchReplay.cs               journal (seed + actions + explanations) -> MatchReview: every hand / step with both hands
    BidFeatures.cs               numbers describing a bidding option (features of a learned evaluator, bidder's knowledge only)
    MatchOdds.cs                 chance to win the match from a score (DP over a measured hand-outcome distribution)
  Belote.Server/                 ASP.NET Core minimal API, serves the built web client from wwwroot
    Games/GameSession.cs         one server-authoritative match: seats, tokens, lock, clock, revision, long-poll wait
    Games/GameManager.cs         in-memory sessions, bot driver, GameClockService (1 s tick)
    Endpoints/GameEndpoints.cs   /api/* HTTP + WebSocket (same for browsers and agents)
  Belote.Web/                    Vite + React 19 + TypeScript (no rules in the client)
    src/api.ts                   types mirroring the server JSON, API calls, seat tickets in localStorage
    src/cards.ts                 Russian labels for cards / actions / combinations / speech bubbles (eventText)
    src/PlayingCard.tsx          card face / back, pure CSS
    src/App.tsx                  lobby: table of open games (player, code, target, combinations, timer) + one settings
                                 panel (name, target, combinations, clock, bot) for both "create game" and "play vs bot"
    src/GameView.tsx             table over the seat WebSocket (bubbles, held trick, clocks)
    src/ReviewView.tsx           "Разбор партии": after the match, step by step with both hands and the bots' reasons
    src/index.css                felt table design + all animations (deal-in, fly-from-*, collect-*, bubble-*, flip-in)
  Belote.Learn/                  self-play data for a learned bidding evaluator (`gen`; run on GitHub: Actions → Bidding data)
tests/
  Belote.Engine.Tests/           xUnit: cards, bidding, play, combinations, showing, scoring, clocks, solver / infoset
                                 search / play inference, match odds, whole bot matches
tools/
  Belote.Arena/                  console: duplicate games between two bots (seats swapped per seed), stats, CSV
.github/workflows/arena.yml      the arena on GitHub's servers (manual run, resumable)
scripts/random-agent.mjs         example external agent: plays a full match over HTTP
docs/                            rules-ru.md, architecture.md, agent-protocol.md
```

## Run

Prerequisites: .NET 10 SDK, Node 22+. A database is optional: live games are in memory; with `ConnectionStrings:Belote` (SQL Server, set in `appsettings.Development.json` for the dev machine: database `BeloteWeb`, Windows login) finished matches are also stored (see "Stored matches").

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
(one hand per game, default; result in units per hand) and `match` (whole matches; win share and Elo). `--seed`,
`--threads`, `--target`, `--csv`, `--save PATH` (progress file, `*.arena.jsonl`: each finished pair is flushed at once;
the same command again goes on where a crash / power cut stopped it, a larger `--pairs` extends a finished run; another
run in the same file is refused). Long runs: always use `--save` and few `--threads` on the dev machine (it overheats
under long full load); big runs belong on GitHub: **Actions → Arena → Run workflow** (`.github/workflows/arena.yml`; inputs:
bots, mode, pairs, seed, shards: the seeds are split over `shards` parallel jobs, default 4, up to 20, and a final job
merges them; `Belote.Arena --merge a.arena.jsonl b.arena.jsonl` gives the same report as one run; report on the run
page, CSV + progress files as an artifact). Each shard's progress file is kept in the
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

## Built-in bots (`Bots.Create`: expert | greedy | random; the server default is expert)

`ExpertBot` decides from its `PlayerView` only — no hidden information — exactly like an external agent:
1. Counting: unseen cards = 24 − own hand − played cards − the out-of-play offered card; they are in the opponent's hand
   or the stock (sizes known).
2. Hard inference from `view.tricks` / `view.events`: did not follow suit → void; did not trump → no trumps; did not
   overtrump → no trump above the led one; took the offered card (`take` event carries it) → holds it; declared a
   combination (its id gives the exact cards) → holds them; Belote → holds the other of K/Q; played K or Q of trump
   WITHOUT Belote while the other was still out → does not hold the other (`NotHeldByBelote`, `BeloteInference`, arena
   `belinf=0|1`, default on; fact `not-holds` in the review). **Arena (GitHub, hands, `play=100,bid=40`, 3000 pairs, seed 30001) vs `belinf=0`: +0.12 ± 0.17 (z = +1.4), no measurable effect** (bots always announce,
   so the inference is exact between bots; the gain is expected against people).
3. Soft inference (sample weights): bidding words (pass / take / choose) vs. the trump strength of the imagined hand.
   Declarations, almost hard (`DeclarationTrust` 0.04 per difference, up to 24 redraws per sample): once the opponent's
   declare window is over, its starting 9 cards (hand + played) must give exactly the combinations it declared.
   No declaration + 10 and J of a suit played → it did not hold 9 or Q of that suit with them; a declared tierce
   10-J-Q → no 9 / K of that suit (it would be a fifty); the same for every run and four of a kind.
   Silence (`DeclarationInference`, `NotHeldBySilence`, arena `declinf=0|1`, default on, reasons `no-run` / `no-fourth`): once the opponent's declaring window is over,
   three known cards of a rank and no four declared → it lacks the fourth; two known cards of a suit within three ranks (J + 10; K + Q of an announced
   Belote) and no run declared → it lacks the third. Only where it would have declared: it was the elder (declares blind), or every combination I declared
   is lower than the one in question (the dealer saw my kind and may stay quiet when outranked); declared cards are left alone; a whole undeclared
   combination in its known cards cancels all of it. Exact against bots (test `SilenceInferenceTests`); **arena (3000 pairs) vs `declinf=0`: +0.12 ± 0.17 (z = +1.3), no measurable effect** (bots always declare).
   The soft sample weight `DeclarationTrust` still penalises every missing declaration, also an outranked one (to refine).
   Kind-only declarations (`KindInference`, `KindAssignments`, arena `kindinf=0|1`, default on, reason `declared-kind`): the elder announces only
   "Терц" / "Каре" (`CombinationInfo.Hidden`). From my own 9 cards the bot lists every card set those kinds can stand for (no card of mine or played by me,
   nothing the map excludes, a lone tierce / fifty is exactly that long); the cards common to all sets are certainly the opponent's (one possible
   combination = its cards are known before the first lead), and imagined deals start from one of the sets (`SampleOpponent`). Nothing fits → ignored.
   Exact against bots (`KindInferenceTests`); arena (3000 pairs) vs `kindinf=0`: +0.12 ± 0.17 (z = +1.4), no measurable effect between bots.
   Card map (`CardMap`, the validation layer before every move): from 1.–2. every one of the 24 cards gets a place —
   mine, played, out of play (the offered card nobody took), certainly the opponent's, certainly in the stock, unknown —
   closed by counting (the opponent's certain cards fill its hand → the rest is in the stock; just enough possible cards →
   all are its). Deals are drawn from the map and each one is checked against it (`Consistent`); impossible evidence
   (e.g. a person who did not announce Belote) is dropped (`Contradiction`, all unseen cards unknown). The review shows
   the map before each bot move with, for every unknown card, the weighted share of deals in which the opponent held it.
4. Sampling: `playSamples` (400) deals consistent with 2. (the card map), weighted by 3.; in each the rest of the hand is solved exactly
   by `DoubleDummySolver` (all move sequences, memoized minimax; ~1 ms for a full 9+9 hand) and turned into the real hand
   score with `BeloteGame.ComputeScore` (contractor threshold, combinations, Belote, tens). Best average wins.
   The solver optimizes (card points, then tricks) — `SolveOutcome` = `points * 16 + tricks`. The hand score only grows
   with that order (threshold, rounding, capot incl. a 0-point 9-on-9 trick that saves one), so per deal this equals
   minimax on the real score (`SolverObjectiveTests`). Any score that is monotone in it (e.g. match win chance) can be
   plugged into `Utility` without changing the solver.
5. Bidding: every option (take / choose suit or "бой", with / without the card) is played out over `bidSamples` (120)
   sampled deals the same way; passing is valued by what follows it (`ModelPass`: the opponent takes / chooses with
   a sigmoid model of its trump strength, or I choose later in round 2), plus `BidMargin`. `ModelPass = false` = the
   old "pass is worth 0". Arena (hands, 1000 pairs): **+0.58 ± 0.36** units per hand over the old model (takes 57 % of
   contracts vs 43 %, makes them as often). Accepted.
6. Match awareness (`MatchAware`, default on): a hand result is worth the chance to win the match after it
   (`MatchOdds.WinChance(myScore, oppScore, iDealNext, target)`, exact DP over all scores below the target with a hand
   outcome distribution measured between expert bots), times `MatchOdds.UnitsPerChance` (~84 for 51) so margins keep
   their unit scale. Used in play (`Utility`) and bidding (`ContractValue`). Arena: `expert:match=0` = old behaviour.
   Arena (GitHub, match mode, `play=100,bid=40`, 2 × 400 pairs, seeds 1 and 10001): match wins 52.3 % ± 2.1 and
   51.6 % ± 2.0, together **≈ 52.0 % ± 1.5** (Elo ≈ +14), units per hand unchanged (−0.08 ± 0.18) — it trades a
   little hand score for match wins near the target. Accepted.
   Target 101 (GitHub, `play=100,bid=40`, all combinations, 1000 pairs = 2000 matches): `match=1` vs `match=0` wins
   **51.4 % ± 1.4** (Elo +9), units per hand −0.03 ± 0.11 — as at 51, it does not hurt and gains a little; the
   `MatchOdds` table for 101 works. No change needed.
   Target 101 without four of a kind and without "100" (1000 pairs): `match=1` vs `match=0` wins **50.6 % ± 1.4** (Elo +4),
   units per hand −0.08 ± 0.09 — no gain here (likely because the `MatchOdds` outcome distribution was measured with all
   combinations; re-measure it for this mode if match awareness is to help). Matches are longer (9.5 hands vs 8.5).
7. Points when the match is decided (`PointsWhenDecided`, default on): the hand-points weight next to the match chance is
   0.01 while the match is open and rises to 1 as the win chance (from the scores before the hand) nears 0 or 1
   (`PointsWeight`), so a lost / won match is played for as many points as possible. It cannot lower the win chance.
   Tie margin (`TieMargin`, default 0 = off; try e.g. 0.02): plays whose average is within it of the best are
   equal (the estimate is noisy); the cheapest card (no trump, fewest points, weakest) is played, so a trump is not spent
   for nothing. **Arena (GitHub, match mode, 400 pairs, `tie=0.02` vs `tie=0`): −0.12 ± 0.22 units per hand, match wins 49.0 % ± 1.6 (Elo −7) — no gain, so it is off** (keys `decided=0|1`, `tie=X`).
   Bidding already values the opponent's combinations: every sampled deal gives both hands, `Combinations.Best` counts
   them; the review shows the expected combination points of both sides per option (`MyCombos` / `OppCombos`).
8. Trump control (`TrumpControl`): when my trumps + played trumps = 6 (the opponent and the stock have none), my last
   trump is kept for the last trick unless playing it now is worth more than `KeepLastTrumpMargin` (1.0 unit) over the
   best other card, and with 2+ trumps a trump is not spent when another card is within `SpareTrumpMargin` (0.3)
   (arena `keeptrump=X`, `sparetrump=X`, 0 = off). The sampled search undervalues it (strategy fusion: in each imagined
   deal it knows which plain card wins the last trick). Rare: ~4 changed moves in 8 bot matches. Arena (GitHub, hands,
   `play=100,bid=40`, 10000 pairs) vs `keeptrump=0,sparetrump=0`: **+0.06 ± 0.09** (z = +1.3) — leaning positive, not
   significant; kept on (asked for by the owner, no harm). The review explains it (`Explanation.TrumpRule`).
9. Safe trump leads (`SafeTrumpMargin`, 1.0, arena `safetrump=X`): while the jack of trump may be with the opponent
   (card map: its or unknown), the 9 / ace of trump is not led when another trump could be, unless the risky lead is
   worth more than the margin over the best safe card (a critical position). Drawing trumps (`DrawTrumpMargin`, 0.5,
   arena `drawtrump=X`): in my own contract, while the opponent may hold trumps, I lead a safe trump when it costs at
   most the margin. In 8 bot matches: draw changed 15 moves, safe 1 (the search rarely leads them anyway). Arena
   (GitHub, hands, `play=100,bid=40`, 10000 pairs) vs `safetrump=0,drawtrump=0`: **+0.01 ± 0.09** — no effect between
   bots; kept on (asked for by the owner, no harm; the gain is expected against people). Review: `TrumpRule` "safe" / "draw".
Declares the most valuable non-overlapping set (`Bots.BestDeclareAction`); shows only when its combination can win;
always announces Belote. Concedes (`Bots.SafeConcedeAction`, expert and greedy) only when that changes no score: it took
the trump, the hand is lost for certain (`Bots.ContractCertainlyLost`: even all cards left in play could not beat the
opponent), it has a trick (no capot given away) and cannot announce Belote any more. Inference over overlapping combinations takes the closest of all ways to declare
(`Combinations.Choices`).
Strength (tests): with full settings it beat GreedyBot 26 of 30 matches at ~0.1 s per move. Arena baseline (500 pairs,
hands mode, 16 threads): expert − greedy **+4.2 ± 0.6** units per hand; expert − `expert:play=50,bid=20` **+0.5 ± 0.5**
(more samples alone gain little — the next gains must come from the method). `ExpertBotTests` checks the
Strength against GreedyBot in whole matches (GitHub, default `expert`, 300 pairs = 600 matches each): to 51 with all
combinations **73.3 % ± 3.0** (Elo +176), to 51 without four of a kind **78.5 % ± 2.9** (+225), to 101 without four of a kind
**86.3 % ± 2.5** (+320; greedy won no pair). To 101 without four of a kind and without "100": **88.3 % ± 2.4** (+352, +4.60 ± 0.25 units per hand; within noise of the previous, greedy won no pair). A longer match and fewer lucky combinations favour the stronger player more.
Not measured: against people, "no combinations", to 101 with all combinations. solver against plain minimax over the engine's `LegalCards`. The server runs each bot once per position (`Seat.TryScheduleBot`)
and the bot locks itself (the solver is not thread-safe).

Ideas for later: information-set search instead of independent deals (the "strategy fusion" weakness of sampling), an
opponent model learned from human games, soft inference from the opponent's card play tuned on human games (see open task 1).

## Bot settings (Settings popup → «Бот»)

`ExpertOptions` (Engine, one record with every `ExpertBot` tunable, defaults = the arena-accepted ones; `Clamped()` bounds a
client's values, `ToBot(seed)` builds the bot) is stored in the user's `UserGameSettings.Expert` (null = defaults) and used by
`POST /api/games` for a built-in `expert` opponent of a signed-in user; `GET /api/bots/expert/defaults` returns the defaults.
The tab (`BotSettings.tsx`) lists what the bot always looks at (disabled checkboxes) and every switchable option: a checkbox per
boolean, a checkbox + threshold per margin (off = 0). **A new `ExpertBot` option must be added to `ExpertOptions` (+ `Clamped`,
`ToBot`), to `api.ts` and to `BotSettings.tsx`**, besides the arena key in `BotSpec`.

## Match review (after the match)

`GameSession` keeps a journal of every applied action (`JournalStep`: seat, action id, the bot's `Explanation`, time).
`GET /api/games/{id}/review` (seat token, only when the match is `Finished`, else 409) replays seed + journal through
the engine (`MatchReplay.Build`) and returns every hand and step with BOTH hands (hidden cards leave the server only
after the end) plus `view.explanation` for bot moves. `IBot.Decide(view)` returns the action with an `Explanation`
(`ChooseAction` stays for the arena and tests; ExpertBot builds the explanation only through `Decide`): kind (forced /
declare / show / concede / bid / play), options with their average values, samples, facts about the opponent's hand
(public information only: void suits, no trumps, cards it certainly holds). Texts are Russian, in `cards.ts`
(`explanationText`, `factText`). Finished sessions stay in memory 6 h; with a database they are kept for good.

## Live bot notes (game page side panel)

While the admin plays a bot, the side panel has two sections, «Бот знает про ваши карты» and «Бот знает про колоду»: every
card the bot's `CardMap` placed for certain (opponent / stock) with the reason (`ExplainCard.Why`: `took-upcard`, `declared`,
`belote`, `void:S`, `no-trumps`, `no-higher-trump`, `not-belote`, `count-opp`, `count-stock`; Russian text in
`cards.ts` `noteReasonText`). `GameSession.RecordNotes` collects them from the bot's explanation at each move (current
hand, a card once per place) and `Observe` sends `botNotes` **only to the admin's `human` seat whose opponent is a bot** (never to
other users, agents or in human-vs-human). Note: "in the stock" tells the person that the card is not in the bot's hand — a deliberate
exception to rule 3 asked for by the owner. Notes are refreshed after every change of the match (`RefreshNotes` runs `ExpertBot.LiveCardMap`), so they appear as soon as the bot could know it (not during bidding: the map is built for play). A fully visible declared run also rules out the card above it and, if shorter than the longest counted run, below it (`RunInference`, arena `runinf=0|1`, reason `run-end`). Arena (GitHub, hands, `play=100,bid=40`, 10000 pairs) vs `runinf=0`: **+0.04 ± 0.09** (z = +0.8) — no measurable effect (the sampler already weighted such deals down hard, and runs are shown rarely); kept on because the inference is exact and the live notes show it.

## Stored matches (SQL Server, optional)

`IGameStore` (`NullGameStore` without a connection string, `SqlServerGameStore` with one; tables `Games` and `Steps` are
created on first use). `GameManager` saves a match once when it finishes: code, seed, rules (JSON), seat names / kinds,
winner, scores, end reason, and every action with the bot's explanation (JSON). Seed + rules + actions replay the match
exactly. Read side: `GET /api/history?limit=` (newest first: names, scores) and `GET /api/history/{key}` (the same
`{review, seats}` as the live review, replayed from the database; a match ended by timeout / resignation is closed with
`BeloteGame.Forfeit`). No token is needed: a stored match is over, so its hidden cards may be shown. Unfinished games are
still lost on a restart. A database failure is logged and never stops a game. The stored human games are the data for an
opponent model (open task 3): `GET /api/history/decisions?kind=human&games=50&forced=false` replays the stored matches
(`MatchReplay.Decisions`) and returns every decision of the seats of that kind as a training example — the seat's own
`view` (hand, bidding state, events, tricks, `legalActions`; no hidden cards of the opponent), the `chosen` action id, and
`forced` (only one legal action; left out unless `forced=true`). `kind` is `human`, `agent` or `bot`. First data: 4 games of
one player against the expert = 192 free decisions (154 plays, 16 bidding, 13 declarations, 9 shows).

## Accounts, dashboards, settings (web shell)

- **Login.** The web client starts at a login page; the left menu (Дашборд / Игры / История / Настройки) follows. At the
  bottom the user's name opens a menu: «Пользователи» (admin only) and «Выйти» (everybody). Phones get a drawer menu.
- **Admin** is not stored: name and password come from configuration `Admin:Username` / `Admin:Password`
  (`appsettings.json`, better `appsettings.Local.json` which is git-ignored, or env `Admin__Password`). Empty password =
  admin login disabled. The admin adds / stops / deletes users and sets their passwords (`/api/admin/users`).
- **Users** live in `data/users.json` (PBKDF2 hashes; `Data:Dir` changes the folder, git-ignored), sessions are cookies
  (`belote_session`, in memory: a restart signs everybody out). A stopped / deleted user is signed out at once.
  Browser games need a login (`POST /api/games`, `/join` with kind `human`); **agents (`kind: "agent"`) stay open** — the
  seat token is still the only credential in a game. `/api/history*` needs a login (`decisions`: admin).
- **Dashboards** (`GET /api/me/dashboard`): from `data/games.jsonl` (`StatsStore`, one line per finished match with the
  account ids of the seats, bot names, rules summary), so they work without SQL Server. By bot, by score target / combination
  mode, against people, last 14 days, streaks, recent games. The admin may open another user's (`?userId=`).
- **Settings popup:** per-user defaults of a new game (stored in the user record; the lobby form starts from them and can
  be changed for one game). Admin tabs: **Туннель** (Cloudflare quick tunnel through `cloudflared`, `TunnelService`, for N
  minutes or until stopped; `Tunnel:Executable` if it is not in Program Files / PATH; the address is given out only after a
  request through it reached the server — name resolved over DNS-over-HTTPS (1.1.1.1) so Windows caches no early
  "no such name", up to 60 s — else an error: Cloudflare sometimes prints an address it never serves, error 1016) and **Telegram** (`TelegramService`:
  bot token, chat, "result after every match" switch, keyword). Settings in `data/integrations.json`. A message to the bot
  with exactly the keyword opens the tunnel and answers with the link; the first such message binds the chat when none is set,
  later ones from other chats are ignored. The match result goes to the bound chat when `GameManager.GameFinished` fires.

## Announcing declarations (as in the real game)

The first to declare (the elder, who leads trick 1) says **only the kind**: "Терц", "Пятьдесят", "Сто", "Каре". The other
player sees no suit and no high card (`CombinationInfo.hidden = true`, id = just the kind, no suit / high card). The
dealer, if it holds the **same kind**, answers in full: "Пятьдесят до Т" (+ "с козырем" when the run is in the trump
suit); `EventView.full = true` marks such an announcement and the elder sees that combination in full. Everything is
revealed after "show" and once the declarations are settled (`EventView.Visible`). Bots work from the same view: the
sampler compares the announced kinds (`DeclarationMismatch` by kind when hidden) and takes the opponent's combinations from
the imagined hand (`CombosNow`). Public event `declare` and `view.declarations` follow this masking, so external agents
see the same as people (documented ids of own `declare:` actions do not change).

## Public events

`view.events` = what was said at the table in this hand, in order: `take` (with the card), `pass`, `choose` (suit /
`NT`, with the card if taken), `declare` (the opponent sees kind / suit / high card, cards only after `show`), `show`,
`belote`, `rebelote` (`concede` ends the hand at once, so it is seen in the history row's `concededBy`). The UI turns the latest event of each player into a speech bubble; bots use them for inference.
`view.tricks` = all completed tricks of the hand.

## Rules as implemented (defaults in `RuleSet`)

The user's answers to the first open questions are in `docs/rules-ru.md` (bottom).

- Deck 24 cards (9..A). First dealer from the seed; the dealer alternates every hand.
- Deal 6 + 6 (elder first), then one face-up card is offered. The elder (dealer's opponent) acts first and leads trick 1.
- Round 1: elder `take` / `pass`, then dealer `take` / `pass`. Taker gets the card + 2, the other 3 (9 cards each,
  6 stay in the stock and are not played). Offered jack: if the elder passes the dealer must take.
- Round 2 (both passed): elder names one of the 3 other suits **or "бой" (no trump)**, with or without the offered card
  (`choose:H`, `choose:NT+take`), or `pass`; then the dealer must choose. Without the offered card: 3 + 3, the card is out.
- Card values with a trump suit: trump J20 9 14 A11 10 10 K4 Q3; plain A11 10 10 K4 Q3 J2 9 0.
  **"Бой"**: no trump suit, all suits plain, **ace 19** (deck still 152), no Belote. Last trick +10 (total 162).
- Follow suit; trump led → must beat if possible; no suit → must trump (beat if possible); else any card. In "бой": follow
  suit, else any card.
- Four of a kind: trump-suit game J200 9 140 A110 10/K/Q 100; "бой" A190 10/K/Q/J 100 9 0. Runs: tierce 20, "50", "100".
- A card counts in one declared combination only (`Combinations.Available`): after four kings are declared the tierce
  J-Q-K is no longer offered (10-J-Q may be, from a longer run); the player chooses by declaring first. Bots pick the most
  valuable complete set (`Combinations.Best`; four kings + tierce 120 > hundred 100).
- Declarations only during trick 1 before playing your card (`declare:<id>`, the opponent sees only the kind). Showing
  (`show`, `BeloteGame.ShowTrick`): the only declarer, or the **senior** of two (stronger best combination: four > runs;
  longer; higher card; trump run; full tie → the elder), may show in trick 2 before its card. If the senior shows, the
  junior may not show at all. If the senior plays its trick-2 card without showing, the junior may show — right away if it
  answers the senior in trick 2, else in trick 3 before its card. Not shown = does not count. Once nobody may show any
  more (after trick 2, or trick 3 in that case) the shown combinations are compared and the winner scores **all** its
  declared combinations, the other none. Bots always show when offered (it is offered only when it counts).
- **Сброс карт** (`concede`, `RuleSet.ConcedeAllowed`, on): once the declarations are settled (nobody may show any more),
  the player on move may give up the rest of the hand. Its tricks stay its own; all cards still in play (both hands and
  the trick on the table) plus the last-trick bonus go to the opponent, then the hand is scored as usual (capot included;
  unannounced Belote is lost, the opponent holding K+Q of trump gets it). `HandResult.ConcededBy` marks it.
- Belote (K+Q of trump): announced with the first of the two cards (`play:KH+belote`), +20, counts in the comparison and
  stays with the announcer — except that a contractor who loses the hand loses its Belote to the opponent (`ContractorLosesBelote`, default on, changed 2026-12-16).
- **Scores in tens** (`ScoreUnit = 10`, target 51; 101 is a setting). Comparison in full points: contractor's cards +
  combinations + Belote > the opponent's →
  contractor gets `16 − opponent's card tens + own combinations`, the opponent keeps own card tens + combinations;
  otherwise (tie included) the contractor gets **0** and the opponent gets **16 + the counted combinations** (also the
  contractor's, if those were the ones that counted). Belote stays with its announcer (2 in tens), but a losing contractor's Belote goes to the opponent with the combinations. Tens round up only from 6: 64 / 65 → 6, 66 → 7.
  Capot (the other side took no tricks): the winner gets **21 instead of 16** (+ combinations, Belote stays);
  `CapotAddsToTotal = true` gives 16 + 21. Sequence tie (equal length and high card, no trump run decides — always in
  "бой") → the one declared earlier, i.e. by the player on move (the elder, who leads the first trick).
- Match: first to 51 after a hand (or 101 — a game setting); equal scores over the target → another hand.
- Clocks: 30 s per move (20–60 allowed), then a 240 s reserve per match; reserve gone → loss. No contact for 240 s → loss.
- **Game settings** (lobby form → partial `RuleSet` in `POST /api/games`, checked by `GameEndpoints.CheckSettings`,
  remembered in localStorage): `TargetScore` 51 / 101; combinations: all / without four of a kind
  (`FourOfAKindEnabled = false`) / without "100" and four of a kind (`HundredEnabled = false` too: a run counts at most
  four cards, the top four are a "50"; no hundred is found, declared, compared or scored) / none (`CombinationsEnabled = false`, Belote still counts); move seconds 20–60 and
  reserve 0–900 s (defaults 30 / 240). Combinations are switched off inside `Combinations.Find`, so legal actions,
  scoring, bots and their inference all follow. Bots read the target from the rules (`MatchOdds` per target); the
  measured hand-outcome distribution in `MatchOdds` is from games with all combinations (close enough for the others).

## Open questions

None at the moment (all answered on 2026-12-13, see `docs/rules-ru.md`). Keep the answered ones configurable:
capot = 21 + combinations (`CapotBonus = 21`, `CapotAddsToTotal = false`); tens round up only from 6 (65 → 6, 66 → 7,
`RuleSet.ToUnits`), the contractor gets 16 − that, so a hand always totals 16 (+ combinations / Belote). `MatchOdds`
was re-measured with this rounding (GitHub arena, 4000 hands, 2026-12-13).

## Open tasks

1. Next bot improvements, in order (each accepted only on an arena gain): (a) soft inference from the opponent's card
   play — done as `PlayInference` (off; arena `infer=1`, `temp=X`): deals weighted by "throws its cheapest losing card".
   Arena vs. expert (hands, 3000 pairs): **−0.07 ± 0.17** — no gain, so it stays off. The expert itself does not throw the
   cheapest card (it discards by exact search), so the model does not fit it; retry against human games later (with a
   `temp` fitted to how people discard). People throw the cheapest card 69 of 73 times (95 %, the owner's games, can't win the
   trick with a choice of 2+ cards of the suit). Arena against such an opponent (`cheap=1` makes the expert do the same; hands, 3000 pairs):
   `infer=1,cheap=1` vs `cheap=1` **+0.04 ± 0.14**, `infer=1` vs `expert` **+0.05 ± 0.13**: still no gain, stays off.
   `hide=0.3` (play a card the opponent already knows I hold, from a declared combination, over a new one when the value
   is within 0.3) vs `expert`: **+0.05 ± 0.13**, no measurable effect (rare position), stays off (`HideMargin` 0); (b) + (c) done as `InfoSetTricks` (off; arena `infoset=N`, `worlds=N`): `InfoSetSearch` over ALL consistent opponent
   hands, one card of mine for the worlds I cannot tell apart (tests: equals the solver with one world, strictly below
   the clairvoyant value in ~10 % of moves). Arena vs. expert (hands, 2000 pairs): infoset=3 **−0.03 ± 0.21**,
   infoset=4 **−0.08 ± 0.21** — no gain, stays off. Likely reasons: the opponent is modelled as seeing my cards in each
   world (pessimistic: fewer capots tried, 40 vs 50), and the positions where fusion matters are rare and often lead to
   the same card. Next try, if any: an opponent that does not see my cards either (it also picks one card per its own
   information set); (d) ~~tune `BidMargin` / the opponent bidding thresholds~~ — done: arena keys `margin`, `take`, `choose`; each of
   margin 0 / 1, take 4.75 / 5.75, choose 4.5 / 5.5 against the defaults (0.5, 5.25, 5.0), hands, 2000 pairs: all
   between −0.12 and −0.03 ± 0.21 — the defaults sit on a flat optimum, kept;
   (e) declaring / showing by expected value: first step done as `SmartDeclare` (off; arena `smartdecl=1`): the dealer does
   not declare when the elder's final declarations outrank everything it could declare (it would score nothing and only
   show its cards). Showing is already offered only when it counts. `expert:smartdecl=1` vs `expert` (GitHub, hands, 3000 pairs): **+0.11 ± 0.17** (z = +1.2), no measurable effect; stays off. Next, if it pays: the elder (declares blind) by the chance that the dealer outranks it.

(f) learned bidding evaluator (`tools/Belote.Learn`, `BidFeatures`): 61 504 labelled options (self-play, 4000 deals) and a
   linear model on 23 features: test R² 0.21, well calibrated; products of trump cards add only +0.003. Against the bot's own
   sampled value on the same 6044 options of 400 unseen deals: real-result correlation **bot 0.459, model 0.451, average
   0.462**; the option each would pick in round 2 really scored +2.24 / +2.16 / +2.25 (random −5.53, best in hindsight
   +9.44). So the sampled evaluator is NOT biased enough to lose to a model trained on real play: replacing it gains no
   strength (only speed); what is left to the hindsight is hidden information. Not worth plugging into `Bid` for strength.

Settled (no longer open): Belote stays with its announcer, but a losing contractor's Belote goes to the opponent (owner, 2026-12-16; the old answer was "stays", flag `ContractorLosesBelote = false`); "бой" only in the second round;
a sequence tie goes to the one declared earlier (the player on move); Belote only with the first of K+Q; Belote and a
run with the same K / Q both count; both over the target → the higher score wins, exactly 51 is enough; the dealer
forced to choose may name "бой"; concede only on your own move, by either player, the conceder's unannounced Belote
is lost (the opponent's K+Q gets it), a conceder without tricks gives a capot; "Сдаться" loses the whole match.

## Conventions

- Code, identifiers, comments, commit messages: **English**. UI text: **Russian** (server error messages shown to the
  user are Russian too; engine exception messages are English).
- C#: nullable enabled, records for state, minimal APIs grouped in `Endpoints/`, camelCase JSON, enums as strings.
- TypeScript strict, `verbatimModuleSyntax` (use `import type`), no enums (`erasableSyntaxOnly`).
- Don't add heavy dependencies without need.
- Git: work on branch `claude-agent`; `main` holds the initial commit. Commit only when asked.
