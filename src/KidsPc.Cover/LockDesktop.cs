using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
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

    /// <summary>
    /// Locks until <paramref name="stop"/> is cancelled or the worker exits, then restores the Default desktop.
    /// The worker is this exe started with <paramref name="workerArguments"/>; it must call <see cref="LockWorker.Run"/>.
    /// After a stop it has 5 seconds to exit by itself. Returns only once Default is confirmed active, however
    /// long the sign-in desktop is showing. Returns 0 only if the lock was shown and ended normally.
    /// </summary>
    public static int Supervise(string workerArguments, CancellationToken stop)
    {
        IntPtr lockDesktop = IntPtr.Zero;
        ProcessWaitHandle? worker = null;
        using var ready = new ManualResetEvent(false);
        bool ok = false;
        try
        {
            lockDesktop = CreateLockDesktop();
            worker = WorkerProcess.Start(workerArguments, ready);

            // Switch only once every window exists, so a failure or hang there never hides the real desktop.
            if (WaitHandle.WaitAny([stop.WaitHandle, worker, ready]) == 2)
            {
                ok = Guard(lockDesktop, worker, stop);
                if (!ok) CoverLog.Write("The lock was never shown.");
            }
            else
            {
                CoverLog.Write("Stopped before the lock windows were ready; never switched.");
            }
        }
        catch (Exception ex)
        {
            CoverLog.Write($"Lock failed: {ex}");
            ok = false;
        }
        finally
        {
            InputDesktop.Release();
            if (worker is not null)
            {
                if (!WorkerProcess.End(worker)) ok = false;
                worker.Dispose();
            }
            // Keep the lock desktop until Default is back, so Windows always has a desktop to return to.
            InputDesktop.WaitForDefault(() => true);
            if (lockDesktop != IntPtr.Zero)
            {
                bool closed = CloseDesktop(lockDesktop);
                CoverLog.Write($"CloseDesktop({LockName}): {Result(closed)}");
            }
        }
        return ok ? 0 : 1;
    }

    /// <summary>Waits a short while for an earlier lock desktop to go. <see cref="Supervise"/> refuses if it stays.</summary>
    public static void WaitUntilGone(TimeSpan limit, CancellationToken stop)
    {
        long start = Stopwatch.GetTimestamp();
        while (Exists() && Stopwatch.GetElapsedTime(start) < limit && !stop.WaitHandle.WaitOne(100)) { }
    }

    /// <summary>Keeps the lock showing until stopped. Returns true if it was shown at least once.</summary>
    private static bool Guard(IntPtr lockDesktop, WaitHandle worker, CancellationToken stop)
    {
        bool shown = false;
        string? previous = DefaultName;
        do
        {
            string? active = InputDesktop.GetName();
            if (active != previous) CoverLog.Write($"Active desktop: {previous ?? "unknown"} -> {active ?? "unknown"}");

            if (ShouldShowLock(active) && SwitchToLock(lockDesktop))
            {
                active = LockName;
                shown = true;
            }
            previous = active;
        }
        while (WaitHandle.WaitAny([stop.WaitHandle, worker], InputDesktop.PollInterval) == WaitHandle.WaitTimeout);
        return shown;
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
