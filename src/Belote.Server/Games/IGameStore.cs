using Belote.Engine;

namespace Belote.Server.Games;

/// <summary>
/// A finished match as it is kept for good: everything needed to replay it (seed + rules + every action). <see cref="Hints"/>:
/// the people at the table saw the strong bot's hints, so their decisions are not theirs alone (left out of the training data).
/// </summary>
public sealed record FinishedGame(
    string Code,
    DateTimeOffset CreatedAt,
    DateTimeOffset FinishedAt,
    ulong Seed,
    RuleSet Rules,
    IReadOnlyList<FinishedSeat> Seats,
    int? Winner,
    int[] Scores,
    int Hands,
    string? EndReason,
    IReadOnlyList<JournalStep> Steps,
    bool Hints = false);

public sealed record FinishedSeat(int Index, string? Name, string? Kind);

public static class FinishedGames
{
    /// <summary>
    /// The review of a stored match: the journal is replayed over the engine; a match that ended by a timeout, a
    /// resignation or a disconnect (no action ended it) is closed the way the live session closed it.
    /// </summary>
    public static MatchReview Review(this FinishedGame g)
    {
        var state = BeloteGame.NewMatch(g.Seed, g.Rules);
        foreach (var s in g.Steps) state = BeloteGame.Apply(state, s.Seat, s.ActionId);
        if (state.Phase != MatchPhase.MatchOver && g.Winner is { } w)
            state = BeloteGame.Forfeit(state, 1 - w, g.EndReason ?? "forfeit");
        return MatchReplay.Build(g.Seed, g.Rules, g.Steps, state);
    }
}

/// <summary>One line of the history list.</summary>
public sealed record GameSummary(long Key, string Code, DateTimeOffset FinishedAt, IReadOnlyList<FinishedSeat> Seats,
    int? Winner, int[] Scores, int Hands, int TargetScore, string? EndReason, bool Hints = false);

/// <summary>Where finished matches go. The default does nothing (games live in memory only).</summary>
public interface IGameStore
{
    /// <summary>Saves a finished match; never throws (a failure is logged, the game is not affected).</summary>
    Task SaveAsync(FinishedGame game, CancellationToken ct = default);

    /// <summary>The newest finished matches first (empty when nothing is stored or the store is down).</summary>
    Task<IReadOnlyList<GameSummary>> ListAsync(int limit, CancellationToken ct = default);

    /// <summary>One stored match with every action, or null.</summary>
    Task<FinishedGame?> LoadAsync(long key, CancellationToken ct = default);

    /// <summary>Deletes a stored match with its actions; false when the store failed.</summary>
    Task<bool> DeleteAsync(long key, CancellationToken ct = default);
}

public sealed class NullGameStore : IGameStore
{
    public Task SaveAsync(FinishedGame game, CancellationToken ct = default) => Task.CompletedTask;
    public Task<IReadOnlyList<GameSummary>> ListAsync(int limit, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<GameSummary>>([]);
    public Task<FinishedGame?> LoadAsync(long key, CancellationToken ct = default) => Task.FromResult<FinishedGame?>(null);
    public Task<bool> DeleteAsync(long key, CancellationToken ct = default) => Task.FromResult(false);
}
