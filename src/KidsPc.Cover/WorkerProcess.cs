using System.Globalization;
using System.Runtime.InteropServices;
using KidsPc.Core;
using Microsoft.Win32.SafeHandles;
using static KidsPc.Cover.NativeMethods;
using static KidsPc.Cover.Win32Error;

namespace KidsPc.Cover;

/// <summary>
/// The second process, which shows the windows: starting and ending it, and the handles it inherits.
/// </summary>
internal static class WorkerProcess
{
    public const string ReadyVariable = "KIDSPC_READY_HANDLE";
    public const string SupervisorVariable = "KIDSPC_SUPERVISOR_HANDLE";
    private static readonly TimeSpan KillLimit = TimeSpan.FromSeconds(5);

    /// <summary>Lets a worker started later use this event. The variable only holds the handle's number.</summary>
    public static void LetWorkerInherit(EventWaitHandle handle, string variable)
    {
        if (!SetHandleInformation(handle.SafeWaitHandle, HANDLE_FLAG_INHERIT, HANDLE_FLAG_INHERIT)) throw LastError("SetHandleInformation");
        Environment.SetEnvironmentVariable(variable, handle.SafeWaitHandle.DangerousGetHandle().ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Worker only: the event passed with <see cref="LetWorkerInherit"/>.</summary>
    /// <exception cref="InvalidOperationException">This process was not started by <see cref="Start"/>.</exception>
    public static EventWaitHandle InheritedEvent(string variable)
    {
        SafeWaitHandle handle = InheritedHandle(variable);
        var inherited = new EventWaitHandle(false, EventResetMode.ManualReset);
        inherited.SafeWaitHandle.Dispose();
        inherited.SafeWaitHandle = handle;
        return inherited;
    }

    /// <summary>Worker only: signalled once the supervising process has died.</summary>
    /// <exception cref="InvalidOperationException">This process was not started by <see cref="Start"/>.</exception>
    public static ProcessWaitHandle Supervisor() => new(InheritedHandle(SupervisorVariable));

    public static ProcessWaitHandle Start(string arguments, ManualResetEvent ready)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("The path of this exe is unknown.");
        LetWorkerInherit(ready, ReadyVariable);

        // The inherited handle lets the worker notice if this process dies, with no risk of a reused process id.
        IntPtr self = OpenProcess(SYNCHRONIZE, true, (uint)Environment.ProcessId);
        if (self == IntPtr.Zero) throw LastError("OpenProcess");
        using var selfHandle = new SafeWaitHandle(self, ownsHandle: true);
        Environment.SetEnvironmentVariable(SupervisorVariable, self.ToString(CultureInfo.InvariantCulture));

        // Every thread in the worker starts on the lock desktop, so none has to be moved there later.
        var startup = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = $@"winsta0\{DesktopRules.LockName}" };
        char[] commandLine = $"\"{exe}\" {arguments}\0".ToCharArray();
        if (!CreateProcess(exe, commandLine, IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, ref startup, out PROCESS_INFORMATION process))
            throw LastError("CreateProcess");

        var worker = new ProcessWaitHandle(new SafeWaitHandle(process.hProcess, ownsHandle: true));
        if (!CloseHandle(process.hThread)) CoverLog.Write($"CloseHandle(thread): {Result(false)}");
        CoverLog.Write($"Worker process {process.dwProcessId} created.");
        return worker;
    }

    /// <summary>Returns its exit code, or null if it had to be terminated.</summary>
    /// <param name="limit">How long it may take to end by itself.</param>
    public static uint? End(ProcessWaitHandle worker, TimeSpan limit)
    {
        if (!worker.WaitOne(limit))
        {
            bool killed = TerminateProcess(worker.SafeWaitHandle, 3);
            CoverLog.Write($"Worker still running; TerminateProcess: {Result(killed)}");
            worker.WaitOne(KillLimit);
            return null;
        }
        if (!GetExitCodeProcess(worker.SafeWaitHandle, out uint exitCode))
        {
            CoverLog.Write($"GetExitCodeProcess: {Result(false)}");
            return null;
        }
        CoverLog.Write($"Worker exit code: 0x{exitCode:X}");
        return exitCode;
    }

    private static SafeWaitHandle InheritedHandle(string variable)
    {
        if (!nint.TryParse(Environment.GetEnvironmentVariable(variable), NumberStyles.None, CultureInfo.InvariantCulture, out nint handle))
            throw new InvalidOperationException($"{variable} is missing.");
        return new SafeWaitHandle(handle, ownsHandle: true);
    }
}

/// <summary>Owns a process handle and is signalled when the process exits.</summary>
internal sealed class ProcessWaitHandle : WaitHandle
{
    public ProcessWaitHandle(SafeWaitHandle process) => SafeWaitHandle = process;
}
