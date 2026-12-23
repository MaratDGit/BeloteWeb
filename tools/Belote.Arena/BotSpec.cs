using System.Globalization;
using Belote.Engine;

namespace Belote.Arena;

/// <summary>
/// A bot with settings, written as <c>name</c> or <c>name:key=value,key=value</c>, e.g. <c>expert:play=100,bid=60,margin=0.3</c>.
/// The whole text is the label in reports, so two settings of the same bot can be compared. <c>id</c> is a name only
/// (candidates of the knockout tournament), it changes nothing.
/// </summary>
public sealed record BotSpec(string Label, string Name, IReadOnlyDictionary<string, string> Options)
{
    private static readonly string[] ExpertKeys = ["id", "play", "bid", "margin", "pass", "match", "infer", "temp", "take", "choose", "infoset", "worlds", "decided", "tie", "smartdecl", "cheap", "hide", "belinf", "runinf", "declinf", "kindinf", "nineinf", "keeptrump", "sparetrump", "safetrump", "drawtrump", "voidctl", "ntmargin", "humanopp", "strict", "forcedinf", "thrinf", "ntpass", "quietinf", "scaled", "bidexact", "allhands"];

    private static readonly Dictionary<string, string[]> Known = new()
    {
        ["expert"] = ExpertKeys,
        ["human"] = ExpertKeys, // bids like people, plays with these expert settings
        ["greedy"] = [],
        ["random"] = [],
    };

    public static BotSpec Parse(string text)
    {
        var parts = text.Split(':', 2);
        var name = parts[0].Trim().ToLowerInvariant();
        if (!Known.TryGetValue(name, out var keys))
            throw new ArgumentException($"Unknown bot '{name}'. Known: {string.Join(", ", Known.Keys)}.");
        var options = new Dictionary<string, string>();
        if (parts.Length == 2)
            foreach (var kv in parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = kv.Split('=', 2);
                var key = p[0].Trim().ToLowerInvariant();
                if (p.Length != 2 || !keys.Contains(key))
                    throw new ArgumentException($"Bad option '{kv}' for {name}. Known: {(keys.Length == 0 ? "none" : string.Join(", ", keys))}.");
                options[key] = p[1].Trim();
            }
        return new BotSpec(text, name, options);
    }

    public IBot Create(ulong seed) => Name switch
    {
        "expert" => Expert().ToBot(seed),
        "human" => Expert().ToHumanBot(seed),
        _ => Bots.Create(Name, seed),
    };

    /// <summary>The expert settings: every key not given keeps the site's default (<see cref="ExpertOptions.Default"/>), so the arena and the site never drift apart.</summary>
    public ExpertOptions Expert()
    {
        var d = ExpertOptions.Default;
        return new ExpertOptions
        {
            PlaySamples = Int("play", d.PlaySamples), BidSamples = Int("bid", d.BidSamples), BidMargin = Double("margin", d.BidMargin),
            ModelPass = Bool("pass", d.ModelPass), MatchAware = Bool("match", d.MatchAware), PlayInference = Bool("infer", d.PlayInference),
            DiscardTemperature = Double("temp", d.DiscardTemperature), OpponentTakeThreshold = Double("take", d.OpponentTakeThreshold),
            OpponentChooseThreshold = Double("choose", d.OpponentChooseThreshold), HumanOpponent = Bool("humanopp", d.HumanOpponent),
            InfoSetTricks = Int("infoset", d.InfoSetTricks), InfoSetMaxWorlds = Int("worlds", d.InfoSetMaxWorlds),
            PointsWhenDecided = Bool("decided", d.PointsWhenDecided), TieMargin = Double("tie", d.TieMargin),
            SmartDeclare = Bool("smartdecl", d.SmartDeclare), CheapDiscard = Bool("cheap", d.CheapDiscard), HideMargin = Double("hide", d.HideMargin),
            StrictMargins = Bool("strict", d.StrictMargins), KeepLastTrumpMargin = Double("keeptrump", d.KeepLastTrumpMargin),
            SpareTrumpMargin = Double("sparetrump", d.SpareTrumpMargin), VoidTrumpControl = Bool("voidctl", d.VoidTrumpControl),
            NoTrumpFollowerMargin = Double("ntmargin", d.NoTrumpFollowerMargin), SafeTrumpMargin = Double("safetrump", d.SafeTrumpMargin),
            DrawTrumpMargin = Double("drawtrump", d.DrawTrumpMargin), BeloteInference = Bool("belinf", d.BeloteInference),
            RunInference = Bool("runinf", d.RunInference), DeclarationInference = Bool("declinf", d.DeclarationInference),
            KindInference = Bool("kindinf", d.KindInference), NineInference = Bool("nineinf", d.NineInference), ForcedBidInference = Bool("forcedinf", d.ForcedBidInference),
            ThresholdsInInference = Bool("thrinf", d.ThresholdsInInference), NoTrumpPassInference = Bool("ntpass", d.NoTrumpPassInference),
            QuietDeclarations = Bool("quietinf", d.QuietDeclarations), ScaledMargins = Bool("scaled", d.ScaledMargins),
            ExactBidReading = Bool("bidexact", d.ExactBidReading), AllHands = Bool("allhands", d.AllHands),
        };
    }

    private bool Bool(string key, bool fallback) => Options.ContainsKey(key) ? Int(key, 0) != 0 : fallback;

    private int Int(string key, int fallback) =>
        Options.TryGetValue(key, out var v) ? int.Parse(v, CultureInfo.InvariantCulture) : fallback;

    private double Double(string key, double fallback) =>
        Options.TryGetValue(key, out var v) ? double.Parse(v, CultureInfo.InvariantCulture) : fallback;
}
