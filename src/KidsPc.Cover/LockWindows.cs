using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using KidsPc.Core;
using static KidsPc.Cover.NativeMethods;
using static KidsPc.Cover.Win32Error;

namespace KidsPc.Cover;

/// <summary>Keeps one window on every monitor, and the keyboard on one of them. Use it from one STA thread.</summary>
internal sealed class LockWindows(Func<Window> createWindow)
{
    private readonly List<Window> _windows = [];

    // Its monitor is gone, so it may close.
    private Window? _surplus;

    /// <summary>Shows the windows, tells the supervisor they are ready, and returns once stopped.</summary>
    public void Run(CancellationToken stop)
    {
        using EventWaitHandle ready = WorkerProcess.InheritedEvent(WorkerProcess.ReadyVariable);

        // A static screen gains nothing from the GPU, and this avoids device loss on desktop switches.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        FitToMonitors();

        // The supervisor switches desktops, so watch for the lock appearing and then take the keyboard.
        string? previous = null;
        var timer = new DispatcherTimer { Interval = InputDesktop.PollInterval };
        timer.Tick += (_, _) =>
        {
            FollowMonitors();
            string? active = InputDesktop.GetName();
            if (DesktopRules.ShouldTakeKeyboard(active, previous, ForegroundWindow() is not null)) Activate();
            previous = active;
        };
        timer.Start();

        using CancellationTokenRegistration onStop = stop.Register(() => dispatcher.BeginInvokeShutdown(DispatcherPriority.Send));
        if (!ready.Set()) throw LastError("SetEvent");
        Dispatcher.Run();
    }

    /// <summary>Monitors can be missing for a moment, for example after switching user, so a failure is not the end.</summary>
    private void FollowMonitors()
    {
        try
        {
            FitToMonitors();
            CoverLog.WriteChanged("Monitors", $"{_windows.Count} covered");
        }
        catch (Exception ex)
        {
            CoverLog.WriteChanged("Monitors", ex.Message);
        }
    }

    private void FitToMonitors()
    {
        List<RECT> monitors = GetMonitors();
        for (int i = 0; i < monitors.Count; i++)
        {
            if (i == _windows.Count)
            {
                _windows.Add(ShowOn(monitors[i]));
                continue;
            }

            IntPtr handle = new WindowInteropHelper(_windows[i]).Handle;
            if (!GetWindowRect(handle, out RECT actual)) throw LastError("GetWindowRect");
            if (actual == monitors[i]) continue;
            Place(handle, monitors[i]);
            Place(handle, monitors[i]); // See ShowOn.
            CoverLog.WriteChanged($"Window {i} moved", $"{actual} to {monitors[i]}");
        }

        while (_windows.Count > monitors.Count)
        {
            Window last = _windows[^1];
            _windows.RemoveAt(_windows.Count - 1);
            CloseSurplus(last);
        }
    }

    private void CloseSurplus(Window window)
    {
        _surplus = window;
        window.Close();
    }

    private Window ShowOn(RECT monitor)
    {
        Window window = createWindow();
        try
        {
            ShowOn(monitor, window);
            return window;
        }
        catch
        {
            CloseSurplus(window); // Tried again with a new one.
            throw;
        }
    }

    private void ShowOn(RECT monitor, Window window)
    {
        // Alt+F4. Stopping shuts the dispatcher down instead.
        window.Closing += (_, e) => e.Cancel = window != _surplus;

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

    private void Activate()
    {
        foreach (Window window in _windows) window.InvalidateVisual();

        // Not Window.IsActive: Show() can set it while the desktop is still hidden.
        Window? target = ForegroundWindow();
        if (target is null)
        {
            target = _windows[0];
            target.Activate();
        }
        // The window names its PIN box as its focused element. Asking again is harmless if it already has the keyboard.
        IInputElement focused = Keyboard.Focus(FocusManager.GetFocusedElement(target) ?? target);
        CoverLog.WriteChanged("Lock window focus",
            $"foreground {(ForegroundWindow() is null ? "no" : "yes")}, keyboard on {focused?.GetType().Name ?? "nothing"}");
    }

    private Window? ForegroundWindow()
    {
        IntPtr foreground = GetForegroundWindow();
        return _windows.Find(w => new WindowInteropHelper(w).Handle == foreground);
    }
}
