using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using KidsPc.Core;

namespace KidsPc.Cover;

/// <summary>
/// The real lock, started by the service. It ends when the service signals the stop event, or when nothing
/// has been heard from the service for 2 minutes, so that nobody is locked out for good.
/// </summary>
internal static class ServiceLock
{
    public const string SupervisorArgument = "--lock";
    public const string WorkerArgument = "--lock-worker";
    private const string StopVariable = "KIDSPC_STOP_HANDLE";

    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ServiceSilenceLimit = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan OldDesktopLimit = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan UiStartLimit = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan UiHangLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(5);

    public static int Supervise()
    {
        using EventWaitHandle stopEvent = CreateStopEvent();
        WorkerProcess.LetWorkerInherit(stopEvent, StopVariable);
        CoverLog.Write("Lock start.");

        var stop = new CancellationTokenSource(); // Not disposed, as the thread may outlast this method.
        new Thread(() =>
        {
            stopEvent.WaitOne();
            stop.Cancel();
        }) { IsBackground = true, Name = "Stop event" }.Start();

        // The worker of a lock whose supervisor was killed may still be giving the desktop back.
        LockDesktop.WaitUntilGone(OldDesktopLimit, stop.Token);
        int exitCode = LockDesktop.Supervise(WorkerArgument, stop.Token);
        CoverLog.Write($"Lock end. {(stop.IsCancellationRequested ? "Stopped by the service" : "Ended by itself")}, exit code {exitCode}.");
        return exitCode;
    }

    public static int RunWorker()
    {
        EventWaitHandle stopEvent;
        try
        {
            stopEvent = WorkerProcess.InheritedEvent(StopVariable);
        }
        catch (InvalidOperationException ex)
        {
            CoverLog.Write($"Worker refused: {ex.Message}");
            return 1;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => LockWorker.Abort($"Unhandled: {e.ExceptionObject}");
        var service = new SilenceLimit(TimeProvider.System, ServiceSilenceLimit);
        var screen = new LockScreen(service.Heard);
        var stop = new CancellationTokenSource(); // Not disposed, as the thread may outlast this method.
        new Thread(() => Watch(stopEvent, service, screen, stop)) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Watchdog" }.Start();
        return LockWorker.Run(screen.CreateWindow, stop.Token);
    }

    /// <summary>Ends the worker when it is told to, when the service is gone, or when something is stuck.</summary>
    private static void Watch(WaitHandle stopEvent, SilenceLimit service, LockScreen screen, CancellationTokenSource stop)
    {
        var uiStart = new SilenceLimit(TimeProvider.System, UiStartLimit);
        var uiHang = new SilenceLimit(TimeProvider.System, UiHangLimit);
        bool uiStarted = false;

        while (!stopEvent.WaitOne(CheckInterval))
        {
            if (LockWorker.SupervisorHasDied) LockWorker.Abort("The supervisor has died; releasing.");

            screen.PingUi(() =>
            {
                Volatile.Write(ref uiStarted, true);
                uiHang.Heard();
            });
            if (!Volatile.Read(ref uiStarted) && uiStart.IsOver())
                LockWorker.Abort("The windows took too long to start.", CoverExit.NotShown);
            if (Volatile.Read(ref uiStarted) && uiHang.IsOver())
                LockWorker.Abort("The windows do not respond.", CoverExit.Hung);

            if (service.IsOver())
            {
                CoverLog.Write("Nothing heard from the service for 2 minutes; releasing.");
                break;
            }
        }

        stop.Cancel();
        // By now the process has normally ended, and this background thread with it.
        Thread.Sleep(CloseLimit);
        LockWorker.Abort("The windows did not close in time.");
    }

    private static EventWaitHandle CreateStopEvent()
    {
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var security = new EventWaitHandleSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(system);
        security.AddAccessRule(new(system, EventWaitHandleRights.FullControl, AccessControlType.Allow));

        using Process self = Process.GetCurrentProcess();
        string name = CoverMessages.StopEventName(self.Id, self.StartTime);
        EventWaitHandle stop = EventWaitHandleAcl.Create(false, EventResetMode.ManualReset, name, out bool createdNew, security);
        if (createdNew) return stop;
        stop.Dispose();
        throw new InvalidOperationException("Someone else has created the stop event.");
    }
}
