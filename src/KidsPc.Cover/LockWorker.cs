using System.Windows;
using KidsPc.Core;
using static KidsPc.Cover.NativeMethods;

namespace KidsPc.Cover;

/// <summary>The process that shows the windows on the lock desktop. See <see cref="LockDesktop"/>.</summary>
internal static class LockWorker
{
    private static volatile ProcessWaitHandle? s_supervisor;

    /// <summary>True once the supervising process has died, leaving this one to give the desktop back.</summary>
    public static bool SupervisorHasDied => s_supervisor?.WaitOne(0) == true;

    /// <summary>
    /// Shows one window per monitor until <paramref name="stop"/> is cancelled.
    /// Only works in a process started by <see cref="LockDesktop.Supervise"/>. <paramref name="createWindow"/> is
    /// called on the UI thread, for each monitor now and for any added later. Returns 0 after a normal stop,
    /// otherwise 1.
    /// </summary>
    public static int Run(Func<Window> createWindow, CancellationToken stop)
    {
        string? desktop = InputDesktop.GetName(GetThreadDesktop(GetCurrentThreadId()));
        CoverLog.Write($"Worker started on desktop {desktop ?? "unknown"}.");
        if (desktop != DesktopRules.LockName)
        {
            CoverLog.Write($"Worker refused: it must be started on {DesktopRules.LockName}.");
            return 1;
        }

        try
        {
            s_supervisor = WorkerProcess.Supervisor();
        }
        catch (InvalidOperationException ex)
        {
            CoverLog.Write($"Worker refused: {ex.Message}");
            return 1;
        }

        DesktopDiagnostics.WatchSwitches();
        bool ok = false;
        var ui = new Thread(() =>
        {
            try
            {
                new LockWindows(createWindow).Run(stop);
                ok = true;
            }
            catch (Exception ex)
            {
                CoverLog.Write($"UI thread failed: {ex}");
            }
        }) { IsBackground = true, Name = "Lock UI" };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();

        Release();
        return ok ? 0 : 1;
    }

    /// <summary>
    /// Gives the desktop back and ends this process at once. Not Environment.Exit, which can wait on a hung
    /// thread, nor a crash, which can wait on error reporting.
    /// </summary>
    public static void Abort(string reason, uint exitCode = CoverExit.Failed)
    {
        try
        {
            InputDesktop.Release();
            CoverLog.Write(reason);
            Release();
        }
        finally
        {
            TerminateProcess(GetCurrentProcess(), exitCode);
        }
    }

    /// <summary>
    /// Call before the worker exits. Tries once in case the supervisor is stuck, then leaves the rest to it.
    /// If the supervisor has died, keeps trying until Default is confirmed active.
    /// </summary>
    private static void Release()
    {
        InputDesktop.Release();
        InputDesktop.WaitForDefault(_ => SupervisorHasDied);
    }
}
