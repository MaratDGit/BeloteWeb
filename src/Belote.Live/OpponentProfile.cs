namespace Belote.Live;

/// <summary>A saved game against the opponent. <paramref name="Won"/>: by the person, null = not known; <paramref name="Rated"/>: its judged hands (null = not rated yet).</summary>
public sealed record OpponentGame(string Game, DateTimeOffset At, bool? Won, LiveGame Recognised, IReadOnlyList<HandRating>? Rated);

/// <summary>One line of the card's history: how the opponent played that game.</summary>
public sealed record ProfileGame(string Game, DateTimeOffset At, bool? Won, int Hands, double? Loss, string? Level);

public sealed record ProfileMistake(string Game, RatedMistake Mistake);

/// <summary>How often a side took the contract of <see cref="Hands"/> hands with a known taker, and how many of those it won by points (of <see cref="Scored"/>).</summary>
public sealed record TakingStyle(int Hands, int Took, int Scored, int Won);

/// <summary>
/// An opponent over all the saved games with it. Losses in units per hand over the judged hands together; <see cref="Margin"/>: the 95 % interval's half;
/// <see cref="Certainty"/>: low | medium | high; <see cref="Luck"/>: what the cards gave the person per hand.
/// </summary>
public sealed record OpponentProfile(string Id, int Games, int Won, int Lost, int Hands, double? Loss, double? Play, double? Bid, double? Margin,
    string? Level, string? Certainty, double? Luck, TakingStyle Opponent, TakingStyle Me, IReadOnlyList<ProfileMistake> Mistakes, IReadOnlyList<ProfileGame> History);

/// <summary>Puts the rated games with one opponent together (docs/agents/rating.md). Pure.</summary>
public static class OpponentProfiles
{
    /// <summary>The spread of one hand's loss measured on real opponents: it stands for <see cref="PriorHands"/> hands, so a few equal hands do not look certain.</summary>
    private const double HandSpread = 3.8;
    private const int PriorHands = 5, MistakesShown = 5;
    public const double HighWithin = 1.0, MediumWithin = 2.0;

    public static OpponentProfile Of(string id, IEnumerable<OpponentGame> games)
    {
        var list = games.OrderByDescending(g => g.At).ToList();
        var hands = list.SelectMany(g => g.Rated ?? []).ToList();
        var total = GameRater.Combine(hands, list.Sum(g => g.Recognised.Hands.Count));
        double? margin = null;
        if (hands.Count > 0)
        {
            var losses = hands.Select(h => h.Top.Play + h.Top.Bid).ToList();
            var mean = losses.Average();
            var variance = (PriorHands * HandSpread * HandSpread + losses.Sum(x => (x - mean) * (x - mean))) / (PriorHands + losses.Count - 1);
            margin = Math.Round(2 * Math.Sqrt(variance / losses.Count), 2);
        }
        return new(id, list.Count, list.Count(g => g.Won == true), list.Count(g => g.Won == false), hands.Count,
            total.Top?.Loss, total.Top?.Play, total.Top?.Bid, margin, total.Top?.Level,
            margin is { } m ? m <= HighWithin ? "high" : m <= MediumWithin ? "medium" : "low" : null,
            hands.Count > 0 ? total.Luck : null,
            Taking(list, Side.Top), Taking(list, Side.Bottom),
            [.. list.SelectMany(g => (g.Rated ?? []).SelectMany(h => h.Mistakes).Where(x => x.Side == Side.Top).Select(x => new ProfileMistake(g.Game, x)))
                .OrderByDescending(x => x.Mistake.Loss).Take(MistakesShown)],
            [.. list.Select(g =>
            {
                var r = GameRater.Combine(g.Rated ?? [], g.Recognised.Hands.Count);
                return new ProfileGame(g.Game, g.At, g.Won, r.Hands, r.Top?.Loss, r.Top?.Level);
            })]);
    }

    private static TakingStyle Taking(List<OpponentGame> games, Side side)
    {
        int hands = 0, took = 0, scored = 0, won = 0;
        foreach (var g in games)
        {
            var rules = GameRater.RulesOf(g.Recognised);
            foreach (var h in g.Recognised.Hands.Where(h => !h.Partial && h.Taker is not null))
            {
                hands++;
                if (h.Taker != side) continue;
                took++;
                if (LiveResults.HandScore(h, rules) is not { } s) continue;
                scored++;
                if (side == Side.Bottom ? s.Bottom > s.Top : s.Top > s.Bottom) won++;
            }
        }
        return new(hands, took, scored, won);
    }
}
