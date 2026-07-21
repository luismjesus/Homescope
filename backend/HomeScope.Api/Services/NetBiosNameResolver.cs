using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace HomeScope.Api.Services;

public interface INetBiosNameResolver
{
    Task<string?> ResolveAsync(IPAddress address, int timeoutMilliseconds, CancellationToken cancellationToken);
}

public sealed class NetBiosNameResolver : INetBiosNameResolver
{
    private static readonly TimeSpan PositiveCacheLifetime = TimeSpan.FromHours(6);
    private static readonly TimeSpan NegativeCacheLifetime = TimeSpan.FromMinutes(15);
    private readonly ConcurrentDictionary<IPAddress, CachedResult> _cache = new();

    public async Task<string?> ResolveAsync(
        IPAddress address,
        int timeoutMilliseconds,
        CancellationToken cancellationToken)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork || !IsPrivateAddress(address)) return null;
        if (_cache.TryGetValue(address, out var cached) && cached.ExpiresAtUtc > DateTimeOffset.UtcNow)
        {
            return cached.Name;
        }

        var transactionId = (ushort)RandomNumberGenerator.GetInt32(ushort.MaxValue + 1);
        var name = await QueryAsync(address, transactionId, timeoutMilliseconds, cancellationToken);
        _cache[address] = new CachedResult(
            name,
            DateTimeOffset.UtcNow + (name is null ? NegativeCacheLifetime : PositiveCacheLifetime));
        return name;
    }

    private static async Task<string?> QueryAsync(
        IPAddress address,
        ushort transactionId,
        int timeoutMilliseconds,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Clamp(timeoutMilliseconds, 300, 2_000)));
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Connect(address, 137);
            var query = CreateNodeStatusQuery(transactionId);
            await udp.SendAsync(query, query.Length);
            var response = await udp.ReceiveAsync(timeout.Token);
            return response.RemoteEndPoint.Address.Equals(address)
                ? ParseNodeStatusResponse(response.Buffer, transactionId)
                : null;
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException or InvalidOperationException)
        {
            return null;
        }
    }

    internal static byte[] CreateNodeStatusQuery(ushort transactionId)
    {
        var packet = new byte[50];
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(0, 2), transactionId);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4, 2), 1);
        packet[12] = 32;

        Span<byte> netBiosName = stackalloc byte[16];
        netBiosName[0] = (byte)'*';
        for (var index = 0; index < netBiosName.Length; index++)
        {
            packet[13 + index * 2] = (byte)('A' + (netBiosName[index] >> 4));
            packet[14 + index * 2] = (byte)('A' + (netBiosName[index] & 0x0f));
        }

        packet[45] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(46, 2), 0x0021);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(48, 2), 0x0001);
        return packet;
    }

    internal static string? ParseNodeStatusResponse(byte[] packet, ushort transactionId)
    {
        if (packet.Length < 12
            || BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(0, 2)) != transactionId
            || (BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(2, 2)) & 0x800f) != 0x8000)
        {
            return null;
        }

        var questionCount = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(4, 2));
        var answerCount = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(6, 2));
        var offset = 12;
        for (var question = 0; question < questionCount; question++)
        {
            if (!TrySkipName(packet, ref offset) || offset + 4 > packet.Length) return null;
            offset += 4;
        }

        for (var answer = 0; answer < answerCount; answer++)
        {
            if (!TrySkipName(packet, ref offset) || offset + 10 > packet.Length) return null;
            var type = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(offset, 2));
            var dataLength = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(offset + 8, 2));
            offset += 10;
            if (offset + dataLength > packet.Length) return null;

            if (type == 0x0021)
            {
                return ReadNodeNames(packet.AsSpan(offset, dataLength));
            }

            offset += dataLength;
        }

        return null;
    }

    private static string? ReadNodeNames(ReadOnlySpan<byte> data)
    {
        if (data.Length < 1) return null;
        var count = data[0];
        if (data.Length < 1 + count * 18) return null;
        string? fallback = null;

        for (var index = 0; index < count; index++)
        {
            var entry = data.Slice(1 + index * 18, 18);
            var suffix = entry[15];
            var flags = BinaryPrimitives.ReadUInt16BigEndian(entry.Slice(16, 2));
            var isGroup = (flags & 0x8000) != 0;
            var name = Encoding.ASCII.GetString(entry[..15]).Trim(' ', '\0');
            if (isGroup || !IsUsefulName(name)) continue;
            if (suffix == 0x00) return name;
            if (fallback is null && suffix is 0x20 or 0x03) fallback = name;
        }

        return fallback;
    }

    private static bool TrySkipName(byte[] packet, ref int offset)
    {
        if (offset >= packet.Length) return false;
        if ((packet[offset] & 0xc0) == 0xc0)
        {
            offset += 2;
            return offset <= packet.Length;
        }

        while (offset < packet.Length)
        {
            var length = packet[offset++];
            if (length == 0) return true;
            if (length > 63 || offset + length > packet.Length) return false;
            offset += length;
        }

        return false;
    }

    private static bool IsUsefulName(string name) => !string.IsNullOrWhiteSpace(name)
        && !name.Equals("WORKGROUP", StringComparison.OrdinalIgnoreCase)
        && !name.Equals("MSHOME", StringComparison.OrdinalIgnoreCase)
        && !name.Contains("__MSBROWSE__", StringComparison.OrdinalIgnoreCase);

    private static bool IsPrivateAddress(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && (bytes[0] == 10
            || bytes[0] == 192 && bytes[1] == 168
            || bytes[0] == 172 && bytes[1] is >= 16 and <= 31);
    }

    private sealed record CachedResult(string? Name, DateTimeOffset ExpiresAtUtc);
}
