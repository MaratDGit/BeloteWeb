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

### Round 2 / 3 (2026-12-17, match mode, all combinations, "бой" on, `B = expert:play=100,bid=40`, `H = human:play=100,bid=40`, `C = B,infer=1,humanopp=1,hide=0.3,infoset=3,strict=1`)

R2: target 51, 2000 pairs, seeds from 200001, [run 50107564263](https://github.com/MaratDGit/BeloteWeb/actions/runs/50107564263).
R3: target 101, 1500 pairs, seeds from 300001, [run 50107571116](https://github.com/MaratDGit/BeloteWeb/actions/runs/50107571116).
Paired against B's own line (same opponent, same seeds), units per hand and match wins:

| A | vs | R2 (51) units | R2 wins | R3 (101) units | R3 wins |
|---|---|---:|---:|---:|---:|
| `infer=1` | B | +0.067 ± 0.059 (z 2.2) | +0.5% ± 0.6% | +0.034 ± 0.063 | −0.1% ± 0.9% |
| `hide=0.3` | B | +0.127 ± 0.093 (z 2.7) | +1.3% ± 0.9% | −0.025 ± 0.097 | −1.1% ± 1.3% |
| `infoset=3` | B | +0.087 ± 0.115 | +0.4% ± 1.1% | +0.042 ± 0.111 | −0.2% ± 1.4% |
| `humanopp=1` | B | −0.003 ± 0.092 | +0.0% ± 0.8% | −0.046 ± 0.092 | −1.2% ± 1.2% |
| `strict=1` | B | **0 ± 0** (identical moves) | 0 | 0 ± 0 | 0 |
| C | B | +0.094 ± 0.133 | +0.7% ± 1.2% | +0.021 ± 0.121 | −1.3% ± 1.5% |
| `match=0` | B | +0.188 ± 0.080 (z 4.6) | **−1.3% ± 0.8%** | +0.035 ± 0.069 | **−2.0% ± 1.0%** |
| C | H | −0.041 ± 0.122 | −0.3% ± 1.1% | +0.072 ± 0.106 | −0.6% ± 1.4% |
| `humanopp=1` | H | −0.074 ± 0.087 | −0.5% ± 0.8% | +0.045 ± 0.080 | +0.2% ± 1.1% |

B against H: 51 +0.69 ± 0.15 units, 56.2% ± 1.1% of matches (Elo +43); 101 +0.73 ± 0.12, 58.1% ± 1.3% (Elo +57).

Decisions: `match=1` (MatchAware) **stays**: it gives up points per hand but wins more matches (significant at both
targets): the right trade, the matches are what counts. `strict=1` never changed a move at default margins (the cascade
needs `hide` + a trump rule together): harmless, no value. `infer=1` is the only option positive at both targets
(small, z 2.2 / 1.0 in units, ±0 in wins). `hide` and `humanopp` flip sign between 51 and 101: noise. The combination C is
not better than its parts. Options do not move match wins beyond ±1%: **play options are settled; samples are what is left.**

### Round 4 (2026-12-17, sample grid in match mode, `expert` = 400/120)

R4: target 51, 1000 pairs, 8 shards, seeds from 400001, [run 50129664440](https://github.com/MaratDGit/BeloteWeb/actions/runs/50129664440) (2 h 40 min).
Paired against `expert | expert` on the same seeds:

| A (play / bid samples) | units/hand | z | match wins | ms per move |
|---|---:|---:|---:|---:|
| 1600 / 480 | **+0.273 ± 0.150** | +3.6 | +1.4% ± 1.3% | 822 |
| 800 / 480 | +0.161 ± 0.154 | +2.0 | +0.8% ± 1.3% | 743 |
| 800 / 240 | +0.107 ± 0.145 | +1.4 | +0.5% ± 1.3% | 441 |
| 1600 / 240 | +0.105 ± 0.144 | +1.4 | +0.5% ± 1.4% | 540 |

Both sample counts matter and add up: more bid samples (480 vs 240) about +0.06 to +0.17, more play samples (1600 vs 800)
about +0.0 to +0.11. 1600/480 is the strongest line of the whole tournament so far (4× slower than the default).

R4b: target 101, 800 pairs, 8 shards, seeds from 500001, [run 50129671274](https://github.com/MaratDGit/BeloteWeb/actions/runs/50129671274).
Paired against `expert | expert`: 1600/480 −0.005 ± 0.121 units, −1.2% ± 1.6% wins; 800/480 +0.052, −0.8%; 800/240
−0.027, −1.9%; 1600/240 −0.061, −1.4%. **The R4 gain does not repeat at 101**: no sample count wins more matches.

### Round 5 (2026-12-18, game modes, hands mode, 1000 pairs each, 4 shards, seeds 600001 + 10000 per mode)

Matchups `C* = expert:play=1600,bid=480,infer=1`, `P = expert:play=1600,bid=480`, and `expert` (400/120), each against
`expert`. Paired against `expert | expert` on the same seeds, units per hand (± about 0.17–0.24):

| combinations | "бой" | C* | P | C* − P |
|---|---|---:|---:|---:|
| all | on | +0.270 (z 2.2) | +0.251 (z 2.2) | +0.02 |
| all | off | +0.129 | +0.072 | +0.06 |
| no4 | on | +0.040 | −0.065 | +0.11 |
| no4 | off | +0.086 | −0.103 | +0.19 |
| no100 | on | −0.067 | −0.113 | +0.05 |
| no100 | off | +0.106 | +0.094 | +0.01 |
| none | on | +0.176 (z 1.9) | +0.080 | +0.10 |
| none | off | +0.083 | +0.109 | −0.03 |
| **mean of 8** | | **+0.10** | **+0.04** | **+0.06** |

Runs: [all/on](https://github.com/MaratDGit/BeloteWeb/actions/runs/50161772733), [all/off](https://github.com/MaratDGit/BeloteWeb/actions/runs/50161779058),
[no4/on](https://github.com/MaratDGit/BeloteWeb/actions/runs/50161785531), [no4/off](https://github.com/MaratDGit/BeloteWeb/actions/runs/50161791694),
[no100/on](https://github.com/MaratDGit/BeloteWeb/actions/runs/50161797265), [no100/off](https://github.com/MaratDGit/BeloteWeb/actions/runs/50161802642),
[none/on](https://github.com/MaratDGit/BeloteWeb/actions/runs/50161807958), [none/off](https://github.com/MaratDGit/BeloteWeb/actions/runs/50161813693).
C* is positive in 7 of 8 modes but significant in none alone; `infer=1` is better than without in 7 of 8 modes. No game
mode makes the samples clearly worth 4× the time.

### Round 6 (2026-12-18, confirmation on fresh seeds, match mode, 1500 pairs, 10 shards)

Matchups `C* | expert ; expert:infer=1 | expert ; expert | expert`, paired against `expert | expert`.

R6 target 51, seeds from 700001, [run 50180571950](https://github.com/MaratDGit/BeloteWeb/actions/runs/50180571950):
C* +0.098 ± 0.125 units (z 1.5), match wins +0.5% ± 1.1%; `expert:infer=1` +0.000 ± 0.066, +0.1% ± 0.6%.

R6 target 101, seeds from 800001, [run 50180577016](https://github.com/MaratDGit/BeloteWeb/actions/runs/50180577016):
C* +0.076 ± 0.092 units (z 1.6), match wins +1.0% ± 1.2%; `expert:infer=1` +0.023 ± 0.059, +0.7% ± 0.8%.

## Summary (2026-12-18)

- **No setting passes the acceptance rule** (95% interval of the gain above zero, confirmed on fresh seeds): the defaults
  stay. The current `expert` is already at a plateau: options move a hand by < 0.1 units and matches by < ±1%.
- **Best candidate: `play=1600,bid=480,infer=1`.** Positive almost everywhere (R4 51 +0.27, R5 7 of 8 modes, mean +0.10;
  R6 51 +0.10, 101 +0.08 units; match wins +0.5% / +1.0%), but never confirmed alone, not at 101 in R4b, and 4× slower
  (≈ 0.85 s instead of 0.2 s per move on one thread). A possible "strong" level for the site, not a new default.
- **`infer=1` (PlayInference)**: small, consistent lean (+0.0 to +0.07 units, +0.1% to +0.7% wins); costs nothing.
  Candidate for a default after one larger run.
- **`match=1` stays** (proven: −1.3% / −2.0% match wins without it). `strict` never changes a move at default margins.
  `hide`, `infoset`, `humanopp`, thresholds, margins: noise.
- The base bot beats `human` (the owner's bidding style) by +0.7 units per hand, 56–58% of matches.
- Next gains must come from new methods (the learned bidding evaluator, `Belote.Learn`), not from these switches.

## Knockout of 100 candidates (run 2026-12-18..21)

Owner's request: 100 bots with different settings (internal only, never in the UI or the settings popup), a knockout
bracket where each match is 1000 games, many matches in parallel, the loser leaves; one champion that beats bots and
people by numbers, not by luck.

**What the stored human games say** (SQL Server `BeloteWeb`, 102 matches of the owner against the expert, replayed with
the engine; throwaway analyzer in the session scratchpad):
- The expert now wins **65 of 102 matches (64%)**, +1.3 ± 1.2 units per hand (the first 21 matches, before the bidding
  work of 2026-12-15..17: human 13 : 8; since then 24 : 57).
- Round-1 bids of the person follow `HumanBid` (take from strength 6) in **361 of 377 (96%)**: never a take below 5, 2 of 89
  at 5, 54 of 65 at 6, all from 8. Round 2 (68 bids): 76% pass-or-choose agreement.
- Every bidding category of the expert is positive now (units of the hand, contractor's side): round-1 take +4.9 (n 158),
  round-2 choice without the offered card +3.8 (n 72, it was −4.7 on 2026-12-15), with it +5.7 (n 30), "бой" with the card
  +4.4 (n 14), "бой" without it −5.5 (n 4). Contracts made: expert 81%, person 79%; the expert plays 61% of the contracts.
- Consequence for the candidates: half model the opponent as this person (`humanopp=1`), the rest vary the soft model's
  thresholds around it (`take` 4.5–6.5, `choose` 4.5–7.5); `margin` −0.25…1.5; and `human` stays in the final check.

**Candidates** (`Belote.Arena --candidates 100 --seed 20261218`, `tools/Belote.Arena/Candidates.cs`): K000 = the current
defaults, K001 = `infer=1`, K002–K099 random: `margin`, `humanopp` or `take`/`choose`, `infer` + `temp` (60%), `tie` (50%),
`hide` (60%), `keeptrump`, `sparetrump`, `safetrump`, `drawtrump` (each off in 20%), `strict` (30%), `smartdecl` (50%),
`infoset` 2/3/4 (50%). Fixed: samples 400 / 120 for every bot (more samples are known to win, so equal samples compare the
rules, not the thinking time), `match`, `decided`, the hard inferences, `pass`. The `id=K…` key is a name only.

**Bracket** (`tools/Belote.Arena/Knockout.cs`, workflow **Actions → Arena** with input `knockout=start`, `.github/workflows/arena.yml`; started with `gh workflow run arena.yml --ref claude-agent -f knockout=start -f mode=match -f pairs=500 -f seed=20261218`): match mode,
target 51, all combinations, "бой" on. Seeded draw, 100 → 50 → 25 → 13 → 7 → 4 → 2 → 1 (byes to the most convincing
winner). A match starts with 500 pairs = 1000 games (duplicate: every seed twice, seats swapped). Winner = match wins
beyond |z| ≥ 2.36, else units per hand beyond it; otherwise a statistical tie: the match goes on with twice the pairs on
new seeds (1000, 2000, 4000 pairs). 2.36 is Pocock's bound for four looks, so the repeated looks keep a wrong call at 5%.
A tie still open at 4000 pairs (8000 games) goes to the larger estimate and is marked "tie at the cap": those two are equal
within about ±0.13 units per hand / ±1% match wins. The champion then plays 4000 pairs each against `expert` (the current
defaults), `human` and `greedy`; adopted as the default only if the interval against `expert` is above zero (AGENTS.md).

**Expectation (honest)**: 1000 games detect only differences above about 0.36 units per hand or 2.6% match wins; every
option measured so far moves a bot by less than 0.1 units and 1% (rounds 1–6). Clearly bad candidates fall in 1000 games;
most matches between reasonable ones will need 4000 pairs and many will end "tie at the cap". The bracket then finds a
bot that is not worse than the others, and the gauntlet says by how much it beats the default.

**Cost** (GitHub's 4-core runners, about 8–10 s per pair in match mode at 400 / 120; public repository: no charge, up to 20
jobs at once): 99 matches × 500 pairs ≈ 125 runner-hours if every match were decided at once; realistically 500–750
runner-hours (most matches extended), at most ≈ 1000; plus the gauntlet ≈ 25. Wall time ≈ 1–2 days (≈ 50 h at most);
the workflow starts every next stage itself, a stopped stage resumes with `knockout` = the id of the last run whose `decide` job finished.

**Results** (finished 2026-12-21 04:36 UTC, 62 h wall, 35 self-dispatched stages from
[run 50310669987](https://github.com/MaratDGit/BeloteWeb/actions/runs/50310669987) to
[run 50719584028](https://github.com/MaratDGit/BeloteWeb/actions/runs/50719584028); full tables in its `knockout-state`
artifact, `summary.md`). 99 matches, 324 500 pairs (649 000 games) plus 12 000 pairs in the gauntlet. One job hit a GitHub
503 at checkout (stage 2); its seeds were replayed by the next stage. Stages 2.. ran on commits with `voidctl` / `ntmargin`
added (both off by default and in every candidate, so no candidate changed).

- As expected, mostly ties: **55 of 99 matches went to 4000 pairs and ended "tie at the cap"**; only 9 were decided in the
  first 1000 games (clearly bad settings, e.g. K010 −0.44, K074 −0.37, K067 −0.33 units per hand).
- K000 (the defaults) beat K006 (+0.16, decided) and lost K063 at the cap (−0.03 ± 0.08, a tie). K001 (defaults +
  `infer=1`) reached the semi-final (beat K028 +0.18, K088 +0.21, K029 +0.19, all decided).
- **Champion K022** won 7 rounds: K050 +0.19, K026 +0.16, K052 +0.15 (decided), K018 +0.04 (cap), K084 +0.09 (decided by
  match wins), K038 +0.10 (decided), final K055 +0.07 ± 0.07 (cap).
  `expert:margin=0.96,take=5.85,choose=4.57,infer=1,temp=3.68,keeptrump=1.83,sparetrump=0,safetrump=0.47,drawtrump=0,infoset=4`
  (against the defaults: higher bid margin 0.96 vs 0.5, soft opponent model take 5.85 / choose 4.57 vs 5.25 / 5.0, play
  inference on, keep the last trump longer, never spare / draw trumps by margin, exact endgame search from 4 tricks).
  Same speed as the default (≈ 200 ms per move).

Gauntlet (4000 pairs each, fresh seeds 109 000 000+, so no selection bias):

| K022 against | units per hand (95%) | match wins (95%) | z units / wins |
|---|---:|---:|---:|
| `expert` (defaults) | **+0.086 ± 0.069** | 50.3% ± 0.6% | +2.4 / +1.1 |
| `human` | +0.840 ± 0.103 | 56.6% ± 0.8% | +16.0 / +17.0 |
| `greedy` | +4.406 ± 0.119 | 76.5% ± 0.8% | +72.8 / +65.3 |

Conclusion: K022 meets the AGENTS.md rule against the defaults (units interval +0.017…+0.155, above zero), but the gain
is small and match wins are not significant; against `human` it is about +0.1 units per hand better than the base bot's
earlier +0.7–0.77 (round 1b / summary), within the noise of those runs. 100 random settings did not find a large jump: as
in rounds 1–6, the next real gains must come from new methods. Adoption as the default: pending the owner's decision.

## Exact weights and "Версия 1" against K022 (2026-12-23, mode split)

[Run 51319782001](https://github.com/MaratDGit/BeloteWeb/actions/runs/51319782001), commit 94c3e53, first hands at 0:0, target 51, all combinations, "бой" on,
seeds from 120000001, 8000 pairs each. Base = `expert:play=400,bid=120` (the defaults).

| A | B | A − B units/hand (95%) | deals played differently |
|---|---|---:|---:|
| base + `allhands=1` | base | +0.001 ± 0.025 | 17.2% |
| base + `bidexact=1` | base | +0.015 ± 0.017 (z 1.7) | 5.1% |
| base + `humanopp=1,bidexact=1` | base | −0.006 ± 0.056 | 20.8% |
| "Версия 1" of the site | K022 | +0.020 ± 0.079 (z 0.5) | 93.7% |

- No option passes the acceptance rule: `allhands`, `bidexact`, `humanopp` stay off by default. The mode does its job: ± 0.02–0.06 instead of ± 0.15 at 4000 pairs before.
- **"Версия 1" and K022 are equal per hand** (within about −0.06…+0.10), although "Версия 1" takes about 6 times longer per move (1.24 s against 0.21 s on one
  thread of GitHub). Its bidding is more careful (47% : 53% of the contracts, made 77.2% : 75.8%), which gains nothing: deals that first differed in the bidding
  (14%) +0.06 ± 0.46; same final contract (89%) +0.03 ± 0.06, so 4 times the samples show no gain in card play either.
- Not covered: match wins and scores near the target (`scaled=1`, match awareness only matter there), and people as opponents.
- "ms per decision" of progress files merged on another system is wrong (ticks of the machine that played: GitHub's are 100 times finer than Windows'); the run page is right.
