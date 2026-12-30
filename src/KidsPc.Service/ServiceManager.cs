using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using KidsPc.Core;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using static KidsPc.Service.NativeMethods;

namespace KidsPc.Service;

/// <summary>Registers, starts and stops the KidsPc service.</summary>
internal static class ServiceManager
{
    public const string Name = "KidsPc";
    private const string DisplayName = "KidsPc parental control";
    private const string Description = "Locks this PC, blocks apps and switches the internet as a parent has set.";
    private const string SafeBoot = @"SYSTEM\CurrentControlSet\Control\SafeBoot";
    private static readonly string[] s_safeModes = ["Minimal", "Network"];

    private static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(2);

    // Longer than Windows waits before it starts a service that has crashed.
    private static readonly TimeSpan SettleTime = RestartDelay + TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan StopLimit = LockService.StopLimit + TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(250);

    public static ServiceState State()
    {
        using SafeServiceHandle? service = Open();
        if (service is null) return ServiceState.Missing;
        return Status(service).dwCurrentState == SERVICE_STOPPED ? ServiceState.Stopped : ServiceState.Running;
    }

    /// <summary>What Windows has saved about it tells whether it is to start by itself, and whether it is being removed.</summary>
    public static GuardedState GuardedState()
    {
        using RegistryKey? saved = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{Name}");
        if (saved?.GetValue("Start") is not (int)SERVICE_AUTO_START || saved.GetValue("DeleteFlag") is not null) return Core.GuardedState.Gone;
        using SafeServiceHandle? service = Open();
        if (service is null) return Core.GuardedState.Gone;
        return Status(service).dwCurrentState switch
        {
            SERVICE_STOPPED => Core.GuardedState.Stopped,
            SERVICE_RUNNING => Core.GuardedState.Running,
            _ => Core.GuardedState.Changing,
        };
    }

    /// <summary>
    /// It depends on no other service, as Safe Mode has few. Windows starts it again whenever it ends without
    /// having been asked to, whatever its exit code.
    /// </summary>
    public static void Register(string program)
    {
        using SafeServiceHandle manager = OpenManager(SC_MANAGER_CONNECT | SC_MANAGER_CREATE_SERVICE);
        using SafeServiceHandle? found = Open();
        string commandLine = $"\"{program}\"";
        if (found is not null && !ChangeServiceConfig(found, SERVICE_WIN32_OWN_PROCESS, SERVICE_AUTO_START, SERVICE_ERROR_NORMAL, commandLine,
            null, IntPtr.Zero, dependencies: "", "LocalSystem", "", DisplayName))
            throw Readable(LastError("ChangeServiceConfig"));
        using SafeServiceHandle? created = found is not null ? null : CreateService(manager, Name, DisplayName, SERVICE_ALL_ACCESS,
            SERVICE_WIN32_OWN_PROCESS, SERVICE_AUTO_START, SERVICE_ERROR_NORMAL, commandLine, null, IntPtr.Zero, null, null, null);
        if (created is { IsInvalid: true }) throw Readable(LastError("CreateService"));
        SafeServiceHandle service = found ?? created!;

        SetRecovery(service);
        IntPtr description = Marshal.StringToHGlobalUni(Description);
        try
        {
            if (!ChangeServiceConfig2(service, SERVICE_CONFIG_DESCRIPTION, ref description)) throw LastError("ChangeServiceConfig2");
        }
        finally
        {
            Marshal.FreeHGlobal(description);
        }
    }

    private static void SetRecovery(SafeServiceHandle service)
    {
        IntPtr restart = Marshal.AllocHGlobal(Marshal.SizeOf<SC_ACTION>());
        try
        {
            Marshal.StructureToPtr(new SC_ACTION { Type = SC_ACTION_RESTART, Delay = (uint)RestartDelay.TotalMilliseconds }, restart, false);
            // Windows repeats the last action for every further failure.
            var actions = new SERVICE_FAILURE_ACTIONS { dwResetPeriod = INFINITE, cActions = 1, lpsaActions = restart };
            if (!ChangeServiceConfig2(service, SERVICE_CONFIG_FAILURE_ACTIONS, ref actions)) throw LastError("ChangeServiceConfig2");
        }
        finally
        {
            Marshal.FreeHGlobal(restart);
        }

        IntPtr alsoWithoutCrash = 1; // Stopping with an exit code other than 0 counts too.
        if (!ChangeServiceConfig2(service, SERVICE_CONFIG_FAILURE_ACTIONS_FLAG, ref alsoWithoutCrash)) throw LastError("ChangeServiceConfig2");
    }

    /// <summary>Returns once it runs, and has kept running for a few seconds.</summary>
    public static void Start()
    {
        using SafeServiceHandle service = Open() ?? throw new InvalidOperationException("The service is not registered.");
        WaitFor(() => TryStart(service), StartLimit, "Windows could not start the service.");
        uint id = 0;
        WaitFor(() =>
        {
            var status = Status(service);
            id = status.dwProcessId;
            return status.dwCurrentState == SERVICE_RUNNING;
        }, StartLimit, "The service did not start in time.");

        Thread.Sleep(SettleTime + TimeSpan.FromSeconds(2));
        var now = Status(service);
        if (now.dwCurrentState != SERVICE_RUNNING || now.dwProcessId != id)
            throw new InvalidOperationException($"The service started, but ended again. The reason may be in {LockService.OpenLog().FilePath}");
    }

