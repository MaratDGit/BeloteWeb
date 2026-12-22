using System.Globalization;
using System.Text.RegularExpressions;

namespace Belote.Live;

/// <summary>Who played against the person: the ID (the site's table writes «100382776/1», the ID itself is 100382776), and how it was found ("offer" | "table" | "history").</summary>
public sealed record FoundOpponent(string Id, string How)
{
    /// <summary>The stake of the game; null = not seen.</summary>
    public decimal? Stake { get; init; }

    /// <summary>What the game paid by the site's history: 0 = lost, null = not known (the history was not seen yet).</summary>
    public decimal? Win { get; init; }

    /// <summary>The win after the site's lucky spin multiplied it; null = no spin.</summary>
    public decimal? Spin { get; init; }
}

/// <summary>
/// Finds the opponent's ID of one person's games on the other site from what the hall page shows (<see cref="HallTable"/>); the
/// card table itself names nobody. Sources, both just before the game (then the hall gives way to the card table): the popup that says
/// who joined the person's table, and the person's own row in the hall's table, which names the owner when the person joined.
/// Should the hall stay on the page during the game, the row also corrects the first find. The row needs the person's own ID: told by
/// the person (<see cref="OwnId"/>) or learned from the popups (the owner of the row the joined player is in).
/// Unclear cases give nothing: no ID is better than a wrong one. Pure: time is passed in.
/// </summary>
public sealed partial class OpponentTracker
{
    /// <summary>A game belongs to an offer seen at most this long before it.</summary>
    public static readonly TimeSpan OfferFor = TimeSpan.FromMinutes(2);
    /// <summary>The row of the previous game may still be in the table when the next one starts.</summary>
    public static readonly TimeSpan TableAfter = TimeSpan.FromSeconds(8);

    private readonly Dictionary<string, int> _votes;
    private (string Id, DateTimeOffset At, decimal? Stake)? _offer;
    private (string Name, DateTimeOffset Start, FoundOpponent? Found)? _game;

    /// <param name="votes">what was learned before: possible own ID → in how many offers it owned the table</param>
    public OpponentTracker(IReadOnlyDictionary<string, int>? votes = null) => _votes = votes is null ? [] : new(votes);

    public IReadOnlyDictionary<string, int> Votes => _votes;

    /// <summary>The own ID the person typed in; null = learn it.</summary>
    public string? OwnId { get; set; }

    /// <summary>The person's own ID: the one typed in, or once two offers agree on it.</summary>
    public string? Me
    {
        get
        {
            if (OwnId is not null) return Key(OwnId);
            var top = _votes.OrderByDescending(v => v.Value).Take(2).ToList();
            return top.Count > 0 && top[0].Value >= 2 && (top.Count == 1 || top[0].Value > top[1].Value) ? top[0].Key : null;
        }
    }

    /// <summary>«100382776/1» and «100382776» are the same player.</summary>
    public static string Key(string id) => id.Split('/')[0].Trim();
    private static bool Same(string? a, string? b) => a is not null && b is not null && Key(a) == Key(b);
    public static bool IsId(string? s) => s is not null && Key(s) is { Length: >= 6 } k && k.All(char.IsAsciiDigit);

