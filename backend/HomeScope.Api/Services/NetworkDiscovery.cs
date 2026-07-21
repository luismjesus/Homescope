using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using HomeScope.Api.Models;
using HomeScope.Api.Options;
using Microsoft.Extensions.Options;

namespace HomeScope.Api.Services;

public sealed partial class NetworkDiscovery(
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<ServiceMonitoringOptions> options,
    DeviceAliasStore deviceAliases,
    IMdnsNameResolver mdnsNames,
    ISsdpNameResolver ssdpNames,
    INetBiosNameResolver netBiosNames,
    HistoryEventStore history,
    ILogger<NetworkDiscovery> logger) : INetworkDiscovery
{
    private readonly SemaphoreSlim _scanLock = new(1, 1);
    private readonly object _stateLock = new();
    private readonly Dictionary<string, TrackedDevice> _trackedDevices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TrackedService> _trackedServices = new(StringComparer.OrdinalIgnoreCase);
    private NetworkDeviceMonitoringSnapshot? _currentDevices;
    private ServiceCheckResult[] _currentServices = [];
    private DateTimeOffset _lastDeviceScanUtc;
    private DateTimeOffset _lastServiceScanUtc;

    public NetworkDeviceMonitoringSnapshot? CurrentDevices => Volatile.Read(ref _currentDevices);

    public void RenameDevice(string id, string name)
    {
        lock (_stateLock)
        {
            var current = _currentDevices;
            if (current is null) return;

            var devices = current.Devices
                .Select(device => device.Id.Equals(id, StringComparison.OrdinalIgnoreCase)
                    ? device with { Name = name, IsIdentified = true }
                    : device)
                .ToArray();
            Volatile.Write(ref _currentDevices, current with { Devices = devices });
        }
    }

    public async Task<IReadOnlyList<ServiceCheckResult>> DiscoverServicesAsync(CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue.AutoDiscovery;
        if (!settings.IncludeLocalNetwork)
        {
            Volatile.Write(ref _currentDevices, new NetworkDeviceMonitoringSnapshot(DateTimeOffset.UtcNow, []));
            Volatile.Write(ref _currentServices, []);
            return [];
        }

        var now = DateTimeOffset.UtcNow;
        var deviceScanDue = IsDue(_lastDeviceScanUtc, settings.NetworkScanIntervalSeconds, now);
        var serviceScanDue = IsDue(_lastServiceScanUtc, settings.NetworkServiceScanIntervalSeconds, now);
        if (!deviceScanDue && !serviceScanDue)
        {
            return Volatile.Read(ref _currentServices);
        }

        await _scanLock.WaitAsync(cancellationToken);
        try
        {
            now = DateTimeOffset.UtcNow;
            deviceScanDue = IsDue(_lastDeviceScanUtc, settings.NetworkScanIntervalSeconds, now);
            serviceScanDue = IsDue(_lastServiceScanUtc, settings.NetworkServiceScanIntervalSeconds, now);
            if (!deviceScanDue && !serviceScanDue)
            {
                return Volatile.Read(ref _currentServices);
            }

            var scopes = GetNetworkScopes();
            if (scopes.Count == 0)
            {
                UpdateState(deviceScanDue ? [] : null, serviceScanDue ? [] : null, now, settings);
                return Volatile.Read(ref _currentServices);
            }

            IReadOnlyList<DiscoveredDevice>? devices = null;
            IPAddress[] remoteAddresses;
            if (deviceScanDue)
            {
                var hosts = EnumerateHosts(scopes, settings.MaxNetworkHosts);
                var onlineAddresses = await ProbeHostsAsync(hosts, settings, cancellationToken);
                var neighbours = await ReadNeighbourTableAsync(cancellationToken);
                foreach (var neighbour in neighbours.Where(pair => pair.Value.IsReachable).Select(pair => pair.Key).Where(hosts.Contains))
                {
                    onlineAddresses.Add(neighbour);
                }

                var localAddresses = scopes.Select(scope => scope.LocalAddress).ToHashSet();
                remoteAddresses = onlineAddresses
                    .Where(address => !localAddresses.Contains(address))
                    .OrderBy(ToUInt32)
                    .ToArray();
                var macAddresses = neighbours.ToDictionary(pair => pair.Key, pair => pair.Value.MacAddress);
                devices = await BuildDiscoveredDevicesAsync(scopes, remoteAddresses, macAddresses, settings, cancellationToken);
            }
            else
            {
                remoteAddresses = CurrentDevices?.Devices
                    .Where(device => device.Status == "online" && !device.IsLocalHost)
                    .Select(device => IPAddress.TryParse(device.IpAddress, out var address) ? address : null)
                    .Where(address => address is not null)
                    .Cast<IPAddress>()
                    .ToArray() ?? [];
            }

            var services = serviceScanDue
                ? await DiscoverNetworkServicesAsync(remoteAddresses, settings, cancellationToken)
                : null;

            UpdateState(devices, services, now, settings);
            logger.LogDebug(
                "Pesquisa da rede concluída: presença={DeviceScan}, serviços={ServiceScan}.",
                deviceScanDue,
                serviceScanDue);
            return Volatile.Read(ref _currentServices);
        }
        finally
        {
            _scanLock.Release();
        }
    }

    private void UpdateState(
        IReadOnlyList<DiscoveredDevice>? discoveredDevices,
        IReadOnlyList<ServiceCheckResult>? discoveredServices,
        DateTimeOffset scannedAtUtc,
        ServiceAutoDiscoveryOptions settings)
    {
        lock (_stateLock)
        {
            var retention = TimeSpan.FromMinutes(settings.NetworkOfflineRetentionMinutes);
            if (discoveredDevices is not null)
            {
                var activeDeviceIps = discoveredDevices.Select(device => device.IpAddress).ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var device in discoveredDevices)
                {
                    var hasPrevious = _trackedDevices.TryGetValue(device.IpAddress, out var previous);
                    if (!hasPrevious && !string.IsNullOrWhiteSpace(device.MacAddress))
                    {
                        var previousByMac = _trackedDevices.FirstOrDefault(pair =>
                            pair.Value.MacAddress?.Equals(device.MacAddress, StringComparison.OrdinalIgnoreCase) == true);
                        if (!string.IsNullOrWhiteSpace(previousByMac.Key))
                        {
                            previous = previousByMac.Value;
                            hasPrevious = true;
                            _trackedDevices.Remove(previousByMac.Key);
                        }
                    }

                    if (hasPrevious && previous is not null)
                    {
                        var macAddress = device.MacAddress ?? previous.MacAddress;
                        var displayName = ResolveDeviceName(device.IpAddress, macAddress, device.Name);
                        if (!device.IsLocalHost && _lastDeviceScanUtc != default && previous.LastSeenAtUtc < _lastDeviceScanUtc)
                        {
                            history.Publish(
                                "device",
                                "device.rejoined",
                                "info",
                                $"{displayName} voltou à rede",
                                $"Detetado novamente em {device.IpAddress}",
                                BuildDeviceId(device.IpAddress, macAddress));
                        }

                        _trackedDevices[device.IpAddress] = previous with
                        {
                            Name = device.Name,
                            Description = device.Description,
                            IpAddress = device.IpAddress,
                            MacAddress = macAddress,
                            LastSeenAtUtc = scannedAtUtc,
                            IsIdentified = device.IsIdentified,
                            IsLocalHost = device.IsLocalHost,
                        };
                    }
                    else
                    {
                        _trackedDevices[device.IpAddress] = new TrackedDevice(
                            device.Name,
                            device.Description,
                            device.IpAddress,
                            device.MacAddress,
                            scannedAtUtc,
                            scannedAtUtc,
                            device.IsIdentified,
                            device.IsLocalHost);

                        if (!device.IsLocalHost)
                        {
                            var displayName = ResolveDeviceName(device.IpAddress, device.MacAddress, device.Name);
                            var macDetail = string.IsNullOrWhiteSpace(device.MacAddress) ? string.Empty : $" · {device.MacAddress}";
                            history.Publish(
                                "device",
                                "device.joined",
                                displayName != "Dispositivo desconhecido" ? "info" : "warning",
                                displayName != "Dispositivo desconhecido" ? $"{displayName} entrou na rede" : "Novo dispositivo por identificar",
                                $"{device.IpAddress}{macDetail}",
                                BuildDeviceId(device.IpAddress, device.MacAddress));
                        }
                    }
                }

                if (_lastDeviceScanUtc != default)
                {
                    foreach (var device in _trackedDevices.Values.Where(device =>
                        !device.IsLocalHost
                        && !activeDeviceIps.Contains(device.IpAddress)
                        && device.LastSeenAtUtc == _lastDeviceScanUtc))
                    {
                        var displayName = ResolveDeviceName(device.IpAddress, device.MacAddress, device.Name);
                        history.Publish(
                            "device",
                            "device.left",
                            "neutral",
                            $"{displayName} saiu da rede",
                            $"Última deteção em {device.IpAddress}",
                            BuildDeviceId(device.IpAddress, device.MacAddress));
                    }
                }

                foreach (var staleIp in _trackedDevices
                    .Where(pair => !activeDeviceIps.Contains(pair.Key) && scannedAtUtc - pair.Value.LastSeenAtUtc > retention)
                    .Select(pair => pair.Key)
                    .ToArray())
                {
                    _trackedDevices.Remove(staleIp);
                }

                var deviceSnapshots = _trackedDevices.Values
                    .Select(device =>
                    {
                        var id = BuildDeviceId(device.IpAddress, device.MacAddress);
                        var alias = ResolveDeviceAlias(device.IpAddress, device.MacAddress);
                        var name = alias ?? device.Name;
                        return new NetworkDeviceSnapshot(
                            id,
                            name,
                            device.Description,
                            device.IpAddress,
                            device.MacAddress,
                            activeDeviceIps.Contains(device.IpAddress) ? "online" : "offline",
                            device.FirstSeenAtUtc,
                            device.LastSeenAtUtc,
                            scannedAtUtc - device.FirstSeenAtUtc < TimeSpan.FromMinutes(10),
                            device.IsIdentified || alias is not null,
                            device.IsLocalHost);
                    })
                    .OrderByDescending(device => device.Status == "online")
                    .ThenBy(device => ParseAddress(device.IpAddress), Comparer<IPAddress>.Create((left, right) => ToUInt32(left).CompareTo(ToUInt32(right))))
                    .ToArray();

                _lastDeviceScanUtc = scannedAtUtc;
                Volatile.Write(ref _currentDevices, new NetworkDeviceMonitoringSnapshot(scannedAtUtc, deviceSnapshots));
            }

            if (discoveredServices is not null)
            {
                var activeServiceIds = discoveredServices.Select(service => service.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var service in discoveredServices)
                {
                    _trackedServices[service.Id] = new TrackedService(service, scannedAtUtc);
                }

                foreach (var pair in _trackedServices.Where(pair => !activeServiceIds.Contains(pair.Key)).ToArray())
                {
                    if (scannedAtUtc - pair.Value.LastSeenAtUtc > retention)
                    {
                        _trackedServices.Remove(pair.Key);
                        continue;
                    }

                    var previous = pair.Value.Check;
                    _trackedServices[pair.Key] = pair.Value with
                    {
                        Check = previous with
                        {
                            Status = "offline",
                            Detail = $"Rede · sem resposta · {ReadEndpointFromDetail(previous.Detail)}",
                            LatencyMs = null,
                            CheckedAtUtc = scannedAtUtc,
                        },
                    };
                }

                var services = _trackedServices.Values
                    .Select(value => value.Check)
                    .OrderBy(service => service.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray();

                _lastServiceScanUtc = scannedAtUtc;
                Volatile.Write(ref _currentServices, services);
            }
        }
    }

    private static bool IsDue(DateTimeOffset lastScanUtc, int intervalSeconds, DateTimeOffset now) =>
        lastScanUtc == default || now - lastScanUtc >= TimeSpan.FromSeconds(intervalSeconds);

    private static IReadOnlyList<NetworkScope> GetNetworkScopes()
    {
        var scopes = new List<NetworkScope>();
        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (networkInterface.OperationalStatus != OperationalStatus.Up
                || networkInterface.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel
                || IsVirtualInterface(networkInterface))
            {
                continue;
            }

            var properties = networkInterface.GetIPProperties();
            if (!properties.GatewayAddresses.Any(gateway => gateway.Address.AddressFamily == AddressFamily.InterNetwork
                && !gateway.Address.Equals(IPAddress.Any)))
            {
                continue;
            }

            var macAddress = FormatMacAddress(networkInterface.GetPhysicalAddress());
            foreach (var unicast in properties.UnicastAddresses.Where(address => address.Address.AddressFamily == AddressFamily.InterNetwork))
            {
                if (!IsPrivateAddress(unicast.Address)) continue;
                var prefixLength = Math.Clamp(unicast.PrefixLength, 0, 32);
                if (prefixLength < 24) prefixLength = 24;
                scopes.Add(new NetworkScope(
                    unicast.Address,
                    prefixLength,
                    macAddress,
                    FriendlyInterfaceType(networkInterface.NetworkInterfaceType)));
            }
        }

        return scopes
            .GroupBy(scope => scope.LocalAddress)
            .Select(group => group.First())
            .ToArray();
    }

    private static HashSet<IPAddress> EnumerateHosts(IReadOnlyList<NetworkScope> scopes, int maxHosts)
    {
        var hosts = new HashSet<IPAddress>();
        foreach (var scope in scopes)
        {
            var address = ToUInt32(scope.LocalAddress);
            var mask = scope.PrefixLength == 0 ? 0u : uint.MaxValue << (32 - scope.PrefixLength);
            var network = address & mask;
            var broadcast = network | ~mask;
            for (var candidate = network + 1; candidate < broadcast && hosts.Count < maxHosts; candidate++)
            {
                var candidateAddress = FromUInt32(candidate);
                if (!candidateAddress.Equals(scope.LocalAddress)) hosts.Add(candidateAddress);
            }

            if (hosts.Count >= maxHosts) break;
        }

        return hosts;
    }

    private static async Task<HashSet<IPAddress>> ProbeHostsAsync(
        HashSet<IPAddress> hosts,
        ServiceAutoDiscoveryOptions settings,
        CancellationToken cancellationToken)
    {
        var online = new ConcurrentDictionary<IPAddress, byte>();
        await Parallel.ForEachAsync(hosts, new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = Math.Min(settings.MaxNetworkConcurrency, 64),
        }, async (address, token) =>
        {
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(address, settings.NetworkConnectTimeoutMilliseconds);
                if (reply.Status == IPStatus.Success) online.TryAdd(address, 0);
            }
            catch (Exception exception) when (exception is PingException or InvalidOperationException)
            {
                // A tabela de vizinhos ainda pode identificar o equipamento.
            }
        });

        return online.Keys.ToHashSet();
    }

    private async Task<IReadOnlyList<ServiceCheckResult>> DiscoverNetworkServicesAsync(
        IReadOnlyList<IPAddress> addresses,
        ServiceAutoDiscoveryOptions settings,
        CancellationToken cancellationToken)
    {
        var ports = settings.NetworkPorts
            .Except(settings.ExcludedPorts)
            .Distinct()
            .Order()
            .ToArray();
        var endpoints = addresses.SelectMany(address => ports.Select(port => new IPEndPoint(address, port)));
        var results = new ConcurrentBag<ServiceCheckResult>();

        await Parallel.ForEachAsync(endpoints, new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = settings.MaxNetworkConcurrency,
        }, async (endpoint, token) =>
        {
            var result = await TryDiscoverEndpointAsync(endpoint, settings, token);
            if (result is not null) results.Add(result);
        });

        return results.ToArray();
    }

    private async Task<ServiceCheckResult?> TryDiscoverEndpointAsync(
        IPEndPoint endpoint,
        ServiceAutoDiscoveryOptions settings,
        CancellationToken cancellationToken)
    {
        using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectTimeout.CancelAfter(TimeSpan.FromMilliseconds(settings.NetworkConnectTimeoutMilliseconds));
        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(endpoint.Address, endpoint.Port, connectTimeout.Token);
            stopwatch.Stop();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception) when (exception is SocketException or IOException or InvalidOperationException)
        {
            return null;
        }

        var checkedAtUtc = DateTimeOffset.UtcNow;
        if (settings.ProbeHttp)
        {
            var httpResult = await TryProbeHttpAsync(endpoint, settings.HttpProbeTimeoutMilliseconds, cancellationToken);
            if (httpResult is not null)
            {
                return new ServiceCheckResult(
                    $"lan-{NormalizeId(endpoint.Address.ToString())}-{endpoint.Port}",
                    httpResult.Title ?? FriendlyServiceName(endpoint.Address, endpoint.Port),
                    "http",
                    httpResult.StatusCode >= 500 ? "warning" : "operational",
                    $"Rede · HTTP {httpResult.StatusCode} · {endpoint.Address}:{endpoint.Port}",
                    httpResult.LatencyMs,
                    checkedAtUtc);
            }
        }

        return new ServiceCheckResult(
            $"lan-{NormalizeId(endpoint.Address.ToString())}-{endpoint.Port}",
            FriendlyServiceName(endpoint.Address, endpoint.Port),
            "tcp",
            "operational",
            $"Rede · TCP · {endpoint.Address}:{endpoint.Port}",
            Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1),
            checkedAtUtc);
    }

    private async Task<HttpProbeResult?> TryProbeHttpAsync(
        IPEndPoint endpoint,
        int timeoutMilliseconds,
        CancellationToken cancellationToken)
    {
        var schemes = endpoint.Port is 443 or 8443 or 8920 or 9443 ? new[] { "https", "http" } : new[] { "http", "https" };
        foreach (var scheme in schemes)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(timeoutMilliseconds));
            var stopwatch = Stopwatch.StartNew();
            try
            {
                var uri = new UriBuilder(scheme, endpoint.Address.ToString(), endpoint.Port).Uri;
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                using var response = await httpClientFactory.CreateClient("ServiceDiscovery")
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                stopwatch.Stop();
                var title = await TryReadHtmlTitleAsync(response, timeout.Token);
                return new HttpProbeResult((int)response.StatusCode, title, Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Tenta o protocolo seguinte.
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidOperationException)
            {
                // Mantém a porta como TCP se não responder em HTTP.
            }
        }

        return null;
    }

    private static async Task<string?> TryReadHtmlTitleAsync(HttpResponseMessage response, CancellationToken cancellationToken)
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

    private async Task<IReadOnlyList<DiscoveredDevice>> BuildDiscoveredDevicesAsync(
        IReadOnlyList<NetworkScope> scopes,
        IReadOnlyList<IPAddress> remoteAddresses,
        IReadOnlyDictionary<IPAddress, string> neighbours,
        ServiceAutoDiscoveryOptions settings,
        CancellationToken cancellationToken)
    {
        var devices = new ConcurrentBag<DiscoveredDevice>();
        foreach (var scope in scopes)
        {
            devices.Add(new DiscoveredDevice(
                "Servidor HomeScope",
                $"{scope.InterfaceType} · este servidor",
                scope.LocalAddress.ToString(),
                scope.MacAddress,
                true,
                true));
        }

        await Parallel.ForEachAsync(remoteAddresses, new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = Math.Min(settings.MaxNetworkConcurrency, 32),
        }, async (address, token) =>
        {
            var mdnsName = settings.IncludeMdns ? mdnsNames.GetName(address) : null;
            var ssdpName = settings.IncludeSsdp ? ssdpNames.GetName(address) : null;
            var dnsName = mdnsName is null && ssdpName is null
                ? await TryResolveHostNameAsync(address, settings.NetworkConnectTimeoutMilliseconds * 2, token)
                : null;
            var netBiosName = mdnsName is null && ssdpName is null && dnsName is null && settings.IncludeNetBios
                ? await netBiosNames.ResolveAsync(address, settings.NetworkConnectTimeoutMilliseconds * 3, token)
                : null;
            var hostName = mdnsName ?? ssdpName ?? dnsName ?? netBiosName;
            var identified = !string.IsNullOrWhiteSpace(hostName);
            devices.Add(new DiscoveredDevice(
                identified ? hostName! : "Dispositivo desconhecido",
                DescribeNameSource(mdnsName, ssdpName, dnsName, netBiosName),
                address.ToString(),
                neighbours.GetValueOrDefault(address),
                identified,
                false));
        });

        return devices.ToArray();
    }

    private static string DescribeNameSource(
        string? mdnsName,
        string? ssdpName,
        string? dnsName,
        string? netBiosName)
    {
        if (mdnsName is not null) return "Rede local · mDNS/Bonjour";
        if (ssdpName is not null) return "Rede local · UPnP/SSDP";
        if (dnsName is not null) return "Rede local · nome DNS";
        if (netBiosName is not null) return "Rede local · NetBIOS";
        return "Rede local · identidade por confirmar";
    }

    private static async Task<string?> TryResolveHostNameAsync(IPAddress address, int timeoutMilliseconds, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(timeoutMilliseconds, 300)));
        try
        {
            var entry = await Dns.GetHostEntryAsync(address).WaitAsync(timeout.Token);
            var hostName = entry.HostName.Trim().TrimEnd('.');
            return string.IsNullOrWhiteSpace(hostName) || hostName == address.ToString()
                ? null
                : hostName[..Math.Min(hostName.Length, 80)];
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException or ArgumentException)
        {
            return null;
        }
    }

    private static async Task<IReadOnlyDictionary<IPAddress, NeighbourEntry>> ReadNeighbourTableAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = OperatingSystem.IsWindows()
                ? await RunProcessAsync("netsh", ["interface", "ipv4", "show", "neighbors"], TimeSpan.FromSeconds(3), cancellationToken)
                : await RunProcessAsync("ip", ["neigh", "show"], TimeSpan.FromSeconds(3), cancellationToken);
            if (result.ExitCode != 0) return new Dictionary<IPAddress, NeighbourEntry>();

            var neighbours = new Dictionary<IPAddress, NeighbourEntry>();
            foreach (var line in result.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var ipMatch = Ipv4Address().Match(line);
                var macMatch = MacAddress().Match(line);
                if (ipMatch.Success && macMatch.Success && IPAddress.TryParse(ipMatch.Value, out var address)
                    && IsPrivateAddress(address))
                {
                    neighbours[address] = new NeighbourEntry(NormalizeMac(macMatch.Value), IsReachableNeighbourLine(line));
                }
            }

            return neighbours;
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or InvalidOperationException or OperationCanceledException)
        {
            return new Dictionary<IPAddress, NeighbourEntry>();
        }
    }

    private static bool IsReachableNeighbourLine(string line)
    {
        var state = line.TrimEnd().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        return OperatingSystem.IsWindows()
            ? state?.Equals("Reachable", StringComparison.OrdinalIgnoreCase) == true
            : state is "REACHABLE" or "PERMANENT";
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

    private static string FriendlyServiceName(IPAddress address, int port) => port switch
    {
        22 => $"SSH em {address}",
        1883 => $"MQTT em {address}",
        3306 => $"MySQL em {address}",
        5432 => $"PostgreSQL em {address}",
        6379 => $"Redis em {address}",
        8096 or 8920 => $"Jellyfin em {address}",
        8123 => $"Home Assistant em {address}",
        9200 => $"Elasticsearch em {address}",
        30120 => $"FiveM em {address}",
        32400 => $"Plex em {address}",
        _ => $"Serviço em {address}:{port}",
    };

    private static string ReadEndpointFromDetail(string detail)
    {
        var parts = detail.Split('·', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.LastOrDefault() ?? "endereço desconhecido";
    }

    private static bool IsPrivateAddress(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && (bytes[0] == 10
            || bytes[0] == 192 && bytes[1] == 168
            || bytes[0] == 172 && bytes[1] is >= 16 and <= 31);
    }

    private static bool IsVirtualInterface(NetworkInterface networkInterface)
    {
        var text = $"{networkInterface.Name} {networkInterface.Description}";
        return VirtualInterface().IsMatch(text);
    }

    private static string FriendlyInterfaceType(NetworkInterfaceType type) => type switch
    {
        NetworkInterfaceType.Wireless80211 => "Wi-Fi",
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.FastEthernetT => "Ethernet",
        _ => "Rede local",
    };

    private static string? FormatMacAddress(PhysicalAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 0 ? null : string.Join(':', bytes.Select(value => value.ToString("X2", CultureInfo.InvariantCulture)));
    }

    private static string NormalizeMac(string value)
    {
        var compact = value.Replace(":", string.Empty).Replace("-", string.Empty).ToUpperInvariant();
        return string.Join(':', Enumerable.Range(0, compact.Length / 2).Select(index => compact.Substring(index * 2, 2)));
    }

    private static uint ToUInt32(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }

    private static IPAddress FromUInt32(uint value) => new([
        (byte)(value >> 24),
        (byte)(value >> 16),
        (byte)(value >> 8),
        (byte)value,
    ]);

    private static IPAddress ParseAddress(string value) => IPAddress.Parse(value);

    private string ResolveDeviceName(string ipAddress, string? macAddress, string automaticName)
        => ResolveDeviceAlias(ipAddress, macAddress) ?? automaticName;

    private string? ResolveDeviceAlias(string ipAddress, string? macAddress)
    {
        var id = BuildDeviceId(ipAddress, macAddress);
        var ipFallbackId = BuildDeviceId(ipAddress, null);
        return deviceAliases.Get(id) ?? deviceAliases.Get(ipFallbackId);
    }

    private static string BuildDeviceId(string ipAddress, string? macAddress) =>
        string.IsNullOrWhiteSpace(macAddress)
            ? $"device-ip-{NormalizeId(ipAddress)}"
            : $"device-mac-{NormalizeId(macAddress)}";

    private static string NormalizeId(string value) => NonIdentifier().Replace(value.ToLowerInvariant(), "-").Trim('-');

    [GeneratedRegex("<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTitle();

    [GeneratedRegex("\\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    [GeneratedRegex("(?<![0-9])(?:[0-9]{1,3}\\.){3}[0-9]{1,3}(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex Ipv4Address();

    [GeneratedRegex("(?<![0-9a-f])(?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2}(?![0-9a-f])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MacAddress();

    [GeneratedRegex("(?:docker|veth|br-|virbr|tailscale|wireguard|\\bwg\\d*|\\btun\\d*|\\btap\\d*|vmnet|vbox|virtualbox|hyper-v|vethernet|loopback)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VirtualInterface();

    [GeneratedRegex("[^a-z0-9._-]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonIdentifier();

    private sealed record NetworkScope(IPAddress LocalAddress, int PrefixLength, string? MacAddress, string InterfaceType);
    private sealed record DiscoveredDevice(string Name, string Description, string IpAddress, string? MacAddress, bool IsIdentified, bool IsLocalHost);
    private sealed record TrackedDevice(string Name, string Description, string IpAddress, string? MacAddress, DateTimeOffset FirstSeenAtUtc, DateTimeOffset LastSeenAtUtc, bool IsIdentified, bool IsLocalHost);
    private sealed record TrackedService(ServiceCheckResult Check, DateTimeOffset LastSeenAtUtc);
    private sealed record NeighbourEntry(string MacAddress, bool IsReachable);
    private sealed record HttpProbeResult(int StatusCode, string? Title, double LatencyMs);
    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);
}
