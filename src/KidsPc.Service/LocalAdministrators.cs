using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using KidsPc.Core;
using static KidsPc.Service.NativeMethods;

namespace KidsPc.Service;

/// <summary>Lists who has administrator rights on this PC, and names accounts.</summary>
internal static class LocalAdministrators
{
    public static IReadOnlyList<SetupAccount> List()
    {
        // The group has another name in other languages.
        string group = NameOf(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value);
        group = group[(group.LastIndexOf('\\') + 1)..];
        int error = NetLocalGroupGetMembers(null, group, 2, out IntPtr buffer, MAX_PREFERRED_LENGTH, out uint read, out _, IntPtr.Zero);
        try
        {
            if (error != 0) throw new Win32Exception(error, $"The administrators could not be listed: error {error}.");
            return [.. Enumerable.Range(0, (int)read).Select(i =>
                Read(Marshal.PtrToStructure<LOCALGROUP_MEMBERS_INFO_2>(buffer + i * Marshal.SizeOf<LOCALGROUP_MEMBERS_INFO_2>())))];
        }
        finally
        {
            if (buffer != IntPtr.Zero) _ = NetApiBufferFree(buffer);
        }
    }

    /// <summary>The name of an account, or the SID itself if it has none any more.</summary>
    public static string NameOf(string sid)
    {
        try
        {
            return new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value;
        }
        catch (Exception e) when (e is IdentityNotMappedException or ArgumentException or Win32Exception)
        {
            return sid;
        }
    }

    private static SetupAccount Read(LOCALGROUP_MEMBERS_INFO_2 member)
    {
        string sid = new SecurityIdentifier(member.sid).Value;
        string? name = Marshal.PtrToStringUni(member.domainandname);
        if (string.IsNullOrWhiteSpace(name) || name.EndsWith('\\')) name = sid;

        var (shown, disabled) = Describe(name, member.sidusage == SidTypeUser);
        return new(shown, sid, disabled, member.sidusage is SidTypeGroup or SidTypeAlias or SidTypeWellKnownGroup);
    }

    /// <summary>The name to show for an account, and whether it is disabled.</summary>
    public static (string Shown, bool Disabled) Describe(string name, bool isUser)
    {
        string[] parts = name.Split('\\');
        bool isLocalUser = isUser && parts.Length == 2
            && parts[0].Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
        var (fullName, disabled) = isLocalUser ? Details(parts[1]) : (null, false);
        // Windows shows people the full name, which can differ a lot from the account's own.
        if (!string.IsNullOrWhiteSpace(fullName) && !fullName.Equals(parts[^1], StringComparison.OrdinalIgnoreCase))
            name = $"{name}, shown as {fullName}";
        return (name, disabled);
    }

    private static (string? FullName, bool Disabled) Details(string user)
    {
        int error = NetUserGetInfo(null, user, 23, out IntPtr buffer);
        try
        {
            if (error != 0) return (null, false); // It is listed all the same.
            var info = Marshal.PtrToStructure<USER_INFO_23>(buffer);
            return (Marshal.PtrToStringUni(info.full_name), (info.flags & UF_ACCOUNTDISABLE) != 0);
        }
        finally
        {
            if (buffer != IntPtr.Zero) _ = NetApiBufferFree(buffer);
        }
    }
}
