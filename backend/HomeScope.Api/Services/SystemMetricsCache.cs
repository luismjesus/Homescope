using HomeScope.Api.Models;

namespace HomeScope.Api.Services;

public sealed class SystemMetricsCache
{
    private SystemMetricsSnapshot? _current;

    public SystemMetricsSnapshot? Current => Volatile.Read(ref _current);

    public void Update(SystemMetricsSnapshot snapshot) => Volatile.Write(ref _current, snapshot);
}
