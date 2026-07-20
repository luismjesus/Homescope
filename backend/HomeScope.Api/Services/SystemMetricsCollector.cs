using System.Runtime.InteropServices;
using HomeScope.Api.Models;
using HomeScope.Api.Options;
using Microsoft.Extensions.Options;

namespace HomeScope.Api.Services;

public sealed class SystemMetricsCollector(
    IOptions<MetricsOptions> options,
    ILogger<SystemMetricsCollector> logger) : ISystemMetricsCollector, IDisposable
{
    private readonly LinuxMetricsReader _linux = new();
    private readonly WindowsMetricsReader _windows = new();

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
        var temperature = OperatingSystem.IsLinux()
            ? _linux.ReadTemperature()
            : OperatingSystem.IsWindows()
                ? _windows.ReadTemperature()
                : new TemperatureMetrics(null, null);

        return new SystemMetricsSnapshot(
            DateTimeOffset.UtcNow,
            GetPlatformName(),
            options.Value.ExposeHostName ? Environment.MachineName : null,
            new CpuMetrics(cpuUsage, Environment.ProcessorCount),
            memory,
            disks,
            temperature,
            Math.Max(0, Environment.TickCount64 / 1000));
    }

    private double? ReadCpuUsage()
    {
        if (OperatingSystem.IsLinux())
        {
            return _linux.ReadCpuUsage();
        }

        if (OperatingSystem.IsWindows())
        {
            return _windows.ReadCpuUsage();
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
            return _windows.ReadMemory();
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
            : [GetDefaultDiskPath()];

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
                results.Add(new DiskMetrics(
                    string.IsNullOrWhiteSpace(drive.VolumeLabel) ? drive.Name : drive.VolumeLabel,
                    drive.RootDirectory.FullName,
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

    private static string GetDefaultDiskPath()
    {
        if (OperatingSystem.IsLinux())
        {
            return "/";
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

    public void Dispose()
    {
        _windows.Dispose();
        GC.SuppressFinalize(this);
    }
}
