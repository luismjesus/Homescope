namespace HomeScope.Api.Models;

public sealed record NetworkDeviceMonitoringSnapshot(
    DateTimeOffset ScannedAtUtc,
    IReadOnlyList<NetworkDeviceSnapshot> Devices);

public sealed record NetworkDeviceSnapshot(
    string Id,
    string Name,
    string Description,
    string IpAddress,
    string? MacAddress,
    string Status,
    DateTimeOffset FirstSeenAtUtc,
    DateTimeOffset LastSeenAtUtc,
    bool IsNew,
    bool IsIdentified,
    bool IsLocalHost);
