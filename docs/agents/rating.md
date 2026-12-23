# Rating an opponent by decisions, not by results

Owner's wish (2026-12-23): a lost or won match does not say whether the opponent is strong. All three stages are done: the measure and its check (1),
every saved own game rated and shown in «Партии» (2), a card per opponent and a mark in «Столы тото» (3).

**Measure.** `DecisionJudge` values every option of a decision with the strong bot from the player's own `PlayerView` (nothing the player could not know).
Loss = best option minus the chosen one, in units of the hand (match chance on the unit scale: `MatchAware`). Two independent valuations are crossed
(one picks the best, the other measures it), else sampling noise alone would look like mistakes. Forced moves, declaring and showing are not judged.
Loss per hand is the player's level (0 = the strong bot). Cards (luck) = real result per hand minus the difference of the losses.

**Recorded hands.** `LivePosition.Steps` turns a finished hand into engine positions; it needs all 9 cards of both, so hands with thrown cards are left out.
The opponent's first 6 cards are not seen: `PossibleSixes`, 8 random ones, weighted by exp(-loss), since a sensible bid is likelier with cards that make it
sensible. Unweighted, even the strong bot "lost" 1.34 a hand by bidding. Weighted it is about 0, but the measure is lenient: it finds only about a
quarter of the bidding losses (greedy 0.32 of 1.15). So an opponent's rating rests on the card play.

**Control** (`dotnet run -c Release --project tools/Belote.Rate -- control --hands 100`, rules of the other site: to 51, no 100, no fours, no «бой»; opponent = expert, each deal twice):

| Player | Hands | Loss per hand | Predicted result vs expert | Real result vs expert |
|---|---|---|---|---|
| expert | 200 | -0.04 ± 0.15 | -0.0 | +0.3 ± 1.8 |
| mix10 (10 % random moves) | 120 | 1.40 ± 0.68 | -1.5 | -1.7 ± 2.4 |
| human (`HumanBot`) | 200 | 1.43 ± 0.47 | -1.5 | -0.7 ± 1.8 |
| mix25 | 120 | 3.28 ± 0.97 | -3.3 | -3.5 ± 2.4 |
| greedy | 200 | 6.06 ± 0.83 | -6.0 | -4.0 ± 1.7 |
| random | 200 | 10.79 ± 1.25 | -10.6 | -11.1 ± 1.3 |

The order is right and the loss predicts the result (greedy a little too harsh). The expert's 0 is partly by construction: it is judged by itself.

**The owner's 13 games of 2026-12-22** (`games src/Belote.Server/data`, 62 hands): opponents 1.94 ± 0.97, the owner 0.10 ± 0.59 (hints of this bot may have been on, so
that is no independent yardstick). Opponents by loss per hand: five at 3.0 to 5.0, eight at about 1 or less, one match each. The spread of one hand is about 3.8, so one match (5 hands) is
known to ± 3.4 only, 25 hands (5 matches) to ± 1.5: the rating must be collected by ID and shown with its certainty.

**Limits.** A card played by the site when the time ran out counts as the player's. Losses near the end of a match are on the match-chance scale and can be large (-13).

**On the site (stage 2).** `RatingService` rates the people's own saved games (old ones too, newest first) one at a time on one lowest-priority thread, with
100 card / 30 bid samples; it pauses while any table is on the air. `RatingStore` keeps the judged hands in `data/live-ratings.json`; a game is rated again when its
recording grew or `GameRater.Version` was raised (raise it when the measure changes), and forgotten when the recording is deleted. The rules come from the
recording (target; «100», fours and «бой» only when they were seen in the game: `GameRater.RulesOf`). `GameRatingPanel.tsx` shows the losses, what the cards gave
and up to 3 mistakes of 1.5 or more per player; a click opens the moment. Levels by loss per hand: below 1 strong, below 2.5 medium, else weak; none under 3 judged hands.
The levels are first guesses from the control table, not fitted.

**Opponent's card (stage 3).** `GET /api/live/opponents` = `OpponentProfiles.Of` per opponent ID over the person's own saved games (nobody else's). All judged
hands count the same; the margin is the 95 % half-interval, where the measured spread of one hand (3.8) stands for 5 extra hands, so a few equal hands do not
look certain. Certainty: high within ± 1 (about 60 hands, 12 games), medium within ± 2 (about 15 hands, 3 games), else low: the mark then has a «?» and a dashed
border. Style: how often each side takes the contract, how often the opponent then gets more points. The card opens by a click on the ID in «Столы тото», in the
opened game and at the table on the air; its mistakes and games open the recording.

**Next.** Hands watched as a guest need `Steps` without the first 6 cards of either player. Fit the levels when more opponents have 5 and more games.
