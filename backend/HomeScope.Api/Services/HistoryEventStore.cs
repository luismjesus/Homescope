using System.Threading.Channels;
using HomeScope.Api.Models;
using HomeScope.Api.Options;
using Microsoft.Extensions.Options;

namespace HomeScope.Api.Services;

public sealed class HistoryEventStore(IOptions<HistoryOptions> options)
{
    private readonly object _sync = new();
    private readonly List<HistoryEventSnapshot> _events = [];
    private readonly int _maximumEvents = options.Value.MaxInMemoryEvents;
    private readonly bool _queueForDatabase = options.Value.DatabaseEnabled;
    private readonly Channel<HistoryEventSnapshot> _pendingDatabaseEvents = Channel.CreateBounded<HistoryEventSnapshot>(
        new BoundedChannelOptions(options.Value.MaxInMemoryEvents)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
    private string _persistenceMode = options.Value.DatabaseEnabled ? "database-connecting" : "memory";

    public HistoryEventSnapshot Publish(
        string category,
        string eventType,
        string severity,
        string title,
        string detail,
        string sourceId)
    {
        var historyEvent = new HistoryEventSnapshot(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            category,
            eventType,
            severity,
            title,
            detail,
            sourceId);

        AddToMemory(historyEvent);
        if (_queueForDatabase) _pendingDatabaseEvents.Writer.TryWrite(historyEvent);
        return historyEvent;
    }

    public HistorySnapshot GetSnapshot(int limit)
    {
        lock (_sync)
        {
            return new HistorySnapshot(DateTimeOffset.UtcNow, _persistenceMode, _events.Take(limit).ToArray());
        }
    }

    public void Seed(IEnumerable<HistoryEventSnapshot> historyEvents)
    {
        lock (_sync)
        {
            var existingIds = _events.Select(item => item.Id).ToHashSet();
            _events.AddRange(historyEvents.Where(item => existingIds.Add(item.Id)));
            _events.Sort((left, right) => right.OccurredAtUtc.CompareTo(left.OccurredAtUtc));
            if (_events.Count > _maximumEvents) _events.RemoveRange(_maximumEvents, _events.Count - _maximumEvents);
        }
    }

    public IAsyncEnumerable<HistoryEventSnapshot> ReadPendingDatabaseEventsAsync(CancellationToken cancellationToken) =>
        _pendingDatabaseEvents.Reader.ReadAllAsync(cancellationToken);

    public void SetPersistenceMode(string mode)
    {
        lock (_sync)
        {
            _persistenceMode = mode;
        }
    }

    private void AddToMemory(HistoryEventSnapshot historyEvent)
    {
        lock (_sync)
        {
            _events.Insert(0, historyEvent);
            if (_events.Count > _maximumEvents) _events.RemoveRange(_maximumEvents, _events.Count - _maximumEvents);
        }
    }
}
