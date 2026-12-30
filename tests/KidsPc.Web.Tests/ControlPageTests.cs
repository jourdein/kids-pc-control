using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using KidsPc.Core;

namespace KidsPc.Web.Tests;

/// <summary>One test here sets environment variables, which would also reach servers of other tests.</summary>
[CollectionDefinition(nameof(ControlPageTests), DisableParallelization = true)]
public sealed class AloneCollection;

/// <summary>The page as the service hosts it, over real HTTPS on a loopback port.</summary>
[Collection(nameof(ControlPageTests))]
public sealed class ControlPageTests : IAsyncDisposable
{
    private static readonly IPAddress Address = IPAddress.Parse("192.168.1.50");
    private readonly string _folder = Directory.CreateTempSubdirectory("kidspc-host-test-").FullName;
    private readonly int _port;
    private readonly LogFile _log;
    private readonly CertificateFile _certificate;
    private readonly CancellationTokenSource _stop = new();
    private readonly HttpClient _client;
    private volatile Controller? _controller;
    private volatile string? _thumbprint;
    private Task _running = Task.CompletedTask;

    public ControlPageTests()
    {
        using (var free = new TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            _port = ((IPEndPoint)free.LocalEndpoint).Port;
        }
        _log = new(Path.Combine(_folder, "test.log"));
        _certificate = new(_folder, TimeProvider.System, _log);
        _client = NewClient();
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _running;
        _client.Dispose();
        _certificate.Dispose();
        _stop.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private HttpClient NewClient() => new(new SocketsHttpHandler
    {
        UseCookies = false,
        SslOptions = new()
        {
            RemoteCertificateValidationCallback = (_, certificate, _, _) =>
            {
                _thumbprint = certificate!.GetCertHashString();
                return true;
            },
        },
    }) { BaseAddress = new($"https://127.0.0.1:{_port}"), Timeout = TimeSpan.FromSeconds(5) };

    private void Load()
    {
        var store = new StateStore(_folder);
        store.Save(new Settings("Asia/Kuala_Lumpur", [], [], true, [], [], TestApp.PinHash, false),
            new ControlState(ActionKind.None, null, null, false, [], []));
        _controller = new(store, TimeProvider.System);
    }

    private void Start() => _running = new ControlPage(() => _controller, () => ["notepad"], _certificate, () => Address,
        new(IPAddress.Loopback, _port), TimeProvider.System, _log) { Interval = TimeSpan.FromMilliseconds(50) }.RunAsync(_stop.Token);

    private async Task<HttpResponseMessage> WhenOpen(HttpClient client)
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                return await client.GetAsync("/");
            }
            catch (HttpRequestException) when (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(20))
            {
                await Task.Delay(50);
            }
        }
    }

    private string Log() => File.Exists(_log.FilePath) ? File.ReadAllText(_log.FilePath) : "";

    [Fact]
    public async Task ServesThePageAndControlsThePc()
    {
        Load();
        Start();

        var page = await WhenOpen(_client);
        Assert.Contains("LOCK NOW", await page.Content.ReadAsStringAsync());
        Assert.Equal(_certificate.Current!.Thumbprint, _thumbprint);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/state")).StatusCode);

        var login = await _client.PostAsJsonAsync("/api/login", new { pin = TestApp.Pin });
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/lock");
        request.Headers.Add("Cookie", TestApp.CookieOf(login));
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(request)).StatusCode);

        Assert.True(_controller!.Current.Locked);
    }

    [Fact]
    public async Task WaitsForTheSettings()
    {
        Start();
        await Task.Delay(300);
        await Assert.ThrowsAsync<HttpRequestException>(() => _client.GetAsync("/"));

        Load();

        Assert.Equal(HttpStatusCode.OK, (await WhenOpen(_client)).StatusCode);
    }

    [Fact]
    public async Task ATakenPortIsLoggedOnceAndTriedAgain()
    {
        Load();
        using (var other = new TcpListener(IPAddress.Loopback, _port))
        {
            other.Start();
            Start();
            await Task.Delay(1000);
            Assert.False(_running.IsCompleted);
        }

        Assert.Equal(HttpStatusCode.OK, (await WhenOpen(_client)).StatusCode);
        Assert.Single(Log().Split('\n'), l => l.Contains("could not be opened"));
    }

    [Fact]
    public async Task ANewCertificateIsUsedWithoutARestart()
    {
        Load();
        Start();
        await WhenOpen(_client);
        var old = _thumbprint;

        using (var command = new CertificateFile(_folder, TimeProvider.System, _log))
            command.EnsureFor(IPAddress.Parse("192.168.1.51"));
        File.SetLastWriteTimeUtc(Path.Combine(_folder, "page.pfx"), DateTime.UtcNow.AddSeconds(5));
        await Task.Delay(500);
        using var phone = NewClient();
        await phone.GetAsync("/");

        Assert.NotEqual(old, _thumbprint);
        Assert.Equal(_certificate.Current!.Thumbprint, _thumbprint);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task StoppingIsQuickEvenWithAPhoneConnected()
    {
        Load();
        Start();
        await WhenOpen(_client);
        using var idle = new TcpClient();
        await idle.ConnectAsync(IPAddress.Loopback, _port);

        var start = Stopwatch.GetTimestamp();
        await _stop.CancelAsync();
        await _running;

        Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(4));
        await Assert.ThrowsAsync<HttpRequestException>(() => _client.GetAsync("/"));
    }

    [Fact]
    public async Task EnvironmentVariablesDoNotMoveIt()
    {
        Environment.SetEnvironmentVariable("ASPNETCORE_URLS", "http://127.0.0.1:1");
        Environment.SetEnvironmentVariable("ASPNETCORE_KESTREL__ENDPOINTS__X__URL", "http://127.0.0.1:1");
        try
        {
            Load();
            Start();
            Assert.Equal(HttpStatusCode.OK, (await WhenOpen(_client)).StatusCode);
            Assert.DoesNotContain("could not be opened", Log());
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_URLS", null);
            Environment.SetEnvironmentVariable("ASPNETCORE_KESTREL__ENDPOINTS__X__URL", null);
        }
    }

    [Fact]
    public async Task TheLogHoldsProblemsButNoSecrets()
    {
        Load();
        Start();
        await WhenOpen(_client);
        Directory.CreateDirectory(Path.Combine(_folder, "state.json.tmp")); // Saving fails from now on.

        await _client.PostAsJsonAsync("/api/login", new { pin = "987654" });
        var cookie = TestApp.CookieOf(await _client.PostAsJsonAsync("/api/login", new { pin = TestApp.Pin }));
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/lock");
        request.Headers.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await _client.SendAsync(request)).StatusCode);

        var log = Log();
        Assert.Contains("/api/lock failed", log);
        Assert.DoesNotContain("987654", log);
        Assert.DoesNotContain(TestApp.Pin, log);
        Assert.DoesNotContain(cookie.Split('=')[1], log);
        Assert.DoesNotContain("Request starting", log);
    }
}
