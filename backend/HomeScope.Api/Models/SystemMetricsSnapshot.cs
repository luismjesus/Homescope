namespace HomeScope.Api.Models;

public sealed record SystemMetricsSnapshot(
    DateTimeOffset CollectedAtUtc,
    string Platform,
    string? HostName,
    CpuMetrics Cpu,
    MemoryMetrics Memory,
    IReadOnlyList<DiskMetrics> Disks,
    TemperatureMetrics Temperature,
    NetworkMetrics Network,
    long UptimeSeconds);

public sealed record CpuMetrics(
    double? UsagePercent,
    int LogicalProcessorCount);

public sealed record MemoryMetrics(
    long? TotalBytes,
    long? UsedBytes,
    long? AvailableBytes,
    double? UsagePercent);

public sealed record DiskMetrics(
    string Name,
    string MountPoint,
    string? FileSystem,
    long TotalBytes,
    long UsedBytes,
    long AvailableBytes,
    double UsagePercent);

public sealed record TemperatureMetrics(
    double? Celsius,
    string? Sensor);

public sealed record NetworkMetrics(
    double? DownloadBytesPerSecond,
    double? UploadBytesPerSecond,
    long TotalReceivedBytes,
    long TotalSentBytes,
    int InterfaceCount);
