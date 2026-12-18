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
    private static readonly Dictionary<string, string[]> Known = new()
    {
        ["expert"] = ["id", "play", "bid", "margin", "pass", "match", "infer", "temp", "take", "choose", "infoset", "worlds", "decided", "tie", "smartdecl", "cheap", "hide", "belinf", "runinf", "declinf", "kindinf", "keeptrump", "sparetrump", "safetrump", "drawtrump", "voidctl", "ntmargin", "humanopp", "strict"],
        ["human"] = ["play", "bid"],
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
        "expert" => new ExpertBot(seed, Int("play", 400), Int("bid", 120)) { BidMargin = Double("margin", 0.5), ModelPass = Int("pass", 1) != 0, MatchAware = Int("match", 1) != 0,
            PlayInference = Int("infer", 0) != 0, DiscardTemperature = Double("temp", 4.0),
            OpponentTakeThreshold = Double("take", 5.25), OpponentChooseThreshold = Double("choose", 5.0), HumanOpponent = Int("humanopp", 0) != 0,
            InfoSetTricks = Int("infoset", 0), InfoSetMaxWorlds = Int("worlds", 400),
            PointsWhenDecided = Int("decided", 1) != 0, TieMargin = Double("tie", 0),
            SmartDeclare = Int("smartdecl", 0) != 0, CheapDiscard = Int("cheap", 0) != 0, HideMargin = Double("hide", 0), StrictMargins = Int("strict", 0) != 0,
            KeepLastTrumpMargin = Double("keeptrump", 1.0), SpareTrumpMargin = Double("sparetrump", 0.3), VoidTrumpControl = Int("voidctl", 0) != 0, NoTrumpFollowerMargin = Double("ntmargin", 0),
            SafeTrumpMargin = Double("safetrump", 1.0), DrawTrumpMargin = Double("drawtrump", 0.5),
            BeloteInference = Int("belinf", 1) != 0, RunInference = Int("runinf", 1) != 0, DeclarationInference = Int("declinf", 1) != 0, KindInference = Int("kindinf", 1) != 0 },
        "human" => new HumanBot(seed, Int("play", 400), Int("bid", 120)),
        _ => Bots.Create(Name, seed),
    };

    private int Int(string key, int fallback) =>
        Options.TryGetValue(key, out var v) ? int.Parse(v, CultureInfo.InvariantCulture) : fallback;

    private double Double(string key, double fallback) =>
        Options.TryGetValue(key, out var v) ? double.Parse(v, CultureInfo.InvariantCulture) : fallback;
}
