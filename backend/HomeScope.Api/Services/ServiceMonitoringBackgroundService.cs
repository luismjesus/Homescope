using HomeScope.Api.Options;
using Microsoft.Extensions.Options;

namespace HomeScope.Api.Services;

public sealed class ServiceMonitoringBackgroundService(
    IServiceMonitor monitor,
    ServiceMonitorCache cache,
    IOptionsMonitor<ServiceMonitoringOptions> options,
    ILogger<ServiceMonitoringBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                cache.Update(await monitor.CheckAllAsync(stoppingToken));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Não foi possível verificar os serviços configurados.");
            }

            try
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(options.CurrentValue.CollectionIntervalSeconds),
                    stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
