using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HomeScope.Api.Models;
using LibreHardwareMonitor.Hardware;

namespace HomeScope.Api.Services;

internal interface IWindowsMetricsReader : IDisposable
{
    double? ReadCpuUsage();
    MemoryMetrics ReadMemory();
    TemperatureMetrics ReadTemperature();
}

internal static class WindowsMetricsReaderFactory
{
    // Mantém o carregamento da biblioteca de hardware do Windows fora do caminho Linux.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IWindowsMetricsReader Create() => new WindowsMetricsReader();
}

internal sealed class WindowsMetricsReader : IWindowsMetricsReader
{
    private CpuSample? _previousCpuSample;
    private readonly Computer _computer = new()
    {
        IsCpuEnabled = true,
        IsMotherboardEnabled = true,
    };
    private bool _hardwareMonitorOpened;

    public double? ReadCpuUsage()
    {
        if (!GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
        {
            return null;
        }

        var current = new CpuSample(ToUInt64(idleTime), ToUInt64(kernelTime) + ToUInt64(userTime));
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

    public MemoryMetrics ReadMemory()
    {
        var status = new MemoryStatusEx();
        if (!GlobalMemoryStatusEx(status))
        {
            return new MemoryMetrics(null, null, null, null);
        }

        var total = (long)Math.Min(status.TotalPhysical, long.MaxValue);
        var available = (long)Math.Min(status.AvailablePhysical, long.MaxValue);
        var used = Math.Max(0, total - available);
        return new MemoryMetrics(total, used, available, total <= 0 ? null : Math.Round(used * 100d / total, 1));
    }

    public TemperatureMetrics ReadTemperature()
    {
        try
        {
            if (!_hardwareMonitorOpened)
            {
                _computer.Open();
                _hardwareMonitorOpened = true;
            }

            var candidates = new List<TemperatureCandidate>();
            foreach (var hardware in _computer.Hardware)
            {
                ReadTemperatureSensors(hardware, candidates);
            }

            var selected = candidates
                .OrderBy(candidate => candidate.HardwarePriority)
                .ThenBy(candidate => candidate.SensorPriority)
                .ThenByDescending(candidate => candidate.Celsius)
                .FirstOrDefault();

            return selected is null
                ? new TemperatureMetrics(null, null)
                : new TemperatureMetrics(Math.Round(selected.Celsius, 1), selected.Sensor);
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or UnauthorizedAccessException
            or IOException
            or ExternalException)
        {
            return new TemperatureMetrics(null, null);
        }
    }

    private static void ReadTemperatureSensors(
        IHardware hardware,
        ICollection<TemperatureCandidate> candidates)
    {
        hardware.Update();

        foreach (var sensor in hardware.Sensors)
        {
            if (sensor.SensorType != SensorType.Temperature || sensor.Value is not float value || value is < -20 or > 150)
            {
                continue;
            }

            candidates.Add(new TemperatureCandidate(
                value,
                sensor.Name,
                HardwarePriority(hardware.HardwareType),
                SensorPriority(sensor.Name)));
        }

        foreach (var subHardware in hardware.SubHardware)
        {
            ReadTemperatureSensors(subHardware, candidates);
        }
    }

    private static int HardwarePriority(HardwareType hardwareType) => hardwareType switch
    {
        HardwareType.Cpu => 0,
        HardwareType.Motherboard => 1,
        _ => 2,
    };

    private static int SensorPriority(string sensorName)
    {
        var normalized = sensorName.ToLowerInvariant();
        if (normalized.Contains("package")) return 0;
        if (normalized.Contains("average")) return 1;
        if (normalized.Contains("cpu")) return 2;
        if (normalized.Contains("core")) return 3;
        return 4;
    }

    public void Dispose()
    {
        if (_hardwareMonitorOpened)
        {
            _computer.Close();
        }
    }

    private static ulong ToUInt64(NativeFileTime time) => ((ulong)time.High << 32) | time.Low;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(
        out NativeFileTime idleTime,
        out NativeFileTime kernelTime,
        out NativeFileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatusEx buffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeFileTime
    {
        public uint Low;
        public uint High;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private sealed class MemoryStatusEx
    {
        public uint Length = (uint)Marshal.SizeOf<MemoryStatusEx>();
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    private sealed record CpuSample(ulong Idle, ulong Total);
    private sealed record TemperatureCandidate(
        double Celsius,
        string Sensor,
        int HardwarePriority,
        int SensorPriority);
}
