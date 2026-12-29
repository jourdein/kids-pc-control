using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using KidsPc.Core;
using static KidsPc.Core.DesktopRules;
using static KidsPc.Cover.NativeMethods;
using static KidsPc.Cover.Win32Error;

namespace KidsPc.Cover;

/// <summary>
/// Shows windows on a separate desktop that only SYSTEM can open, using two processes.
/// <see cref="Supervise"/> owns the desktop and all switching. It starts this exe again on that desktop,
/// where <see cref="LockWorker.Run"/> shows the windows. A hung or crashed window process cannot keep the lock up.
/// </summary>
internal static class LockDesktop
{
    private const string SystemOnly = "O:SYD:P(A;;GA;;;SY)";
    private static readonly TimeSpan WorkerExitLimit = TimeSpan.FromSeconds(5);

    // Longer than the worker's own limit, for one that is too stuck to keep it.
    private static readonly TimeSpan ReadyLimit = TimeSpan.FromSeconds(30);

    private enum GuardResult { NeverInFront, WasInFront, KeptBehind }

    /// <summary>
    /// Locks until <paramref name="stop"/> is cancelled or the worker exits, then restores the Default desktop.
    /// The worker is this exe started with <paramref name="workerArguments"/>; it must call <see cref="LockWorker.Run"/>.
    /// After a stop it has 5 seconds to exit by itself. Returns only once Default is confirmed active, however
    /// long the sign-in desktop is showing, unless a program keeps some other desktop in front; see
    /// <see cref="LeaveWatch"/>. Returns a <see cref="CoverExit"/> code, which is 0 only if the lock was shown
    /// and ended normally.
    /// </summary>
    public static int Supervise(string workerArguments, CancellationToken stop)
    {
        IntPtr lockDesktop = IntPtr.Zero;
        ProcessWaitHandle? worker = null;
        using var windowsReady = new ManualResetEvent(false);
        bool ready = false;
        GuardResult guarded = GuardResult.NeverInFront;
        uint? workerExit = null;
        try
        {
            lockDesktop = CreateLockDesktop();
            worker = WorkerProcess.Start(workerArguments, windowsReady);

            // Switch only once every window exists, so a failure or hang there never hides the real desktop.
            ready = WaitHandle.WaitAny([stop.WaitHandle, worker, windowsReady], ReadyLimit) == 2;
            if (ready)
            {
                guarded = Guard(lockDesktop, worker, stop);
                if (guarded == GuardResult.NeverInFront) CoverLog.Write("The lock was never shown.");
            }
            else
            {
                CoverLog.Write("Stopped before the lock windows were ready; never switched.");
            }
        }
        catch (Exception ex)
        {
            CoverLog.Write($"Lock failed: {ex}");
        }
        finally
        {
            InputDesktop.Release();
            if (worker is not null)
            {
                // Only a worker that was told to stop, or is stopping by itself, needs time for it.
                workerExit = WorkerProcess.End(worker, guarded == GuardResult.KeptBehind ? TimeSpan.Zero : WorkerExitLimit);
                worker.Dispose();
            }
            // Keep the lock desktop until Default is back, so Windows always has a desktop to return to.
            var watch = new LeaveWatch(TimeProvider.System);
            InputDesktop.WaitForDefault(active => !watch.MayLeave(active, InputDesktop.SessionIsActive()));
            if (lockDesktop != IntPtr.Zero)
            {
                bool closed = CloseDesktop(lockDesktop);
                CoverLog.Write($"CloseDesktop({LockName}): {Result(closed)}");
            }
        }
        return (int)ExitCode(ready, guarded, workerExit);
    }

    private static uint ExitCode(bool ready, GuardResult guarded, uint? workerExit) => (ready, guarded, workerExit) switch
    {
        (false, _, _) => CoverExit.NotShown,
        (_, GuardResult.KeptBehind, _) => CoverExit.NotInFront,
        (_, _, CoverExit.Hung) => CoverExit.Hung,
        (_, GuardResult.WasInFront, CoverExit.Ended) => CoverExit.Ended,
        _ => CoverExit.Failed,
    };

