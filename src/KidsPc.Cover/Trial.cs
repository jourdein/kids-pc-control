using System.Diagnostics;
using static KidsPc.Cover.NativeMethods;

namespace KidsPc.Cover;

/// <summary>
/// The 60-second trial. Three independent things end it, each covering failures of the one before:
/// the normal stop at 60 s, a watchdog thread in the same process at 62 s, and a supervising
/// process at 65 s, which also brings the desktop back if the trial process dies at any point.
/// </summary>
internal static class Trial
{
    public const string WorkerArgument = "--trial-worker";
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan WatchdogLimit = TimeSpan.FromSeconds(62);
    private static readonly TimeSpan SupervisorLimit = TimeSpan.FromSeconds(65);
    private static readonly TimeSpan RecoveryLimit = TimeSpan.FromMinutes(5);

    /// <summary>Runs the lock in a child process and makes sure the normal desktop is back afterwards.</summary>
    public static int Supervise()
    {
        CoverLog.Write("Trial start.");
        string? active = LockDesktop.GetInputDesktopName();
        if (active != "Default")
        {
            CoverLog.Write($"Trial refused: active desktop is {active ?? "unknown"}, not Default.");
            return 1;
        }

        int exitCode = 1;
        try
        {
            using Process worker = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, WorkerArgument) { UseShellExecute = false })!;
            if (worker.WaitForExit(SupervisorLimit))
            {
                exitCode = worker.ExitCode;
            }
            else
            {
                CoverLog.Write("Supervisor: trial process overran; stopping it.");
                worker.Kill();
                worker.WaitForExit(TimeSpan.FromSeconds(5));
            }
        }
        catch (Exception ex)
        {
            CoverLog.Write($"Supervisor: {ex}");
        }

        bool restored = WaitForDefaultDesktop();
        CoverLog.Write($"Trial end. Exit code {exitCode}; normal desktop {(restored ? "is back" : "NOT confirmed")}.");
        return restored ? exitCode : 1;
    }

    public static int RunWorker()
    {
        var elapsed = Stopwatch.StartNew();
        new Thread(() => Watchdog(elapsed)) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Watchdog" }.Start();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            LockDesktop.Release();
            CoverLog.Write($"Unhandled: {e.ExceptionObject}");
        };

        using var stop = new CancellationTokenSource(Length);
        return LockDesktop.Run(() => new LockWindow(() => Length - elapsed.Elapsed), stop.Token);
    }

    private static void Watchdog(Stopwatch elapsed)
    {
        while (elapsed.Elapsed < WatchdogLimit) Thread.Sleep(100);
        try
        {
            LockDesktop.Release();
            CoverLog.Write("Watchdog: trial overran; terminating.");
        }
        finally
        {
            // Not Environment.Exit, which can wait on a hung thread.
            TerminateProcess(GetCurrentProcess(), 2);
        }
    }

    /// <summary>
    /// The trial process is gone by now. If the sign-in desktop is showing (Ctrl+Alt+Del), wait for the
    /// person to leave it, because what Windows returns to when the lock desktop has gone is undocumented.
    /// </summary>
    private static bool WaitForDefaultDesktop()
    {
        var waited = Stopwatch.StartNew();
        while (LockDesktop.GetInputDesktopName() != "Default")
        {
            if (waited.Elapsed > RecoveryLimit) return false;
            LockDesktop.Release();
            Thread.Sleep(500);
        }
        return true;
    }
}
