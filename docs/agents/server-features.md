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
  be changed for one game). Admin tab **Бот**: versions of the built-in bot's settings (`BotVersionStore`,
  `data/bot-versions.json`, `/api/admin/bot-versions`): each version has a name, a description, a creation date and a full
  `ExpertOptions`; exactly one is active and every new game against a built-in bot (all users; `expert`, and the expert inside
  `human`) uses its settings (`UserGameSettings.Expert` is no longer used for the bot). Switch, edit, "save as new", delete
  (with a confirmation; the active version cannot be deleted). First start creates «Версия 1» (the admin's saved bot
  settings until then, active) and «Версия 2 (K022)» (the knockout champion on the engine defaults). Admin tabs: **Туннель** (Cloudflare quick tunnel through `cloudflared`, `TunnelService`, for N
  minutes or until stopped; `Tunnel:Executable` if it is not in Program Files / PATH; the address is given out once cloudflared reports "Registered tunnel connection" (up to 15 s), without further checks, as in Partnerly:
  if Cloudflare publishes no DNS record for it (error 1016) the link does not open, try again later) and **Telegram** (`TelegramService`:
  bot token, chat, "result after every match" switch, keyword). Settings in `data/integrations.json`. A message to the bot
  with exactly the keyword opens the tunnel and answers with the link; the first such message binds the chat when none is set,
  later ones from other chats are ignored. The match result goes to the bound chat when `GameManager.GameFinished` fires.


