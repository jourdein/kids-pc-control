using System.Runtime.InteropServices;
using System.Security.Principal;
using KidsPc.Core;
using Microsoft.Win32.SafeHandles;
using static KidsPc.Service.NativeMethods;

namespace KidsPc.Service;

/// <summary>The real programs behind <see cref="AppCloser"/>, which decides what to close.</summary>
internal sealed class AppBlocker(LogFile log) : IPrograms
{
    private readonly RepeatLog _failures = new(TimeProvider.System, log);

    IEnumerable<IRunningProgram> IPrograms.Running() => Running();

    IReadOnlyList<UserSession> IPrograms.Sessions() => Sessions.List(log);

    /// <summary>Leaves out session 0 and what has just ended.</summary>
    public IEnumerable<RunningProgram> Running()
    {
        foreach (uint id in ProcessIds())
        {
            // Cheaper than opening every service. The session is read again once the process is held open.
            if (ProcessIdToSessionId(id, out uint session) && session != 0 && Open(id) is { } program)
                yield return program;
        }
    }

    private static uint[] ProcessIds()
    {
        for (var ids = new uint[2048]; ; ids = new uint[ids.Length * 2])
        {
            uint size = (uint)ids.Length * sizeof(uint);
            if (!EnumProcesses(ids, size, out uint needed)) throw LastError("EnumProcesses");
            if (needed < size) return ids[..(int)(needed / sizeof(uint))];
        }
    }

    private RunningProgram? Open(uint id)
    {
        SafeProcessHandle process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_TERMINATE, false, id);
        var error = process.IsInvalid ? LastError("OpenProcess") : null;
        if (error?.NativeErrorCode == ERROR_ACCESS_DENIED)
        {
            // Windows protects some of its own even from SYSTEM. If one is to be closed, End fails and says so.
            process.Dispose();
            process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, id);
            error = process.IsInvalid ? LastError("OpenProcess") : null;
        }

        if (error is null && !HasEnded(process)) return new(id, process);
        process.Dispose();
        if (error is not null && error.NativeErrorCode != ERROR_INVALID_PARAMETER) // That one means it has ended.
            _failures.Write($"A running program could not be opened: {error.Message}");
        return null;
    }

    private static bool HasEnded(SafeProcessHandle process) =>
        GetExitCodeProcess(process, out uint code) && code != STILL_ACTIVE;

    private static string ReadUserSid(SafeAccessTokenHandle token)
    {
        _ = GetTokenInformation(token, TokenUser, IntPtr.Zero, 0, out int size);
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!GetTokenInformation(token, TokenUser, buffer, size, out _)) throw LastError("GetTokenInformation");
            return new SecurityIdentifier(Marshal.ReadIntPtr(buffer)).Value; // TOKEN_USER begins with a pointer to it.
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>The open handle keeps the process id from being used again, so all of this is about one program.</summary>
    internal sealed class RunningProgram(uint id, SafeProcessHandle process) : IRunningProgram
    {
        private const int UsualPath = 1024;
        private const int LongestPath = 32768;

        public uint Id => id;

        public uint SessionId => ProcessIdToSessionId(id, out uint session) ? session : throw LastError("ProcessIdToSessionId");

        public string Path => ReadPath(UsualPath) ?? ReadPath(LongestPath) ?? throw LastError("QueryFullProcessImageName");

        /// <summary>Asks for no more than to look, as an administrator may not get more of a SYSTEM program's token.</summary>
        public string UserSid
        {
            get
            {
                if (!OpenProcessToken(process, TOKEN_QUERY, out SafeAccessTokenHandle token)) throw LastError("OpenProcessToken");
                using (token) return ReadUserSid(token);
            }
        }

        public void End()
        {
            if (TerminateProcess(process, 1)) return;
            var error = LastError("TerminateProcess");
            if (!HasEnded(process)) throw error;
        }

        public void Dispose() => process.Dispose();

        /// <summary>Null if the path is longer than that.</summary>
        private string? ReadPath(int longest)
        {
            var path = new char[longest];
            uint size = (uint)longest;
            if (QueryFullProcessImageName(process, 0, path, ref size)) return new(path, 0, (int)size);
            var error = LastError("QueryFullProcessImageName");
            return error.NativeErrorCode == ERROR_INSUFFICIENT_BUFFER ? null : throw error;
        }
    }
}
