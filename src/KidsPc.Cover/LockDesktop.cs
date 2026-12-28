using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static KidsPc.Cover.NativeMethods;

namespace KidsPc.Cover;

/// <summary>
/// Shows windows on a separate desktop that only SYSTEM can open. One run at a time per process.
/// The calling thread does all the switching, so a hung or crashed UI thread cannot keep the lock up.
/// </summary>
public static class LockDesktop
{
    private const string LockName = "KidsPcLock";
    private const string DefaultName = "Default";
    private const string SignInName = "Winlogon"; // also hosts Ctrl+Alt+Del and UAC prompts
    private const string SystemOnly = "O:SYD:P(A;;GA;;;SY)";
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    private static readonly object SwitchGate = new();
    private static volatile bool s_released;

    /// <summary>
    /// Locks until <paramref name="stop"/> is cancelled. <paramref name="createWindow"/> is called once
    /// per monitor, on the UI thread. Returns 0 after a normal stop, 1 if the lock failed or ended early.
    /// </summary>
    public static int Run(Func<Window> createWindow, CancellationToken stop)
    {
        s_released = false;
        IntPtr lockDesktop = IntPtr.Zero;
        UiThread? ui = null;
        bool failed = false;
        try
        {
            List<RECT> monitors = GetMonitors();
            lockDesktop = CreateLockDesktop();
            ui = new UiThread(lockDesktop, monitors, createWindow);

            // Switch only once every window exists, so a failure or hang there never hides the real desktop.
            int signalled = WaitHandle.WaitAny([stop.WaitHandle, ui.Finished, ui.Ready]);
            if (signalled == 2)
            {
                if (!SwitchToLock(lockDesktop)) throw new InvalidOperationException("Could not switch to the lock desktop.");
                ui.Activate();
                signalled = Guard(lockDesktop, ui, stop);
            }
            if (signalled == 1)
            {
                CoverLog.Write("UI thread ended before the lock was stopped.");
                failed = true;
            }
        }
        catch (Exception ex)
        {
            CoverLog.Write($"Lock failed: {ex}");
            failed = true;
        }
        finally
        {
            if (!Release()) failed = true;
            if (ui is not null && !ui.Stop(TimeSpan.FromSeconds(1)))
            {
                CoverLog.Write("UI thread did not stop in time.");
                failed = true;
            }
            if (lockDesktop != IntPtr.Zero)
            {
                bool closed = CloseDesktop(lockDesktop);
                CoverLog.Write($"CloseDesktop({LockName}): {Result(closed)}");
            }
        }
        return failed ? 1 : 0;
    }

    /// <summary>
    /// Permanently ends the current lock and returns to the Default desktop. Safe from any thread.
    /// Returns false if the switch failed, or was left out because the sign-in desktop is showing.
    /// </summary>
    internal static bool Release()
    {
        s_released = true; // Guard re-checks this under the gate, so it cannot switch back afterwards.
        bool entered = Monitor.TryEnter(SwitchGate, 500); // Go ahead even if a switch is stuck.
        try
        {
            string? active = GetInputDesktopName();
            if (active == DefaultName) return true;
            if (active == SignInName)
            {
                CoverLog.Write("Sign-in desktop is showing; not switching away from it.");
                return false;
            }
            return SwitchToDefault(active);
        }
        finally
        {
            if (entered) Monitor.Exit(SwitchGate);
        }
    }

    /// <summary>Name of the desktop receiving input, or null if Windows will not say.</summary>
    internal static string? GetInputDesktopName()
    {
        IntPtr desktop = OpenInputDesktop(0, false, DESKTOP_READOBJECTS);
        if (desktop == IntPtr.Zero)
        {
            CoverLog.Write($"OpenInputDesktop: {Result(false)}");
            return null;
        }
        try
        {
            var name = new char[256];
            if (!GetUserObjectInformation(desktop, UOI_NAME, name, name.Length * sizeof(char), out _))
            {
                CoverLog.Write($"GetUserObjectInformation: {Result(false)}");
                return null;
            }
            return new string(name, 0, Array.IndexOf(name, '\0'));
        }
        finally
        {
            if (!CloseDesktop(desktop)) CoverLog.Write($"CloseDesktop(input): {Result(false)}");
        }
    }

    private static int Guard(IntPtr lockDesktop, UiThread ui, CancellationToken stop)
    {
        string? previous = LockName;
        while (true)
        {
            int signalled = WaitHandle.WaitAny([stop.WaitHandle, ui.Finished], PollInterval);
            if (signalled != WaitHandle.WaitTimeout) return signalled;

            string? active = GetInputDesktopName();
            if (active != previous) CoverLog.Write($"Active desktop: {previous ?? "unknown"} -> {active ?? "unknown"}");

            // Only Default is taken back. The sign-in desktop, and anything unknown, is left alone.
            if (active == DefaultName && SwitchToLock(lockDesktop)) active = LockName;
            if (active == LockName && previous != LockName) ui.Activate();
            previous = active;
        }
    }

