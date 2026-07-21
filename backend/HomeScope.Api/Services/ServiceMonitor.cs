using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using HomeScope.Api.Options;
using Microsoft.Extensions.Options;

namespace HomeScope.Api.Services;

public sealed class ServiceMonitor(
    IHttpClientFactory httpClientFactory,
    IServiceDiscovery discovery,
    IOptionsMonitor<ServiceMonitoringOptions> options) : IServiceMonitor
{
    public async Task<IReadOnlyList<ServiceCheckResult>> CheckAllAsync(CancellationToken cancellationToken)
    {
        var targets = options.CurrentValue.Targets.Where(target => target.Enabled).ToArray();
        var configuredChecks = Task.WhenAll(targets.Select(target => CheckTargetAsync(target, cancellationToken)));
        var discoveredChecks = discovery.DiscoverAsync(cancellationToken);
        await Task.WhenAll(configuredChecks, discoveredChecks);

        return configuredChecks.Result
            .Concat(discoveredChecks.Result)
            .GroupBy(check => check.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();
    }

    private async Task<ServiceCheckResult> CheckTargetAsync(
        ServiceTargetOptions target,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(target.TimeoutSeconds));
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var result = target.Type.Trim().ToLowerInvariant() switch
            {
                "http" => await CheckHttpAsync(target, timeout.Token),
                "tcp" => await CheckTcpAsync(target, timeout.Token),
                "systemd" => await CheckSystemdAsync(target, timeout.Token),
                "docker" => await CheckDockerAsync(target, timeout.Token),
                _ => new CheckOutcome("offline", "Tipo de verificação inválido"),
            };

            stopwatch.Stop();
            return CreateResult(target, result, stopwatch.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            return CreateResult(target, new CheckOutcome("offline", "Tempo limite excedido"), stopwatch.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException
            or SocketException
            or IOException
            or Win32Exception
            or InvalidOperationException)
        {
            stopwatch.Stop();
            return CreateResult(target, new CheckOutcome("offline", FailureDetail(target.Type)), stopwatch.Elapsed.TotalMilliseconds);
        }
    }

    private async Task<CheckOutcome> CheckHttpAsync(
        ServiceTargetOptions target,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(new HttpMethod(target.Method), target.Address);
        using var response = await httpClientFactory.CreateClient("ServiceMonitor")
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        var statusCode = (int)response.StatusCode;
        var expected = target.ExpectedStatusCodes.Length > 0
            ? target.ExpectedStatusCodes.Contains(statusCode)
            : statusCode is >= 200 and <= 299;

        return new CheckOutcome(
            expected ? "operational" : "warning",
            $"HTTP · {statusCode} {response.ReasonPhrase}".TrimEnd());
    }

    private static async Task<CheckOutcome> CheckTcpAsync(
        ServiceTargetOptions target,
        CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(target.Address, target.Port!.Value, cancellationToken);
        return new CheckOutcome("operational", $"TCP · porta {target.Port}");
    }

    private static async Task<CheckOutcome> CheckSystemdAsync(
        ServiceTargetOptions target,
        CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
        {
            return new CheckOutcome("offline", "systemd indisponível neste sistema");
        }

        var result = await RunProcessAsync(
            "systemctl",
            ["show", target.ServiceName, "--property=LoadState", "--property=ActiveState", "--property=SubState", "--no-page"],
            cancellationToken);

        var properties = result.StandardOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.OrdinalIgnoreCase);

        var loadState = properties.GetValueOrDefault("LoadState", "unknown");
        var activeState = properties.GetValueOrDefault("ActiveState", "unknown");
        var subState = properties.GetValueOrDefault("SubState", "unknown");

        if (loadState == "not-found")
        {
            return new CheckOutcome("offline", "systemd · serviço não encontrado");
        }

        var status = activeState switch
        {
            "active" => "operational",
            "activating" or "deactivating" or "reloading" => "warning",
            _ => "offline",
        };

        return new CheckOutcome(status, $"systemd · {activeState}/{subState}");
    }

    private static async Task<CheckOutcome> CheckDockerAsync(
        ServiceTargetOptions target,
        CancellationToken cancellationToken)
    {
        var result = await RunProcessAsync(
            "docker",
            ["inspect", "--format", "{{.State.Status}}|{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}", target.ContainerName],
            cancellationToken);

        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            return new CheckOutcome("offline", "Docker · container não encontrado");
        }

        var states = result.StandardOutput.Trim().Split('|', 2);
        var containerState = states[0];
        var healthState = states.Length > 1 ? states[1] : "none";

        var status = containerState switch
        {
            "running" when healthState == "unhealthy" => "warning",
            "running" => "operational",
            "restarting" or "paused" => "warning",
            _ => "offline",
        };

        var detail = healthState is "none" or ""
            ? $"Docker · {containerState}"
            : $"Docker · {containerState}/{healthState}";
        return new CheckOutcome(status, detail);
    }

    private static async Task<ProcessResult> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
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

        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        process.Start();
        var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardError = process.StandardError.ReadToEndAsync(cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken);
            return new ProcessResult(process.ExitCode, await standardOutput, await standardError);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            throw;
        }
    }

    private static ServiceCheckResult CreateResult(
        ServiceTargetOptions target,
        CheckOutcome outcome,
        double latencyMs) => new(
            target.Id,
            target.Name,
            target.Type.Trim().ToLowerInvariant(),
            outcome.Status,
            outcome.Detail,
            Math.Round(latencyMs, 1),
            DateTimeOffset.UtcNow);

    private static string FailureDetail(string type) => type.Trim().ToLowerInvariant() switch
    {
        "http" => "HTTP · sem resposta",
        "tcp" => "TCP · ligação recusada",
        "systemd" => "systemd · verificação indisponível",
        "docker" => "Docker · verificação indisponível",
        _ => "Verificação indisponível",
    };

    private sealed record CheckOutcome(string Status, string Detail);
    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);
}
