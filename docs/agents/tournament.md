# Tuning tournament: the strongest bot settings per game mode

Goal (owner, 2026-12-17): many variants of bot settings and game settings; find the strongest bot settings for every
game mode, by tournament: a variant that beats another clearly goes on to play the next ones. All runs on GitHub only
(**Actions → Arena**, branch `claude-agent`, `.github/workflows/arena.yml`), never long runs on the dev machine.

## Method

- Opponents: `expert` (the current defaults, the anchor), `human` (bids like the owner, plays like the expert: the
  measure for bidding settings), `greedy` (a check that nothing got weaker against a simple player).
- Bidding settings are tuned against `human`; play settings against `expert`, then checked against `human`.
- Speed: screening rounds use `play=100,bid=40` (about 4× faster); the number of samples is its own ladder from 50 to
  2000 (`play`) and 20 to 800 (`bid`).
- Game modes: target 51 and 101 (match mode: the length of the match matters), combinations all / no4 / no100 / none,
  "бой" on / off. Hands mode (one hand per game) is the cheapest, low-noise screen; match mode decides.
- Rounds: (1) one change at a time against the base; (2) value grids for what moved; (3) the winners combined, tested
  in pairs against each other; (4) the champion and its neighbours over the game modes; (5) confirmation on fresh seeds
  (other `seed`), full samples, and only then new defaults (95% interval above zero, AGENTS.md).
- Every matchup plays the same seeds, so the ratings of one round are comparable.

## Rounds

(results are added here after each run: inputs, link to the run, table, decision)

### Round 1 (2026-12-17, hands mode, target 51, all combinations, "бой" on, seeds from 100001, base `B = expert:play=100,bid=40`)

**R1a: one option at a time against B** (4000 pairs each, [run 50077155797](https://github.com/MaratDGit/BeloteWeb/actions/runs/50077155797)).
A − B units per hand, 95% ± 0.14 for every line: `infer=1` +0.09, `hide=0.3` +0.06, `infoset=3` +0.06, all trump rules
off +0.05, all inference off +0.05, `margin=0` +0.05, `strict=1` +0.03, `smartdecl=1` +0.03, `take=6` +0.03,
`take=4.5` +0.03, `tie=0.02` +0.02, `margin=1` −0.01, `humanopp=1` −0.01. **Nothing significant** (|z| ≤ 1.2); 11 of 13
lines lean the same way because all matchups share the seeds and B (common luck), so the spread between lines is
smaller than each interval.

**R1b: bidding against `human:play=100,bid=40`** (4000 pairs each, [run 50077162107](https://github.com/MaratDGit/BeloteWeb/actions/runs/50077162107)).
B beats human by **+0.77 ± 0.19** units per hand (takes 62% of contracts vs 38%). Paired over the same seeds against
B's own line (much sharper): `humanopp=1,margin=0` +0.05 ± 0.09, `humanopp=1,margin=1` +0.03 ± 0.09, `humanopp=1`
+0.03 ± 0.08, `take=6` +0.00 ± 0.02, `margin=0` −0.01 ± 0.05, `take=4.5` −0.02 ± 0.04, `margin=1` −0.03 ± 0.05.
**Nothing significant**; `humanopp` leans positive against the opponent it models.

**R1c: sample ladder** (2000 pairs each, [run 50077167618](https://github.com/MaratDGit/BeloteWeb/actions/runs/50077167618); `expert` = 400/120).
800/240 vs 400/120 **+0.18 ± 0.15 (z +2.3)**; 1600/480 vs 800/240 +0.11 ± 0.14 (z +1.6); 2000/800 vs 1600/480 −0.12 ± 0.11
(z −2.1); 2000/800 vs 400/120 +0.08 ± 0.15; 400/120 vs 200/80 +0.13 ± 0.17; 200/80 vs 100/40 +0.01; 100/40 vs 50/20 +0.07.
Ratings (400/120 = 0): 1600/480 +0.24, 800/240 +0.15, 2000/800 +0.10, 200/80 −0.13, 100/40 −0.14, 50/20 −0.22.
Time per move on a runner (one thread): 100/40 66 ms, 400/120 ~200 ms, 800/240 420 ms, 1600/480 810 ms, 2000/800 1.2–1.4 s.
More samples help up to about 800–1600 (the first significant line of the whole round); 2000/800 is not better
(perhaps noise, perhaps the larger bid sample). Round 4 separates play and bid samples in match mode.

Conclusion so far: in one hand at 0:0 the bot is flat in every switch: the sampled search already finds about the
same moves, the rules change few of them. Gains, if any, must come from match play (51 / 101), the number of samples
(R1c) or new methods.
