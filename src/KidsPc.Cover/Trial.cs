using System.Diagnostics;
using static KidsPc.Cover.NativeMethods;

namespace KidsPc.Cover;

/// <summary>
/// The 60-second trial. Three independent things end it, all timed from the same start:
/// at 60 s the supervising process switches back and the worker stops; at 62 s a watchdog thread in the
/// worker switches back and terminates it, even if the supervisor has died; at 65 s the supervisor
/// terminates a worker that is still running. If the worker dies early, the supervisor switches back at once.
/// If the sign-in desktop is showing at the end, the switch back waits until the person leaves it.
/// </summary>
internal static class Trial
{
    public const string WorkerArgument = "--trial-worker";
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan WatchdogLimit = TimeSpan.FromSeconds(62);

    public static int Supervise()
    {
        CoverLog.Write("Trial start.");
        string? active = LockDesktop.GetInputDesktopName();
        if (active != "Default")
        {
            CoverLog.Write($"Trial refused: active desktop is {active ?? "unknown"}, not Default.");
            return 1;
        }

        // Stopwatch timestamps are shared by all processes on Windows, so the worker can use this start too.
        long start = Stopwatch.GetTimestamp();
        using var stop = new CancellationTokenSource(Length);
        int exitCode = LockDesktop.Supervise($"{WorkerArgument} {start}", stop.Token); // Kills at stop + 5 s.
        CoverLog.Write($"Trial end after {Stopwatch.GetElapsedTime(start).TotalSeconds:F1} s. Exit code {exitCode}; active desktop {LockDesktop.GetInputDesktopName() ?? "unknown"}.");
        return exitCode;
    }

    public static int RunWorker(long start)
    {
        TimeSpan Remaining() => Length - Stopwatch.GetElapsedTime(start);
        TimeSpan remaining = Remaining();
        if (remaining <= TimeSpan.Zero || remaining > Length)
        {
            CoverLog.Write("Worker refused: the trial start time is not valid.");
            return 1;
        }

        new Thread(() => Watchdog(start)) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Watchdog" }.Start();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Abort($"Unhandled: {e.ExceptionObject}");

        using var stop = new CancellationTokenSource(remaining);
        return LockDesktop.Run(() => new LockWindow(Remaining), stop.Token);
    }

    private static void Watchdog(long start)
    {
        while (Stopwatch.GetElapsedTime(start) < WatchdogLimit) Thread.Sleep(100);
        Abort("Watchdog: trial overran; releasing and terminating.");
    }

    /// <summary>Not Environment.Exit, which can wait on a hung thread, nor a crash, which can wait on error reporting.</summary>
    private static void Abort(string reason)
    {
        try
        {
            CoverLog.Write(reason);
            LockDesktop.ReleaseFromWorker();
        }
        finally
        {
            TerminateProcess(GetCurrentProcess(), 2);
        }
    }
}