    /// <summary>Waits a short while for an earlier lock desktop to go. <see cref="Supervise"/> refuses if it stays.</summary>
    public static void WaitUntilGone(TimeSpan limit, CancellationToken stop)
    {
        long start = Stopwatch.GetTimestamp();
        while (Exists() && Stopwatch.GetElapsedTime(start) < limit && !stop.WaitHandle.WaitOne(100)) { }
    }

    /// <summary>Keeps the lock showing until stopped, or until it turns out not to stay in front.</summary>
    private static GuardResult Guard(IntPtr lockDesktop, WaitHandle worker, CancellationToken stop)
    {
        var watch = new FrontWatch(TimeProvider.System);
        bool shown = false;
        string? previous = DefaultName;
        do
        {
            string? active = InputDesktop.GetName();
            if (active != previous) CoverLog.Write($"Active desktop: {previous ?? "unknown"} -> {active ?? "unknown"}");

            bool sessionActive = active is not (LockName or SignInName) && InputDesktop.SessionIsActive();
            bool covered = ShouldShowLock(active, sessionActive) && SwitchToLock(lockDesktop);
            if (covered) shown = true;
            if (watch.Note(active, covered, sessionActive))
            {
                CoverLog.Write($"The lock does not stay in front of {active ?? "a desktop that cannot be read"}; giving up.");
                return GuardResult.KeptBehind;
            }
            previous = covered ? LockName : active;
        }
        while (WaitHandle.WaitAny([stop.WaitHandle, worker], watch.NextLook) == WaitHandle.WaitTimeout);
        return shown ? GuardResult.WasInFront : GuardResult.NeverInFront;
    }

    private static bool SwitchToLock(IntPtr lockDesktop)
    {
        bool switched = SwitchDesktop(lockDesktop);
        string result = Result(switched);
        if (switched) CoverLog.Write($"SwitchDesktop({LockName}): {result}");
        else CoverLog.WriteChanged($"SwitchDesktop({LockName})", result); // Retried every poll.
        return switched;
    }

    private static IntPtr CreateLockDesktop()
    {
        // CreateDesktop silently opens a desktop that already exists, keeping its creator's permissions.
        // Refuse instead, or a program run by the kids' account could make one it is able to control.
        if (Exists()) throw new InvalidOperationException($"A desktop named {LockName} already exists.");

        if (!ConvertStringSecurityDescriptorToSecurityDescriptor(SystemOnly, SDDL_REVISION_1, out IntPtr descriptor, IntPtr.Zero))
            throw LastError("ConvertStringSecurityDescriptorToSecurityDescriptor");
        try
        {
            var security = new SECURITY_ATTRIBUTES
            {
                nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
                lpSecurityDescriptor = descriptor,
            };
            IntPtr desktop = CreateDesktop(LockName, IntPtr.Zero, IntPtr.Zero, 0, GENERIC_ALL, ref security);
            if (desktop == IntPtr.Zero) throw LastError("CreateDesktop");
            CoverLog.Write($"CreateDesktop({LockName}): ok");
            return desktop;
        }
        finally
        {
            if (LocalFree(descriptor) != IntPtr.Zero) CoverLog.Write($"LocalFree: {Result(false)}");
        }
    }

    private static bool Exists()
    {
        IntPtr existing = OpenDesktop(LockName, 0, false, DESKTOP_READOBJECTS);
        int openError = Marshal.GetLastPInvokeError();
        if (existing != IntPtr.Zero)
        {
            CloseDesktop(existing);
            return true;
        }
        if (openError != ERROR_FILE_NOT_FOUND) throw new Win32Exception(openError, $"Checking for an existing {LockName}: error {openError}");
        return false;
    }
}
