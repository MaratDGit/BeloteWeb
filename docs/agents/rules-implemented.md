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
  K+Q of trump still in a hand count as Belote for their holder — with `BeloteMandatory` off the conceder's is lost). `HandResult.ConcededBy` marks it.
- Belote (K+Q of trump): announced with the first of the two cards (`play:KH+belote`), +20, counts in the comparison and
  **must be announced** (`BeloteMandatory`, default on, owner 2026-12-19: the first of K+Q is offered only as `+belote`, the
  second is "Ребелот" automatically; in a conceded hand an unannounced K+Q counts as Belote for whoever holds it, the conceder
  included). It stays with the announcer — except that a contractor who loses the hand loses its Belote to the opponent (`ContractorLosesBelote`, default on, changed 2026-12-16).
- **Scores in tens** (`ScoreUnit = 10`, target 51; 101 is a setting). Comparison in full points: contractor's cards +
  combinations + Belote ≥ the opponent's (a tie wins for the contractor, `TieGoesToContractor`, owner 2026-12-19: 72 : 72 →
  opponent 7, contractor 9) →
  contractor gets `16 − opponent's card tens + own combinations`, the opponent keeps own card tens + combinations;
  otherwise the contractor gets **0** and the opponent gets **16 + the counted combinations** (also the
  contractor's, if those were the ones that counted). Belote stays with its announcer (2 in tens), but a losing contractor's Belote goes to the opponent with the combinations. Tens round up only from 6: 64 / 65 → 6, 66 → 7.
  Capot (the other side took no tricks): the winner gets **21 instead of 16** (+ combinations, Belote stays);
  `CapotAddsToTotal = true` gives 16 + 21. Sequence tie (equal length and high card, no trump run decides — always in
  "бой") → the one declared earlier, i.e. by the player on move (the elder, who leads the first trick).
- Match: first to 51 after a hand (or 101 — a game setting); equal scores over the target → another hand.
- Clocks: 30 s per move (10–60 allowed), then a 240 s reserve per match; reserve gone → loss. No contact for 240 s → loss.
- **Game settings** (lobby form → partial `RuleSet` in `POST /api/games`, checked by `GameEndpoints.CheckSettings`,
  remembered in localStorage; the server accepts only `ScoreUnit` 10 and `TargetScore` 51 / 101 / 201 — the bots' match-odds
  table is measured in tens and has target × target cells, `MatchOdds.Supports`): `TargetScore` 51 / 101; combinations: all / without four of a kind
  (`FourOfAKindEnabled = false`) / without "100" and four of a kind (`HundredEnabled = false` too: a run counts at most
  four cards, the top four are a "50"; no hundred is found, declared, compared or scored) / none (`CombinationsEnabled = false`, Belote still counts); "бой" allowed / not (`AllowNoTrump = false`: round 2 offers only the three suits; engine, bots and the lobby follow it); move seconds 10–60 and
  reserve 0–900 s (defaults 30 / 240). Combinations are switched off inside `Combinations.Find`, so legal actions,
  scoring, bots and their inference all follow. Bots read the target from the rules (`MatchOdds` per target); the
  measured hand-outcome distribution in `MatchOdds` has profiles: all combinations, without 100 and fours, all combinations
  without "бой"; other settings use the first (close enough).

