using System.Runtime.InteropServices;
using System.Net.NetworkInformation;
using HomeScope.Api.Models;
using HomeScope.Api.Options;
using Microsoft.Extensions.Options;

namespace HomeScope.Api.Services;

public sealed class SystemMetricsCollector(
    IOptions<MetricsOptions> options,
    ILogger<SystemMetricsCollector> logger) : ISystemMetricsCollector, IDisposable
{
    private readonly LinuxMetricsReader _linux = new(options.Value.ProcPath, options.Value.SysPath);
    private readonly IWindowsMetricsReader? _windows = OperatingSystem.IsWindows()
        ? WindowsMetricsReaderFactory.Create()
        : null;
    private NetworkCounters? _previousNetworkCounters;

    public async Task<SystemMetricsSnapshot> CollectAsync(CancellationToken cancellationToken)
    {
        var cpuUsage = ReadCpuUsage();

        if (cpuUsage is null && (OperatingSystem.IsLinux() || OperatingSystem.IsWindows()))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
            cpuUsage = ReadCpuUsage();
        }

        var memory = ReadMemory();
        var disks = ReadDisks();
        var network = options.Value.IncludeNetwork ? ReadNetwork() : new NetworkMetrics(null, null, 0, 0, 0);
        var temperature = OperatingSystem.IsLinux()
            ? _linux.ReadTemperature()
            : OperatingSystem.IsWindows()
                ? _windows!.ReadTemperature()
                : new TemperatureMetrics(null, null);

        return new SystemMetricsSnapshot(
            DateTimeOffset.UtcNow,
            GetPlatformName(),
            options.Value.ExposeHostName ? ReadHostName() : null,
            new CpuMetrics(cpuUsage, ReadLogicalProcessorCount()),
            memory,
            disks,
            temperature,
            network,
            ReadUptimeSeconds());
    }

    private double? ReadCpuUsage()
    {
        if (OperatingSystem.IsLinux())
        {
            return _linux.ReadCpuUsage();
        }

        if (OperatingSystem.IsWindows())
        {
            return _windows!.ReadCpuUsage();
        }

        return null;
    }

    private MemoryMetrics ReadMemory()
    {
        if (OperatingSystem.IsLinux())
        {
            return _linux.ReadMemory();
        }

        if (OperatingSystem.IsWindows())
        {
            return _windows!.ReadMemory();
        }

        return new MemoryMetrics(null, null, null, null);
    }

    private IReadOnlyList<DiskMetrics> ReadDisks()
    {
        var configuredPaths = options.Value.DiskPaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .ToArray();

        var requestedPaths = configuredPaths.Length > 0
            ? configuredPaths
            : [GetDefaultDiskPath(options.Value.HostRootPath)];

        var availableDrives = DriveInfo.GetDrives()
            .Where(drive => drive.IsReady)
            .OrderByDescending(drive => drive.RootDirectory.FullName.Length)
            .ToArray();

        var results = new List<DiskMetrics>();
        var seenMountPoints = new HashSet<string>(StringComparerForCurrentPlatform());

        foreach (var requestedPath in requestedPaths)
        {
            try
            {
                var fullPath = Path.GetFullPath(requestedPath);
                var drive = availableDrives.FirstOrDefault(candidate =>
                    fullPath.StartsWith(candidate.RootDirectory.FullName, StringComparisonForCurrentPlatform()));

                if (drive is null || !seenMountPoints.Add(drive.RootDirectory.FullName))
                {
                    logger.LogWarning("O caminho de disco {DiskPath} não corresponde a um volume disponível.", requestedPath);
                    continue;
                }

                var usedBytes = drive.TotalSize - drive.AvailableFreeSpace;
                var isHostRoot = IsSamePath(fullPath, options.Value.HostRootPath);
                results.Add(new DiskMetrics(
                    isHostRoot ? "Host /" : string.IsNullOrWhiteSpace(drive.VolumeLabel) ? drive.Name : drive.VolumeLabel,
                    isHostRoot ? "/" : drive.RootDirectory.FullName,
                    string.IsNullOrWhiteSpace(drive.DriveFormat) ? null : drive.DriveFormat,
                    drive.TotalSize,
                    usedBytes,
                    drive.AvailableFreeSpace,
                    Percentage(usedBytes, drive.TotalSize)));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                logger.LogWarning(exception, "Não foi possível ler o volume configurado em {DiskPath}.", requestedPath);
            }
        }

        return results;
    }

    private NetworkMetrics ReadNetwork()
    {
        var receivedBytes = 0L;
        var sentBytes = 0L;
        var interfaceCount = 0;

        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (networkInterface.OperationalStatus != OperationalStatus.Up
                || networkInterface.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            try
            {
                var properties = networkInterface.GetIPProperties();
                if (!properties.GatewayAddresses.Any(gateway => !gateway.Address.Equals(System.Net.IPAddress.Any)
                    && !gateway.Address.Equals(System.Net.IPAddress.IPv6Any)))
                {
                    continue;
                }

                var statistics = networkInterface.GetIPStatistics();
                receivedBytes += statistics.BytesReceived;
                sentBytes += statistics.BytesSent;
                interfaceCount++;
            }
            catch (NetworkInformationException)
            {
                // Algumas interfaces virtuais desaparecem durante a leitura.
            }
        }

        var now = DateTimeOffset.UtcNow;
        double? downloadRate = null;
        double? uploadRate = null;
        if (_previousNetworkCounters is { } previous)
        {
            var elapsedSeconds = (now - previous.CollectedAtUtc).TotalSeconds;
            if (elapsedSeconds > 0 && receivedBytes >= previous.ReceivedBytes && sentBytes >= previous.SentBytes)
            {
                downloadRate = Math.Round((receivedBytes - previous.ReceivedBytes) / elapsedSeconds, 1);
                uploadRate = Math.Round((sentBytes - previous.SentBytes) / elapsedSeconds, 1);
            }
        }

        _previousNetworkCounters = new NetworkCounters(now, receivedBytes, sentBytes);
        return new NetworkMetrics(downloadRate, uploadRate, receivedBytes, sentBytes, interfaceCount);
    }

    private string ReadHostName() => OperatingSystem.IsLinux()
        ? _linux.ReadHostName() ?? Environment.MachineName
        : Environment.MachineName;

    private int ReadLogicalProcessorCount() => OperatingSystem.IsLinux()
        ? _linux.ReadLogicalProcessorCount() ?? Environment.ProcessorCount
        : Environment.ProcessorCount;

    private long ReadUptimeSeconds() => OperatingSystem.IsLinux()
        ? _linux.ReadUptimeSeconds() ?? Math.Max(0, Environment.TickCount64 / 1000)
        : Math.Max(0, Environment.TickCount64 / 1000);

    private static string GetDefaultDiskPath(string hostRootPath)
    {
        if (OperatingSystem.IsLinux())
        {
            return string.IsNullOrWhiteSpace(hostRootPath) ? "/" : hostRootPath;
        }

        return Path.GetPathRoot(AppContext.BaseDirectory) ?? AppContext.BaseDirectory;
    }

    private static double Percentage(long used, long total) =>
        total <= 0 ? 0 : Math.Round(used * 100d / total, 1);

    private static string GetPlatformName()
    {
        if (OperatingSystem.IsLinux()) return "Linux";
        if (OperatingSystem.IsWindows()) return "Windows";
        if (OperatingSystem.IsMacOS()) return "macOS";
        return RuntimeInformation.OSDescription;
    }

    private static StringComparison StringComparisonForCurrentPlatform() =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static StringComparer StringComparerForCurrentPlatform() =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static bool IsSamePath(string path, string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return false;
        return string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate)),
            StringComparisonForCurrentPlatform());
    }

    public void Dispose()
    {
        _windows?.Dispose();
        GC.SuppressFinalize(this);
    }

    private sealed record NetworkCounters(DateTimeOffset CollectedAtUtc, long ReceivedBytes, long SentBytes);
}
