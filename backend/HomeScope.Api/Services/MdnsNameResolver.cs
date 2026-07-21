using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using HomeScope.Api.Options;
using Makaretu.Dns;
using Microsoft.Extensions.Options;

namespace HomeScope.Api.Services;

public interface IMdnsNameResolver
{
    string? GetName(IPAddress address);
}

public sealed class MdnsNameResolver(
    IOptionsMonitor<ServiceMonitoringOptions> options,
    ILogger<MdnsNameResolver> logger) : BackgroundService, IMdnsNameResolver
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(2);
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
        MulticastService? multicast = null;
        ServiceDiscovery? discovery = null;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var settings = options.CurrentValue.AutoDiscovery;
                if (!settings.IncludeLocalNetwork || !settings.IncludeMdns)
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
                    continue;
                }

                if (multicast is null)
                {
                    multicast = new MulticastService
                    {
                        UseIpv4 = true,
                        UseIpv6 = false,
                        IgnoreDuplicateMessages = true,
                    };
                    discovery = new ServiceDiscovery(multicast)
                    {
                        AnswersContainsAdditionalRecords = true,
                    };

                    multicast.AnswerReceived += (_, eventArgs) => ProcessMessage(eventArgs.Message);
                    discovery.ServiceDiscovered += (_, serviceName) =>
                    {
                        try
                        {
                            discovery.QueryServiceInstances(serviceName);
                        }
                        catch (Exception exception) when (exception is InvalidOperationException or SocketException)
                        {
                            logger.LogDebug(exception, "Não foi possível consultar instâncias do serviço mDNS {ServiceName}.", serviceName);
                        }
                    };
                    discovery.ServiceInstanceDiscovered += (_, eventArgs) =>
                    {
                        ProcessMessage(eventArgs.Message);
                        Remember(eventArgs.RemoteEndPoint?.Address, FriendlyName(eventArgs.ServiceInstanceName));
                    };

                    multicast.Start();
                    logger.LogInformation("Descoberta mDNS/Bonjour iniciada na rede local.");
                }

                try
                {
                    discovery!.QueryAllServices();
                }
                catch (Exception exception) when (exception is InvalidOperationException or SocketException)
                {
                    logger.LogDebug(exception, "A consulta periódica mDNS/Bonjour falhou.");
                }

                RemoveExpiredNames();
                await Task.Delay(TimeSpan.FromSeconds(settings.MdnsQueryIntervalSeconds), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Encerramento normal da aplicação.
        }
        catch (Exception exception) when (exception is InvalidOperationException or SocketException)
        {
            logger.LogWarning(exception, "A descoberta mDNS/Bonjour não pôde ser iniciada. A restante monitorização continua ativa.");
        }
        finally
        {
            discovery?.Dispose();
            if (multicast is not null)
            {
                try
                {
                    multicast.Stop();
                }
                catch (InvalidOperationException)
                {
                    // O socket pode já ter sido fechado pelo sistema operativo.
                }

                multicast.Dispose();
            }
        }
    }

    private void ProcessMessage(Message message)
    {
        var records = message.Answers
            .Concat(message.AuthorityRecords)
            .Concat(message.AdditionalRecords)
            .ToArray();

        var namesByHost = records
            .OfType<SRVRecord>()
            .Select(record => new
            {
                Host = record.Target.ToString(),
                Name = FriendlyName(record.Name),
            })
            .Where(item => item.Name is not null)
            .GroupBy(item => item.Host, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Name!, StringComparer.OrdinalIgnoreCase);

        foreach (var record in records.OfType<AddressRecord>())
        {
            if (record.Address.AddressFamily != AddressFamily.InterNetwork) continue;
            var recordName = record.Name.ToString();
            var name = namesByHost.GetValueOrDefault(recordName) ?? FriendlyName(record.Name);
            Remember(record.Address, name);
        }
    }

    private void Remember(IPAddress? address, string? name)
    {
        if (address is null || address.AddressFamily != AddressFamily.InterNetwork || string.IsNullOrWhiteSpace(name)) return;
        if (!IsPrivateAddress(address)) return;

        _names.AddOrUpdate(
            address,
            _ => new CachedName(name, DateTimeOffset.UtcNow),
            (_, existing) => new CachedName(PreferName(existing.Name, name), DateTimeOffset.UtcNow));
    }

    private void RemoveExpiredNames()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var pair in _names.Where(pair => now - pair.Value.SeenAtUtc > CacheLifetime))
        {
            _names.TryRemove(pair.Key, out _);
        }
    }

    private static string? FriendlyName(DomainName domainName)
    {
        var label = domainName.Labels.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value) && !value.StartsWith('_'));
        if (string.IsNullOrWhiteSpace(label)) return null;

        var name = label.Replace("\\032", " ", StringComparison.Ordinal).Trim();
        if (name.Equals("local", StringComparison.OrdinalIgnoreCase)
            || name.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || IPAddress.TryParse(name, out _))
        {
            return null;
        }

        return name[..Math.Min(name.Length, 80)];
    }

    private static string PreferName(string current, string candidate) =>
        current.Contains(' ') || !candidate.Contains(' ')
            ? current
            : candidate;

    private static bool IsPrivateAddress(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10
            || bytes[0] == 127
            || bytes[0] == 192 && bytes[1] == 168
            || bytes[0] == 172 && bytes[1] is >= 16 and <= 31
            || bytes[0] == 169 && bytes[1] == 254;
    }

    private sealed record CachedName(string Name, DateTimeOffset SeenAtUtc);
}
