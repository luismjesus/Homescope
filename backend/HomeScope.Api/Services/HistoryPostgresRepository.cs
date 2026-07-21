using HomeScope.Api.Models;
using HomeScope.Api.Options;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace HomeScope.Api.Services;

public sealed class HistoryPostgresRepository : IAsyncDisposable
{
    private readonly NpgsqlDataSource? _dataSource;
    private readonly HistoryOptions _options;

    public HistoryPostgresRepository(
        IConfiguration configuration,
        IOptions<HistoryOptions> options)
    {
        _options = options.Value;
        var connectionString = configuration.GetConnectionString("HomeScope");
        IsConfigured = _options.DatabaseEnabled && !string.IsNullOrWhiteSpace(connectionString);
        if (IsConfigured) _dataSource = NpgsqlDataSource.Create(connectionString!);
    }

    public bool IsConfigured { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        if (_dataSource is null) return;
        const string sql = """
            CREATE TABLE IF NOT EXISTS homescope_history_events (
                id uuid PRIMARY KEY,
                occurred_at_utc timestamptz NOT NULL,
                category varchar(32) NOT NULL,
                event_type varchar(64) NOT NULL,
                severity varchar(16) NOT NULL,
                title varchar(160) NOT NULL,
                detail text NOT NULL,
                source_id varchar(200) NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_homescope_history_occurred_at
                ON homescope_history_events (occurred_at_utc DESC);
            """;
        await using var command = _dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(cancellationToken);

        await using var cleanup = _dataSource.CreateCommand(
            "DELETE FROM homescope_history_events WHERE occurred_at_utc < @threshold;");
        cleanup.Parameters.AddWithValue("threshold", NpgsqlDbType.TimestampTz, DateTimeOffset.UtcNow.AddDays(-_options.RetentionDays));
        await cleanup.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<HistoryEventSnapshot>> LoadRecentAsync(int limit, CancellationToken cancellationToken)
    {
        if (_dataSource is null) return [];
        const string sql = """
            SELECT id, occurred_at_utc, category, event_type, severity, title, detail, source_id
            FROM homescope_history_events
            ORDER BY occurred_at_utc DESC
            LIMIT @limit;
            """;
        await using var command = _dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("limit", NpgsqlDbType.Integer, limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var events = new List<HistoryEventSnapshot>();
        while (await reader.ReadAsync(cancellationToken))
        {
            events.Add(new HistoryEventSnapshot(
                reader.GetGuid(0),
                reader.GetFieldValue<DateTimeOffset>(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetString(7)));
        }

        return events;
    }

    public async Task InsertAsync(HistoryEventSnapshot historyEvent, CancellationToken cancellationToken)
    {
        if (_dataSource is null) return;
        const string sql = """
            INSERT INTO homescope_history_events
                (id, occurred_at_utc, category, event_type, severity, title, detail, source_id)
            VALUES
                (@id, @occurredAt, @category, @eventType, @severity, @title, @detail, @sourceId)
            ON CONFLICT (id) DO NOTHING;
            """;
        await using var command = _dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, historyEvent.Id);
        command.Parameters.AddWithValue("occurredAt", NpgsqlDbType.TimestampTz, historyEvent.OccurredAtUtc);
        command.Parameters.AddWithValue("category", NpgsqlDbType.Varchar, historyEvent.Category);
        command.Parameters.AddWithValue("eventType", NpgsqlDbType.Varchar, historyEvent.EventType);
        command.Parameters.AddWithValue("severity", NpgsqlDbType.Varchar, historyEvent.Severity);
        command.Parameters.AddWithValue("title", NpgsqlDbType.Varchar, historyEvent.Title);
        command.Parameters.AddWithValue("detail", NpgsqlDbType.Text, historyEvent.Detail);
        command.Parameters.AddWithValue("sourceId", NpgsqlDbType.Varchar, historyEvent.SourceId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_dataSource is not null) await _dataSource.DisposeAsync();
    }
}