    private static bool SwitchToLock(IntPtr lockDesktop)
    {
        lock (SwitchGate)
        {
            if (s_released) return false;
            bool switched = SwitchDesktop(lockDesktop);
            CoverLog.Write($"SwitchDesktop({LockName}): {Result(switched)}");
            return switched;
        }
    }

    private static bool SwitchToDefault(string? from)
    {
        IntPtr desktop = OpenDesktop(DefaultName, 0, false, DESKTOP_SWITCHDESKTOP);
        if (desktop == IntPtr.Zero)
        {
            CoverLog.Write($"OpenDesktop({DefaultName}): {Result(false)}");
            return false;
        }
        bool switched = SwitchDesktop(desktop);
        string result = Result(switched);
        CoverLog.Write($"SwitchDesktop({DefaultName}) from {from ?? "unknown"}: {result}");
        if (!CloseDesktop(desktop)) CoverLog.Write($"CloseDesktop({DefaultName}): {Result(false)}");
        return switched;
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

    /// <summary>Owns the STA thread and its windows. It never switches desktops.</summary>
    private sealed class UiThread
    {
        private readonly IntPtr _desktop;
        private readonly List<RECT> _monitors;
        private readonly Func<Window> _createWindow;
        private readonly List<Window> _windows = [];
        private readonly Thread _thread;
        private readonly object _gate = new();
        private Dispatcher? _dispatcher;
        private bool _stopping;

        public ManualResetEvent Ready { get; } = new(false);
        public ManualResetEvent Finished { get; } = new(false);

        public UiThread(IntPtr desktop, List<RECT> monitors, Func<Window> createWindow)
        {
            _desktop = desktop;
            _monitors = monitors;
            _createWindow = createWindow;
            _thread = new Thread(Main) { IsBackground = true, Name = "Lock UI" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }

        /// <summary>Gives the keyboard to the lock after the desktop changes.</summary>
        public void Activate()
        {
            Dispatcher? dispatcher;
            lock (_gate) dispatcher = _dispatcher;
            dispatcher?.BeginInvoke(() =>
            {
                foreach (Window window in _windows) window.InvalidateVisual();
                if (!_windows.Any(w => w.IsActive) && !_windows[0].Activate())
                    CoverLog.Write("Could not activate the lock window.");
            });
        }

        public bool Stop(TimeSpan timeout)
        {
            Dispatcher? dispatcher;
            lock (_gate)
            {
                _stopping = true;
                dispatcher = _dispatcher;
            }
            dispatcher?.BeginInvokeShutdown(DispatcherPriority.Send);
            return _thread.Join(timeout);
        }

        private void Main()
        {
            try
            {
                // Must come first: it fails once the thread owns a window, and a Dispatcher owns one.
                if (!SetThreadDesktop(_desktop)) throw LastError("SetThreadDesktop");
                CoverLog.Write($"SetThreadDesktop({LockName}): ok");

                // A static screen gains nothing from the GPU, and this avoids device loss on desktop switches.
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

                lock (_gate)
                {
                    if (_stopping) return;
                    _dispatcher = Dispatcher.CurrentDispatcher;
                }
                foreach (RECT monitor in _monitors) ShowOn(monitor);
                Ready.Set();
                Dispatcher.Run();
            }
            catch (Exception ex)
            {
                CoverLog.Write($"UI thread failed: {ex}");
            }
            finally
            {
                Finished.Set();
            }
        }

        private void ShowOn(RECT monitor)
        {
            Window window = _createWindow();
            _windows.Add(window);
            window.Closing += (_, e) => e.Cancel = true; // Alt+F4. Stopping shuts the dispatcher down instead.

            IntPtr handle = new WindowInteropHelper(window).EnsureHandle();
            // Moving to a monitor with another DPI makes WPF resize the window, so place it a second time.
            Place(handle, monitor);
            Place(handle, monitor);
            window.Show();
            Place(handle, monitor);

            if (!GetWindowRect(handle, out RECT actual)) throw LastError("GetWindowRect");
            CoverLog.Write($"Window shown: monitor {monitor}, window {actual}");
        }

        private static void Place(IntPtr handle, RECT r)
        {
            if (!SetWindowPos(handle, HWND_TOPMOST, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, SWP_NOACTIVATE))
                throw LastError("SetWindowPos");
        }
    }
}
