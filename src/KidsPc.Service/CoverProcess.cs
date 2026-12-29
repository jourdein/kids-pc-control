using System.Diagnostics;
using System.Security.Principal;
using KidsPc.Core;
using Microsoft.Win32.SafeHandles;
using static KidsPc.Service.NativeMethods;

namespace KidsPc.Service;

/// <summary>A lock screen's supervising process. The open handle keeps its process id from being used again.</summary>
internal sealed class CoverProcess(uint sessionId, uint processId, SafeProcessHandle process) : ICover
{
    public uint SessionId => sessionId;

    public uint? ExitCode
    {
        get
        {
            if (!GetExitCodeProcess(process, out uint code)) throw LastError("GetExitCodeProcess");
            return code == STILL_ACTIVE ? null : code;
        }
    }

    public bool RequestStop()
    {
        using EventWaitHandle? stop = OpenStopEvent();
        return stop?.Set() == true;
    }

    public void Dispose() => process.Dispose();

    /// <summary>The lock screens running now, whoever started them.</summary>
    public static IReadOnlyList<ICover> Running(LogFile log)
    {
        var running = new List<ICover>();
        foreach (Process found in Process.GetProcessesByName("KidsPc.Cover"))
        {
            using (found)
            {
                try
                {
                    SafeProcessHandle handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)found.Id);
                    if (handle.IsInvalid)
                    {
                        var error = LastError("OpenProcess");
                        handle.Dispose();
                        throw error;
                    }
                    var cover = new CoverProcess((uint)found.SessionId, (uint)found.Id, handle);
                    if (cover.IsSupervisor()) running.Add(cover);
                    else cover.Dispose();
                }
                catch (Exception e)
                {
                    log.WriteChanged($"Reading process {found.Id}", e.Message); // It may just have ended.
                }
            }
        }
        return running;
    }

    /// <summary>
    /// Only a supervisor has a stop event, not its worker, a warning or a trial. A program of the kids' could
    /// imitate all of that, but not run as SYSTEM.
    /// </summary>
    private bool IsSupervisor()
    {
        if (ExitCode is not null || !IsSystem()) return false;
        using EventWaitHandle? stop = OpenStopEvent();
        return stop is not null;
    }

    private bool IsSystem()
    {
        if (!OpenProcessToken(process, TOKEN_QUERY | TOKEN_DUPLICATE, out SafeAccessTokenHandle token)) throw LastError("OpenProcessToken");
        using (token)
        using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
            return identity.IsSystem;
    }

    private EventWaitHandle? OpenStopEvent()
    {
        if (!GetProcessTimes(process, out long creation, out _, out _, out _)) throw LastError("GetProcessTimes");
        string name = CoverMessages.StopEventName((int)processId, DateTime.FromFileTimeUtc(creation));
        return EventWaitHandle.TryOpenExisting(name, out EventWaitHandle? stop) ? stop : null;
    }
}
