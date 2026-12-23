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
   The 9 under the jack (`NineInference`, arena `nineinf=0|1`, default on, fact `hardly-trumps`): I led the jack of trump and the opponent gave the 9 →
   deals where it still has a trump count `NineTrust` 0.03 (redrawn, not only weighted). Not a hard fact: in 254 stored games people did it 33 times, once
   with a trump known from Belote and 4 of the other 32 times with another trump (ace or 10). Dropped as soon as a trump of its turns up. **Arena mode
   `nine`** (only hands where it happens, the rest played with A and with B as the leader; 8000 pairs, `play=100,bid=40`, seed 60000001, run 51094205765),
   gain per situation vs `nineinf=0`: default bot **+0.32 ± 0.08**, version 1 of the site +0.10 ± 0.06, K022 +0.11 ± 0.05 (those two have `PlayInference`, which
   already told a part of it). Ordinary hands (4000 pairs): +0.16 ± 0.15 and +0.14 ± 0.15, no harm (too large for such a rare case: mostly noise). Bots
   give the 9 only when it is their last trump, so against people the gain is somewhat smaller.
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
   Extension `VoidTrumpControl` (arena `voidctl=1`, off until the arena confirms it): the same control also when the
   opponent is known void in trumps (it did not follow a trump lead; the unseen trumps are in the dead stock). Found in
   a stored match (JCVKAJ, hand 4): the bot held J-10-Q-K of trumps, the opponent showed no trump, and the bot still
   cashed all four trumps in a row (all moves valued equal, the match was nearly won) instead of keeping them to take
   the opponent's aces. Across 121 stored matches: 42 of 319 bot-contract hands had such leads, no loss of the last trick
   found, so the gain is expected small; the arena decides.
   `NoTrumpFollowerMargin` (arena `ntmargin=X`, 0 = off): "бой" without the first lead (the opponent is the elder)
   must beat the best other option by X more. Why: in 121 stored matches the bot named "бой" 21 times, 18 of them
   leading; one of the 3 followed cases lost 1 of 9 tricks (opponent ran 5 in a row). The search solves each imagined deal
   with both hands known, which flatters a follower in "бой".
9. Safe trump leads (`SafeTrumpMargin`, 1.0, arena `safetrump=X`): while the jack of trump may be with the opponent
   (card map: its or unknown), the 9 / ace of trump is not led when another trump could be, unless the risky lead is
   worth more than the margin over the best safe card (a critical position). Drawing trumps (`DrawTrumpMargin`, 0.5,
   arena `drawtrump=X`): in my own contract, while the opponent may hold trumps, I lead a safe trump when it costs at
   most the margin. In 8 bot matches: draw changed 15 moves, safe 1 (the search rarely leads them anyway). Arena
   (GitHub, hands, `play=100,bid=40`, 10000 pairs) vs `safetrump=0,drawtrump=0`: **+0.01 ± 0.09** — no effect between
   bots; kept on (asked for by the owner, no harm; the gain is expected against people). Review: `TrumpRule` "safe" / "draw".
10. Margins measured from the best move (`StrictMargins`, arena `strict=1`, default off until the league shows it): the
   play rules above run one after another (tie → hide → safe → draw → keep / spare), and in the old chain each one
   compares its card with the move the previous rule chose, so the losses add up (with all of them on, up to the sum of
   the margins). Strict: every rule compares with the arithmetic best. `CheapDiscard` is arena only (`Clamped()` turns it
   off for the server, it is not in the settings tab). With `HumanOpponent` the two opponent thresholds are unused (hidden
   in the tab), `PointsWhenDecided` needs `MatchAware`, `DiscardTemperature` needs `PlayInference`, `InfoSetMaxWorlds`
   needs `InfoSetTricks`. The InfoSet endgame (exact) goes through `HideMargin` only: the tie and trump rules correct the
   sampled search (noise, strategy fusion) and the exact search has neither. Tried 2026-12-19 to send its values through all
   the rules: game R2L4HQ, hand 2, trick 8 — 9♦ better than A♦ by 0.0014, the tie rule played the "cheaper" ace, then the
   hide rule did the same (A♦ was in a declared tierce), and the opponent's J♦ took the 9 (−3 points). `HideMargin` applies
   only while the opponent still has a choice (2+ cards). `VoidTrumpControl` needs
   `KeepLastTrumpMargin` or `SpareTrumpMargin` (noted in the tab).
