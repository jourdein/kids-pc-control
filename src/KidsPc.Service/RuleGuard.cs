using System.Diagnostics;
using System.Runtime.InteropServices;
using KidsPc.Core;
using Microsoft.Win32.SafeHandles;
using static KidsPc.Service.NativeMethods;

namespace KidsPc.Service;

/// <summary>
/// A second process that removes the rules trial's firewall rule once the trial has ended, even if the trial was
/// killed and could not do it. This is the trial's hold on it; <see cref="Run"/> is what the process does.
/// </summary>
internal sealed class RuleGuard : IDisposable
{
    public const string Argument = "rules-cleanup";
    private static readonly TimeSpan ReadyLimit = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ReadyCheck = TimeSpan.FromMilliseconds(200);

    private readonly SafeProcessHandle _process;

    private RuleGuard(SafeProcessHandle process) => _process = process;

    public bool IsRunning => !HasEnded(_process, TimeSpan.Zero);

    /// <summary>Returns once the process is watching this one. Throws if that does not happen.</summary>
    public static RuleGuard Start(LogFile log)
    {
        // Nobody else can know the name, and only SYSTEM and administrators may open the event.
        string name = $"KidsPc.TrialGuard.{Guid.NewGuid():N}";
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        var guard = new RuleGuard(StartProcess($"trial {Argument} {Environment.ProcessId} {name}", log));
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

    /// <summary>The second process: waits for the trial to end, and removes its rule.</summary>
    /// <param name="readyName">The event to set once the trial's process is held open.</param>
    public static int Run(uint trialId, string readyName)
    {
        LogFile log = LockService.OpenLog();
        using SafeProcessHandle trial = OpenProcess(SYNCHRONIZE, false, trialId);
        var error = trial.IsInvalid ? LastError("OpenProcess") : null;

        // The event lives as long as the trial, so finding it proves that the handle is the trial's and not that
        // of a later process with the same id.
        bool found = false;
        if (error is null && EventWaitHandle.TryOpenExisting(readyName, out EventWaitHandle? ready))
        {
            using (ready) found = ready.Set();
        }
        log.Write(found ? "Guarding the rules trial's firewall rule." : $"The rules trial has gone already. {error?.Message}");

        bool gone = RulesTrial.CleanUpAfter(limit => !found || HasEnded(trial, limit));
        log.Write($"Guard of the rules trial: firewall rule gone: {gone}.");
        return gone ? 0 : 1;
    }

    /// <summary>Lets go of the process, which goes on.</summary>
    public void Dispose() => _process.Dispose();

    private static bool HasEnded(SafeProcessHandle process, TimeSpan limit) =>
        WaitForSingleObject(process, (uint)limit.TotalMilliseconds) switch
        {
            WAIT_OBJECT_0 => true,
            WAIT_TIMEOUT => false,
            _ => throw LastError("WaitForSingleObject"),
        };

    /// <summary>With no console, no inherited handles and, if allowed, no job, so that it does not end with this process.</summary>
    private static SafeProcessHandle StartProcess(string arguments, LogFile log)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("The path of this program is unknown.");
        if (TryStart(exe, arguments, DETACHED_PROCESS | CREATE_BREAKAWAY_FROM_JOB, out SafeProcessHandle? process)) return process;

        var error = LastError("CreateProcess");
        if (error.NativeErrorCode != ERROR_ACCESS_DENIED) throw error;
        log.Write("The guard of the rules trial may not leave this process's job, so it could be ended together with it.");
        return TryStart(exe, arguments, DETACHED_PROCESS, out process) ? process : throw LastError("CreateProcess");
    }

    private static bool TryStart(string exe, string arguments, uint flags, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SafeProcessHandle? process)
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
