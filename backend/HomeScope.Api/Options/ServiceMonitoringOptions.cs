using System.Text.RegularExpressions;

namespace HomeScope.Api.Options;

public sealed partial class ServiceMonitoringOptions
{
    public const string SectionName = "HomeScope:Services";

    public int CollectionIntervalSeconds { get; init; } = 10;

    public string AliasesFilePath { get; init; } = "data/service-aliases.json";

    public string DeviceAliasesFilePath { get; init; } = "data/device-aliases.json";

    public ServiceAutoDiscoveryOptions AutoDiscovery { get; init; } = new();

    public ServiceTargetOptions[] Targets { get; init; } = [];

    public static bool IsValid(ServiceMonitoringOptions options)
    {
        if (options.CollectionIntervalSeconds is < 5 or > 300
            || options.Targets.Length > 100
            || options.AutoDiscovery.HttpProbeTimeoutMilliseconds is < 200 or > 5_000
            || options.AutoDiscovery.MaxDiscoveredServices is < 1 or > 1_000
            || options.AutoDiscovery.NetworkScanIntervalSeconds is < 3 or > 300
            || options.AutoDiscovery.NetworkServiceScanIntervalSeconds is < 30 or > 3_600
            || options.AutoDiscovery.NetworkConnectTimeoutMilliseconds is < 100 or > 5_000
            || options.AutoDiscovery.MaxNetworkHosts is < 1 or > 1_024
            || options.AutoDiscovery.MaxNetworkConcurrency is < 1 or > 256
            || options.AutoDiscovery.NetworkOfflineRetentionMinutes is < 1 or > 1_440
            || options.AutoDiscovery.MdnsQueryIntervalSeconds is < 15 or > 3_600
            || options.AutoDiscovery.SsdpQueryIntervalSeconds is < 30 or > 3_600
            || options.AutoDiscovery.SsdpResponseWindowSeconds is < 1 or > 5
            || string.IsNullOrWhiteSpace(options.AliasesFilePath)
            || string.IsNullOrWhiteSpace(options.DeviceAliasesFilePath)
            || options.AutoDiscovery.ExcludedPorts.Any(port => port is < 1 or > 65_535)
            || options.AutoDiscovery.NetworkPorts.Length is < 1 or > 100
            || options.AutoDiscovery.NetworkPorts.Any(port => port is < 1 or > 65_535))
        {
            return false;
        }

        var enabledTargets = options.Targets.Where(target => target.Enabled).ToArray();
        if (enabledTargets.Select(target => target.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != enabledTargets.Length)
        {
            return false;
        }

        return enabledTargets.All(IsTargetValid);
    }

    private static bool IsTargetValid(ServiceTargetOptions target)
    {
        if (string.IsNullOrWhiteSpace(target.Id)
            || !SafeIdentifier().IsMatch(target.Id)
            || string.IsNullOrWhiteSpace(target.Name)
            || target.Name.Length > 80
            || target.TimeoutSeconds is < 1 or > 30)
        {
            return false;
        }

        return target.Type.Trim().ToLowerInvariant() switch
        {
            "http" => Uri.TryCreate(target.Address, UriKind.Absolute, out var uri)
                && uri.Scheme is "http" or "https"
                && target.Method.Trim().ToUpperInvariant() is "GET" or "HEAD"
                && target.ExpectedStatusCodes.All(statusCode => statusCode is >= 100 and <= 599),
            "tcp" => !string.IsNullOrWhiteSpace(target.Address) && target.Port is >= 1 and <= 65535,
            "systemd" => !string.IsNullOrWhiteSpace(target.ServiceName) && SafeCommandName().IsMatch(target.ServiceName),
            "docker" => !string.IsNullOrWhiteSpace(target.ContainerName) && target.ContainerName.Length <= 128,
            _ => false,
        };
    }

    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeIdentifier();

    [GeneratedRegex("^[a-zA-Z0-9@][a-zA-Z0-9@_.:-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeCommandName();
}

public sealed class ServiceAutoDiscoveryOptions
{
    public bool Enabled { get; init; } = true;
    public bool ProbeHttp { get; init; } = true;
    public bool IncludeDocker { get; init; } = true;
    public bool IncludeSystemd { get; init; } = true;
    public bool IncludeLocalNetwork { get; init; } = true;
    public bool IncludeMdns { get; init; } = true;
    public bool IncludeSsdp { get; init; } = true;
    public bool IncludeNetBios { get; init; } = true;
    public int HttpProbeTimeoutMilliseconds { get; init; } = 800;
    public int MaxDiscoveredServices { get; init; } = 300;
    public int NetworkScanIntervalSeconds { get; init; } = 5;
    public int NetworkServiceScanIntervalSeconds { get; init; } = 60;
    public int NetworkConnectTimeoutMilliseconds { get; init; } = 180;
    public int MaxNetworkHosts { get; init; } = 256;
    public int MaxNetworkConcurrency { get; init; } = 64;
    public int NetworkOfflineRetentionMinutes { get; init; } = 30;
    public int MdnsQueryIntervalSeconds { get; init; } = 60;
    public int SsdpQueryIntervalSeconds { get; init; } = 120;
    public int SsdpResponseWindowSeconds { get; init; } = 2;
    public int[] NetworkPorts { get; init; } =
    [
        22,
        80,
        443,
        1883,
        3000,
        3001,
        3306,
        4000,
        4173,
        4200,
        5000,
        5001,
        5080,
        5173,
        5174,
        5432,
        6379,
        8000,
        8001,
        8080,
        8081,
        8096,
        8123,
        8443,
        8888,
        8920,
        9000,
        9090,
        9200,
        30120,
        32400,
    ];
    public int[] ExcludedPorts { get; init; } = [];
}

public sealed class ServiceTargetOptions
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Address { get; init; } = string.Empty;
    public int? Port { get; init; }
    public string Method { get; init; } = "GET";
    public int[] ExpectedStatusCodes { get; init; } = [];
    public string ServiceName { get; init; } = string.Empty;
    public string ContainerName { get; init; } = string.Empty;
    public int TimeoutSeconds { get; init; } = 5;
    public bool Enabled { get; init; } = true;
}
