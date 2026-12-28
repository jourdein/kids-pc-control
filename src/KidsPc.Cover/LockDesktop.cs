using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;
using static KidsPc.Cover.NativeMethods;

namespace KidsPc.Cover;

/// <summary>
/// Shows windows on a separate desktop that only SYSTEM can open, using two processes.
/// <see cref="Supervise"/> owns the desktop and all switching. It starts this exe again on that desktop,
/// where <see cref="Run"/> shows the windows. A hung or crashed window process cannot keep the lock up.
/// </summary>
public static class LockDesktop
{
    private const string LockName = "KidsPcLock";
    private const string DefaultName = "Default";
    private const string SignInName = "Winlogon"; // also hosts Ctrl+Alt+Del and UAC prompts
    private const string SystemOnly = "O:SYD:P(A;;GA;;;SY)";
    private const string ReadyVariable = "KIDSPC_READY_HANDLE";
    private const string SupervisorVariable = "KIDSPC_SUPERVISOR_HANDLE";
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan WorkerExitLimit = TimeSpan.FromSeconds(5);

    /// <summary>Worker only: signalled once the supervising process has died.</summary>
    private static ProcessWaitHandle? s_supervisor;

    /// <summary>
    /// Locks until <paramref name="stop"/> is cancelled or the worker exits, then restores the Default desktop.
    /// The worker is this exe started with <paramref name="workerArguments"/>; it must call <see cref="Run"/>.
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
            worker = StartWorker(workerArguments, ready);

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
            Release();
            if (worker is not null)
            {
                if (!EndWorker(worker)) ok = false;
                worker.Dispose();
            }
            // Keep the lock desktop until Default is back, so Windows always has a desktop to return to.
            WaitForDefault(() => true);
            if (lockDesktop != IntPtr.Zero)
            {
                bool closed = CloseDesktop(lockDesktop);
                CoverLog.Write($"CloseDesktop({LockName}): {Result(closed)}");
            }
        }
        return ok ? 0 : 1;
    }

    /// <summary>
    /// Worker side: shows one window per monitor until <paramref name="stop"/> is cancelled.
    /// Only works in a process started by <see cref="Supervise"/>. <paramref name="createWindow"/> is called
    /// once per monitor, on the UI thread. Returns 0 after a normal stop, otherwise 1.
    /// </summary>
    public static int Run(Func<Window> createWindow, CancellationToken stop)
    {
        string? desktop = GetDesktopName(GetThreadDesktop(GetCurrentThreadId()));
        CoverLog.Write($"Worker started on desktop {desktop ?? "unknown"}.");
        if (desktop != LockName)
        {
            CoverLog.Write($"Worker refused: it must be started on {LockName}.");
            return 1;
        }

        try
        {
            s_supervisor = new ProcessWaitHandle(InheritedHandle(SupervisorVariable));
        }
        catch (InvalidOperationException ex)
        {
            CoverLog.Write($"Worker refused: {ex.Message}");
            return 1;
        }

        bool ok = false;
        var ui = new Thread(() =>
        {
            try
            {
                ShowWindows(createWindow, stop);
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

        ReleaseFromWorker();
        return ok ? 0 : 1;
    }

    /// <summary>
    /// Call before the worker exits. Tries once in case the supervisor is stuck, then leaves the rest to it.
    /// If the supervisor has died, keeps trying until Default is confirmed active.
    /// </summary>
    internal static void ReleaseFromWorker()
    {
        Release();
        WaitForDefault(() => s_supervisor?.WaitOne(0) == true);
    }

    /// <summary>
    /// True if a message box from this thread would be on the normal desktop, with no lock in front of it.
    /// </summary>
    internal static bool CanShowMessage() =>
        GetDesktopName(GetThreadDesktop(GetCurrentThreadId())) == DefaultName
        && GetInputDesktopName() is not (null or LockName);

    /// <summary>
    /// Returns to the Default desktop. Safe from any thread. Does nothing if Default is already showing, or
    /// if the sign-in desktop is, because that must not be dismissed on the person's behalf.
    /// </summary>
    private static void Release()
    {
        string? active = GetInputDesktopName();
        if (active == DefaultName) return;
        if (active == SignInName)
        {
            CoverLog.WriteChanged("Release", "sign-in desktop is showing; not switching away from it");
            return;
        }

        IntPtr desktop = OpenDesktop(DefaultName, 0, false, DESKTOP_SWITCHDESKTOP);
        if (desktop == IntPtr.Zero)
        {
            CoverLog.WriteChanged("Release", $"OpenDesktop({DefaultName}) {Result(false)}");
            return;
        }
        bool switched = SwitchDesktop(desktop);
        string result = Result(switched);
        CoverLog.WriteChanged("Release", $"SwitchDesktop({DefaultName}) from {active ?? "unknown"} {result}");
        if (!CloseDesktop(desktop)) CoverLog.WriteChanged($"CloseDesktop({DefaultName})", Result(false));
    }

    /// <summary>Name of the desktop receiving input, or null if Windows will not say.</summary>
    internal static string? GetInputDesktopName()
    {
        IntPtr desktop = OpenInputDesktop(0, false, DESKTOP_READOBJECTS);
        string result = Result(desktop != IntPtr.Zero);
        CoverLog.WriteChanged("OpenInputDesktop", result);
        if (desktop == IntPtr.Zero) return null;
        string? name = GetDesktopName(desktop);
        if (!CloseDesktop(desktop)) CoverLog.WriteChanged("CloseDesktop(input)", Result(false));
        return name;
    }

    private static string? GetDesktopName(IntPtr desktop)
    {
        var name = new char[256];
        if (!GetUserObjectInformation(desktop, UOI_NAME, name, name.Length * sizeof(char), out _))
        {
            CoverLog.WriteChanged("GetUserObjectInformation", Result(false));
            return null;
        }
        return new string(name, 0, Array.IndexOf(name, '\0'));
    }

    /// <summary>Keeps the lock showing until stopped. Returns true if it was shown at least once.</summary>
    private static bool Guard(IntPtr lockDesktop, WaitHandle worker, CancellationToken stop)
    {
        bool shown = false;
        string? previous = DefaultName;
        do
        {
            string? active = GetInputDesktopName();
            if (active != previous) CoverLog.Write($"Active desktop: {previous ?? "unknown"} -> {active ?? "unknown"}");

            // Only Default is replaced. The sign-in desktop, and anything unknown, is left alone.
            if (active == DefaultName && SwitchToLock(lockDesktop))
            {
                active = LockName;
                shown = true;
            }
            previous = active;
        }
        while (WaitHandle.WaitAny([stop.WaitHandle, worker], PollInterval) == WaitHandle.WaitTimeout);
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

    /// <summary>
    /// Keeps returning to Default until it is confirmed active. There is no time limit on purpose: someone may
    /// lock Windows and walk away, and must not come back to an empty lock desktop with nothing left to end it.
    /// </summary>
    private static void WaitForDefault(Func<bool> keepWaiting)
    {
        while (GetInputDesktopName() is var active && active != DefaultName && keepWaiting())
        {
            CoverLog.WriteChanged("Waiting for Default; active desktop", active ?? "unknown");
            Release();
            Thread.Sleep(PollInterval);
        }
    }

    private static ProcessWaitHandle StartWorker(string arguments, ManualResetEvent ready)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("The path of this exe is unknown.");
        if (!SetHandleInformation(ready.SafeWaitHandle, HANDLE_FLAG_INHERIT, HANDLE_FLAG_INHERIT)) throw LastError("SetHandleInformation");
        Environment.SetEnvironmentVariable(ReadyVariable, ready.SafeWaitHandle.DangerousGetHandle().ToString(CultureInfo.InvariantCulture));

        // The inherited handle lets the worker notice if this process dies, with no risk of a reused process id.
        IntPtr self = OpenProcess(SYNCHRONIZE, true, (uint)Environment.ProcessId);
        if (self == IntPtr.Zero) throw LastError("OpenProcess");
        using var selfHandle = new SafeWaitHandle(self, ownsHandle: true);
        Environment.SetEnvironmentVariable(SupervisorVariable, self.ToString(CultureInfo.InvariantCulture));

        // Every thread in the worker starts on the lock desktop, so none has to be moved there later.
        var startup = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = $@"winsta0\{LockName}" };
        char[] commandLine = $"\"{exe}\" {arguments}\0".ToCharArray();
        if (!CreateProcess(exe, commandLine, IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, ref startup, out PROCESS_INFORMATION process))
            throw LastError("CreateProcess");

        var worker = new ProcessWaitHandle(new SafeWaitHandle(process.hProcess, ownsHandle: true));
        if (!CloseHandle(process.hThread)) CoverLog.Write($"CloseHandle(thread): {Result(false)}");
        CoverLog.Write($"Worker process {process.dwProcessId} created.");
        return worker;
    }

    /// <summary>Returns true if the worker ended by itself with exit code 0.</summary>
    private static bool EndWorker(ProcessWaitHandle worker)
    {
        if (!worker.WaitOne(WorkerExitLimit))
        {
            bool killed = TerminateProcess(worker.SafeWaitHandle, 3);
            CoverLog.Write($"Worker overran; TerminateProcess: {Result(killed)}");
            worker.WaitOne(WorkerExitLimit);
            return false;
        }
        if (!GetExitCodeProcess(worker.SafeWaitHandle, out uint exitCode))
        {
            CoverLog.Write($"GetExitCodeProcess: {Result(false)}");
            return false;
        }
        CoverLog.Write($"Worker exit code: 0x{exitCode:X}");
        return exitCode == 0;
    }

    private static IntPtr CreateLockDesktop()
    {
        // CreateDesktop silently opens a desktop that already exists, keeping its creator's permissions.
        // Refuse instead, or a program run by the kids' account could make one it is able to control.
        IntPtr existing = OpenDesktop(LockName, 0, false, DESKTOP_READOBJECTS);
        int openError = Marshal.GetLastPInvokeError();
        if (existing != IntPtr.Zero)
        {
            CloseDesktop(existing);
            throw new InvalidOperationException($"A desktop named {LockName} already exists.");
        }
        if (openError != ERROR_FILE_NOT_FOUND) throw new Win32Exception(openError, $"Checking for an existing {LockName}: error {openError}");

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

    private static List<RECT> GetMonitors()
    {
        var monitors = new List<RECT>();
        MonitorEnumProc add = (IntPtr _, IntPtr _, ref RECT bounds, IntPtr _) =>
        {
            monitors.Add(bounds);
            return true;
        };
        if (!EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, add, IntPtr.Zero)) throw LastError("EnumDisplayMonitors");
        if (monitors.Count == 0) throw new InvalidOperationException("No monitors found.");
        return monitors;
    }

    private static Win32Exception LastError(string call)
    {
        int error = Marshal.GetLastPInvokeError();
        return new Win32Exception(error, $"{call} failed: error {error} ({Marshal.GetPInvokeErrorMessage(error)})");
    }

    // Call straight after the P/Invoke, before anything can overwrite the error code.
    private static string Result(bool ok)
    {
        if (ok) return "ok";
        int error = Marshal.GetLastPInvokeError();
        return $"failed, error {error} ({Marshal.GetPInvokeErrorMessage(error)})";
    }

    private static void ShowWindows(Func<Window> createWindow, CancellationToken stop)
    {
        using EventWaitHandle ready = OpenReadyEvent();

        // A static screen gains nothing from the GPU, and this avoids device loss on desktop switches.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        List<Window> windows = GetMonitors().ConvertAll(monitor => ShowOn(monitor, createWindow()));

        // The supervisor switches desktops, so watch for the lock appearing and then take the keyboard.
        string? previous = null;
        var timer = new DispatcherTimer { Interval = PollInterval };
        timer.Tick += (_, _) =>
        {
            string? active = GetInputDesktopName();
            // Nothing else belongs on the lock desktop, so also recover if the lock lost the foreground.
            if (active == LockName && (previous != LockName || ForegroundWindow(windows) is null)) Activate(windows);
            previous = active;
        };
        timer.Start();

        using CancellationTokenRegistration onStop = stop.Register(() => dispatcher.BeginInvokeShutdown(DispatcherPriority.Send));
        if (!ready.Set()) throw LastError("SetEvent");
        Dispatcher.Run();
    }

    private static EventWaitHandle OpenReadyEvent()
    {
        SafeWaitHandle handle = InheritedHandle(ReadyVariable);
        var ready = new EventWaitHandle(false, EventResetMode.ManualReset);
        ready.SafeWaitHandle.Dispose();
        ready.SafeWaitHandle = handle;
        return ready;
    }

    private static SafeWaitHandle InheritedHandle(string variable)
    {
        if (!nint.TryParse(Environment.GetEnvironmentVariable(variable), NumberStyles.None, CultureInfo.InvariantCulture, out nint handle))
            throw new InvalidOperationException($"{variable} is missing.");
        return new SafeWaitHandle(handle, ownsHandle: true);
    }

    private static void Activate(List<Window> windows)
    {
        foreach (Window window in windows) window.InvalidateVisual();

        // Not Window.IsActive: Show() can set it while the desktop is still hidden.
        Window? target = ForegroundWindow(windows);
        if (target is null)
        {
            target = windows[0];
            target.Activate();
        }
        // The window names its PIN box as its focused element. Asking again is harmless if it already has the keyboard.
        IInputElement focused = Keyboard.Focus(FocusManager.GetFocusedElement(target) ?? target);
        CoverLog.WriteChanged("Lock window focus",
            $"foreground {(ForegroundWindow(windows) is null ? "no" : "yes")}, keyboard on {focused?.GetType().Name ?? "nothing"}");
    }

    private static Window? ForegroundWindow(List<Window> windows)
    {
        IntPtr foreground = GetForegroundWindow();
        return windows.Find(w => new WindowInteropHelper(w).Handle == foreground);
    }

    private static Window ShowOn(RECT monitor, Window window)
    {
        window.Closing += (_, e) => e.Cancel = true; // Alt+F4. Stopping shuts the dispatcher down instead.

        IntPtr handle = new WindowInteropHelper(window).EnsureHandle();
        // Moving to a monitor with another DPI makes WPF resize the window, so place it a second time.
        Place(handle, monitor);
        Place(handle, monitor);
        window.Show();
        Place(handle, monitor);

        if (!GetWindowRect(handle, out RECT actual)) throw LastError("GetWindowRect");
        CoverLog.Write($"Window shown: monitor {monitor}, window {actual}");
        return window;
    }

    private static void Place(IntPtr handle, RECT r)
    {
        if (!SetWindowPos(handle, HWND_TOPMOST, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, SWP_NOACTIVATE))
            throw LastError("SetWindowPos");
    }

    /// <summary>Owns a process handle and is signalled when the process exits.</summary>
    private sealed class ProcessWaitHandle : WaitHandle
    {
        public ProcessWaitHandle(SafeWaitHandle process) => SafeWaitHandle = process;
    }
}
