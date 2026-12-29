using KidsPc.Core;
using Microsoft.Extensions.Hosting;

namespace KidsPc.Service;

/// <summary>
/// Everything that locks the PC, from settings in one folder. When it stops, a lock screen that is showing
/// stays up for the next run to take over.
/// </summary>
internal sealed class LockService : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);
    private readonly CoverPipe _pipe;

    /// <param name="folder">Holds the saved settings.</param>
    public LockService(string folder, LogFile log)
    {
        var store = new StateStore(folder);
        Settings = new(() => new Controller(store, TimeProvider.System), TimeProvider.System, log);
        _pipe = new(attempt => PinDesk.Try(Settings.Controller, attempt, log), log);
        Enforcer = new(Settings, new WindowsPc(_pipe, log), TimeProvider.System, log);
    }

    public static LogFile OpenLog() => new(Path.Combine(ServiceFolder.Path, "KidsPc.Service.log"));

    public SettingsLoader Settings { get; }

    public Enforcer Enforcer { get; }

    /// <summary>Runs until stopped, and then returns without an exception.</summary>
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

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => RunAsync(stoppingToken);
}
