using System.Runtime.InteropServices;
using System.Security.Claims;
using System.Security.Principal;
using KidsPc.Core;
using Microsoft.Win32.SafeHandles;
using static KidsPc.Service.NativeMethods;

namespace KidsPc.Service;

/// <summary>The people signed in to Windows, each in a session of their own.</summary>
internal static class Sessions
{
    private static readonly string Administrators =
        new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value;

    /// <summary>A session that cannot be read is logged and left out, so that it does not hide the others.</summary>
    public static IReadOnlyList<UserSession> List(LogFile log)
    {
        if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out IntPtr buffer, out uint count)) throw LastError("WTSEnumerateSessions");
        try
        {
            var signedIn = new List<UserSession>();
            for (int i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<WTS_SESSION_INFO>(buffer + i * Marshal.SizeOf<WTS_SESSION_INFO>());
                if (info.SessionId == 0) continue; // Services.
                try
                {
                    if (Read(info) is { } session) signedIn.Add(session);
                }
                catch (Exception e)
                {
                    log.WriteChanged($"Reading session {info.SessionId}", e.Message);
                }
            }
            return signedIn;
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    public static void Disconnect(uint sessionId)
    {
        if (!WTSDisconnectSession(IntPtr.Zero, sessionId, wait: false)) throw LastError("WTSDisconnectSession");
    }

    /// <summary>The token of the person signed in there, or null if nobody is.</summary>
    public static SafeAccessTokenHandle? UserToken(uint sessionId)
    {
        if (WTSQueryUserToken(sessionId, out SafeAccessTokenHandle token)) return token;
        var error = LastError("WTSQueryUserToken");
        token.Dispose();
        return error.NativeErrorCode == ERROR_NO_TOKEN ? null : throw error;
    }

    private static UserSession? Read(WTS_SESSION_INFO info)
    {
        using SafeAccessTokenHandle? token = UserToken(info.SessionId);
        if (token is null) return null;

        if (!GetTokenInformation(token, TokenStatistics, out TOKEN_STATISTICS statistics, Marshal.SizeOf<TOKEN_STATISTICS>(), out _))
            throw LastError("GetTokenInformation");
        long logonId = ((long)statistics.AuthenticationIdHigh << 32) | statistics.AuthenticationIdLow;

        using var identity = new WindowsIdentity(token.DangerousGetHandle());
        string sid = identity.User?.Value ?? throw new InvalidOperationException("The token has no user.");

        // An administrator who is not elevated has the group for deny-only checks, which IsInRole ignores.
        bool administrator = identity.Claims.Any(c =>
            c.Type is ClaimTypes.GroupSid or ClaimTypes.DenyOnlySid && c.Value == Administrators);
        return new(info.SessionId, sid, logonId, info.State == WTS_ACTIVE, administrator);
    }
}
