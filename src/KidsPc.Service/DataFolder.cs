using System.Security.AccessControl;
using System.Security.Principal;
using KidsPc.Core;

namespace KidsPc.Service;

/// <summary>
/// The folder with the settings. Every user can create folders in %ProgramData%, so one that is already there
/// may be a trap: its owner can change its permissions at any time, and a link can lead anywhere. A folder that
/// is not right is therefore never mended but replaced.
/// </summary>
/// <param name="me">The administrator running this.</param>
internal sealed class DataFolder(string path, SecurityIdentifier me, LogFile log)
{
    private static readonly SecurityIdentifier s_system = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier s_administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private const string AsideSuffix = ".old-";
    private const string NewSuffix = ".new-";

    public FolderState State() => State(path);

    private FolderState State(string folder)
    {
        if (Attributes(folder) is not { } attributes) return FolderState.Missing;
        try
        {
            if (!IsPlain(attributes) || !attributes.HasFlag(FileAttributes.Directory)) return FolderState.Unsafe;
            var directory = new DirectoryInfo(folder);
            DirectorySecurity security = directory.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            if (!IsTrusted(Owner(security))) return FolderState.Unsafe;
            bool open = !security.AreAccessRulesProtected || LetsOthersIn(security);

            foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos())
            {
                if (!IsPlain(entry.Attributes)) return FolderState.Unsafe;
                if (Security(entry) is not { } inner) continue;
                if (!IsTrusted(Owner(inner))) return FolderState.Unsafe;
                open |= LetsOthersIn(inner);
            }
            return open ? FolderState.Open : FolderState.Safe;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or PrivilegeNotHeldException)
        {
            log.Write($"{folder} cannot be checked, so it is not trusted: {e.Message}");
            return FolderState.Unsafe;
        }
    }

    /// <summary>Null if it has just gone, as the service's temporary files do.</summary>
    private static FileSystemSecurity? Security(FileSystemInfo entry)
    {
        const AccessControlSections parts = AccessControlSections.Owner | AccessControlSections.Access;
        try
        {
            return entry is DirectoryInfo directory ? directory.GetAccessControl(parts) : ((FileInfo)entry).GetAccessControl(parts);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Puts a folder with these settings there, which has the right permissions from the moment it exists. What
    /// was there is deleted unread, or put back if the new one cannot take its place.
    /// </summary>
    public void Replace(Settings settings, ControlState state)
    {
        string fresh = path + NewSuffix + Guid.NewGuid().ToString("N");
        var security = new DirectorySecurity();
        security.SetOwner(s_administrators);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (SecurityIdentifier sid in new[] { s_system, s_administrators })
            security.AddAccessRule(new(sid, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
        security.CreateDirectory(fresh);
        if (State(fresh) != FolderState.Safe) throw new IOException($"The new folder {fresh} does not have the right permissions.");

        var store = new StateStore(fresh);
        store.Save(settings, state);
        store.Save(settings, state); // The backup.

        string? aside = MoveAside();
        try
        {
            Directory.Move(fresh, path); // Fails if someone has made another one just now.
        }
        catch when (aside is not null && Attributes(path) is null)
        {
            Move(aside, path);
            throw;
        }
        if (aside is not null) TryDelete(aside);
    }

    public void Remove()
    {
        MoveAside();
        string parent = Path.GetDirectoryName(path)!, name = Path.GetFileName(path);
        // Also what an earlier run could not delete.
        foreach (string left in new[] { AsideSuffix, NewSuffix }.SelectMany(s => Directory.GetFileSystemEntries(parent, name + s + "*")))
            Delete(left);
    }

    /// <summary>Renames what is there. Of a link, only the link itself moves.</summary>
    private string? MoveAside()
    {
        if (Attributes(path) is null) return null;
        string aside = path + AsideSuffix + Guid.NewGuid().ToString("N");
        Move(path, aside);
        return aside;
    }

    private static void Move(string from, string to)
    {
        if (File.GetAttributes(from).HasFlag(FileAttributes.Directory)) Directory.Move(from, to);
        else File.Move(from, to);
    }

    private void TryDelete(string aside)
    {
        try
        {
            Delete(aside);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Write($"{aside} could not be deleted; nothing uses it: {e.Message}");
        }
    }

    private static void Delete(string left)
    {
        if (Attributes(left) is not { } attributes) return;
        if (!attributes.HasFlag(FileAttributes.Directory)) File.Delete(left);
        else Directory.Delete(left, recursive: IsPlain(attributes)); // Links inside are removed, not followed.
    }

    private static FileAttributes? Attributes(string path)
    {
        try
        {
            return File.GetAttributes(path); // Of a link, those of the link itself.
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static bool IsPlain(FileAttributes attributes) => !attributes.HasFlag(FileAttributes.ReparsePoint);

    private static IdentityReference? Owner(FileSystemSecurity security) => security.GetOwner(typeof(SecurityIdentifier));

    private bool IsTrusted(IdentityReference? sid) => s_system.Equals(sid) || s_administrators.Equals(sid) || me.Equals(sid);

    private bool LetsOthersIn(FileSystemSecurity security) =>
        security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Any(rule => rule.AccessControlType == AccessControlType.Allow && !IsTrusted(rule.IdentityReference));
}
