using HomeScope.Api.Options;
using Microsoft.Extensions.Options;

namespace HomeScope.Api.Services;

public sealed class SystemMetricsBackgroundService(
    ISystemMetricsCollector collector,
    SystemMetricsCache cache,
    IOptions<MetricsOptions> options,
    ILogger<SystemMetricsBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(options.Value.CollectionIntervalSeconds);
        using var timer = new PeriodicTimer(interval);

        await CollectAsync(stoppingToken);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await CollectAsync(stoppingToken);
        }
    }

    private async Task CollectAsync(CancellationToken cancellationToken)
    {
        try
        {
            cache.Update(await collector.CollectAsync(cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Encerramento normal da aplicação.
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Não foi possível recolher as métricas do sistema.");
        }
    }
}
