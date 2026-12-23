namespace Belote.Engine;

/// <summary>
/// How good one decision was. <see cref="Loss"/>: units of the hand given away against the best option (match chance on the
/// unit scale near the end of a match); about 0 = as good as the best, slightly below 0 is noise. <see cref="Range"/>: best
/// minus worst option, i.e. how much was at stake.
/// </summary>
public sealed record DecisionVerdict(string Kind, string ActionId, string BestId, double Loss, double Range);

/// <summary>
/// Judges decisions of any player (person or bot) by what that player could know: the strong bot values every option from the
/// player's own <see cref="PlayerView"/>. Two independent valuations are crossed: the best option is picked by one and measured by the other,
/// so a loss is not made of sampling noise (taking the largest of noisy numbers would always show one). Declaring and showing
/// are not judged, nor are forced moves (null).
/// </summary>
public sealed class DecisionJudge(ulong seed, int playSamples = 200, int bidSamples = 150)
{
    private readonly ExpertBot[] _judges =
        [new(SplitMix64.Derive(seed, 1), playSamples, bidSamples), new(SplitMix64.Derive(seed, 2), playSamples, bidSamples)];

    public DecisionVerdict? Judge(PlayerView view, string actionId)
    {
        var bidding = view.Phase == nameof(MatchPhase.Bidding);
        var options = view.LegalActions.Where(a => bidding
            ? a.Type is ActionTypes.Take or ActionTypes.Choose or ActionTypes.Pass
            : a.Type == ActionTypes.Play).ToList();
        if (options.FirstOrDefault(a => a.Id == actionId) is not { } done) return null;
        if (options.Select(a => a.Card ?? a.Id).Distinct().Count() < 2) return null;
        // Only these options: the bot would otherwise declare, show or give up first and value nothing.
        view = view with { LegalActions = options };
        var values = new Dictionary<string, double>[2];
        for (var i = 0; i < 2; i++)
        {
            if (_judges[i].Decide(view).Explanation?.Options is not { } o) return null;
            values[i] = o.ToDictionary(x => Key(x.ActionId), x => x.Value);
        }
        var chosen = Key(done.Id);
        if (!values.All(v => v.ContainsKey(chosen))) return null;
        double Crossed(int pick, int measure) => values[measure][values[pick].MaxBy(x => x.Value).Key] - values[measure][chosen];
        var mean = values[0].ToDictionary(x => x.Key, x => (x.Value + values[1][x.Key]) / 2);
        var best = mean.MaxBy(x => x.Value);
        return new DecisionVerdict(bidding ? ExplanationKinds.Bid : ExplanationKinds.Play, done.Id,
            options.First(a => Key(a.Id) == best.Key).Id, (Crossed(0, 1) + Crossed(1, 0)) / 2, best.Value - mean.Values.Min());
    }

    /// <summary>A king of trump with or without «Belote» is the same card.</summary>
    private static string Key(string id) => id.Split("+belote")[0];
}
