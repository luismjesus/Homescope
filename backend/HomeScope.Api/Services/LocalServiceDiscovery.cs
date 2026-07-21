using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using HomeScope.Api.Options;
using Microsoft.Extensions.Options;

namespace HomeScope.Api.Services;

public sealed partial class LocalServiceDiscovery(
    IHttpClientFactory httpClientFactory,
    INetworkDiscovery networkDiscovery,
    IOptionsMonitor<ServiceMonitoringOptions> options) : IServiceDiscovery
{
    public async Task<IReadOnlyList<ServiceCheckResult>> DiscoverAsync(CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        if (!settings.AutoDiscovery.Enabled)
        {
            return [];
        }

        var configuredPorts = GetConfiguredPorts(settings.Targets);
        var excludedPorts = settings.AutoDiscovery.ExcludedPorts.ToHashSet();
        var listeners = IPGlobalProperties.GetIPGlobalProperties()
            .GetActiveTcpListeners()
            .Where(endpoint => !configuredPorts.Contains(endpoint.Port) && !excludedPorts.Contains(endpoint.Port))
            .GroupBy(endpoint => endpoint.Port)
            .Select(group => ChooseEndpoint(group))
            .OrderBy(endpoint => endpoint.Port)
            .ToArray();

        var processNames = await GetListeningProcessNamesAsync(cancellationToken);
        var listenerChecksTask = Task.WhenAll(listeners.Select(endpoint =>
            DiscoverListenerAsync(endpoint, processNames.GetValueOrDefault(endpoint.Port), settings.AutoDiscovery, cancellationToken)));
        var dockerChecksTask = settings.AutoDiscovery.IncludeDocker
            ? DiscoverDockerAsync(settings.Targets, cancellationToken)
            : Task.FromResult<IReadOnlyList<ServiceCheckResult>>([]);
        var systemdChecksTask = settings.AutoDiscovery.IncludeSystemd && OperatingSystem.IsLinux()
            ? DiscoverSystemdAsync(settings.Targets, cancellationToken)
            : Task.FromResult<IReadOnlyList<ServiceCheckResult>>([]);
        var networkChecksTask = settings.AutoDiscovery.IncludeLocalNetwork
            ? networkDiscovery.DiscoverServicesAsync(cancellationToken)
            : Task.FromResult<IReadOnlyList<ServiceCheckResult>>([]);

        await Task.WhenAll(listenerChecksTask, dockerChecksTask, systemdChecksTask, networkChecksTask);

        return listenerChecksTask.Result
            .Concat(dockerChecksTask.Result)
            .Concat(systemdChecksTask.Result)
            .Concat(networkChecksTask.Result)
            .Take(settings.AutoDiscovery.MaxDiscoveredServices)
            .ToArray();
    }

    private async Task<ServiceCheckResult> DiscoverListenerAsync(
        IPEndPoint endpoint,
        string? processName,
        ServiceAutoDiscoveryOptions settings,
        CancellationToken cancellationToken)
    {
        var checkedAtUtc = DateTimeOffset.UtcNow;
        if (settings.ProbeHttp)
        {
            var httpResult = await TryProbeHttpAsync(endpoint, settings.HttpProbeTimeoutMilliseconds, cancellationToken);
            if (httpResult is not null)
            {
                var name = !string.IsNullOrWhiteSpace(httpResult.Title)
                    ? httpResult.Title
                    : BuildListenerName(processName, endpoint.Port);
                return new ServiceCheckResult(
                    $"auto-http-{endpoint.Port}",
                    name,
                    "http",
                    httpResult.StatusCode >= 500 ? "warning" : "operational",
                    $"HTTP · {httpResult.StatusCode} · porta {endpoint.Port}",
                    httpResult.LatencyMs,
                    checkedAtUtc);
            }
        }

        return new ServiceCheckResult(
            $"auto-tcp-{endpoint.Port}",
            BuildListenerName(processName, endpoint.Port),
            "tcp",
            "operational",
            $"TCP · porta {endpoint.Port}",
            null,
            checkedAtUtc);
    }

    private async Task<HttpProbeResult?> TryProbeHttpAsync(
        IPEndPoint endpoint,
        int timeoutMilliseconds,
        CancellationToken cancellationToken)
    {
        var schemes = endpoint.Port is 443 or 8443 or 9443 ? new[] { "https", "http" } : new[] { "http", "https" };
        foreach (var scheme in schemes)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(timeoutMilliseconds));
            var stopwatch = Stopwatch.StartNew();

            try
            {
                var host = GetProbeAddress(endpoint.Address).ToString();
                var uri = new UriBuilder(scheme, host, endpoint.Port).Uri;
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                using var response = await httpClientFactory.CreateClient("ServiceDiscovery")
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                stopwatch.Stop();

                var title = await TryReadHtmlTitleAsync(response, timeout.Token);
                return new HttpProbeResult((int)response.StatusCode, title, Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // A porta pode usar outro protocolo.
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidOperationException)
            {
                // Tenta o protocolo seguinte ou mantém o serviço como TCP.
            }
        }

        return null;
    }

    private static async Task<string?> TryReadHtmlTitleAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentType?.MediaType?.Contains("html", StringComparison.OrdinalIgnoreCase) != true)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var buffer = new char[8_192];
        var read = await reader.ReadBlockAsync(buffer.AsMemory(), cancellationToken);
        var match = HtmlTitle().Match(new string(buffer, 0, read));
        if (!match.Success) return null;

        var title = WebUtility.HtmlDecode(Whitespace().Replace(match.Groups[1].Value, " ")).Trim();
        return string.IsNullOrWhiteSpace(title) ? null : title[..Math.Min(title.Length, 80)];
    }

    private static async Task<IReadOnlyList<ServiceCheckResult>> DiscoverDockerAsync(
        IEnumerable<ServiceTargetOptions> configuredTargets,
        CancellationToken cancellationToken)
    {
        var configuredContainers = configuredTargets
            .Where(target => target.Enabled && target.Type.Equals("docker", StringComparison.OrdinalIgnoreCase))
            .Select(target => target.ContainerName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        try
        {
            var result = await RunProcessAsync(
                "docker",
                ["ps", "-a", "--format", "{{.ID}}|{{.Names}}|{{.State}}|{{.Status}}"],
                TimeSpan.FromSeconds(3),
                cancellationToken);
            if (result.ExitCode != 0) return [];

            return result.StandardOutput
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Split('|', 4))
                .Where(parts => parts.Length == 4 && !configuredContainers.Contains(parts[1]))
                .Select(parts =>
                {
                    var state = parts[2].ToLowerInvariant();
                    var statusText = parts[3];
                    var status = state switch
                    {
                        "running" when statusText.Contains("unhealthy", StringComparison.OrdinalIgnoreCase) => "warning",
                        "running" => "operational",
                        "restarting" or "paused" => "warning",
                        _ => "offline",
                    };
                    return new ServiceCheckResult(
                        $"auto-docker-{parts[0]}",
                        parts[1],
                        "docker",
                        status,
                        $"Docker · {statusText}",
                        null,
                        DateTimeOffset.UtcNow);
                })
                .ToArray();
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or InvalidOperationException or OperationCanceledException)
        {
            return [];
        }
    }

    private static async Task<IReadOnlyList<ServiceCheckResult>> DiscoverSystemdAsync(
        IEnumerable<ServiceTargetOptions> configuredTargets,
        CancellationToken cancellationToken)
    {
        var configuredUnits = configuredTargets
            .Where(target => target.Enabled && target.Type.Equals("systemd", StringComparison.OrdinalIgnoreCase))
            .Select(target => target.ServiceName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        try
        {
            var result = await RunProcessAsync(
                "systemctl",
                ["list-units", "--type=service", "--all", "--no-legend", "--no-pager"],
                TimeSpan.FromSeconds(5),
                cancellationToken);
            if (result.ExitCode != 0) return [];

            return result.StandardOutput
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim().Split([' ', '\t'], 5, StringSplitOptions.RemoveEmptyEntries))
                .Where(parts => parts.Length >= 4 && !configuredUnits.Contains(parts[0]))
                .Select(parts =>
                {
                    var unit = parts[0];
                    var active = parts[2];
                    var sub = parts[3];
                    var description = parts.Length == 5 ? parts[4] : unit;
                    var status = active switch
                    {
                        "active" => "operational",
                        "activating" or "deactivating" or "reloading" => "warning",
                        _ => "offline",
                    };
                    return new ServiceCheckResult(
                        $"auto-systemd-{NormalizeId(unit)}",
                        description,
                        "systemd",
                        status,
                        $"systemd · {active}/{sub}",
                        null,
                        DateTimeOffset.UtcNow);
                })
                .ToArray();
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or InvalidOperationException or OperationCanceledException)
        {
            return [];
        }
    }

    private static async Task<Dictionary<int, string>> GetListeningProcessNamesAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = OperatingSystem.IsWindows()
                ? await RunProcessAsync("netstat", ["-ano", "-p", "tcp"], TimeSpan.FromSeconds(3), cancellationToken)
                : await RunProcessAsync("ss", ["-H", "-lntp"], TimeSpan.FromSeconds(3), cancellationToken);
            var portToPid = OperatingSystem.IsWindows()
                ? ParseWindowsNetstat(result.StandardOutput)
                : ParseLinuxSs(result.StandardOutput);

            var names = new Dictionary<int, string>();
            foreach (var (port, pid) in portToPid)
            {
                try
                {
                    names[port] = Process.GetProcessById(pid).ProcessName;
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
                {
                    // O processo pode ter terminado ou estar protegido.
                }
            }

            return names;
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or InvalidOperationException or OperationCanceledException)
        {
            return [];
        }
    }

    private static Dictionary<int, int> ParseWindowsNetstat(string output)
    {
        var result = new Dictionary<int, int>();
        foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5 || !parts[0].Equals("TCP", StringComparison.OrdinalIgnoreCase) || !parts[3].Equals("LISTENING", StringComparison.OrdinalIgnoreCase)) continue;
            if (TryReadPort(parts[1], out var port) && int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
            {
                result[port] = pid;
            }
        }

        return result;
    }

    private static Dictionary<int, int> ParseLinuxSs(string output)
    {
        var result = new Dictionary<int, int>();
        foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            var pidMatch = ProcessId().Match(line);
            if (parts.Length >= 5 && TryReadPort(parts[3], out var port) && pidMatch.Success
                && int.TryParse(pidMatch.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
            {
                result[port] = pid;
            }
        }

        return result;
    }

    private static async Task<ProcessResult> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            },
        };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);

        process.Start();
        var output = process.StandardOutput.ReadToEndAsync(linked.Token);
        var error = process.StandardError.ReadToEndAsync(linked.Token);
        try
        {
            await process.WaitForExitAsync(linked.Token);
            return new ProcessResult(process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw;
        }
    }

    private static HashSet<int> GetConfiguredPorts(IEnumerable<ServiceTargetOptions> targets)
    {
        var ports = new HashSet<int>();
        foreach (var target in targets.Where(target => target.Enabled))
        {
            if (target.Type.Equals("tcp", StringComparison.OrdinalIgnoreCase) && target.Port is int tcpPort)
            {
                ports.Add(tcpPort);
            }
            else if (target.Type.Equals("http", StringComparison.OrdinalIgnoreCase)
                && Uri.TryCreate(target.Address, UriKind.Absolute, out var uri))
            {
                ports.Add(uri.Port);
            }
        }

        return ports;
    }

    private static IPEndPoint ChooseEndpoint(IEnumerable<IPEndPoint> endpoints) => endpoints
        .OrderByDescending(endpoint => IPAddress.IsLoopback(endpoint.Address))
        .ThenBy(endpoint => endpoint.AddressFamily)
        .First();

    private static IPAddress GetProbeAddress(IPAddress address)
    {
        if (address.Equals(IPAddress.Any)) return IPAddress.Loopback;
        if (address.Equals(IPAddress.IPv6Any)) return IPAddress.IPv6Loopback;
        return address;
    }

    private static bool TryReadPort(string endpoint, out int port)
    {
        var separator = endpoint.LastIndexOf(':');
        if (separator >= 0)
        {
            return int.TryParse(endpoint[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out port);
        }

        port = 0;
        return false;
    }

    private static string BuildListenerName(string? processName, int port) =>
        string.IsNullOrWhiteSpace(processName) ? $"Serviço na porta {port}" : $"{processName} · porta {port}";

    private static string NormalizeId(string value)
    {
        var normalized = NonIdentifier().Replace(value.ToLowerInvariant(), "-").Trim('-');
        return string.IsNullOrWhiteSpace(normalized) ? "service" : normalized;
    }

    [GeneratedRegex("<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTitle();

    [GeneratedRegex("\\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    [GeneratedRegex("pid=(\\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex ProcessId();

    [GeneratedRegex("[^a-z0-9._-]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonIdentifier();

    private sealed record HttpProbeResult(int StatusCode, string? Title, double LatencyMs);
    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);
}