11. Audit of setting interactions (2026-12-19, branch `bot-settings-audit`; arena keys in brackets):
   - `ForcedBidInference` (on, `forcedinf`): forced words are not read as strength — the dealer's take of an offered jack after
     the elder passed tells nothing; its forced round-2 choice only that the named option was its best.
   - `NoTrumpPassInference` (on, `ntpass`): a round-2 pass is read against the best of the suits AND "бой" (when allowed).
     With `HumanOpponent` the opponent's round-2 trump in the pass model is now `HumanBid.BestChoice` (was the soft model's).
   - `ThresholdsInInference` (off, `thrinf=1`): past bids are read with `OpponentTake/ChooseThreshold` instead of the fixed
     5.5 / 5 (round 1 pass / take) and 5.5 / 4.5 (round 2 pass / choose).
   - `QuietDeclarations` (on, `quietinf`): the declaration weight (`DeclarationTrust`) no longer counts a combination the
     dealer was allowed to keep quiet (mine outrank it, the rule of `NotHeldBySilence`).
   - `ScaledMargins` (off, `scaled=1`): with `MatchAware` every margin (bid, "бой" follower, tie, hide, safe / draw, keep /
     spare) is multiplied by `MarginScale` = the local value of one hand unit in `Worth` (win-chance slope between "I win a
     16-unit hand" and "the opponent does", times `UnitsPerChance`, plus `PointsWeight`): ~1 at the start, more near the
     target, less when decided, so a margin means the same number of hand units at any score.
   - `NoTrumpFollowerMargin` is also taken off my own later "бой" in the value of a round-1 pass of the dealer.
   - `VoidTrumpControl` uses the card map: no trump of the opponent's or unknown (also "did not trump a suit it lacked").
   - The play explanation names `TieMargin` only when the tie rule made the final choice.
   - `HumanBot` plays with the user's `ExpertOptions` (`ExpertOptions.ToHumanBot`, `Bots.Create("human", …)`) and the server
     shows its live notes; the arena builds `expert` / `human` from `ExpertOptions.Default` (`BotSpec.Expert()`), so the
     arena and the site cannot drift apart; `human` takes every expert key.
   - `MatchAware` falls back to hand units when `MatchOdds.Supports(rules)` is false (not tens, target over 301).
   - Arena (GitHub, commit b191ef1, base `expert:play=100,bid=40`, target 51, all combinations, "бой" on): hands mode,
     4002 pairs each (runs 50480335716) — on vs off: `forcedinf` +0.003 ± 0.148, `ntpass` +0.011 ± 0.148, `quietinf`
     −0.010 ± 0.147; `thrinf=1` vs off −0.005 ± 0.148; match mode, 2000 pairs (run 50480338488) — `scaled=1` vs off
     −0.044 ± 0.118 units/hand, match wins 50.1% ± 0.9%. All neutral: bot against bot the inference fixes rarely change a
     decision (they model how the OPPONENT bids, which matters against people), the defaults stay (inference fixes on,
     `thrinf` and `scaled` off).
   `MatchOdds` outcome tables (`MatchOdds.ProfileOf`): all combinations; without 100 and fours; all combinations without
   "бой" (2026-12-20, GitHub run 50606557567, 12000 first hands, elder +0.89 units on average). Not done yet: "no
   combinations" (uses the default table).
12. Exact weights (2026-12-23, both off: arena, 8000 pairs in mode split, `allhands` +0.001 ± 0.025, `bidexact` +0.015 ± 0.017, see `tournament.md`, "Exact weights"):
   - `ExactBidReading` (`bidexact=1`): the opponent bid with 6 cards, an imagined hand has 9. The old reading multiplies the strength of all 9 by 6/9,
     which also cuts the offered card (known for certain) and is wrong when the opponent took it (then 8 cards are unknown). Now the likelihood is
     averaged over every choice of the first 6 (84, or 28 when it took the card), the offered card in full (`BidReader`: packed sums + lookup, no
     measurable time). Tests: `PossibleHandsTests`.
   - `AllHands` (`allhands=1`): when the card map leaves no more possible opponent hands than `PlaySamples`, each is solved once with its exact weight
     instead of random draws with repeats (no sampling noise, never more work). The trump / tie rules still apply (it is not the InfoSet search).
   - How much the reading tells (mean log of weight of the true hand / mean weight of random hands consistent with the taken card, start of play; higher
     is better; 600 hands bid by `human`, 200 by `expert`, throwaway tool): soft model 0.116 → 0.113 (gain −0.003 ± 0.008) and 0.061 → 0.064
     (+0.002 ± 0.013): **no gain from the exact average alone**, the soft sigmoids hide the difference. With `humanopp=1` against `human` bidding
     0.160 → **0.186** (+0.026 ± 0.023), clearly more than the soft model's 0.116. So the model of WHO bids matters more than the
     arithmetic; the candidate against people is `humanopp=1,bidexact=1`. `human` bids by the very rule that model knows, so this is the best case.
   - **On real people** (2026-12-23, throwaway tool over the stored matches without hints, SQL Server): 1090 hands of people at the start of play, the same
     measure over the possible hands. The `HumanBid` rule was fitted on 2026-12-17, so only the 694 hands since 2026-12-18 are a fair test:
     soft model (default) 0.086, `thrinf=1` 0.086, `bidexact=1` 0.086, `humanopp=1` 0.096 (gain +0.010 ± 0.022), **`humanopp=1,bidexact=1` 0.130
     (gain +0.045 ± 0.015)**; the log-loss of single cards and of trumps improves too (+0.034 ± 0.014, +0.023 ± 0.010). The two options only work together:
     the sharp human threshold needs the exact 6-card average. Mostly the owner's hands (560, +0.052 ± 0.015; `HumanBid` agrees with 96% of 462 new round-1
     bids); two other people (71 and 63 hands, agreement 82% and 67%): +0.009 ± 0.064 and +0.018 ± 0.060, no gain and no harm seen.
     It measures the reading of the hand, not strength; against bots the pair is neutral (−0.006 ± 0.056).
   - Local arena (`play=60,bid=12`, split, ~120 deals only, no conclusion on strength): `bidexact` changed 2 deals (1.7%), `allhands` 15 (12%), +0.10 ± 0.24.
