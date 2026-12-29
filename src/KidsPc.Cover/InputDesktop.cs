using System.Globalization;
using System.Runtime.InteropServices;
using KidsPc.Core;
using static KidsPc.Core.DesktopRules;
using static KidsPc.Cover.NativeMethods;
using static KidsPc.Cover.Win32Error;

namespace KidsPc.Cover;

/// <summary>Finds which desktop receives input, and goes back to the Default one. Safe from any thread.</summary>
internal static class InputDesktop
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Returns to the Default desktop. Safe from any thread. Does nothing if Default is already showing, or
    /// if the sign-in desktop is, because that must not be dismissed on the person's behalf.
    /// </summary>
    public static void Release()
    {
        string? active = GetName();
        switch (DesktopRules.NextRelease(active))
        {
            case ReleaseStep.Done:
                return;
            case ReleaseStep.Wait:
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
    public static string? GetName()
    {
        IntPtr desktop = OpenInputDesktop(0, false, DESKTOP_READOBJECTS);
        string result = Result(desktop != IntPtr.Zero);
        CoverLog.WriteChanged("OpenInputDesktop", result);
        if (desktop == IntPtr.Zero) return null;
        string? name = GetName(desktop);
        if (!CloseDesktop(desktop)) CoverLog.WriteChanged("CloseDesktop(input)", Result(false));
        return name;
    }

    /// <summary>
    /// False if this session is switched away or disconnected, or if Windows will not say. The desktop found
    /// then is only the one that will show when it comes back.
    /// </summary>
    public static bool SessionIsActive()
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, WTS_CURRENT_SESSION, WTSConnectState, out IntPtr buffer, out _))
        {
            CoverLog.WriteChanged("WTSQuerySessionInformation", Result(false));
            return false;
        }
        int state = Marshal.ReadInt32(buffer);
        WTSFreeMemory(buffer);
        CoverLog.WriteChanged("Session state", state.ToString(CultureInfo.InvariantCulture));
        return state == WTSActive;
    }

    public static string? GetName(IntPtr desktop)
    {
        var name = new char[256];
        if (!GetUserObjectInformation(desktop, UOI_NAME, name, name.Length * sizeof(char), out _))
        {
            CoverLog.WriteChanged("GetUserObjectInformation", Result(false));
            return null;
        }
        return new string(name, 0, Array.IndexOf(name, '\0'));
    }

    /// <summary>
    /// Keeps returning to Default until it is confirmed active. There is no time limit on purpose: someone may
    /// lock Windows and walk away, and must not come back to an empty lock desktop with nothing left to end it.
    /// </summary>
    /// <param name="keepWaiting">Given the active desktop, whether to go on.</param>
    public static void WaitForDefault(Func<string?, bool> keepWaiting)
    {
        while (GetName() is var active && DesktopRules.NextRelease(active) != ReleaseStep.Done && keepWaiting(active))
        {
            CoverLog.WriteChanged("Waiting for Default; active desktop", active ?? "unknown");
            Release();
            Thread.Sleep(PollInterval);
        }
    }
}
