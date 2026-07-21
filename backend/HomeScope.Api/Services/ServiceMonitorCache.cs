using HomeScope.Api.Models;

namespace HomeScope.Api.Services;

public sealed class ServiceMonitorCache(ServiceAliasStore aliases, HistoryEventStore history)
{
    private readonly object _sync = new();
    private ServiceMonitoringSnapshot? _current;

    public ServiceMonitoringSnapshot? Current => Volatile.Read(ref _current);

    public void Update(IReadOnlyList<ServiceCheckResult> checks)
    {
        lock (_sync)
        {
            var previousById = _current?.Services.ToDictionary(service => service.Id, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, ServiceStatusSnapshot>(StringComparer.OrdinalIgnoreCase);

            var services = checks.Select(check =>
            {
                previousById.TryGetValue(check.Id, out var previous);
                var statusChanged = previous is null || !string.Equals(previous.Status, check.Status, StringComparison.Ordinal);
                var lastChangedAtUtc = statusChanged ? check.CheckedAtUtc : previous!.LastChangedAtUtc;
                var availableSinceUtc = check.Status == "operational"
                    ? previous?.Status == "operational" ? previous.AvailableSinceUtc : check.CheckedAtUtc
                    : null;

                return new ServiceStatusSnapshot(
                    check.Id,
                    aliases.Get(check.Id) ?? check.Name,
                    check.Type,
                    check.Status,
                    check.Detail,
                    check.LatencyMs,
                    check.CheckedAtUtc,
                    lastChangedAtUtc,
                    availableSinceUtc);
            }).ToArray();

            foreach (var service in services)
            {
                if (!previousById.TryGetValue(service.Id, out var previous)
                    || string.Equals(previous.Status, service.Status, StringComparison.Ordinal))
                {
                    continue;
                }

                var (eventType, severity, title) = service.Status switch
                {
                    "operational" => ("service.recovered", "success", $"{service.Name} recuperou"),
                    "warning" => ("service.warning", "warning", $"{service.Name} apresenta problemas"),
                    _ => ("service.offline", "error", $"{service.Name} ficou indisponível"),
                };
                history.Publish(
                    "service",
                    eventType,
                    severity,
                    title,
                    service.Detail,
                    service.Id);
            }

            Volatile.Write(ref _current, new ServiceMonitoringSnapshot(DateTimeOffset.UtcNow, services));
        }
    }

    public void Rename(string id, string name)
    {
        lock (_sync)
        {
            if (_current is null) return;
            var services = _current.Services
                .Select(service => service.Id.Equals(id, StringComparison.OrdinalIgnoreCase)
                    ? service with { Name = name }
                    : service)
                .ToArray();
            Volatile.Write(ref _current, _current with { Services = services });
        }
    }
}
