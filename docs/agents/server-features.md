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

## Hints of the strong bot (games «с подсказками», 2026-12-21)

A game may be created with hints (`POST /api/games {..., hints: true}`; the lobby dialog «Подсказки сильного бота», remembered
in localStorage `belote.hints`): vs the bot, or an open game, where the lobby shows «с подсказками» so whoever joins agrees to it.
Hints are for people only: every `human` seat of such a game gets them; an agent's game (`kind: agent`) never has hints and an
agent seat never gets them. `GameSession.HintBot` (an `ExpertBot` with the active bot version, own random seed, `BotWorkers`
threads) works out, once per position (`TryScheduleHint`, driven by `GameManager.DriveHint` on every change, no delay), what it
would do from the person's OWN `PlayerView` (rule 3 holds: nothing the seat could not know), and `Observe` sends it as
`Observation.hint {seat, version, actionId, explanation}` to that seat only while the position is current (`hints: true` tells the
page to show «Сильный бот думает…» meanwhile). The page says the hints by the yellow smiley of the air (`HintBot.tsx`, `SunFace` of `LiveBot.tsx`,
«Подсказчик»; the person's wish: like the live commentators, text and voice): its bubble shows the line of `hintRemark.ts`
(«Д♣. В среднем +38.6, следующий вариант «9♣» — +29.6.»), 🔊 says the advice itself with a Russian browser voice
(`belote.hints.voice`, off by default; a declaration hint names all the bot would declare, by kind as a player says it: `HintView.Declares` from `Bots.BestDeclareSet`, «Объявите пятьдесят и терц»: «дама треф.»), a new position cuts the old one short; «Почему?» opens the reason
said to the person (`cards.ts` `hintDetail`), the top options and the facts about the opponent's cards; ✕ hides it
(`belote.hints.show`). Wide screens: at the top of the side panel; narrow ones (≤ 1000 px, `useNarrow`): over the table under
the opponent; only one smiley is rendered (its face's gradient has a fixed id). The advised card / button glows blue. While the
person's desktop bot runs (`GET /api/live/desktop-bot` = `{on}`, asked every 15 s, the same 45 s heartbeat as on the air) the
page's smiley keeps quiet and says «🙂 Подсказывает бот на компьютере». **Kept apart:** a match with hints is stored with `Hints` (SQL column `Games.Hints`, added by
the schema script; `FinishedGame` / `GameSummary` / `GameRecord.Hints`), left out of `/api/history/decisions` (the people's
decisions were the bot's advice too) and counted apart on the dashboard (`byBot` key `expert+hints` → «Сильный бот (с
подсказками)»). **Desktop bot (agent 0.5.0):** `GET /api/agent/hint` = `{playing, game, hint, action}` of the person's own
going game with hints (the same hint as on the page); the agent asks it every second with the live hands and says
`hintRemark.ts` (`beloteHint` in the desktop bundle): «Д♠. В среднем +40.0, следующий вариант «10♠» — +36.2.», aloud
only «дама пик.», face «thinking»; ahead of any commentary, a hint of a gone position is dropped, nothing when only one
move is possible. Against an older site without the endpoint it stays quiet. Checked end to end on a throwaway server copy
(page on desktop / tablet / phone, lobby flag, agents get no hints, dashboard key) and a test agent (its bubble showed the
take and then the card hints). Not checked: the `Games.Hints` column on a real SQL Server.

