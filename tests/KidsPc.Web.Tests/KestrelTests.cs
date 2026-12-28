using System.Net.Sockets;
using System.Text;

namespace KidsPc.Web.Tests;

/// <summary>Bad requests that only a real server reports.</summary>
public class KestrelTests
{
    [Theory]
    [InlineData("Content-Length: 40000000", "", 413)]
    [InlineData("Transfer-Encoding: chunked", "not a chunk size\r\n", 400)]
    public async Task ABadBodyIsTheCallersFault(string header, string body, int status)
    {
        using var pc = await TestApp.Create(kestrel: true);
        using var client = new TcpClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await client.ConnectAsync("127.0.0.1", pc.Port, timeout.Token);
        var stream = client.GetStream();

        await stream.WriteAsync(Encoding.ASCII.GetBytes("POST /api/login HTTP/1.1\r\nHost: localhost\r\n"
            + $"Content-Type: application/json\r\nConnection: close\r\n{header}\r\n\r\n{body}"), timeout.Token);
        var reply = await new StreamReader(stream).ReadToEndAsync(timeout.Token);

        Assert.StartsWith($"HTTP/1.1 {status} ", reply);
        Assert.Contains("\"error\"", reply);
        Assert.Empty(pc.Errors);
    }
}
