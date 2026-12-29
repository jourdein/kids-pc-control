using System.Runtime.InteropServices;
using KidsPc.Core;
using Microsoft.Win32.SafeHandles;
using static KidsPc.Service.NativeMethods;

namespace KidsPc.Service;

/// <summary>Starts KidsPc.Cover.exe in someone's session. The service itself has no screen to show anything on.</summary>
internal static class SessionLauncher
{
    /// <summary>The cover folder is next to this program's folder.</summary>
    public static readonly string CoverPath =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "cover", "KidsPc.Cover.exe"));

    /// <summary>Starts the lock screen as SYSTEM, so that nobody at the PC can end it.</summary>
    public static ICover StartCover(uint sessionId)
    {
        const uint access = TOKEN_ASSIGN_PRIMARY | TOKEN_DUPLICATE | TOKEN_QUERY | TOKEN_ADJUST_DEFAULT | TOKEN_ADJUST_SESSIONID;
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_DUPLICATE | TOKEN_QUERY, out SafeAccessTokenHandle own)) throw LastError("OpenProcessToken");
        using (own)
        {
            if (!DuplicateTokenEx(own, access, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out SafeAccessTokenHandle token)) throw LastError("DuplicateTokenEx");
            using (token)
            {
                if (!SetTokenInformation(token, TokenSessionId, ref sessionId, sizeof(uint))) throw LastError("SetTokenInformation");
                PROCESS_INFORMATION process = Start(token, "--lock", 0, IntPtr.Zero);
                return new CoverProcess(sessionId, process.dwProcessId, new SafeProcessHandle(process.hProcess, ownsHandle: true));
            }
        }
    }

    /// <summary>Shows a message as the person signed in there. It closes by itself.</summary>
    public static void ShowWarning(uint sessionId, Warning warning)
    {
        using SafeAccessTokenHandle token = Sessions.UserToken(sessionId)
            ?? throw new InvalidOperationException($"Nobody is signed in to session {sessionId}.");
        if (!CreateEnvironmentBlock(out IntPtr environment, token, false)) throw LastError("CreateEnvironmentBlock");
        try
        {
            // The texts are LockTexts' own and hold no quotes.
            string arguments = $"--warn \"{warning.Text}\"" + (warning.BackAt is null ? "" : $" \"{warning.BackAt}\"");
            PROCESS_INFORMATION process = Start(token, arguments, CREATE_UNICODE_ENVIRONMENT, environment);
            CloseHandle(process.hProcess);
        }
        finally
        {
            DestroyEnvironmentBlock(environment);
        }
    }

    /// <summary>Starts the program on the normal desktop of the token's session. The caller closes hProcess.</summary>
    private static PROCESS_INFORMATION Start(SafeAccessTokenHandle token, string arguments, uint flags, IntPtr environment)
    {
        var startup = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = @"winsta0\default" };
        char[] commandLine = $"\"{CoverPath}\" {arguments}\0".ToCharArray();
        // Handles cannot be inherited by another session.
        if (!CreateProcessAsUser(token, CoverPath, commandLine, IntPtr.Zero, IntPtr.Zero, false, flags, environment, null,
            ref startup, out PROCESS_INFORMATION process))
            throw LastError("CreateProcessAsUser");
        CloseHandle(process.hThread);
        return process;
    }
}
