using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace KidsPc.Service;

/// <summary>What only installing and uninstalling need.</summary>
internal static partial class NativeMethods
{
    public const int ERROR_SERVICE_ALREADY_RUNNING = 1056;
    public const int ERROR_SERVICE_DOES_NOT_EXIST = 1060;
    public const int ERROR_SERVICE_CANNOT_ACCEPT_CTRL = 1061;
    public const int ERROR_SERVICE_NOT_ACTIVE = 1062;
    public const int ERROR_SERVICE_MARKED_FOR_DELETE = 1072;

    public const uint SC_MANAGER_CONNECT = 0x0001;
    public const uint SC_MANAGER_CREATE_SERVICE = 0x0002;
    public const uint SERVICE_ALL_ACCESS = 0xF01FF;
    public const uint SERVICE_WIN32_OWN_PROCESS = 0x00000010;
    public const uint SERVICE_AUTO_START = 2;
    public const uint SERVICE_ERROR_NORMAL = 1;
    public const uint SERVICE_CONTROL_STOP = 1;
    public const uint SERVICE_STOPPED = 1;
    public const uint SERVICE_RUNNING = 4;
    public const int SC_STATUS_PROCESS_INFO = 0;
    public const uint SERVICE_CONFIG_DESCRIPTION = 1;
    public const uint SERVICE_CONFIG_FAILURE_ACTIONS = 2;
    public const uint SERVICE_CONFIG_FAILURE_ACTIONS_FLAG = 4;
    public const uint SC_ACTION_RESTART = 1;
    public const uint INFINITE = 0xFFFFFFFF;

    public const uint MOVEFILE_DELAY_UNTIL_REBOOT = 4;

    public const int TokenUser = 1;
    public const int WTSUserName = 5;
    public const int WTSDomainName = 7;

    public const uint MAX_PREFERRED_LENGTH = 0xFFFFFFFF;
    public const int SidTypeUser = 1;
    public const int SidTypeGroup = 2;
    public const int SidTypeAlias = 4;
    public const int SidTypeWellKnownGroup = 5;
    public const uint UF_ACCOUNTDISABLE = 2;

    public sealed class SafeServiceHandle() : SafeHandleZeroOrMinusOneIsInvalid(ownsHandle: true)
    {
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SERVICE_STATUS_PROCESS
    {
        public uint dwServiceType, dwCurrentState, dwControlsAccepted, dwWin32ExitCode, dwServiceSpecificExitCode;
        public uint dwCheckPoint, dwWaitHint, dwProcessId, dwServiceFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SERVICE_STATUS
    {
        public uint dwServiceType, dwCurrentState, dwControlsAccepted, dwWin32ExitCode, dwServiceSpecificExitCode;
        public uint dwCheckPoint, dwWaitHint;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SC_ACTION
    {
        public uint Type, Delay;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SERVICE_FAILURE_ACTIONS
    {
        public uint dwResetPeriod;
        public IntPtr lpRebootMsg, lpCommand;
        public uint cActions;
        public IntPtr lpsaActions;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct LOCALGROUP_MEMBERS_INFO_2
    {
        public IntPtr sid;
        public int sidusage;
        public IntPtr domainandname;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct USER_INFO_23
    {
        public IntPtr name, full_name, comment;
        public uint flags;
        public IntPtr user_sid;
    }

    /// <summary>For kinds that are text. Free the result with <see cref="WTSFreeMemory"/>. A zero server is this PC.</summary>
    [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WTSQuerySessionInformation(IntPtr server, uint sessionId, int kind, out IntPtr text, out uint bytes);

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    public static extern SafeServiceHandle OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    public static extern SafeServiceHandle OpenService(SafeServiceHandle manager, string name, uint access);

    /// <summary>Without an account it runs as LocalSystem.</summary>
    [DllImport("advapi32.dll", EntryPoint = "CreateServiceW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    public static extern SafeServiceHandle CreateService(SafeServiceHandle manager, string name, string displayName, uint access,
        uint type, uint start, uint errorControl, string commandLine, string? group, IntPtr tag, string? dependencies,
        string? account, string? password);

    /// <summary>A null leaves that part as it is, and empty dependencies remove them.</summary>
    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ChangeServiceConfig(SafeServiceHandle service, uint type, uint start, uint errorControl,
        string commandLine, string? group, IntPtr tag, string? dependencies, string? account, string? password, string? displayName);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ChangeServiceConfig2(SafeServiceHandle service, uint level, ref SERVICE_FAILURE_ACTIONS actions);

    /// <summary>For the levels whose structure is one BOOL or one pointer.</summary>
    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ChangeServiceConfig2(SafeServiceHandle service, uint level, ref IntPtr value);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool QueryServiceStatusEx(SafeServiceHandle service, int level, out SERVICE_STATUS_PROCESS status, int size, out int needed);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ControlService(SafeServiceHandle service, uint control, out SERVICE_STATUS status);

    [DllImport("advapi32.dll", EntryPoint = "StartServiceW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool StartService(SafeServiceHandle service, uint argumentCount, IntPtr arguments);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteService(SafeServiceHandle service);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    /// <summary>For information of any size. Without a buffer it fails, but tells the size.</summary>
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetTokenInformation(SafeAccessTokenHandle token, int informationClass, IntPtr information,
        int length, out int returnLength);

    /// <summary>A null new name means delete.</summary>
    [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool MoveFileEx(string path, string? newPath, uint flags);

    /// <summary>Returns 0, or an error code. Free the buffer with <see cref="NetApiBufferFree"/>.</summary>
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern int NetLocalGroupGetMembers(string? server, string group, uint level, out IntPtr buffer, uint preferredLength,
        out uint read, out uint total, IntPtr resume);

    /// <summary>Returns 0, or an error code. Free the buffer with <see cref="NetApiBufferFree"/>.</summary>
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern int NetUserGetInfo(string? server, string user, uint level, out IntPtr buffer);

    [DllImport("netapi32.dll", ExactSpelling = true)]
    public static extern int NetApiBufferFree(IntPtr buffer);
}
