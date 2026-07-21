using HomeScope.Api.Models;

namespace HomeScope.Api.Services;

public interface IServiceMonitor
{
    Task<IReadOnlyList<ServiceCheckResult>> CheckAllAsync(CancellationToken cancellationToken);
}

public sealed record ServiceCheckResult(
    string Id,
    string Name,
    string Type,
    string Status,
    string Detail,
    double? LatencyMs,
    DateTimeOffset CheckedAtUtc);
