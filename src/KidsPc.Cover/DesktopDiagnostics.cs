using System.Diagnostics;
using static KidsPc.Cover.NativeMethods;
using static KidsPc.Cover.Win32Error;

namespace KidsPc.Cover;

/// <summary>
/// Logs what else Windows says about desktop switches, to find out why Ctrl+Alt+Del has left no trace. Nothing
/// depends on it: it runs on threads of its own, which end with the process, and its failures are only logged.
/// </summary>
internal static class DesktopDiagnostics
{
    private const int MostLogged = 100;
    private static readonly WinEventProc s_onSwitch = OnSwitch; // Windows holds a pointer to it, so keep it alive.
    private static int s_switches;

    /// <summary>How many switches Windows has reported to this process.</summary>
    public static int Switches => Volatile.Read(ref s_switches);

    /// <summary>
    /// Logs each desktop switch as Windows reports it. A hook belongs to its thread's desktop, and it is not
    /// documented which desktop a switch is reported on, so both processes of a lock watch.
    /// </summary>
    public static void WatchSwitches() => Start("Desktop switches", () =>
    {
        IntPtr hook = SetWinEventHook(EVENT_SYSTEM_DESKTOPSWITCH, EVENT_SYSTEM_DESKTOPSWITCH, IntPtr.Zero, s_onSwitch, 0, 0, WINEVENT_OUTOFCONTEXT);
        CoverLog.Write($"Watching for desktop switches: {(hook != IntPtr.Zero ? "ok" : "failed")}");
        if (hook == IntPtr.Zero) return;

        // The callback runs inside GetMessage.
        int result;
        while ((result = GetMessage(out _, IntPtr.Zero, 0, 0)) > 0) { }
        CoverLog.Write($"No longer watching for desktop switches: {Result(result == 0)}");
    });

    /// <summary>LogonUI.exe draws the Ctrl+Alt+Del screen, so it shows that the screen was up even if no desktop does.</summary>
    public static void WatchLogonUI() => Start("LogonUI", () =>
    {
        using Process self = Process.GetCurrentProcess();
        int session = self.SessionId;
        while (true)
        {
            CoverLog.WriteChanged("LogonUI.exe in this session", IsRunning("LogonUI", session) ? "running" : "not running");
            Thread.Sleep(InputDesktop.PollInterval);
        }
    });

    private static void OnSwitch(IntPtr hook, uint eventId, IntPtr window, int objectId, int childId, uint thread, uint time)
    {
        try
        {
            int number = Interlocked.Increment(ref s_switches);
            if (number <= MostLogged)
                CoverLog.Write($"Windows reported desktop switch {number}; active desktop now {InputDesktop.GetName() ?? "unknown"}.");
        }
        catch (Exception)
        {
            // An exception must not reach Windows.
        }
    }

    private static bool IsRunning(string name, int session)
    {
        bool found = false;
        foreach (Process process in Process.GetProcessesByName(name))
        {
            using (process) found |= IsIn(process, session);
        }
        return found;
    }

    private static bool IsIn(Process process, int session)
    {
        try
        {
            return process.SessionId == session;
        }
        catch (InvalidOperationException)
        {
            return false; // It has just ended.
        }
    }

    private static void Start(string name, Action watch)
    {
        try
        {
            new Thread(() =>
            {
                try
                {
                    watch();
                }
                catch (Exception ex)
                {
                    CoverLog.Write($"{name}: diagnostics ended: {ex.Message}");
                }
            }) { IsBackground = true, Name = name }.Start();
        }
        catch (Exception ex)
        {
            CoverLog.Write($"{name}: diagnostics did not start: {ex.Message}");
        }
    }
}
