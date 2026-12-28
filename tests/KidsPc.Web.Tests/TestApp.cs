using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using KidsPc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace KidsPc.Web.Tests;

/// <summary>The web app on an in-memory server, over saved settings in a temporary folder.</summary>
internal sealed class TestApp : IDisposable
{
    internal const string Pin = "123456";
    internal const string WrongPin = "000000";

    /// <summary>A request header that sets the caller's address, which the test server has none of.</summary>
    private const string AddressHeader = "X-Test-Address";

    // Hashing is slow by design, so every test shares one.
    internal static readonly string PinHash = PinHasher.Hash(Pin);

    // 2026-12-28 10:00 is a Monday morning in Kuala Lumpur, which is UTC+8 all year.
    internal static readonly DateTimeOffset Start = new(2026, 12, 28, 10, 0, 0, TimeSpan.FromHours(8));

    private WebApplication _app = null!;

    internal string Folder { get; } = Directory.CreateTempSubdirectory("kidspc-web-test-").FullName;
    internal FakeTimeProvider Clock { get; } = new(Start);
    internal Controller Controller { get; private set; } = null!;
    internal HttpClient Client { get; private set; } = null!;
    /// <summary>Messages logged as errors.</summary>
    internal ConcurrentQueue<string> Errors { get; } = new();

    /// <summary>Whether to serve on a real socket, at a port of the system's choosing.</summary>
    private bool _kestrel;

    internal int Port => new Uri(_app.Urls.First()).Port;

    internal Func<string[]> RunningApps { get; set; } = () => ["notepad", "RobloxPlayerBeta"];

    private TestApp()
    {
    }

    internal static async Task<TestApp> Create(bool kestrel = false)
    {
        var test = new TestApp { _kestrel = kestrel };
        new StateStore(test.Folder).Save(
            new Settings("Asia/Kuala_Lumpur", [],
                [new("roblox", "Roblox", ["RobloxPlayerBeta"], ["\\Roblox\\"], true)], true,
                ["aa-bb-cc-dd-ee-ff"], ["S-1-5-21-1000"], PinHash, false),
            new ControlState(ActionKind.None, null, null, false, [], []));
        await test.StartApp();
        return test;
    }

    /// <summary>Starts again on the same folder, as after a restart of the PC.</summary>
    internal async Task Restart()
    {
        await _app.DisposeAsync();
        await StartApp();
    }

    private async Task StartApp()
    {
        Controller = new(new StateStore(Folder), Clock);
        var builder = WebApplication.CreateBuilder();
        if (_kestrel)
            builder.WebHost.UseUrls("http://127.0.0.1:0");
        else
            builder.WebHost.UseTestServer();
        builder.Logging.AddProvider(new ErrorLog(Errors));
        _app = builder.Build();
        _app.Use((context, next) =>
        {
            if (context.Request.Headers.TryGetValue(AddressHeader, out var address))
                context.Connection.RemoteIpAddress = IPAddress.Parse(address.ToString());
            return next(context);
        });
        WebApp.Map(_app, Controller, () => RunningApps());
        await _app.StartAsync();
        if (!_kestrel)
        {
            Client = _app.GetTestClient();
            Client.BaseAddress = new("https://localhost");
        }
    }

    internal Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body = null,
        string? cookie = null, string? address = null)
    {
        var content = body switch
        {
            null => null,
            HttpContent c => c,
            string json => new StringContent(json, Encoding.UTF8, "application/json"),
            _ => JsonContent.Create(body),
        };
        var request = new HttpRequestMessage(method, path) { Content = content };
        if (cookie is not null)
            request.Headers.Add("Cookie", cookie);
        if (address is not null)
            request.Headers.Add(AddressHeader, address);
        return Client.SendAsync(request);
    }

    internal Task<HttpResponseMessage> Login(string pin = Pin, string? address = null) =>
        Send(HttpMethod.Post, "/api/login", new { pin }, address: address);

    /// <summary>Signs in and returns the cookie to send back.</summary>
    internal async Task<string> SignIn()
    {
        var response = await Login();
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return CookieOf(response);
    }

    internal static string CookieOf(HttpResponseMessage response) =>
        Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';')[0];

    internal static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    internal async Task<JsonElement> State(string cookie)
    {
        var response = await Send(HttpMethod.Get, "/api/state", cookie: cookie);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    internal void Advance(int minutes) => Clock.Advance(TimeSpan.FromMinutes(minutes));

    internal void BreakSaving() => Directory.CreateDirectory(Path.Combine(Folder, "state.json.tmp"));

    public void Dispose()
    {
        _app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Directory.Delete(Folder, recursive: true);
    }
}

/// <summary>Keeps what is logged as an error.</summary>
internal sealed class ErrorLog(ConcurrentQueue<string> errors) : ILoggerProvider, ILogger
{
    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
            errors.Enqueue(formatter(state, exception));
    }

    public void Dispose()
    {
    }
}
