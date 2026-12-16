using DeskPilot.Core.P6.Models;

namespace DeskPilot.Core.P6.Memory;

public interface IMemoryStore : IAsyncDisposable
{
    int SchemaVersion { get; }
    Task EnsureCreatedAsync(CancellationToken ct = default);
    Task UpsertExperienceAsync(ExperienceRecord record, CancellationToken ct = default);
    Task<ExperienceRecord?> GetExperienceAsync(string experienceId, CancellationToken ct = default);
    Task<IReadOnlyList<MemoryHit>> SearchAsync(MemoryQuery query, CancellationToken ct = default);
}

public sealed class MemoryQuery
{
    public string? Text { get; init; }
    public string? TaskType { get; init; }
    public string? Application { get; init; }
    public string? EnvironmentId { get; init; }
    public string? WorkflowId { get; init; }
    public string? FailureCategory { get; init; }
    public string? Status { get; init; }
    public int Limit { get; init; } = 5;
}