    /// <summary>«1,000» → 1000; of «300/ 600» (the stake and what it may be doubled to) the first; null = no number.</summary>
    public static decimal? Money(string? s) =>
        decimal.TryParse((s ?? "").Split('/')[0].Replace(",", "").Replace(" ", "").Replace("\u00a0", ""), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>The stake in the text of an offer: the line «Դրույք: 1000» (its pieces come as «Դրույք | : | 1000»).</summary>
    public static decimal? StakeIn(string? popup) => StakeLine().Match(popup ?? "") is { Success: true } m ? Money(m.Groups[1].Value) : null;

    [GeneratedRegex(@"(?:^|\|)\s*Դրույք[\s|:]*(\d[\d,.]*)")]
    private static partial Regex StakeLine();

    /// <summary>The person's own game (not watched, not a replay) appeared.</summary>
    public FoundOpponent? GameStarted(string name, DateTimeOffset now, FoundOpponent? known = null)
    {
        if (_game?.Name == name) return _game.Value.Found;
        if (known is null && _offer is { } o && now - o.At <= OfferFor)
        {
            known = new FoundOpponent(Key(o.Id), "offer") { Stake = o.Stake };
            _offer = null; // one offer = one game
        }
        _game = (name, now, known);
        return known;
    }

    public void GameEnded() => _game = null;

    /// <summary>
    /// The opponents, stakes and wins the other site's own history names, where they differ from what is saved: it is surer than the
    /// popups. <paramref name="recorded"/>: is there a recording of this game; <paramref name="saved"/>: what is saved for it.
    /// </summary>
    public static IReadOnlyList<(string Game, FoundOpponent Opponent)> FromHistory(HallTable hall, Func<string, bool> recorded, Func<string, FoundOpponent?> saved)
    {
        var list = new List<(string, FoundOpponent)>();
        foreach (var h in hall.History ?? [])
        {
            if (h.Game is not { Length: >= 6 and <= 12 } g || !g.All(char.IsAsciiDigit) || !IsId(h.Opponent)) continue;
            var old = saved(g);
            var now = new FoundOpponent(Key(h.Opponent!), "history")
            {
                // an older agent names no money: what is saved stays
                Stake = Money(h.Stake) ?? old?.Stake,
                Win = h.Win?.Trim() == "-" ? 0 : Money(h.Win) ?? old?.Win,
                Spin = Money(h.Spin?.Split('/').ElementAtOrDefault(1)) ?? old?.Spin,
            };
            if (old is null || now != old with { How = "history" })
                if (recorded(g)) list.Add((g, now));
        }
        return list;
    }

    /// <summary>The hall page as it is now. Returns the opponent of the game going on when it was found or corrected.</summary>
    public (string Game, FoundOpponent Opponent)? Hall(HallTable hall, DateTimeOffset now)
    {
        var rows = hall.Rows ?? [];
        // the person sits at a table with somebody: the opponent of the game about to start (not the row of the game going on)
        if (OwnRow(rows) is { } seat && (seat.Waiting || !Same(seat.Other, _game?.Found?.Id))) _offer = (seat.Other, now, seat.Stake);
        foreach (var p in hall.Popups ?? [])
        {
            // an offer is answered yes or no; a message has only its close button
            if (p.Buttons < 2) continue;
            var ids = (p.Ids ?? []).Where(i => IsId(i) && !Same(i, Me)).DistinctBy(Key).ToList();
            if (ids.Count != 1) continue;
            var id = ids[0];
            // the row of the person's table: still waiting, the joined player already in it
            var mine = rows.Where(r => r.Status == "3" && Same(r.Player2, id) && IsId(r.Player1)).ToList();
            var isNew = _offer is not { } last || !Same(last.Id, id);
            if (mine.Count == 1 && isNew)
            {
                id = mine[0].Player2!;
                var owner = Key(mine[0].Player1!);
                _votes[owner] = _votes.GetValueOrDefault(owner) + 1;
            }
            var stake = StakeIn(p.Text) ?? (mine.Count == 1 ? Money(mine[0].Stake) : null);
            _offer = isNew ? (id, now, stake) : (_offer!.Value.Id, now, stake ?? _offer.Value.Stake);
        }

        if (_game is not { } g || now - g.Start < TableAfter || OwnRow(rows) is not { Waiting: false } own || Same(g.Found?.Id, own.Other)) return null;
        var found = new FoundOpponent(Key(own.Other), "table") { Stake = own.Stake };
        _game = g with { Found = found };
        return (g.Name, found);
    }

    /// <summary>Who sits with the person, and whether that game has not started yet; null when nobody, or at several tables at once.</summary>
    private (string Other, bool Waiting, decimal? Stake)? OwnRow(IReadOnlyList<HallRow> rows)
    {
        if (Me is not { } me) return null;
        var own = rows.Where(r => IsId(r.Player1) && IsId(r.Player2) && (Same(r.Player1, me) || Same(r.Player2, me))).ToList();
        if (own.Count != 1) return null;
        var other = Same(own[0].Player1, me) ? own[0].Player2! : own[0].Player1!;
        return Same(other, me) ? null : (other, own[0].Status == "3", Money(own[0].Stake));
    }
}
