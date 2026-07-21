namespace HomeScope.Api.Options;

public sealed class MetricsOptions
{
    public const string SectionName = "HomeScope:Metrics";

    public int CollectionIntervalSeconds { get; init; } = 5;

    public string[] DiskPaths { get; init; } = [];

    public string ProcPath { get; init; } = "/proc";

    public string SysPath { get; init; } = "/sys";

    public string HostRootPath { get; init; } = string.Empty;

    public bool ExposeHostName { get; init; }

    public bool IncludeNetwork { get; init; } = true;
}
