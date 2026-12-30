using System.Net;
using KidsPc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace KidsPc.Web;

/// <summary>
/// Serves the control page over HTTPS for as long as the service runs. It has nothing to do with the lock's
/// own loop: whatever goes wrong here is logged and tried again.
/// </summary>
/// <param name="controller">Null until the settings are loaded.</param>
/// <param name="address">The PC's address, for a new certificate.</param>
public sealed class ControlPage(Func<Controller?> controller, Func<string[]> runningApps, CertificateFile certificate,
    Func<IPAddress?> address, IPEndPoint listenOn, TimeProvider clock, LogFile log)
{
    // Phones keep a connection open, and Windows allows little time when it shuts down.
    private static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(2);

    private readonly RepeatLog _failures = new(clock, log);

    /// <summary>The time between tries to start, and between looks at the certificate.</summary>
    internal TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Runs until stopped, and then returns without an exception.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (controller() is { } loaded)
                    await ServeAsync(loaded, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                _failures.Write($"The control page could not be opened, and is tried again: {e.Message}");
            }
            await WaitAsync(stop);
        }
    }

    private async Task ServeAsync(Controller loaded, CancellationToken stop)
    {
        certificate.Refresh(address);
        if (certificate.Current is null)
            return;

        await using var app = Build(loaded);
        await app.StartAsync(stop);
        log.Write($"The control page is open on port {listenOn.Port}.");
        while (!stop.IsCancellationRequested)
        {
            await WaitAsync(stop);
            RefreshCertificate();
        }

        using var limit = new CancellationTokenSource(StopLimit);
        await app.StopAsync(limit.Token);
    }

    /// <summary>A failure leaves the page open with the certificate it has.</summary>
    private void RefreshCertificate()
    {
        try
        {
            certificate.Refresh(address);
        }
        catch (Exception e)
        {
            _failures.Write($"The control page's certificate could not be checked: {e.Message}");
        }
    }

    private Task WaitAsync(CancellationToken stop) =>
        Task.Delay(Interval, stop).ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);

    private WebApplication Build(Controller loaded)
    {
        // Empty, so that neither environment variables nor appsettings files have a say.
        var builder = WebApplication.CreateEmptyBuilder(new());
        builder.Logging.AddProvider(new PageLog(clock, log));
        builder.Services.AddRoutingCore();
        builder.Services.AddSingleton<IHostLifetime, NoLifetime>();
        builder.WebHost.UseKestrelCore().ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Listen(listenOn, listen => listen.UseHttps(https =>
                https.ServerCertificateSelector = (_, _) => certificate.Current));
        });
        var app = builder.Build();
        WebApp.Map(app, loaded, runningApps);
        return app;
    }

    /// <summary>The usual one answers Ctrl+C and Windows' shutdown itself, which is up to the service here.</summary>
    private sealed class NoLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
