namespace HomeScope.Api.Models;

public sealed record HistorySnapshot(
    DateTimeOffset CollectedAtUtc,
    string PersistenceMode,
    IReadOnlyList<HistoryEventSnapshot> Events);

public sealed record HistoryEventSnapshot(
    Guid Id,
    DateTimeOffset OccurredAtUtc,
    string Category,
    string EventType,
    string Severity,
    string Title,
    string Detail,
    string SourceId);
