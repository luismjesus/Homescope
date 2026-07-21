using System.Buffers.Binary;
using System.Text;
using HomeScope.Api.Services;

namespace HomeScope.Api.Tests;

public sealed class NetBiosNameResolverTests
{
    [Fact]
    public void CreateNodeStatusQuery_EncodesWildcardNbstatRequest()
    {
        const ushort transactionId = 0x1234;

        var query = NetBiosNameResolver.CreateNodeStatusQuery(transactionId);

        Assert.Equal(50, query.Length);
        Assert.Equal(transactionId, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(0, 2)));
        Assert.Equal((byte)'C', query[13]);
        Assert.Equal((byte)'K', query[14]);
        Assert.Equal((ushort)0x0021, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(46, 2)));
    }

    [Fact]
    public void ParseNodeStatusResponse_ReturnsUniqueWorkstationName()
    {
        const ushort transactionId = 0x1234;
        var response = CreateResponse(transactionId, "LIVINGROOM", suffix: 0x00, group: false);

        var name = NetBiosNameResolver.ParseNodeStatusResponse(response, transactionId);

        Assert.Equal("LIVINGROOM", name);
    }

    [Fact]
    public void ParseNodeStatusResponse_IgnoresGroupNames()
    {
        const ushort transactionId = 0x4321;
        var response = CreateResponse(transactionId, "WORKGROUP", suffix: 0x00, group: true);

        var name = NetBiosNameResolver.ParseNodeStatusResponse(response, transactionId);

        Assert.Null(name);
    }

    private static byte[] CreateResponse(ushort transactionId, string name, byte suffix, bool group)
    {
        var response = new byte[43];
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(0, 2), transactionId);
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(2, 2), 0x8500);
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(6, 2), 1);
        response[12] = 0xc0;
        response[13] = 0x0c;
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(14, 2), 0x0021);
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(16, 2), 0x0001);
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(22, 2), 19);
        response[24] = 1;
        Encoding.ASCII.GetBytes(name.PadRight(15)[..15]).CopyTo(response, 25);
        response[40] = suffix;
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(41, 2), group ? (ushort)0x8000 : (ushort)0x0000);
        return response;
    }
}
