using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using HomeScope.Api.Options;
using Microsoft.Extensions.Options;

namespace HomeScope.Api.Services;

public interface ISsdpNameResolver
{
    string? GetName(IPAddress address);
}

public sealed class SsdpNameResolver(
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<ServiceMonitoringOptions> options,
    ILogger<SsdpNameResolver> logger) : BackgroundService, ISsdpNameResolver
{
    private const int MaxDescriptionBytes = 128 * 1024;
    private static readonly IPEndPoint MulticastEndpoint = new(IPAddress.Parse("239.255.255.250"), 1900);
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(6);
    private readonly ConcurrentDictionary<IPAddress, CachedName> _names = new();

    public string? GetName(IPAddress address)
    {
        if (!_names.TryGetValue(address, out var cached)) return null;
        if (DateTimeOffset.UtcNow - cached.SeenAtUtc <= CacheLifetime) return cached.Name;

        _names.TryRemove(address, out _);
        return null;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var settings = options.CurrentValue.AutoDiscovery;
            if (settings.IncludeLocalNetwork && settings.IncludeSsdp)
            {
                try
                {
                    await DiscoverAsync(settings.SsdpResponseWindowSeconds, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception) when (exception is SocketException or IOException or InvalidOperationException)
                {
                    logger.LogWarning(exception, "A descoberta UPnP/SSDP não pôde ser concluída.");
                }
            }

            RemoveExpiredNames();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(settings.SsdpQueryIntervalSeconds), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task DiscoverAsync(int responseWindowSeconds, CancellationToken cancellationToken)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));

        var request = Encoding.ASCII.GetBytes(
            "M-SEARCH * HTTP/1.1\r\n" +
            "HOST: 239.255.255.250:1900\r\n" +
            "MAN: \"ssdp:discover\"\r\n" +
            $"MX: {responseWindowSeconds}\r\n" +
            "ST: ssdp:all\r\n\r\n");
        await udp.SendAsync(request, request.Length, MulticastEndpoint);

        using var responseWindow = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        responseWindow.CancelAfter(TimeSpan.FromSeconds(responseWindowSeconds + 1));
        var descriptions = new Dictionary<Uri, IPAddress>();

        while (!responseWindow.IsCancellationRequested)
        {
            try
            {
                var response = await udp.ReceiveAsync(responseWindow.Token);
                if (!IsPrivateAddress(response.RemoteEndPoint.Address)) continue;
                if (!TryReadLocation(response.Buffer, response.RemoteEndPoint.Address, out var location)) continue;
                descriptions.TryAdd(location, response.RemoteEndPoint.Address);
            }
            catch (OperationCanceledException) when (responseWindow.IsCancellationRequested)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }
        }

        await Parallel.ForEachAsync(descriptions, new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = 4,
        }, async (description, token) =>
        {
            var name = await ReadDeviceNameAsync(description.Key, token);
            if (name is null) return;

            _names.AddOrUpdate(
                description.Value,
                _ => new CachedName(name, DateTimeOffset.UtcNow),
                (_, existing) => new CachedName(PreferName(existing.Name, name), DateTimeOffset.UtcNow));
        });
    }

    internal static bool TryReadLocation(byte[] response, IPAddress sender, out Uri location)
    {
        location = null!;
        var text = Encoding.UTF8.GetString(response);
        var lines = text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0 || !lines[0].StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase)) return false;

        var value = lines
            .Select(line => line.Split(':', 2, StringSplitOptions.TrimEntries))
            .FirstOrDefault(parts => parts.Length == 2 && parts[0].Equals("LOCATION", StringComparison.OrdinalIgnoreCase))?
            .ElementAtOrDefault(1);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed)
            || parsed.Scheme is not ("http" or "https")
            || !IPAddress.TryParse(parsed.Host, out var locationAddress)
            || !locationAddress.Equals(sender)
            || !IsPrivateAddress(locationAddress))
        {
            return false;
        }

        location = parsed;
        return true;
    }

    private async Task<string?> ReadDeviceNameAsync(Uri location, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, location);
            using var response = await httpClientFactory.CreateClient("DeviceDescription")
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxDescriptionBytes) return null;

            await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var output = new MemoryStream();
            var buffer = new byte[8 * 1024];
            while (true)
            {
                var read = await input.ReadAsync(buffer, timeout.Token);
                if (read == 0) break;
                if (output.Length + read > MaxDescriptionBytes) return null;
                output.Write(buffer, 0, read);
            }

            output.Position = 0;
            using var xmlReader = XmlReader.Create(output, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxDescriptionBytes,
            });
            return ReadNameFromDescription(XDocument.Load(xmlReader));
        }
        catch (Exception exception) when (exception is HttpRequestException
            or IOException
            or XmlException
            or OperationCanceledException
            or InvalidOperationException)
        {
            return null;
        }
    }

    internal static string? ReadNameFromDescription(XDocument document)
    {
        var friendlyName = ReadElement(document, "friendlyName");
        var modelName = ReadElement(document, "modelName");
        var manufacturer = ReadElement(document, "manufacturer");

        if (IsUsefulFriendlyName(friendlyName)) return Limit(friendlyName!);
        if (!string.IsNullOrWhiteSpace(modelName) && !string.IsNullOrWhiteSpace(manufacturer))
        {
            return Limit($"{manufacturer} {modelName}");
        }

        return Limit(modelName ?? manufacturer);
    }

    private static string? ReadElement(XDocument document, string localName) => document
        .Descendants()
        .FirstOrDefault(element => element.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase))?
        .Value
        .Trim();

    private static bool IsUsefulFriendlyName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return name.Trim().ToLowerInvariant() is not ("internet gateway device" or "root device" or "upnp device");
    }

    private static string? Limit(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var normalized = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return normalized[..Math.Min(normalized.Length, 80)];
    }

    private static string PreferName(string current, string candidate) =>
        current.Contains(' ') || !candidate.Contains(' ')
            ? current
            : candidate;

    private void RemoveExpiredNames()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var pair in _names.Where(pair => now - pair.Value.SeenAtUtc > CacheLifetime))
        {
            _names.TryRemove(pair.Key, out _);
        }
    }

    private static bool IsPrivateAddress(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && (bytes[0] == 10
            || bytes[0] == 127
            || bytes[0] == 192 && bytes[1] == 168
            || bytes[0] == 172 && bytes[1] is >= 16 and <= 31
            || bytes[0] == 169 && bytes[1] == 254);
    }

    private sealed record CachedName(string Name, DateTimeOffset SeenAtUtc);
}
