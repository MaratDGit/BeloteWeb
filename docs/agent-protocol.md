# Agent protocol

How a program (built-in bot, script, LLM agent) plays a seat. Browsers use exactly the same API — there is no
"human-only" path. Base URL in dev: `http://localhost:1859` (or `:5173` through the Vite proxy).

## Seats and tokens

A game has two seats (0 and 1). Taking a seat returns a **seat ticket** `{ gameId, seat, token }`. The token is the
seat's secret: send it as `Authorization: Bearer <token>` (HTTP) or `?token=<token>` (WebSocket). Nobody else can
see the seat's hand or act for it.

| Call | Purpose |
|---|---|
| `POST /api/games {name, kind:"agent", opponent:"bot"\|"open", bot?, rules?, seed?, hints?}` | Create a game, take seat A. `opponent:"bot"` seats a built-in bot (`GET /api/bots`), `"open"` waits for a second player. `rules` is a partial `RuleSet` (missing fields keep the defaults; `scoreUnit` must be 10 and `targetScore` 51, 101 or 201); the lobby sends the game settings `{targetScore: 51\|101, combinationsEnabled, fourOfAKindEnabled, hundredEnabled, allowNoTrump, moveSeconds: 10–60, reserveSeconds: 0–900}` (`combinationsEnabled:false` = no declarations at all, Belote still counts; `fourOfAKindEnabled:false` = runs only; `hundredEnabled:false` = a run counts at most four cards, no "100"). Read them back from `view.rules`; `legalActions` already respect them. `seed` is ignored unless the server sets `Games:AllowClientSeed` (tests only: a known seed reveals every card). `hints` (games of people only, ignored for `kind:"agent"`): the strong bot's hints for every person at the table; the lobby list (`GET /api/games`) says `hints: true`, and agent seats never get them. |
| `GET /api/games` | Lobby: games waiting for a second player. |
| `POST /api/games/{id}/join {name, kind:"agent"}` | Take the free seat. |
| `GET /api/games/{id}/state[?since=<revision>&waitMs=<=30000]` | Observation of your seat. With `since` + `waitMs` it is a long poll: it returns as soon as anything changes. |
| `POST /api/games/{id}/actions {actionId, expectedVersion?}` | Act. 400 = illegal, 409 = not your turn yet / stale `expectedVersion`; the body carries `error` and the fresh `state`. |
| `POST /api/games/{id}/resign` | Give up. |
| `GET /api/games/{id}/review` | Only after the match (else 409): the whole match as `{review, seats}` — every hand and step with both hands, and the bots' `explanation` per move. |
| `GET /api/games/{id}/ws?token=` (WebSocket) | Server pushes `{"type":"state","state":Observation}` on every change; send `{"type":"action","actionId":"...","expectedVersion":N}`, `{"type":"resign"}` or `{"type":"ping"}`. Errors come as `{"type":"error","error":"..."}`. |

## Observation

```jsonc
{
  "gameId": "R5PMLY",
  "revision": 7,                 // bumps on any change (use for long polling)
  "status": "Playing",           // Waiting | Playing | Finished
  "seats": [{ "seat": 0, "name": "agent", "kind": "agent", "online": true }, ...],
  "clock": { "seat": 1, "moveLeftMs": 29802, "reserveLeftMs": [240000, 240000], "moveSeconds": 30, "serverNow": "..." },
  "view": {
    "seat": 0, "version": 3,     // version = number of applied actions; send it as expectedVersion
    "phase": "Bidding",          // Bidding | Playing | MatchOver
    "biddingRound": "First",     // First (take/pass the offered card) | Second (name another trump)
    "toAct": 0, "yourTurn": true,
    "handNumber": 1, "dealer": 1, "elder": 0,
    "hand": ["9C", "JC", "KC", "KD", "9S", "QS"],
    "opponentCardCount": 6, "stockCount": 11,
    "upcard": "AS", "trump": null, "contractor": null,  // trump "NT" = "бой" (no trump)
    "leader": 0, "currentTrick": [], "lastTrick": null,
    "tricksWon": [0, 0], "cardPointsTaken": [0, 0],
    "declarations": [[], []], "shown": [false, false], "declarationWinner": null, "declarationsResolved": false, "beloteSeat": null,
    "scores": [0, 0], "targetScore": 51,      // in tens by default "history": [ /* one row per finished hand */ ],
    "winner": null, "endReason": null,
    "tricks": [ /* completed tricks of this hand: {leader, cards[2], winner, points} */ ],
    "events": [ /* what was said: {seat, type: take|pass|choose|declare|show|belote|rebelote|concede, suit?, takeUpcard?, combinations?, card?} */ ],
    "rules": { /* RuleSet of the match: card values, scoring, clocks */ },
    "legalActions": [
      { "id": "take", "type": "take" },
      { "id": "pass", "type": "pass" }
    ]
  }
}
```

