using HomeScope.Api.Models;

namespace HomeScope.Api.Services;

public interface ISystemMetricsCollector
{
    Task<SystemMetricsSnapshot> CollectAsync(CancellationToken cancellationToken);
}
