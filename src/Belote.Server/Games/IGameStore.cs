using Belote.Engine;

namespace Belote.Server.Games;

/// <summary>A finished match as it is kept for good: everything needed to replay it (seed + rules + every action).</summary>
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
    IReadOnlyList<JournalStep> Steps);

public sealed record FinishedSeat(int Index, string? Name, string? Kind);

/// <summary>Where finished matches go. The default does nothing (games live in memory only).</summary>
public interface IGameStore
{
    /// <summary>Saves a finished match; never throws (a failure is logged, the game is not affected).</summary>
    Task SaveAsync(FinishedGame game, CancellationToken ct = default);
}

public sealed class NullGameStore : IGameStore
{
    public Task SaveAsync(FinishedGame game, CancellationToken ct = default) => Task.CompletedTask;
}
