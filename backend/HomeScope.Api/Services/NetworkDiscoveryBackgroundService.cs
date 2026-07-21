using HomeScope.Api.Options;
using Microsoft.Extensions.Options;
using System.Diagnostics;

namespace HomeScope.Api.Services;

public sealed class NetworkDiscoveryBackgroundService(
    INetworkDiscovery discovery,
    IOptionsMonitor<ServiceMonitoringOptions> options,
    ILogger<NetworkDiscoveryBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var scanTimer = Stopwatch.StartNew();
            try
            {
                await discovery.DiscoverServicesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Não foi possível atualizar a presença dos dispositivos da rede.");
            }

            try
            {
                var configuredInterval = TimeSpan.FromSeconds(options.CurrentValue.AutoDiscovery.NetworkScanIntervalSeconds);
                var remainingDelay = configuredInterval - scanTimer.Elapsed;
                await Task.Delay(
                    remainingDelay > TimeSpan.FromMilliseconds(250) ? remainingDelay : TimeSpan.FromMilliseconds(250),
                    stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