**Desktop agent** (`tools/Belote.Agent`, WinForms tray program, `net10.0-windows`; its job is to recognise the whole process of a Belote
game on card sites, for now only Totogaming). Menu of the tray icon (right click): «Открыть Chrome» (Chrome with the agent's OWN
profile `%APPDATA%\BeloteAgent\chrome-profile` and the local debugging port 9222; a freshly started Chrome opens in split view: our site on the left, a new tab on the right where the person goes to the card site himself. Split view can only be made by an extension (`chrome.tabs.create({ splitWithTabId })`, Chrome 155+), so the agent writes a tiny helper extension to `%APPDATA%\BeloteAgent\chrome-helper`, loads it over the debugging port (`Extensions.loadUnpacked`, needs `--enable-unsafe-extension-debugging`) and calls it; on any failure Chrome stays an ordinary window. The split view button is pinned to the toolbar once: `browser.pin_split_tab_button` in the profile), «Версия X», «Обновить»,
«Выход», plus a status line «Сайт: …». Every 2 s the agent reads `http://127.0.0.1:9222/json` (tabs and frames of ITS Chrome) and `SiteDetect` (pure, tested, only hosts are looked at) recognises a known site: Totogaming = host `*.totogaming.am`; the Blot game = a frame of `*.skillgames-p2p.bet` with `gameKindId=15`. A change shows a balloon, the status line, the tooltip and a line in `%APPDATA%\BeloteAgent\agent.log`. New sites: add to `SiteDetect.Sites`. Single instance (mutex). **Not done yet: the game recognition itself** (next step: attach to that Chrome over the debugging
Moves, bids and tricks are not turned into structure yet: the live mirror below records the raw table.
- Distribution: settings popup → tab «Агент» (everybody) shows the published version and `GET /api/me/agent/download`, a zip with
  `BeloteAgent.exe` + `agent.json` (`server` = the address the person used, `token` = a NEW key for this download; `AgentStore`
  keeps only hashes, `data/agent-tokens.json`, at most 10 per user). One program per computer; the agent copies `agent.json` to
  `%APPDATA%\BeloteAgent` and then lives from there.
- Publishing: raise `<Version>` in `Belote.Agent.csproj`, run `scripts/publish-agent.ps1` (self-contained single exe ≈ 50 MB, no .NET
  needed on the person's computer) → `src/Belote.Server/data/agent/BeloteAgent.exe` + `version.txt`. The exe is not code-signed
  (Windows SmartScreen asks once).
- Self-update: at start and every 6 h (and «Обновить») the agent calls `GET /api/agent/latest`; a higher version is downloaded
  (`/api/agent/exe`, SHA-256 checked) to `BeloteAgent.exe.new`, a `cmd` script waits for the exit, moves it over the exe and starts it
  again. Tested end to end (0.1.0 → 0.1.1 replaced itself and restarted).
- Calls with `Authorization: Bearer <key>`: `GET /api/agent/latest`, `GET /api/agent/exe`, `POST /api/agent/ping {machine, version}`
  (the tab shows the computers that pinged since the server started), and the live-mirror calls below (`/api/agent/live`, `/live/sprites`, `/live/end`).

**Live mirror (menu «Прямой эфир», agent 0.3.0+).** The agent (`LiveReader`, every 0.5 s while a Blot game frame is open) finds the
games-provider targets in ITS Chrome (`/json`, one WebSocket per target, `CdpClient` = `Runtime.evaluate`, `Page.getFrameTree`, `Page.createIsolatedWorld`;
nothing is clicked). **The table is NOT a target of its own**: `blot.skillgames-p2p.bet/game/game/?gameId=…` is an iframe inside the hall
frame (`sg-game-hallv1-client…/game-hall/game/15`), same process, so it is read through an isolated world of that frame (seen on a live table
2026-12-17). The script runs in each such frame and the one with `.card-wrapper` elements wins. Real table DOM: `.card-wrapper` (class `flipped` and no
`<svg>` = face-down: the page draws no face for hidden cards), zones by ancestors `beat-card` (taken trick), `board_first_card` / `board_cards`
(table), `cardsContainer.cards-count-N` (+ `.player` = bottom hand), scores `.scoreBar_player-score` / `.scoreBar_opponent-score`, `.clock__txt`,
`.timer_gameTime_text`, `.notification-text` (a call, e.g. Terz), `.guest-mode` (the person only watches: both hands face-down), the game id
(`gameId` in the frame url = the id in the history list). Fingerprint check: J of clubs is `b5e3a97a`. **Score (agent 0.3.2+)**: the snapshot has `score {bottom, top}` = `{n, name}` read from `.scoreBar_player-score` / `.scoreBar_opponent-score` and the label next to each (Armenian «Ես» = I, «Դուք» = you, or P1 / P2 for a guest); the page turns every change of it into a hand (points = the differences). In a history REPLAY the bar shows the final match score and never changes, so per-hand points exist only for tables watched live; the other way is to sum card points of the tricks of a recording. Snapshot: `cards` (fingerprint `fp`
= hash of the gradient-filled corner paths of the card's SVG, rect, `back` = face-down, 3 parent class names) and `texts` (visible text
nodes with rect and class), `sig` = hash with positions quantised to 8 px. A face-down card gets NO `fp` (the page may hide a real
face behind the back; it is never reported). Unchanged snapshots are re-sent every 4 s as a heartbeat. The site answers with the
`fp`s whose drawing it lacks; the agent then sends the card's `<svg>` once (`/api/agent/live/sprites`). Server (`LiveStore`):
latest snapshot per user, every changed one appended to the RECORDING of its game, `data/live/<gameId>.jsonl` (one line `{t, user, snapshot}` per frame, at most 30 000; `nogame-<date>-<user>` when the frame has no game id; raw material for recognising moves). `GET /api/live/recordings` (own; admin: all) and `GET /api/live/recordings` gives `complete` and `hands` per game (`LiveGame.Complete`: first hand seen from its deal, the match started at 0 : 0 or it is a history replay, last hand not cut; the list shows «полная» and a filter «Все / Полные», kept in localStorage); `DELETE /api/live/recordings/{game}` (the ✕ in the «Партии» list: the file is moved to `data/live/discarded/`, the entry of that game in `data/live-issues.json` («Нераспознанное») goes with it; not for a game still on the air; own recordings, admin any), `GET /api/live/recordings/{game}` (`{labels, frames}`) feed the «Записи партий» block of the page (list + frame-by-frame player),
drawings and names in `data/live-cards.json`. `GET /api/live` (own sessions; admin: all), `GET /api/live/{id}?since=rev`
(polled every 0.6 s), `GET /api/live/sprite/{fp}`, `PUT /api/live/labels {fp, code}` (admin: names a fingerprint, e.g. `JC`,
24 values in all, done once). The page draws the cards (as `<img>` of the sprite, isolated from the page's duplicate svg ids) and
texts where the other page had them; unnamed cards have a dashed outline. **Recognition (`src/Belote.Live`, pure, 2026-12-18):** `TableFrame.Parse` turns a snapshot into zones (bottom / top hand by
`cardsContainer[.player]`, `board_first_card` = lead, `board_second_card` = answer, `last-beat.player|opponent` = the last trick moved to its
winner, `trumpcard` = the offered card, shown only while bidding and sometimes during trick 1, `desk_cards` = the stock, there all hand) and
texts (the bubble `notification-text`: its side = above / below half the page height; `scoreBar_*`; in a history replay «N / M» = hand N).
`LiveRecognizer` cuts hands (a replay: the hand number, a rewind is skipped; live / guest: the offered card or the status bubble
«Ղոզի ընտրություն...» appearing with an empty board after cards were played), reads bids («Չեմ ուզում» pass, «Վերցնում եմ» take,
«Վերցնում եմ առանց տակի քարտի» take without the card) and other bubbles as calls (declarations «Թերզ» «50» «100» «Չորս թուղթ», «Բլոտ» /
«Ռե բլոտ», «Նետել քարտերը» thrown cards, «Հանձնվել» surrender, «Ժամանակը ավարտվեց» time over, «Կրկնապատկել» / «Ընդունել» double /
accept: the site has doubling, our rules do not), builds tricks from lead / answer / last-trick sets (a trick seen only in the last-trick
zone gets a guessed order, `OrderSure = false`; the previous hand's last trick drawn again at the next deal is ignored), takes the elder
from the hand that got smaller at the first lead, the trump from a round-1 take (the offered card's suit) or else from the tricks (the
only suit, or «бой», under which every trick went to the side the page moved it to; «Բլոտ» narrows it), and checks the hand with the
engine (`CardValues.TrickWinner`, `BeloteGame.LegalCards` for a side whose 9 cards are known: the person's own in a replay, the other's when
all 9 were played). Every mismatch is a `Problems` line (Russian, shown in red on the page). On the 25 recordings of 2026-12-17/18:
113 of 116 hands consistent (every replay hand; the 3 others: the bid bubble's side contradicts the first lead). Test:
`LiveRecognizerTests` (60 engine hands drawn as the site draws them, in both modes, must come back exactly; plus the local recordings when
`src/Belote.Server/data/live` exists, report to the file in `LIVE_REPORT`). `GET /api/live/recordings/{game}/hands` (`LiveStore.Recognize`,
`LiveHandsDto`) feeds «Распознанная игра» under the replay (click a hand = jump to it). **On the air too (2026-12-18):** the session knows the recording its latest snapshot went to (`LiveSession.Recording`, `recording` in `GET /api/live` and `/api/live/{id}`); the «Прямой эфир» tab shows «Игра сейчас» under the table, fetching `/recordings/{game}/hands` again when the rev changed (at most once a second) and following the newest hand: bids, trump, tricks so far and the person's cards still in hand (all 9 are known once bidding is over). `LiveStore.Recognize` keeps the result until the file grows or a card gets a name. The opponent's cards appear only as they are played (face-down cards carry no face). Test: `RecognisesHandInProgress` (a hand cut after every frame). **Layout:** the table is at most 760 px wide; «Показать / Скрыть распознавание» (remembered in localStorage `belote.live.recognition`) puts «Игра сейчас» in a column on its right (below it on narrow screens). **Journal of what was not recognised** (tab «Нераспознанное»): `LiveIssues.Find` (pure, `src/Belote.Live`) lists per recording every `Problems` line, every bubble text outside `LiveIssues.KnownTexts`, every face-up drawing without a name (`FrameCard.Unnamed`, once per fingerprint) and every finished hand whose trump was not found, each with its hand and moment. `LiveStore` files them in `data/live-issues.json` (one entry per recording, REPLACED at every recognition, so a case the recognizer learned disappears; a recording without issues has no entry) whenever a recording is recognised (the page on the air, a replay) and when the agent leaves the table (`/api/agent/live/end`). `GET /api/live/issues` (own; admin: all), `POST /api/live/issues/check` (admin: every recording again, after a recognizer change). The tab shows a summary (the same text / card over all games, most frequent first: what to support next) and every place by game; a click opens the recording at that moment. Test: `ListsWhatWasNotRecognised`. **Learned from the journal (2026-12-18, all 28 recordings: 135 hands consistent, nothing left in the journal):** `LiveIssues.Meaning` gives every known bubble in Russian (shown in «Объявления и реплики»): «Վերցնում եմ տակի քարտով» = take WITH the offered card (round 2, `BidKind.TakeWithCard`), «Ես խաղում եմ բաց» = plays open (claim), a lone rank «A» / «K Ղոզով» = the high card of a declared sequence while two are compared («in trump»), joined declarations «Չորս թուղթ և թերզ». Two bubbles at once: while one side bids, the status «Քուանշի ընտրություն...» (the offer to double) is over the other side and the page lists it first: `TableFrame.Notification` takes a player's own words first; after a take «Չեմ ուզում» is a call (no double), not a pass. A pause of more than 6 s before the first card (the agent saw nothing) with the first bid not by the first leader = the elder's pass was missed: it is added. Trump: a round-1 take is never no-trump; the page announces «Բլոտ» by itself (35 of 35 hands where a side played K and Q of trump), so a side that played K and Q of a suit without it did not have them in trump. Test: `ReadsTakeUnderTheDoublingStatus`, `KnowsTheSitesWords`; `LocalRecordings` also lists the journal. **Finishing a game on the air (2026-12-18):** «Партии» lists only FINISHED recordings; the game a session is recording now (`LiveSession.Recording`, `Saved` = false) is left out (`recordingState` = `live` | `saved` | null in `GET /api/live` and `/api/live/{id}`). A game is finished by the button «Сохранить партию» (`POST /api/live/{id}/finish {save:true}`, owner or admin), by itself when a player surrenders or the match time runs out (the bubble «Հանձնվել» / «Ժամանակը ավարտվեց» in a snapshot: in every recording it is the end of the match; `LiveStore.MatchOver`), when the agent sent no frame for a minute (`LiveStore.FinishAfter`, checked at every call: the agent's «table closed» (`/api/agent/live/end`) alone does NOT finish it, since the agent reports it for a moment whenever the page redraws, and finishing at once hid the button for the rest of the game) or when another game id appears. `savedHow` (`button` | `surrender` | `left`) in `GET /api/live` and `/api/live/{id}` says why; the page shows it next to «✓ партия сохранена». One game = one file `data/live/<game id>.jsonl`, so there are no duplicates: saving twice is a no-op and frames of the same game that come after saving go on in the same recording. `{save:false}` («Не сохранять»; refused for a saved game) moves the file to `data/live/discarded/` (kept, not listed, its journal entry dropped) and frames of that game are not recorded any more (`LiveSession.Discarded`) until another game appears. **Leaving the page** while the person's own game is `live`: the menu, logout, back / forward and a typed address are held by a guard (`LeaveGuard`, set by `LivePage` in `App`) that asks «Сохранить и уйти / Не сохранять / Остаться»; closing or reloading the tab gets the browser's own question (`beforeunload` allows no choice of ours; the game then stays on the air and is finished by itself later). Checked end to end on a throwaway server copy (save, double save, discard, auto-finish by a new game and by the agent leaving, the dialog in the browser). **Bot commentators (2026-12-20):** two animated smileys, one per player: a violet robot above the table (top player) and a yellow smiley below it (bottom player) (`LiveBot.tsx`, chip «Боты-комментаторы» / «Скрыть ботов», localStorage `belote.live.bot`). They tell the recognised hands as a dialogue, each bot speaking for its player in the first person (`liveCommentary.ts`: deal and open card, «Пас» / «Беру!», trump, the person's hand under it (bottom bot), calls, «Д♠.», «9♥ — взятка моя!» (only the card; the winner adds «взятка моя» in the text, never aloud; the points and the score at the end of a hand are read at rate 2; aloud also without «Раздача N», «я заказал», «Первый ход»), points, score, problems); `other` = the listener's face. Each line has a stable key, so it is said once; at most 3 wait, older ones are skipped. **Speech and text are in step**: one line at a time (80 ms pause between them), a line is shown when its speech starts and the next waits for the end of that speech; with more lines waiting they speak faster (rate 1.6, +0.4 per waiting line, up to 2.8). Silent, or when the browser did not really speak (no click on the page yet, an `end` without `start`, an error), a line stays for its reading time. Voices (🔈 at the top bot, off by default, `belote.live.botVoice`): two different Russian voices of the browser when there are two (bottom male-like, e.g. Microsoft Pavel; top female-like, e.g. Irina) and a different pitch anyway. Cards are read as words («дама пик»). It only describes what the server recognised; no rules in it. **Next:** match the hands with the score table
«Հաշիվ» at the end of a match (`round_score-details` «(55+20)»), declarations' cards, and the review of the person's moves by the bot.
