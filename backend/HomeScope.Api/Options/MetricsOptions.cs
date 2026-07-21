namespace HomeScope.Api.Options;

public sealed class MetricsOptions
{
    public const string SectionName = "HomeScope:Metrics";

    public int CollectionIntervalSeconds { get; init; } = 5;

    public string[] DiskPaths { get; init; } = [];

    public bool ExposeHostName { get; init; }

    public bool IncludeNetwork { get; init; } = true;
}
