using HomeScope.Api.Options;
using Microsoft.Extensions.Options;
using Npgsql;

namespace HomeScope.Api.Services;

public sealed class HistoryPersistenceBackgroundService(
    HistoryEventStore store,
    HistoryPostgresRepository repository,
    IOptions<HistoryOptions> options,
    ILogger<HistoryPersistenceBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.DatabaseEnabled)
        {
            store.SetPersistenceMode("memory");
            return;
        }

        if (!repository.IsConfigured)
        {
            store.SetPersistenceMode("database-unconfigured");
            logger.LogWarning("O histórico PostgreSQL está ativo, mas ConnectionStrings:HomeScope não foi definido.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await repository.InitializeAsync(stoppingToken);
                store.Seed(await repository.LoadRecentAsync(options.Value.MaxInMemoryEvents, stoppingToken));
                store.SetPersistenceMode("postgresql");
                break;
            }
            catch (Exception exception) when (exception is NpgsqlException or TimeoutException or IOException)
            {
                store.SetPersistenceMode("database-unavailable");
                logger.LogWarning(exception, "PostgreSQL indisponível; o histórico continua em memória e será tentado novamente.");
                await DelayRetryAsync(stoppingToken);
            }
        }

        await foreach (var historyEvent in store.ReadPendingDatabaseEventsAsync(stoppingToken))
        {
            var saved = false;
            while (!saved && !stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await repository.InsertAsync(historyEvent, stoppingToken);
                    store.SetPersistenceMode("postgresql");
                    saved = true;
                }
                catch (Exception exception) when (exception is NpgsqlException or TimeoutException or IOException)
                {
                    store.SetPersistenceMode("database-unavailable");
                    logger.LogWarning(exception, "Não foi possível persistir um evento; será tentado novamente.");
                    await DelayRetryAsync(stoppingToken);
                }
            }
        }
    }

    private async Task DelayRetryAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(options.Value.DatabaseRetrySeconds), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Encerramento normal.
        }
    }
}
