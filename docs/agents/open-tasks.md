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

2. Live mirror: queue of unsent snapshots in the desktop agent (`LiveReader`). Now, when the agent cannot reach the site
   (`site.LiveAsync` throws), the snapshots of that time are lost: only the current state is sent after the link returns, so the
   recording has a gap (moves missing, tricks guessed from the last-trick zone, `Problems` in the recognition, the game may not be
   «полная»). Wanted: keep every CHANGED snapshot that failed to send (not the 4 s heartbeats), bounded (a few thousand), send them in
   order before the live ones; ideally persist to a file so an agent restart / power cut does not lose them. Needs: the agent sends the
   real time of each snapshot (the server stamps `t` on receipt today, so queued frames would all land in one second in the player),
   so `/api/agent/live` must accept an optional `t`; frames of a game the server already finished by `FinishAfter` (a minute without
   frames) just go on in the same recording (already so). Worth it mainly when the server is remote / behind the Cloudflare tunnel; with a
   local server an outage between agent and site is unlikely (decide with the owner, 2026-12-20). After the change: raise the agent
   `<Version>` and run `scripts/publish-agent.ps1`.

Settled (no longer open): Belote stays with its announcer, but a losing contractor's Belote goes to the opponent (owner, 2026-12-16; the old answer was "stays", flag `ContractorLosesBelote = false`); "бой" only in the second round;
a sequence tie goes to the one declared earlier (the player on move); equal hand totals win for the contractor (owner 2026-12-19, `TieGoesToContractor`; before: a tie lost); Belote only with the first of K+Q; Belote and a
run with the same K / Q both count; both over the target → the higher score wins, exactly 51 is enough; the dealer
forced to choose may name "бой"; concede only on your own move, by either player, an unannounced K+Q of trump is announced
automatically for its holder, the conceder too (owner 2026-12-19; before: the conceder's was lost), a conceder without tricks gives a capot; Belote must be announced (2026-12-19); "Сдаться" loses the whole match.

