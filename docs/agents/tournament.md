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
