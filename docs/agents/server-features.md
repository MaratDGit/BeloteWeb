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