Declares the most valuable non-overlapping set (`Bots.BestDeclareAction`); shows only when its combination can win;
always announces Belote (mandatory by the rules since 2026-12-19). Concedes (`Bots.SafeConcedeAction`, expert and greedy) only when that changes no score: it took
the trump, the hand is lost for certain (`Bots.ContractCertainlyLost`: even all cards left in play could not beat the
opponent), it has a trick (no capot given away) and — only with `BeloteMandatory` off — cannot announce Belote any more (a mandatory one is said automatically on conceding and counts in `ContractCertainlyLost`). Inference over overlapping combinations takes the closest of all ways to declare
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

## Human style (`HumanBot`, bot name `human`, arena `human` / `expert:humanopp=1`)

Fitted to real bids (2026-12-17; the fit tools were throwaway projects in the session scratchpad): 295 round-1 bids of the site
owner against the expert (79 stored matches, SQL Server) + 50 of a Totogaming player (recorded replays). `HumanBid`: strength
J 3, 9 3, A 2, 10 1, K 2, Q 2 summed over the trump suit with the offered card, **take from 6** — agrees with the owner in 96% of
round-1 bids (5-fold cross-validation over all data 92.5%; the greedy rule J4/9:3/A2 gets 86%, the expert's own bidding 76%).
The Totogaming player is more aggressive (threshold ≈ 4, 82% on his 50 bids): two different people, so the rule is the owner's.
Round 2 has only 50 bids: best named suit by the same strength (the offered card in hand costs 1, people mostly name a suit
without it; "бой" = 2 per ace + 1 per ten), the elder passes below 7 (exact option 62%, pass-or-choose 78%) — thin data.
`HumanBot` bids by this rule (no sampling) and plays / declares like the expert. `ExpertOptions.HumanOpponent`
(arena `humanopp=1`): the expert's model of how the opponent bids (likelihood of its pass / take / choice, and its answer to
my pass) follows this rule with a sharp threshold instead of the soft greedy one; to be accepted only if the arena shows it
**against `human`** (the opponent that really bids like that): `expert:humanopp=1` vs `human`, and `expert` vs `human`.

