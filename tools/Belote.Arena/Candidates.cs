using System.Globalization;
using Belote.Engine;

namespace Belote.Arena;

/// <summary>
/// Candidate settings of the expert for the knockout tournament (<c>--candidates N --seed S</c>): reproducible from the
/// seed, internal to the arena (never stored per user, never in the UI). Every candidate plays with the same samples
/// (400 / 120, the site's strength), so the bracket compares the decision rules, not the thinking time (more samples are
/// known to win, docs/agents/tournament.md R1c / R4). Settings proven or exact stay fixed: match awareness, points when
/// decided, the hard inferences, the pass model.
///
/// The ranges follow the stored human games (102 matches of the owner against the expert, 2026-12-18): people take in
/// round 1 by a sharp strength threshold (6; 96% of 377 bids), so half of the candidates model the opponent as that
/// person (<c>humanopp=1</c>), the others vary the soft thresholds of the bot's own model around it; round-2 choices were
/// the old leak, so the bid margin covers both bolder and more careful bidding.
/// </summary>
public static class Candidates
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>K000 = the current defaults, K001 = the previous tournament's best cheap option (infer=1), then random ones.</summary>
    public static List<string> Generate(int count, ulong seed)
    {
        var list = new List<string> { "expert:id=K000", "expert:id=K001,infer=1" };
        var rng = new SplitMix64(seed);
        double U(double min, double max) => min + (max - min) * (rng.Next() >> 11) / (double)(1UL << 53);
        bool P(double p) => U(0, 1) < p;
        string F(double v) => v.ToString("0.##", Inv);

        for (var i = list.Count; i < count; i++)
        {
            var o = new List<string> { $"id=K{i:000}" };
            // Bidding
            o.Add($"margin={F(Math.Round(U(-0.25, 1.5), 2))}");
            if (P(0.5)) o.Add("humanopp=1");
            else
            {
                o.Add($"take={F(Math.Round(U(4.5, 6.5), 2))}");
                o.Add($"choose={F(Math.Round(U(4.5, 7.5), 2))}");
            }
            // Inference from the opponent's discards
            if (P(0.6)) o.Add($"infer=1,temp={F(Math.Round(Math.Exp(U(Math.Log(1.5), Math.Log(10))), 2))}");
            // Play rules (0 = off)
            if (P(0.5)) o.Add($"tie={F(Math.Round(U(0.01, 0.15), 2))}");
            if (P(0.6)) o.Add($"hide={F(Math.Round(U(0.05, 0.6), 2))}");
            o.Add($"keeptrump={F(P(0.2) ? 0 : Math.Round(U(0.2, 2), 2))}");
            o.Add($"sparetrump={F(P(0.2) ? 0 : Math.Round(U(0.05, 0.8), 2))}");
            o.Add($"safetrump={F(P(0.2) ? 0 : Math.Round(U(0.2, 2), 2))}");
            o.Add($"drawtrump={F(P(0.2) ? 0 : Math.Round(U(0.1, 1.2), 2))}");
            if (P(0.3)) o.Add("strict=1");
            if (P(0.5)) o.Add("smartdecl=1");
            var infoset = (int)rng.NextBelow(6); // 0, 0, 0, 2, 3, 4: half without the endgame search
            if (infoset >= 3) o.Add($"infoset={infoset - 1}");
            list.Add("expert:" + string.Join(',', o));
        }
        return list.Take(count).ToList();
    }

    /// <summary>The <c>id</c> of a candidate spec, or the spec itself (e.g. <c>expert</c>, <c>human</c>).</summary>
    public static string Id(string spec)
    {
        var parts = spec.Split(':', 2);
        if (parts.Length == 2)
            foreach (var kv in parts[1].Split(','))
                if (kv.StartsWith("id=", StringComparison.Ordinal)) return kv[3..];
        return spec;
    }
}
