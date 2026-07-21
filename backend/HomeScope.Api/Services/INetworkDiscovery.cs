using HomeScope.Api.Models;

namespace HomeScope.Api.Services;

public interface INetworkDiscovery
{
    NetworkDeviceMonitoringSnapshot? CurrentDevices { get; }

    Task<IReadOnlyList<ServiceCheckResult>> DiscoverServicesAsync(CancellationToken cancellationToken);

    void RenameDevice(string id, string name);
}
