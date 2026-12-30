using System.Diagnostics;
using System.Net;
using KidsPc.Core;
using KidsPc.Web;
using Microsoft.Extensions.Hosting;

namespace KidsPc.Service;

/// <summary>
/// Everything that controls the PC, from settings in one folder. When it stops, a lock screen that is showing
/// stays up for the next run to take over, unless the installer has asked for it to be closed.
/// </summary>
internal sealed class LockService : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(30);

    /// <summary>The longest that stopping should take, with time to close the lock screens.</summary>
    public static readonly TimeSpan StopLimit = CloseLimit + TimeSpan.FromSeconds(30);

    private readonly LogFile _log;
    private readonly string _folder;
    private readonly CoverPipe _pipe;
    private readonly AppBlocker _programs;
    private readonly PcRules _rules;
    private readonly CoverCloseRequest _closeRequest;

    /// <param name="folder">Holds the saved settings.</param>
    public LockService(string folder, LogFile log)
    {
        (_folder, _log) = (folder, log);
        _closeRequest = new(folder);
        _programs = new(log);
        var store = new StateStore(folder);
        Settings = new(() => new Controller(store, TimeProvider.System), TimeProvider.System, log);
        _pipe = new(attempt => PinDesk.Try(Settings.Controller, attempt, log), log);
        Enforcer = new(Settings, new WindowsPc(_pipe, log), TimeProvider.System, log);
        _rules = new(Settings, _programs, new InternetSwitch(), GatewayProbe.CurrentMacs, TimeProvider.System, log);
    }

    public static LogFile OpenLog() => new(Path.Combine(ServiceFolder.Path, "KidsPc.Service.log"));

    public SettingsLoader Settings { get; }

    public Enforcer Enforcer { get; }

    /// <summary>Runs the lock until stopped, and then returns without an exception.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        Task pipe = _pipe.RunAsync(stop);
        using var timer = new PeriodicTimer(TickInterval);
        try
        {
            do Enforcer.Tick();
            while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
        }
        await pipe.ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            ForgetCloseRequest();
            Task rules = _rules.RunAsync(stoppingToken);
            Task page = Task.Run(() => ServePageAsync(stoppingToken), CancellationToken.None);
            await RunAsync(stoppingToken).ConfigureAwait(false); // Not WhenAll: if this ever fails, the service must end and restart.
            if (_closeRequest.IsMade) await CloseCoversAsync().ConfigureAwait(false);
            await Task.WhenAll(rules, page).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // Left to the host, this would look to Windows like an ordinary stop, and nothing would start it again.
            _log.Write($"The service has failed, and ends so that Windows starts it again: {e}");
            Process.GetCurrentProcess().Kill();
        }
    }

    /// <summary>One from a setup that was cut short must not take a lock away later.</summary>
    private void ForgetCloseRequest()
    {
        try
        {
            _closeRequest.Clear();
        }
        catch (Exception e)
        {
            _log.Write($"An old request to close the lock screens is still there: {e.Message}");
        }
    }

    private async Task CloseCoversAsync()
    {
        long start = Stopwatch.GetTimestamp();
        bool closed;
        while (!(closed = Enforcer.StopCovers()) && Stopwatch.GetElapsedTime(start) < CloseLimit)
            await Task.Delay(500).ConfigureAwait(false);
        _log.Write($"Setup asked for the lock screens to be closed. Closed: {closed}.");
    }

    /// <summary>A failure here never ends the service.</summary>
    private async Task ServePageAsync(CancellationToken stop)
    {
        try
        {
            using var certificate = new CertificateFile(_folder, TimeProvider.System, _log);
            var apps = new RunningApps(_programs, Environment.GetFolderPath(Environment.SpecialFolder.Windows), TimeProvider.System, _log);
            await new ControlPage(() => Settings.Controller,
                () => apps.Names(Settings.Controller?.Settings.ExemptSids ?? []),
                certificate,
                () => GatewayProbe.OwnAddress(Settings.Controller?.Settings.HomeGatewayMacs ?? []),
                new IPEndPoint(IPAddress.Any, PageAddress.Port), TimeProvider.System, _log).RunAsync(stop).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            _log.Write($"The control page has stopped until the service starts again: {e}");
        }
    }
}
