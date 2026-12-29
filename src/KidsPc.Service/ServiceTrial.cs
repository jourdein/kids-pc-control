using System.Diagnostics;
using System.Security.Cryptography;
using KidsPc.Core;

namespace KidsPc.Service;

/// <summary>
/// A run of the real lock for a person to watch, with made-up settings in a temporary folder. It locks after
/// 2 minutes and ends everything after 8, however it went.
/// </summary>
internal static class ServiceTrial
{
    private const int LockAfterMinutes = 2;
    private static readonly TimeSpan Length = TimeSpan.FromMinutes(8);
    private static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(30);

    public static async Task<int> RunAsync()
    {
        if (!File.Exists(SessionLauncher.CoverPath))
        {
            Console.Error.WriteLine($"The lock screen program is missing: {SessionLauncher.CoverPath}");
            return 1;
        }

        // If the rest hangs, this ends the process, and the lock screens end 2 minutes after that.
        new Thread(() =>
        {
            Thread.Sleep(Length + 2 * CloseLimit);
            Process.GetCurrentProcess().Kill();
        }) { IsBackground = true, Name = "Watchdog" }.Start();

        string folder = Directory.CreateTempSubdirectory("kidspc-trial-").FullName;
        try
        {
            return await RunAsync(folder).ConfigureAwait(false);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task<int> RunAsync(string folder)
    {
        string pin = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");
        new StateStore(folder).Save(
            new(TimeZoneInfo.Local.Id, [], [], InternetOn: true, [], ExemptSids: [], PinHasher.Hash(pin), TestMode: true),
            new(ActionKind.None, null, null, AwayLocked: false, [], []));

        LogFile log = LockService.OpenLog();
        log.Write("Service trial start.");
        using var service = new LockService(folder, log);
        service.Settings.Tick();
        if (service.Settings.Controller is not { } controller)
        {
            Console.Error.WriteLine($"The trial settings did not load. See {log.FilePath}");
            return 1;
        }
        controller.LockIn(LockAfterMinutes);

        Console.WriteLine($"""
            PIN for this trial: {pin}   <- write it down now, the lock covers this window.

            Now         A warning: Locking in {LockAfterMinutes} minutes.
            {LockAfterMinutes} minutes   The lock screen, for everyone signed in. Unlock it with the PIN,
                        or wait 2 minutes and it unlocks by itself.
            {Length.TotalMinutes:0} minutes   The trial ends, whatever happens.
            """);

        using var stop = new CancellationTokenSource(Length);
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        Console.CancelKeyPress += onCancel;
        await service.RunAsync(stop.Token).ConfigureAwait(false);
        Console.CancelKeyPress -= onCancel;

        long closing = Stopwatch.GetTimestamp();
        bool closed;
        while (!(closed = service.Enforcer.StopCovers()) && Stopwatch.GetElapsedTime(closing) < CloseLimit)
            await Task.Delay(500).ConfigureAwait(false);

        log.Write($"Service trial end. Lock screens closed: {closed}.");
        Console.WriteLine(closed
            ? "The trial has ended."
            : "The trial has ended. A lock screen is still closing; it goes when its user is back at the normal desktop.");
        Console.WriteLine($"Logs: {ServiceFolder.Path}");
        return closed ? 0 : 1;
    }
}
