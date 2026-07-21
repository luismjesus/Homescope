using System.Globalization;
using HomeScope.Api.Models;

namespace HomeScope.Api.Services;

internal sealed class LinuxMetricsReader(string procRoot = "/proc", string sysRoot = "/sys")
{
    private CpuSample? _previousCpuSample;

    public double? ReadCpuUsage()
    {
        try
        {
            var line = File.ReadLines(Path.Combine(procRoot, "stat")).FirstOrDefault();
            if (line is null || !line.StartsWith("cpu ", StringComparison.Ordinal))
            {
                return null;
            }

            var values = line.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Skip(1)
                .Select(value => ulong.Parse(value, CultureInfo.InvariantCulture))
                .ToArray();

            if (values.Length < 4)
            {
                return null;
            }

            var idle = values[3] + (values.Length > 4 ? values[4] : 0);
            var total = values.Aggregate(0UL, (sum, value) => sum + value);
            var current = new CpuSample(idle, total);
            var previous = _previousCpuSample;
            _previousCpuSample = current;

            if (previous is null || current.Total <= previous.Total)
            {
                return null;
            }

            var totalDelta = current.Total - previous.Total;
            var idleDelta = current.Idle >= previous.Idle ? current.Idle - previous.Idle : 0;
            var activeDelta = totalDelta > idleDelta ? totalDelta - idleDelta : 0;
            return Math.Round(activeDelta * 100d / totalDelta, 1);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            return null;
        }
    }

    public MemoryMetrics ReadMemory()
    {
        try
        {
            var values = File.ReadLines(Path.Combine(procRoot, "meminfo"))
                .Select(ParseMemoryLine)
                .Where(item => item is not null)
                .ToDictionary(item => item!.Value.Key, item => item!.Value.Value, StringComparer.Ordinal);

            if (!values.TryGetValue("MemTotal", out var total))
            {
                return UnavailableMemory();
            }

            var available = values.GetValueOrDefault("MemAvailable");
            if (available <= 0)
            {
                available = values.GetValueOrDefault("MemFree")
                    + values.GetValueOrDefault("Buffers")
                    + values.GetValueOrDefault("Cached");
            }

            var used = Math.Max(0, total - available);
            return new MemoryMetrics(total, used, available, Math.Round(used * 100d / total, 1));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            return UnavailableMemory();
        }
    }

    public TemperatureMetrics ReadTemperature()
    {
        var candidates = new List<TemperatureCandidate>();
        ReadThermalZones(candidates);
        ReadHardwareMonitors(candidates);

        var selected = candidates
            .OrderBy(candidate => candidate.Priority)
            .ThenByDescending(candidate => candidate.Celsius)
            .FirstOrDefault();

        return selected is null
            ? new TemperatureMetrics(null, null)
            : new TemperatureMetrics(Math.Round(selected.Celsius, 1), selected.Sensor);
    }

    public long? ReadUptimeSeconds()
    {
        try
        {
            var value = File.ReadAllText(Path.Combine(procRoot, "uptime"))
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault();
            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
                ? Math.Max(0, (long)seconds)
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public int? ReadLogicalProcessorCount()
    {
        try
        {
            var count = File.ReadLines(Path.Combine(procRoot, "cpuinfo"))
                .Count(line => line.StartsWith("processor", StringComparison.Ordinal));
            return count > 0 ? count : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public string? ReadHostName()
    {
        var value = ReadText(Path.Combine(procRoot, "sys", "kernel", "hostname"));
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static KeyValuePair<string, long>? ParseMemoryLine(string line)
    {
        var separator = line.IndexOf(':');
        if (separator <= 0)
        {
            return null;
        }

        var name = line[..separator];
        var value = line[(separator + 1)..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        return new KeyValuePair<string, long>(name, long.Parse(value, CultureInfo.InvariantCulture) * 1024);
    }

    private void ReadThermalZones(ICollection<TemperatureCandidate> candidates)
    {
        var thermalRoot = Path.Combine(sysRoot, "class", "thermal");
        if (!Directory.Exists(thermalRoot)) return;

        try
        {
            foreach (var directory in Directory.EnumerateDirectories(thermalRoot, "thermal_zone*"))
            {
                var sensor = ReadText(Path.Combine(directory, "type")) ?? Path.GetFileName(directory);
                AddCandidate(candidates, Path.Combine(directory, "temp"), sensor);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Alguns kernels não permitem enumerar todos os sensores.
        }
    }

    private void ReadHardwareMonitors(ICollection<TemperatureCandidate> candidates)
    {
        var hwmonRoot = Path.Combine(sysRoot, "class", "hwmon");
        if (!Directory.Exists(hwmonRoot)) return;

        try
        {
            foreach (var directory in Directory.EnumerateDirectories(hwmonRoot, "hwmon*"))
            {
                var chip = ReadText(Path.Combine(directory, "name")) ?? Path.GetFileName(directory);
                foreach (var inputPath in Directory.EnumerateFiles(directory, "temp*_input"))
                {
                    var labelPath = inputPath.Replace("_input", "_label", StringComparison.Ordinal);
                    var label = ReadText(labelPath);
                    var sensor = string.IsNullOrWhiteSpace(label) ? chip : $"{chip}:{label}";
                    AddCandidate(candidates, inputPath, sensor);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A ausência de temperatura não impede as restantes métricas.
        }
    }

    private static void AddCandidate(
        ICollection<TemperatureCandidate> candidates,
        string temperaturePath,
        string sensor)
    {
        var raw = ReadText(temperaturePath);
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return;

        var celsius = Math.Abs(value) > 200 ? value / 1000d : value;
        if (celsius is < -20 or > 150) return;

        candidates.Add(new TemperatureCandidate(celsius, sensor, SensorPriority(sensor)));
    }

    private static int SensorPriority(string sensor)
    {
        var normalized = sensor.ToLowerInvariant();
        return normalized.Contains("package")
            || normalized.Contains("coretemp")
            || normalized.Contains("k10temp")
            || normalized.Contains("cpu")
            || normalized.Contains("x86_pkg")
            ? 0
            : normalized.Contains("acpi") ? 1 : 2;
    }

    private static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static MemoryMetrics UnavailableMemory() => new(null, null, null, null);

    private sealed record TemperatureCandidate(double Celsius, string Sensor, int Priority);
    private sealed record CpuSample(ulong Idle, ulong Total);
}
