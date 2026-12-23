using Belote.Engine;

namespace Belote.Live;

/// <summary>What one side gave away in a hand, in units: by its cards and by its bids (<see cref="DecisionJudge"/>); how many decisions had something at stake.</summary>
public sealed record SideLoss(double Play, double Bid, int Choices);

/// <summary>A decision that cost much. <see cref="Trick"/>: null = the bidding; <see cref="Action"/> / <see cref="Best"/>: the engine's action ids.</summary>
public sealed record RatedMistake(Side Side, int Hand, int? Trick, string Action, string Best, double Loss);

/// <summary>One judged hand; <see cref="Result"/>: units of the bottom player minus the top one's.</summary>
public sealed record HandRating(int Number, SideLoss Bottom, SideLoss Top, int Result, IReadOnlyList<RatedMistake> Mistakes);

/// <summary>A side over the judged hands, per hand. <see cref="Level"/>: strong | medium | weak, null = too few hands.</summary>
public sealed record SideRating(double Loss, double Play, double Bid, string? Level);

/// <summary>
/// A rated game: <see cref="Hands"/> judged of <see cref="Of"/>. <see cref="Result"/> per hand (bottom − top) = the difference of the losses
/// + <see cref="Luck"/> (what the cards gave the bottom player).
/// </summary>
public sealed record GameRating(int Hands, int Of, SideRating? Bottom, SideRating? Top, double Result, double Luck, IReadOnlyList<RatedMistake> Mistakes);

/// <summary>Rates both players of a recorded game by their decisions, not by the result (docs/agents/rating.md). Pure; a hand takes seconds.</summary>
public static class GameRater
{
    /// <summary>Raise it when the measure changes: saved ratings are then worked out again.</summary>
    public const int Version = 1;
    public const double StrongBelow = 1.0, WeakFrom = 2.5, MistakeFrom = 1.5;
    /// <summary>Fewer judged hands say nothing about a level.</summary>
    public const int MinHands = 3;
    private const int SixesTried = 8, MistakesShown = 3;

    /// <summary>The rules the game was played by, as far as it shows: that site's usual games have no «100», no four of a kind and no «бой».</summary>
    public static RuleSet RulesOf(LiveGame game)
    {
        var said = game.Hands.SelectMany(h => LivePosition.Declared(h.Calls).Kinds.SelectMany(k => k)).ToHashSet();
        return new RuleSet
        {
            TargetScore = game.Target ?? 51,
            HundredEnabled = said.Contains(CombinationKind.Hundred),
            FourOfAKindEnabled = said.Contains(CombinationKind.FourOfAKind),
            AllowNoTrump = game.Hands.Any(h => h.TrumpKnown && h.Trump is null),
        };
    }

    /// <summary>Null: the hand cannot be judged (not all cards seen, thrown cards, recognition problems).</summary>
    public static HandRating? RateHand(LiveHand hand, RuleSet rules, ulong seed, int playSamples = 100, int bidSamples = 30)
    {
        if (LivePosition.Steps(hand, rules) is not { } steps || LiveResults.HandScore(hand, rules) is not { } score) return null;
        var judge = new DecisionJudge(seed, playSamples, bidSamples);
        var play = new double[2];
        var bid = new double[2];
        var choices = new int[2];
        var mistakes = new List<RatedMistake>();
        var sixes = LivePosition.PossibleSixes(hand);
        foreach (var step in steps)
        {
            var view = PlayerView.For(step.Before, step.Seat);
            var bidding = step.Before.Phase == MatchPhase.Bidding;
            if (bidding && step.Seat == LivePosition.Top)
            {
                if (JudgeHiddenBid(judge, view, step.ActionId, sixes, seed) is not { } guess) continue;
                bid[step.Seat] += guess;
                choices[step.Seat]++;
                continue; // which bid would have been better is not known without the cards
            }
            if (judge.Judge(view, step.ActionId) is not { } v) continue;
            (bidding ? bid : play)[step.Seat] += v.Loss;
            if (v.Range > 0.5) choices[step.Seat]++;
            if (v.Loss >= MistakeFrom)
                mistakes.Add(new(step.Seat == LivePosition.Bottom ? Side.Bottom : Side.Top, hand.Number, bidding ? null : step.Before.Hand.Tricks.Length + 1, v.ActionId, v.BestId, Math.Round(v.Loss, 2)));
        }
        SideLoss Of(int seat) => new(Math.Round(play[seat], 3), Math.Round(bid[seat], 3), choices[seat]);
        return new HandRating(hand.Number, Of(0), Of(1), score.Bottom - score.Top, mistakes);
    }

    /// <summary>
    /// A bid of a player whose first 6 cards are not known, judged over some of the hands it may have had. A sensible bid is likelier with cards that make
    /// it sensible, so those weigh more: without it even the strong bot would lose 1.3 a hand.
    /// </summary>
    public static double? JudgeHiddenBid(DecisionJudge judge, PlayerView view, string actionId, IReadOnlyList<IReadOnlyList<Card>> sixes, ulong seed)
    {
        var rng = new SplitMix64(seed);
        double sum = 0, weights = 0;
        for (var i = 0; i < SixesTried; i++)
        {
            var six = sixes[(int)rng.NextBelow((ulong)sixes.Count)];
            if (judge.Judge(view with { Hand = [.. six.Select(c => c.Code)] }, actionId) is not { } v) continue;
            var w = Math.Exp(-Math.Max(v.Loss, 0));
            sum += w * v.Loss;
            weights += w;
        }
        return weights > 0 ? sum / weights : null;
    }

    public static GameRating Combine(IReadOnlyList<HandRating> hands, int of)
    {
        if (hands.Count == 0) return new(0, of, null, null, 0, 0, []);
        SideRating Of(Func<HandRating, SideLoss> side)
        {
            var (play, bid) = (hands.Average(h => side(h).Play), hands.Average(h => side(h).Bid));
            return new(Math.Round(play + bid, 2), Math.Round(play, 2), Math.Round(bid, 2), LevelOf(play + bid, hands.Count));
        }
        var (bottom, top) = (Of(h => h.Bottom), Of(h => h.Top));
        var result = hands.Average(h => h.Result);
        return new(hands.Count, of, bottom, top, Math.Round(result, 2), Math.Round(result - (top.Loss - bottom.Loss), 2),
            [.. hands.SelectMany(h => h.Mistakes).GroupBy(m => m.Side).SelectMany(g => g.OrderByDescending(m => m.Loss).Take(MistakesShown))]);
    }

    public static string? LevelOf(double loss, int hands) =>
        hands < MinHands ? null : loss < StrongBelow ? "strong" : loss < WeakFrom ? "medium" : "weak";
}