**Hints on the air (2026-12-21, the person's wish: the desktop bot gives the strong bot's hints in the game it recognises live
too).** When the person has no going game with hints on this site, `GET /api/agent/hint` answers for the person's own table on
the other site (`LiveHintService`): the latest hand of the recording on the air is rebuilt as an engine position seen by the
bottom player (`LivePosition.Build`, pure, `src/Belote.Live`, seat 0 = bottom): the person's 6 cards while bidding
(`LiveHand.BottomDealt`, new) or all 9, the offered card, the bids, the declarations said (bubble texts → kinds,
`LivePosition.Declarations`), the shown cards and every card played are applied with `BeloteGame.Apply`; the opponent and the
stock get made-up cards that fit everything seen (every card it played legal, its declarations, its Belote; tried with a seeded
`SplitMix64`), and only `PlayerView.For(state, 0)` is used, which hides them. Showing is applied by itself (the page shows
declarations). The elder before any word: the status «Ղոզի ընտրություն...» over the side to act (`LiveRecognizer.ChoosingTrump`).
The rules are the person's own default game settings on this site (settings → game: target 51 / 101 / 201, combinations,
«бой»; `LiveHintService.RulesFor(UserGameSettings)`), the owner's wish, so the strong bot plays by them in full; the other
site's doubling is not in our rules. The active bot version decides once per position in the
background; the answer has the same shape (`{playing, game: "live-<recording>-<hand>", hint, action}`), so the desktop bot
(already 0.5.x) says it unchanged. No hint: watching as a guest (no cards are seen), a hand joined in the middle, the trump taken
in round 2 and not yet found from the tricks («козырь ещё не распознан»; the bubble does not name the suit), the opponent to act.
Tests: `LivePositionTests.RebuildsWhatThePersonSees` (simulated hands cut at every frame: the rebuilt view = the real one,
legal actions included, and the bot's hint is a real move), `LocalRecordingPositions` (report over the dev machine's recordings:
1318 moments, 1139 positions, the rest legitimately without one). Checked end to end on a throwaway server copy: a replayed
recording posted as an agent gave 58 hints over 7 hands, all legal moves. Note: every recording on the air so far was watched as
a guest, so hints while the person plays live themselves are checked with history replays only.
**Showing is the person's move (2026-12-21).** On that site the person shows its declarations itself: in the second trick,
before its card, it says the declaration again (recording 48986432, hand 1: «50» at step 5, the card, the opponent's card, «50»
again at step 8, then its card). So the rebuilt position applies the person's showing only once that repeated bubble was seen
(`LivePosition.Declared` → `Shown`); until then `show` is a legal action and the strong bot's hint says «Покажите комбинации».
(Past tricks are still replayed with the showing: a missed bubble is likelier than a combination not shown.) The page keeps a
bubble over the next move and drops it after, so the repeat is a new bubble; the simulation in the tests now does the same.
Real recordings: the hint «show» comes in both hands where the person showed (49002578 #2, 48986432 #1).
**No waiting between polls (2026-12-21).** The hint starts when a changed table arrives (`POST /api/agent/live` →
`LiveHintService.Prime`, one run per person, a table that comes meanwhile runs once more; only while the person's desktop bot
runs), and `GET /api/agent/hint` waits for a hint still being worked out (up to 6 s, the agent gives up after 8) instead of
answering «not yet» and being asked again a second later. Measured on a throwaway server with a replayed recording (a table every
0.25 s, the agent's request 30 ms after it): table → hint median 51 ms for cards; the strong bot's own thinking remains (card
leads early in a hand 0.3 - 0.7 s, bidding 1.7 - 3 s, as on this site).
**The opponent's declarations on the air (2026-12-21).** The page says a declaration twice: in the first trick and again when it
is shown in the second («Թերզ» … «Թերզ», «Երկու թերզ» twice); `LivePosition.Declared` counts each once (a repeated text of a
side = its showing) and keeps the high card named while two of a kind are compared («K Ղոզով» = to the king, in trump,
`LivePosition.HighCard`). The opponent's made-up hand holds the cards it showed (`LiveHand.TopShown`), a run with the named high
card, and of the combinations it may declare the one it showed / named is declared. So the bot sees, as a player does, the kind
only until the showing, then the shown cards themselves: checked on the person's recordings (tierce ♣ to K = J♣ Q♣ K♣, two tierces
Q♠ K♠ A♠ + Q♦ K♦ A♦, tierce 9♦ 10♦ J♦, exactly as on the table). Tests: `CountsADeclarationOnce`; the simulation repeats the
declaration at the showing.
**Only what to do (agent 0.5.5, the person's wish: «nothing extra»).** The desktop bot no longer says the live commentary
(`DesktopBot.Take` only keeps the game; `/api/agent/live/hands` is still asked: heartbeat); it says only the strong bot's hints,
forced moves too: aloud just the action («Берите.», «Пас.», «Козырь сирт, с картой.», «У вас пятьдесят и терц. Объявите.»,
«Дама пика.», «Король сирт, и скажите Блот.»), as text the action and one short reason without numbers (`hintRemark.ts`
`shortReason`: bid «Рука сильная: брать выгоднее, чем пас. Есть комбинации.», declaration «Это +70 очков.», card: the trump
rule, else a fact about the opponent («У соперника нет червей.») and «Заметно / Чуть лучше других ходов.», «Другого хода нет.»).
The page's hint smiley uses the same line. Tray menu item renamed «Бот-подсказчик».
**An old hint goes at once (agent 0.5.6, 2026-12-22).** When its position is gone the hint is taken back from the queue, the bubble
and the voice (`DesktopBot.TakeBack`). The agent asks `GET /api/agent/hint?wait=false` first: while the bot thinks the site answers
`{playing, game, thinking: true}` at once, the old hint goes, then the agent asks again and waits. No hint at all counts only after
400 ms (a card in flight makes the table unreadable for a moment). The same position again shows its hint without saying it (it is
said again only when it was cut off). The last 200 keys are remembered, the oldest forgotten first, so none is repeated.
**Nothing is lost while the site is away (agent 0.5.6).** `LiveReader` only reads; `LiveSender` keeps every changed snapshot (at most
5000) until the site took it and sends them in order: `POST /api/agent/live {snapshot, ageMs, late}`. `ageMs` = how long ago
it was read (the recording gets the real time; clocks need not agree), `late` = the table has changed since: recorded, but no hint
and not "on the air" for the desktop bot (`LiveSession.CatchingUp`). An older site ignores both fields.
While the site is away, and when the agent closes, the queue is also on the disk (agent 0.5.7, `PendingFile`: `pending.log` in the
agent's folder, a journal of "+time TAB snapshot" and "-" = the first one was taken), so a closed agent or a power cut loses nothing
that was read: the next start sends the rest, from where it stopped, at the real times. The file is deleted when all is sent; an
unfinished last line is ignored; when the disk fails the queue goes on in memory.
**The cards window (agent 0.6.0, 2026-12-22, the person's wish).** A fourth button under the bot's face opens and closes a window
(`CardsWindow`; closed at first, the choice kept in `bot.json` as `cards`) with the unseen cards: «У соперника» and «В колоде» (only
certain ones, "3 из 6"), «Пока неизвестно»; trump with a gold edge. It fades and slides (240 ms), stands above or below the bot's
picture, never over the hint, lets clicks through to Chrome, hides with the small bot. Data: `GET /api/agent/cards` = `{playing, game,
phase, trump, opponentCount, cards}` (`ExpertBot.LiveCardMap`: the game of `/hint`, on the opponent's move too; no `phase` = the
table cannot be read now, the window keeps the old cards for 3 s). Asked only while the window is open, apart from the hints.
**Places of the windows (agent 0.6.1, 2026-12-22, the person's wish).** Tray menu «Расположение окон…» (`DesktopBotWindow.Arrange`): the
hint and the cards (shown even when closed) get a dashed frame and are dragged with the mouse, the bot too; the buttons under the face:
✓ save, ↻ back beside the bot, ✕ cancel; nothing is saved before ✓. **The windows go with the bot (agent 0.6.2):**
dragging the bot, also outside the arranging, takes both along at the set distances. `bot.json`: `hintOffset`, `cardsOffset`
(`WindowOffset`: from the bot to the window's nearest corner; null = beside the bot, as before; `hintPlace` / `cardsPlace` of 0.6.1
are converted once). At Chrome's edge a window stops, or goes to the bot's other side rather than over it; the offset stays. A placed hint is a window of its own (`HintWindow`), else
the bubble is a part of the bot's picture. Order on the screen: hint, cards, bot (`DesktopBotWindow.Order`; hidden windows between
them do not count, and the three share a hidden WinForms owner, hence `SWP_NOOWNERZORDER`).
**A voice that failed is tried again (agent 0.6.3, 2026-12-22).** Windows could once not make the sound of a hint («Not enough memory
resources», cause unknown; the agent itself does not leak), and the hint stayed text only. `DesktopBot.SayAsync` now tries three more
times (after 0.1, 0.3 and 0.7 s) while the hint is still the current one and the voice is on; `agent.log` says «speech made at try N».
A said or dropped sound is closed at once (`FreeSound`, `Drop`).
**Changing the hint's card (agent 0.6.8, 2026-12-22, the person's wish).** While a card hint is shown, arrows at both sides of the
face go through the other cards the strong bot compared, best first («10♠. Вариант 2 из 5. Чуть слабее совета.»), and back to the
advised one; the chosen one is said at once, a new position starts with the advice again (`hintRemark.ts` `otherCards`,
`DesktopBot.ChangeHint`). Only in games «с подсказками» of this site, where the opponent agreed to hints: an answer with `live: true`
(another site's table, played for money against people) gives no other cards.
**Nothing made up reaches the bot (2026-12-22).** The rebuilt position holds a partly made-up hand of the opponent, and its
declarations were taken from that hand: false "certain" cards in 22 of 342 positions of the real recordings, in the hints too. Now
the hint and the cards use `LivePosition.View`: a declaration of the opponent is seen in full only when its cards were really seen or
named exactly, else only its kind; one heard but not fitting the position is there as its kind (no "it kept silent" conclusion). And
a combination with the offered card the opponent took is found (it was lost before). After: 0 wrong with the rules of those games
(«Сто» must be set as on the other site: with it on, a 50 out of a longer run is misread). Test: `NothingMadeUpIsTakenForSure`.
**The trump of round 2 (agent 0.5.4, read since 2026-12-21):** no text of the page names it, so the agent also sends `marks`
in every snapshot: elements whose class speaks of trump / suit and pictures in the bubbles' box (class + parent class, place,
picture file name or a hash of a data URL, svg fingerprint `fp`; the svg is stored like a card's drawing,
`LiveStore.Fingerprints`). The first recording of the person's own games with them (49002578) showed the sign: after the take
the page draws `action_notifications-suits` in the taker's box (`.player` / `.opponent`) by the score bar until the hand ends,
one drawing per suit (4 hands, 4 trumps, 4 drawings). `TableFrame.Marks` / `TrumpSign` read it (`KnownTrumpSigns`: the 4 drawings;
a label «trump:X» in `live-cards.json` for others), `LiveRecognizer` takes the sign of the taker's side after a take
(`LiveHand.TrumpSign`, `TrumpSignSuit`) and, when the offered card was not taken in round 1, the trump is known at once
(`TrumpHow` «значок козыря»; a sign that does not fit the tricks is a problem). `LiveStore.LearnTrumpSigns` names a new drawing
from a clean hand whose trump was found otherwise (offered card, tricks), e.g. «бой», logged. Tests: `ReadsTheTrumpSign`; the
simulation draws the sign, so `RebuildsWhatThePersonSees` now needs a position in every round-2 hand but «бой» (unnamed there).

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

**Dashboard tabs** «Наши игры» / «Totogaming» (`GET /api/me/dashboard?site=toto`): the second one counts only the matches the signed-in person played there (`LiveStore.OwnMatches`: own recordings, also for the admin; no guest tables, replays or the game on the air). The page leaves the table before the final score, so `LiveResults` counts the last hand by the rules (checked on the recordings: 122 of 129 hands equal the page's score); a surrender or a match clock at 00:00 decides too. A recording without a clear end is not counted, only listed as `undecided`.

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
profile `%APPDATA%\BeloteAgent\chrome-profile` and the local debugging port 9222; a freshly started Chrome opens in split view: our site on the left, a new tab on the right where the person goes to the card site himself. Split view can only be made by an extension (`chrome.tabs.create({ splitWithTabId })`, Chrome 155+), so the agent writes a tiny helper extension to `%APPDATA%\BeloteAgent\chrome-helper`, loads it over the debugging port (`Extensions.loadUnpacked`, needs `--enable-unsafe-extension-debugging`) and calls it; on any failure Chrome stays an ordinary window. When the agent's Chrome already runs, «Открыть Chrome» brings its split window to the front or opens a new split one (`beloteShow`, agent 0.6.2; before, it opened one more ordinary window). After `loadUnpacked` the agent waits for the new worker to know the function: the script is there a moment later than the worker. The split view button is pinned to the toolbar once: `browser.pin_split_tab_button` in the profile), «Ширина сторон Chrome…» (agent 0.7.0: `SplitWindow`, a slider and −/+ for each side; Chrome 159 has no API for the panes' width, so `SplitControl` gives the border's handle the focus over UI Automation and posts arrow keys, 50 px each, so the result is the nearest step, not the exact percent; Chrome comes to the front for that moment. Setting the value over accessibility and posted mouse drags do not work. Agent 0.7.1 remembers the width (`SplitMemory`, `split.txt`), also of a border the person moved in Chrome with the mouse, and gives it to every split it opens: Chrome makes them half and half), «Версия X», «Обновить»,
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

**Table of created games (tab «Столы тото», agent 0.6.4+).** Once a second `HallReader` (called by `LiveReader`, same frames and
connection) reads `table.table-lobby` in the hall frame: `data-status` ("3" = waits, "4" = being played; "3" stays for a moment after the
second player sat down), type, time, target, players, score, conditions (`.tooltip-wrapper`: icon class + tooltip), stake, plus the filters
that are on. The page's filters hide games from its table, so they are missing here too (the tab says so). Sent to `POST /api/agent/hall`
when it changed or every 4 s, nothing is queued. `HallBoard` (pure, `src/Belote.Live`, memory only, tested) keeps the latest table per
agent and shows one to every signed-in person: a live one (≤ 12 s old) first, then the fullest. `GET /api/live/hall?since=rev` (asked
every second; no `table` in the answer = unchanged, `{}` = none yet). An opponent of the own games has its number of games, its level mark and its card (`docs/agents/rating.md`). Armenian words are translated in `HallTable.tsx` (`WORDS`),
unknown ones are shown as they are. The tab has its own filters (type, state, stake, target, time, condition, player, «С кем я играл» = the
opponents of the person's own recordings; client only, localStorage `belote.hall.filters`); only the rows scroll. The table is read only while the hall page with it is in the agent's Chrome.

**Replays of recorded games.** A replay (step counter `step-count`) of a game whose recording begins as the person's own game is shown on the air
but never recorded (`LiveStore.Update`): it used to be appended to that recording (49004944: extra hands, the next day's date).

**Opponents from the other site's history (agent 0.6.6+).** Its history page is a `table-lobby` too (class `table-history`, other columns; agent
0.6.5 showed it as created games). `HallReader` sends it apart as `history: [{game, opponent}]`; `OpponentTracker.FromHistory` fills or corrects the
opponent of every recording with that game ID. So opening «history» there completes the old games.
Agent 0.6.7+ also sends stake («Դրույք»), win («Հաղթանակ», «-» = lost) and lucky spin («Հաջողակ պտույտ», `x4/7680` = the win multiplied); before the game the
stake comes from the offer popup's line «Դրույք: 1000» (`OpponentTracker.StakeIn`) or the own row. The history's win decides who won on the dashboard; card
«По ставкам» (`Dashboard.ByStake`) counts net = win − stake (the spin is saved, not shown: owner's wish).
Card «Комбинации» (`Dashboard.Announced`, `LiveCombos`) counts the combinations of both sides that counted, by opponent in its popup; read from the bubbles, which on the 12 games of
2026-12-22 agreed with the known cards except runs of 5 said as «50» and fours (those games play without 100 and 4 cards) and small ones left unsaid.
Only the declarations of one side count in a hand, the higher ones: both had a tierce = 1:0, not 1:1 (`LiveResults.CountingSeat`, the same side the
hand's score is counted with); a Belote always counts (the owner's wish, 2026-12-22; before, all announced ones were counted).

**Opponent's ID of a recorded game (agent 0.6.5+).** The card table names nobody; the hall does. `HallReader` also sends the popups that
name a player (`popups`: title, number of buttons, IDs, text; a popup closed before it was sent goes first; read twice a second).
`OpponentTracker` (pure, `src/Belote.Live`, tested), one per person: an offer (≥ 2 buttons, exactly one ID that is not the person's) seen
at most 2 min before the person's own game starts names the opponent; so does the person's own row in the hall's table with somebody in it
(the person joined and waits for the owner), since the hall is gone once the card table opens. If the hall does stay, the row corrects the
find 8 s after the start. Only with exactly one such row. The row needs the own ID: typed in by each person in the settings popup, tab «Totogaming» (`GET / PUT /api/live/own-id`)
or learned from the offers (owner of the waiting row the joined player is in; two offers must agree). Unclear = nothing is stored. IDs are kept without the «/1» the site's table adds. `OpponentStore` keeps recording → ID in
`data/live-opponents.json` (removed with the recording); `opponent` in `GET /api/live` and `/api/live/recordings`, shown in «Партии», the
replay and on the air. Not for guests and history replays (`LiveStore.OwnGame`: a replay has `step-count`). The popup's markup was read from the
hall's code (`GAME_OFFER`, a chunk loaded only when somebody joins), not seen on a live page yet (2026-12-22).

**Players of a watched game (agent 0.6.9+).** A guest's card table says only P1 / P2; the row of the hall's table has both IDs. The page script
(`HallReader.Script`) has a click listener that only looks: the «watch» button of a row with status 4 puts the row (players, score, stake) into
`watched` for 30 s. `WatchTracker` (pure, `src/Belote.Live`, tested), one per person: the guest table that opens within 45 s of the press gets the
IDs, if the row's score fits its first frame (scores only grow; it also tells who is below: Player 1 = P1 = below, else swapped).
Incognito games have no IDs in the row: nothing is stored. `OpponentStore` keeps them apart from the opponents (`watched` in
`data/live-opponents.json`), so the own statistics are untouched; `players {bottom, top, stake}` in `GET /api/live` and `/api/live/recordings`,
shown in «Партии», the replay and on the air. The button and columns were read from the hall's code, not tried on a live page yet (2026-12-23).
Games watched before have no IDs and cannot get them.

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
latest snapshot per user, every changed one appended to the RECORDING of its game, `data/live/<gameId>.jsonl` (one line `{t, user, snapshot}` per frame, at most 30 000; `nogame-<date>-<user>` when the frame has no game id; raw material for recognising moves). `GET /api/live/recordings` (own; admin: all) and `GET /api/live/recordings` gives `complete` and `hands` per game (`LiveGame.Complete`: first hand seen from its deal, the match started at 0 : 0 or it is a history replay, last hand not cut; the list shows «полная») and `own` (played by the asking person: `LiveStore.OwnGame` on the first frame, not a watched table or a replay, the same games as the Totogaming dashboard); the list has the tabs «Мои» (always the one it opens with) / «Все»; `DELETE /api/live/recordings/{game}` (the ✕ in the «Партии» list: the file is moved to `data/live/discarded/`, the entry of that game in `data/live-issues.json` («Нераспознанное») goes with it; not for a game still on the air; own recordings, admin any), `GET /api/live/recordings/{game}` (`{labels, frames}`) feed the «Записи партий» block of the page (list + frame-by-frame player),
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
`LiveHandsDto`) feeds «Распознанная игра» under the replay (click a hand = jump to it). **On the air too (2026-12-18):** the session knows the recording its latest snapshot went to (`LiveSession.Recording`, `recording` in `GET /api/live` and `/api/live/{id}`); the «Прямой эфир» tab shows «Игра сейчас» under the table, fetching `/recordings/{game}/hands` again when the rev changed (at most once a second) and following the newest hand: bids, trump, tricks so far and the person's cards still in hand (all 9 are known once bidding is over). `LiveStore.Recognize` keeps the result until the file grows or a card gets a name. It reads only this one recording (`MayRead`: its first line), and `Recordings` goes through the archive outside the store's lock: until 2026-12-23 the desktop bot's first question after a server start read the whole archive under the lock (90 MB = 57 s on the owner's hard disk), so the table was not taken and the bot was silent until that ended or a page of the site had read it before. The opponent's cards appear only as they are played (face-down cards carry no face). Test: `RecognisesHandInProgress` (a hand cut after every frame). **Layout:** the table is at most 760 px wide; «Показать / Скрыть распознавание» (remembered in localStorage `belote.live.recognition`) puts «Игра сейчас» in a column on its right (below it on narrow screens). **Journal of what was not recognised** (tab «Нераспознанное»): `LiveIssues.Find` (pure, `src/Belote.Live`) lists per recording every `Problems` line, every bubble text outside `LiveIssues.KnownTexts`, every face-up drawing without a name (`FrameCard.Unnamed`, once per fingerprint) and every finished hand whose trump was not found, each with its hand and moment. `LiveStore` files them in `data/live-issues.json` (one entry per recording, REPLACED at every recognition, so a case the recognizer learned disappears; a recording without issues has no entry) whenever a recording is recognised (the page on the air, a replay) and when the agent leaves the table (`/api/agent/live/end`). `GET /api/live/issues` (own; admin: all), `POST /api/live/issues/check` (admin: every recording again, after a recognizer change). The tab shows a summary (the same text / card over all games, most frequent first: what to support next) and every place by game; a click opens the recording at that moment. Test: `ListsWhatWasNotRecognised`. **Learned from the journal (2026-12-18, all 28 recordings: 135 hands consistent, nothing left in the journal):** `LiveIssues.Meaning` gives every known bubble in Russian (shown in «Объявления и реплики»): «Վերցնում եմ տակի քարտով» = take WITH the offered card (round 2, `BidKind.TakeWithCard`), «Ես խաղում եմ բաց» = plays open (claim), a lone rank «A» / «K Ղոզով» = the high card of a declared sequence while two are compared («in trump»), joined declarations «Չորս թուղթ և թերզ». Two bubbles at once: while one side bids, the status «Քուանշի ընտրություն...» (the offer to double) is over the other side and the page lists it first: `TableFrame.Notification` takes a player's own words first; after a take «Չեմ ուզում» is a call (no double), not a pass. A pause of more than 6 s before the first card (the agent saw nothing) with the first bid not by the first leader = the elder's pass was missed: it is added. Trump: a round-1 take is never no-trump; the page announces «Բլոտ» by itself (35 of 35 hands where a side played K and Q of trump), so a side that played K and Q of a suit without it did not have them in trump. Test: `ReadsTakeUnderTheDoublingStatus`, `KnowsTheSitesWords`; `LocalRecordings` also lists the journal. **Finishing a game on the air (2026-12-18):** «Партии» lists only FINISHED recordings; the game a session is recording now (`LiveSession.Recording`, `Saved` = false) is left out (`recordingState` = `live` | `saved` | null in `GET /api/live` and `/api/live/{id}`). A game is finished by the button «Сохранить партию» (`POST /api/live/{id}/finish {save:true}`, owner or admin), by itself when a player surrenders or the match time runs out (the bubble «Հանձնվել» / «Ժամանակը ավարտվեց» in a snapshot: in every recording it is the end of the match; `LiveStore.MatchOver`), when the agent sent no frame for a minute (`LiveStore.FinishAfter`, checked at every call: the agent's «table closed» (`/api/agent/live/end`) alone does NOT finish it, since the agent reports it for a moment whenever the page redraws, and finishing at once hid the button for the rest of the game) or when another game id appears. `savedHow` (`button` | `surrender` | `left`) in `GET /api/live` and `/api/live/{id}` says why; the page shows it next to «✓ партия сохранена». One game = one file `data/live/<game id>.jsonl`, so there are no duplicates: saving twice is a no-op and frames of the same game that come after saving go on in the same recording. `{save:false}` («Не сохранять»; refused for a saved game) moves the file to `data/live/discarded/` (kept, not listed, its journal entry dropped) and frames of that game are not recorded any more (`LiveSession.Discarded`) until another game appears. **Leaving the page** while the person's own game is `live`: the menu, logout, back / forward and a typed address are held by a guard (`LeaveGuard`, set by `LivePage` in `App`) that asks «Сохранить и уйти / Не сохранять / Остаться»; closing or reloading the tab gets the browser's own question (`beforeunload` allows no choice of ours; the game then stays on the air and is finished by itself later). Checked end to end on a throwaway server copy (save, double save, discard, auto-finish by a new game and by the agent leaving, the dialog in the browser). **Bot commentators (2026-12-20):** two animated smileys, one per player: a violet robot above the table (top player) and a yellow smiley below it (bottom player) (`LiveBot.tsx`, chip «Боты-комментаторы» / «Скрыть ботов», localStorage `belote.live.bot`). They tell the recognised hands as a dialogue, each bot speaking for its player in the first person (`liveCommentary.ts`: deal and open card, «Пас» / «Беру!», trump, the person's hand under it (bottom bot), calls, «Д♠.», «9♥ — взятка моя!» (only the card; the winner adds «взятка моя» in the text, never aloud; the points and the score at the end of a hand are read at rate 2; aloud also without «Раздача N», «я заказал», «Первый ход»), points, score, problems); `other` = the listener's face. Each line has a stable key, so it is said once; at most 3 wait, older ones are skipped. **Speech and text are in step**: one line at a time (80 ms pause between them), a line is shown when its speech starts and the next waits for the end of that speech; with more lines waiting they speak faster (rate 1.6, +0.4 per waiting line, up to 2.8). Silent, or when the browser did not really speak (no click on the page yet, an `end` without `start`, an error), a line stays for its reading time. Voices (🔈 at the top bot, off by default, `belote.live.botVoice`): two different Russian voices of the browser when there are two (bottom male-like, e.g. Microsoft Pavel; top female-like, e.g. Irina) and a different pitch anyway. Cards are read as words («дама пик»). It only describes what the server recognised; no rules in it. **Desktop bot (agent 0.4.6 - 0.4.9, 2026-12-21):** the same yellow smiley in a window of the AGENT that floats just above the agent's Chrome, commenting only the bottom player (the person). `DesktopBot.cs` = the brain: asks `GET /api/agent/live/hands` right after the agent sent a changed table (`LiveReader.Sent`; agent 0.4.8) and every second anyway, turns the hands into the site's own lines by running `liveCommentary.ts` in Jint (`src/Belote.Web/src/desktop/commentary.ts`, built by `npm run build:desktop` into `tools/Belote.Agent/Bot/bot-commentary.js`, git-ignored, embedded in the exe; `publish-agent.ps1` builds it first), keeps the bottom side's lines (the top side's only change the face), one at a time as on the site (faster speech when more wait; since 0.4.8 at most 2 wait, 40 ms between lines, text alone stays 0.7 - 2.6 s, and the voice of the waiting lines is made while the current one is said) and says them with a Russian voice of Windows (`Windows.Media.SpeechSynthesis`, e.g. Microsoft Pavel; off by default). `DesktopBotWindow.cs` = a layered tool window (per-pixel transparency, never takes the focus, not in the taskbar) that draws `SunFace` with GDI+ (moods, blink, float, hop, talking mouth, red dot = no answer from the site), the bubble on the side of the Chrome window with more room, and icon buttons (text on / off, voice on / off, small face; a click on the small face opens it). It finds the agent's Chrome by its debugging port (`SystemInfo.getProcessInfo` → browser process), shows only while that Chrome has a window on the screen, follows the active (or largest) Chrome window, is dragged by the face only inside it and is on top of the screen while the agent's Chrome is the active window (agent 0.4.7, the person's wish: with 0.4.6 a click on Chrome covered it; put on top again at every check) and otherwise just above that Chrome in the order of windows, so another program covering Chrome (the person's own browser) covers the bot too (0.4.9; 0.4.7 - 0.4.8 stayed on top of every program; the agent's own windows change nothing) and follows Chrome's window at once (Windows events: foreground change and Chrome's window moving; a 250 ms timer as fallback). The choices and the place (fractions of the Chrome window) are in `%APPDATA%\BeloteAgent\bot.json`; the tray menu «Бот-комментатор» turns it off. So split view, full screen and pages that keep mouse events for themselves no longer matter. **Speed (0.4.8):** the agent reads the table every 250 ms (was 500). Measured: the server recognises a whole 2.5 - 2.9 MB recording in 70 - 140 ms (again at every new frame), the commentary in Jint takes about 10 ms, Windows makes a line's voice in 30 - 80 ms, so the delay was the waiting between polls and lines; the bot logs a commentary slower than 150 ms. **History (0.4.0 - 0.4.5):** the bot was first a content script + service worker of the helper extension (a smiley inside every page); Chrome kept running old service workers of the unpacked extension (`importScripts` refused after install, a rewritten `sw.js` never re-registered), pages stopped its mouse events and split view needed window coordinates, so it moved out of Chrome. The helper extension is split view only again (its worker file still named `sw-<hash>.js`, so Chrome always registers the current one; the bot's old files are deleted; a split view that fails now logs Chrome's exception). **Test run:** `BELOTE_AGENT_FOLDER=<folder>` (agent.json, bot.json, log and Chrome profile there; no agent.json taken from beside the exe; its own single-instance lock; opens its Chrome at once) and `BELOTE_AGENT_CHROME_PORT=<port>` run a second agent next to the person's. Checked that way against a throwaway server copy with a replayed recording: lines, text / small / drag buttons by window messages, the clamp to the Chrome window, following a moved Chrome window within 60 ms. `GET /api/agent/live/hands` = `{live, hands}` of the person's recording on the air and the desktop bot's heartbeat (`LiveStore.DesktopBotSeen`); while a person's desktop bot asked within 45 s, `/api/live/{id}` says `desktopBot: true` to that person and «Прямой эфир» hides its own bots («🙂 комментирует бот на компьютере»), on any device. **Next:** match the hands with the score table
«Հաշիվ» at the end of a match (`round_score-details` «(55+20)»), declarations' cards, and the review of the person's moves by the bot.
