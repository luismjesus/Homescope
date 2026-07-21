namespace HomeScope.Api.Models;

public sealed record ServiceMonitoringSnapshot(
    DateTimeOffset CollectedAtUtc,
    IReadOnlyList<ServiceStatusSnapshot> Services);

public sealed record ServiceStatusSnapshot(
    string Id,
    string Name,
    string Type,
    string Status,
    string Detail,
    double? LatencyMs,
    DateTimeOffset CheckedAtUtc,
    DateTimeOffset LastChangedAtUtc,
    DateTimeOffset? AvailableSinceUtc);
