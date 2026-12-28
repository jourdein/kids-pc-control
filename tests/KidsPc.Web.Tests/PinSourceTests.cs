using System.Net;

namespace KidsPc.Web.Tests;

public class PinSourceTests
{
    private static readonly IPAddress[] Own =
        [IPAddress.Parse("192.168.1.50"), IPAddress.Parse("2001:db8:1:2::50"), IPAddress.Parse("fe80::1%4")];

    [Theory]
    [InlineData(null)]
    [InlineData("127.0.0.1")]
    [InlineData("127.55.66.77")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("192.168.1.50")]
    [InlineData("::ffff:192.168.1.50")]
    [InlineData("2001:db8:1:2::50")]
    [InlineData("fe80::1")]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    public void ThisPcIsOneSource(string? address) =>
        Assert.Equal("web:this-pc", WebApp.PinSource(address is null ? null : IPAddress.Parse(address), Own));

    [Theory]
    [InlineData("192.168.1.9", "web:192.168.1.9")]
    [InlineData("::ffff:192.168.1.9", "web:192.168.1.9")]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "web:2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2::1", "web:2001:db8:1:2::/64")]
    [InlineData("fe80::abcd%7", "web:fe80::/64")]
    public void OtherCallersAreTheirAddressOrNetwork(string address, string source) =>
        Assert.Equal(source, WebApp.PinSource(IPAddress.Parse(address), Own));
}
