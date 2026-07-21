namespace HomeScope.Api.Services;

public interface IServiceDiscovery
{
    Task<IReadOnlyList<ServiceCheckResult>> DiscoverAsync(CancellationToken cancellationToken);
}
