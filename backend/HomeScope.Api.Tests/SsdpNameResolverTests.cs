using System.Net;
using System.Text;
using System.Xml.Linq;
using HomeScope.Api.Services;

namespace HomeScope.Api.Tests;

public sealed class SsdpNameResolverTests
{
    [Fact]
    public void TryReadLocation_AcceptsPrivateLocationFromRespondingDevice()
    {
        var sender = IPAddress.Parse("192.168.1.1");
        var response = Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\nLOCATION: http://192.168.1.1:1900/device.xml\r\nST: upnp:rootdevice\r\n\r\n");

        var accepted = SsdpNameResolver.TryReadLocation(response, sender, out var location);

        Assert.True(accepted);
        Assert.Equal("http://192.168.1.1:1900/device.xml", location.ToString());
    }

    [Fact]
    public void TryReadLocation_RejectsLocationFromDifferentAddress()
    {
        var sender = IPAddress.Parse("192.168.1.1");
        var response = Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\nLOCATION: http://192.168.1.99/device.xml\r\n\r\n");

        var accepted = SsdpNameResolver.TryReadLocation(response, sender, out _);

        Assert.False(accepted);
    }

    [Fact]
    public void ReadNameFromDescription_PrefersFriendlyName()
    {
        var document = Description(
            "<friendlyName>Extensor da Sala</friendlyName><manufacturer>TP-Link</manufacturer><modelName>RE450</modelName>");

        var name = SsdpNameResolver.ReadNameFromDescription(document);

        Assert.Equal("Extensor da Sala", name);
    }

    [Fact]
    public void ReadNameFromDescription_UsesManufacturerAndModelForGenericGatewayName()
    {
        var document = Description(
            "<friendlyName>Internet Gateway Device</friendlyName><manufacturer>Acme</manufacturer><modelName>Router X1</modelName>");

        var name = SsdpNameResolver.ReadNameFromDescription(document);

        Assert.Equal("Acme Router X1", name);
    }

    private static XDocument Description(string deviceContent) => XDocument.Parse($$"""
        <root xmlns="urn:schemas-upnp-org:device-1-0">
          <device>{{deviceContent}}</device>
        </root>
        """);
}
