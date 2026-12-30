using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using KidsPc.Core;
using Microsoft.Win32.SafeHandles;
using static KidsPc.Service.NativeMethods;

namespace KidsPc.Service;

/// <summary>
/// A second process of this program that waits for this one to end, even if it is killed, and then cleans up.
/// This is the first process's hold on it; the second one calls <see cref="Watch"/>.
/// </summary>
internal sealed class GuardProcess : IDisposable
{
    private static readonly TimeSpan ReadyLimit = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ReadyCheck = TimeSpan.FromMilliseconds(200);

    private readonly SafeProcessHandle _process;

    private GuardProcess(SafeProcessHandle process) => _process = process;

    public bool IsRunning => !HasEnded(_process, TimeSpan.Zero);

    /// <summary>Returns once the process is watching this one. Throws if that does not happen.</summary>
    /// <param name="command">What to run it with. This process's id and the name of an event are added.</param>
    public static GuardProcess Start(string command, LogFile log)
    {
        // Nobody else can know the name, and only SYSTEM and administrators may open the event.
        string name = $"KidsPc.Guard.{Guid.NewGuid():N}";
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        var guard = new GuardProcess(StartProcess($"{command} {Environment.ProcessId} {name}", log));
        try
        {
            long start = Stopwatch.GetTimestamp();
            while (!ready.WaitOne(ReadyCheck))
            {
                if (!guard.IsRunning) throw new InvalidOperationException("It ended by itself.");
                if (Stopwatch.GetElapsedTime(start) >= ReadyLimit) throw new TimeoutException("It took too long to start.");
            }
            return guard;
        }
        catch
        {
            guard.Dispose();
            throw;
        }
    }

    /// <summary>
    /// For the second process: opens the first one and tells it so. Returns null if that one has gone already.
    /// </summary>
    /// <param name="readyName">The event to set once the first process is held open.</param>
    public static SafeProcessHandle? Watch(uint firstId, string readyName, LogFile log)
    {
        SafeProcessHandle first = OpenProcess(SYNCHRONIZE, false, firstId);
        var error = first.IsInvalid ? LastError("OpenProcess") : null;

        // The event lives as long as the first process, so finding it proves that the handle is that one's and
        // not that of a later process with the same id.
        if (error is null && EventWaitHandle.TryOpenExisting(readyName, out EventWaitHandle? ready))
        {
            using (ready)
            {
                if (ready.Set()) return first;
            }
        }
        first.Dispose();
        log.Write($"The process to guard has gone already. {error?.Message}");
        return null;
    }

    public static bool HasEnded(SafeProcessHandle process, TimeSpan limit) =>
        WaitForSingleObject(process, (uint)limit.TotalMilliseconds) switch
        {
            WAIT_OBJECT_0 => true,
            WAIT_TIMEOUT => false,
            _ => throw LastError("WaitForSingleObject"),
        };

    /// <summary>For when there is nothing left to guard.</summary>
    public void End()
    {
        if (!TerminateProcess(_process, 0) && IsRunning) throw LastError("TerminateProcess");
    }

    /// <summary>Lets go of the process, which goes on.</summary>
    public void Dispose() => _process.Dispose();

    /// <summary>With no console, no inherited handles and, if allowed, no job, so that it does not end with this process.</summary>
    private static SafeProcessHandle StartProcess(string arguments, LogFile log)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("The path of this program is unknown.");
        if (TryStart(exe, arguments, DETACHED_PROCESS | CREATE_BREAKAWAY_FROM_JOB, out SafeProcessHandle? process)) return process;

        var error = LastError("CreateProcess");
        if (error.NativeErrorCode != ERROR_ACCESS_DENIED) throw error;
        log.Write("The guard may not leave this process's job, so it could be ended together with it.");
        return TryStart(exe, arguments, DETACHED_PROCESS, out process) ? process : throw LastError("CreateProcess");
    }

    private static bool TryStart(string exe, string arguments, uint flags, [NotNullWhen(true)] out SafeProcessHandle? process)
    {
        process = null;
        var startup = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
        char[] commandLine = $"\"{exe}\" {arguments}\0".ToCharArray();
        if (!CreateProcess(exe, commandLine, IntPtr.Zero, IntPtr.Zero, false, flags, IntPtr.Zero, Environment.SystemDirectory,
            ref startup, out PROCESS_INFORMATION started))
            return false;
        CloseHandle(started.hThread);
        process = new(started.hProcess, ownsHandle: true);
        return true;
    }
}