A seat of a person in a game created with `hints` also gets `"hints": true` and, once the strong bot has worked it out for the
current position, `"hint": {"seat", "version", "actionId", "explanation", "declares"?}` (`declares`: when it advises to declare, every combination it would declare now, strongest first) (what the bot would do in its place, from that seat's
own view only). Agent seats never get these fields.

Card codes: rank `9 10 J Q K A` + suit `C D H S` (`10H`, `JS`). Null fields are omitted in the JSON.

## Action ids

| Id | When |
|---|---|
| `take`, `pass` | Bidding, first round (with an offered jack the dealer gets only `take`). |
| `choose:H`, `choose:H+take`, `choose:NT`, `choose:NT+take` | Second round: name another trump or `NT` = "бой" (no trump), without / with taking the offered card. Only the elder also gets `pass`. |
| `declare:tierce-H-K`, `declare:fifty-S-A`, `declare:hundred-D-A`, `declare:four-J` | First trick, before playing your card; several allowed. The opponent is told only the kind (`declarations` / `declare` events of the other seat carry `hidden: true`, no suit / high card) unless it answers your same kind as the dealer (event `full: true`: "50 до Т"); all is revealed after `show` / once `declarationsResolved`. |
| `show` | Show your declared combinations before playing your card. Offered to the only / senior declarer in the second trick; to the junior only if the senior did not show before its second-trick card — in the second trick when answering the senior, else in the third. Not shown = they do not count. |
| `play:QH`, `play:QH+belote` | Play a card; `+belote` announces Belote with the first of K+Q of trump. Belote is mandatory (`rules.beloteMandatory`, default true): holding K+Q of trump, the first of them is offered **only** as `play:KH+belote` / `play:QH+belote`. |
| `concede` | "Сбросить карты": give up the rest of the hand. Offered on your move once the declarations are settled (`declarationsResolved`, i.e. nobody may show any more) and `rules.concedeAllowed`. Your tricks stay yours; every card still in play (both hands and the trick on the table) and the last-trick bonus go to the opponent; the hand is then scored as usual (capot included; K+Q of trump still held are announced automatically for their holder — yours too unless `rules.beloteMandatory` is false). The history row gets `concededBy`. |

Rule: **only send an id from `legalActions`**. The server re-validates every action with the engine, so an agent can
never make an illegal move; it can only lose time. Timers: `moveSeconds` per move, then the reserve drains; reserve 0 →
loss (`endReason: "timeout"`). No contact (no open WebSocket and no HTTP call) for 240 s → loss (`"disconnect"`); a
long-polling agent stays connected automatically.

## Minimal loop

```
ticket = POST /api/games {kind:"agent", opponent:"bot"}
obs = GET state
while obs.status != "Finished":
    if obs.view.yourTurn: obs = POST actions {actionId: choose(obs.view), expectedVersion: obs.view.version}
    else:                 obs = GET state?since=obs.revision&waitMs=25000
```

Working example: `node scripts/random-agent.mjs http://localhost:1859 greedy`.

## Planned: MCP server

An MCP server (`src/Belote.Mcp`, not written yet) will wrap this API one-to-one so LLM agents can play through tools:

| Tool | Maps to |
|---|---|
| `list_open_games` | `GET /api/games` |
| `create_game(opponent, bot?)` / `join_game(gameId)` | `POST /api/games`, `POST /api/games/{id}/join` (keeps the token in the MCP session) |
| `get_state(waitForChange?)` | `GET /api/games/{id}/state` (long poll when asked) |
| `get_legal_actions` | `view.legalActions` of `get_state` |
| `play_action(actionId)` | `POST /api/games/{id}/actions` |
| `get_rules` | `docs/rules-ru.md` + `GET /api/rules/default` |