    /// <summary>Only asks. False if it is still stopping. Throws if it cannot start.</summary>
    public static bool TryStart()
    {
        using SafeServiceHandle? service = Open();
        return service is not null && TryStart(service);
    }

    private static bool TryStart(SafeServiceHandle service)
    {
        if (StartService(service, 0, IntPtr.Zero)) return true;
        var error = LastError("StartService");
        // That error also comes while it is stopping.
        if (error.NativeErrorCode == ERROR_SERVICE_ALREADY_RUNNING) return Status(service).dwCurrentState == SERVICE_RUNNING;
        throw Readable(error);
    }

    /// <summary>
    /// Returns once the service has stopped, stays stopped, and its process has ended. A version that keeps
    /// crashing only seems to have stopped, until Windows starts it again.
    /// </summary>
    public static void Stop()
    {
        using SafeServiceHandle? service = Open();
        if (service is null) return;
        long start = Stopwatch.GetTimestamp();
        long? stoppedSince = null;
        while (stoppedSince is null || Stopwatch.GetElapsedTime(stoppedSince.Value) < SettleTime)
        {
            if (Stopwatch.GetElapsedTime(start) > StopLimit) throw new TimeoutException("Parental control does not stop. Restart the PC and try again.");
            var status = Status(service);
            if (status.dwCurrentState == SERVICE_STOPPED)
            {
                stoppedSince ??= Stopwatch.GetTimestamp();
            }
            else
            {
                stoppedSince = null;
                RequestStop(service);
                WaitForExit(status.dwProcessId, StopLimit - Stopwatch.GetElapsedTime(start));
            }
            Thread.Sleep(CheckInterval);
        }
    }

    private static void RequestStop(SafeServiceHandle service)
    {
        if (ControlService(service, SERVICE_CONTROL_STOP, out _)) return;
        var error = LastError("ControlService");
        // It is just starting, already stopping, or has just stopped.
        if (error.NativeErrorCode is not (ERROR_SERVICE_CANNOT_ACCEPT_CTRL or ERROR_SERVICE_NOT_ACTIVE)) throw error;
    }

    public static void Remove()
    {
        using SafeServiceHandle? service = Open();
        if (service is null || DeleteService(service)) return;
        var error = LastError("DeleteService");
        if (error.NativeErrorCode != ERROR_SERVICE_MARKED_FOR_DELETE) throw error;
    }

    /// <summary>Ends its process. Remove it first, or Windows starts it again.</summary>
    public static void End()
    {
        using SafeServiceHandle? service = Open();
        if (service is null || Status(service).dwProcessId is not (> 0 and var id)) return;
        using Process process = Process.GetProcessById((int)id);
        process.Kill();
        process.WaitForExit(StartLimit);
    }

    /// <summary>Windows runs only the services that are listed there in Safe Mode.</summary>
    public static void AddToSafeMode()
    {
        foreach (string mode in s_safeModes)
        {
            using RegistryKey key = Registry.LocalMachine.CreateSubKey($@"{SafeBoot}\{mode}\{Name}");
            key.SetValue(null, "Service");
        }
    }

    public static void RemoveFromSafeMode()
    {
        foreach (string mode in s_safeModes)
            Registry.LocalMachine.DeleteSubKeyTree($@"{SafeBoot}\{mode}\{Name}", throwOnMissingSubKey: false);
    }

    /// <summary>Null if there is no such service.</summary>
    private static SafeServiceHandle? Open()
    {
        using SafeServiceHandle manager = OpenManager(SC_MANAGER_CONNECT);
        SafeServiceHandle service = OpenService(manager, Name, SERVICE_ALL_ACCESS);
        if (!service.IsInvalid) return service;
        var error = LastError("OpenService");
        service.Dispose();
        return error.NativeErrorCode == ERROR_SERVICE_DOES_NOT_EXIST ? null : throw error;
    }

    private static SafeServiceHandle OpenManager(uint access)
    {
        SafeServiceHandle manager = OpenSCManager(null, null, access);
        if (!manager.IsInvalid) return manager;
        var error = LastError("OpenSCManager");
        manager.Dispose();
        throw error;
    }

    private static SERVICE_STATUS_PROCESS Status(SafeServiceHandle service) =>
        QueryServiceStatusEx(service, SC_STATUS_PROCESS_INFO, out SERVICE_STATUS_PROCESS status, Marshal.SizeOf<SERVICE_STATUS_PROCESS>(), out _)
            ? status : throw LastError("QueryServiceStatusEx");

    /// <summary>Windows calls a service stopped a little before its process has ended and let go of its files.</summary>
    private static void WaitForExit(uint processId, TimeSpan limit)
    {
        if (processId == 0 || limit <= TimeSpan.Zero) return;
        using SafeProcessHandle process = OpenProcess(SYNCHRONIZE, false, processId);
        if (!process.IsInvalid) _ = WaitForSingleObject(process, (uint)limit.TotalMilliseconds);
    }

    private static void WaitFor(Func<bool> condition, TimeSpan limit, string failure)
    {
        long start = Stopwatch.GetTimestamp();
        while (!condition())
        {
            if (Stopwatch.GetElapsedTime(start) > limit) throw new TimeoutException(failure);
            Thread.Sleep(CheckInterval);
        }
    }

    private static Exception Readable(Win32Exception error) => error.NativeErrorCode == ERROR_SERVICE_MARKED_FOR_DELETE
        ? new InvalidOperationException("Windows has not finished removing the earlier version. Restart the PC and try again.", error)
        : error;
}
