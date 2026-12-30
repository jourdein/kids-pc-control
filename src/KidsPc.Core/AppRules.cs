namespace KidsPc.Core;

/// <summary>Which programs a blocked app stands for.</summary>
public static class AppRules
{
    /// <summary>
    /// The app every PC starts with. The names are the website's version, and the path is the package folder
    /// of the Microsoft Store's version.
    /// </summary>
    public static readonly BlockedApp Roblox = new("roblox", "Roblox",
        ["RobloxPlayerBeta", "RobloxPlayerLauncher"], ["ROBLOXCORPORATION.ROBLOX"], Blocked: true);

    // Closing these would break Windows.
    private static readonly HashSet<string> WindowsProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost",
        "fontdrvhost", "dwm", "explorer", "sihost", "logonui", "taskhostw", "ctfmon", "userinit", "lsaiso",
    };

    private const string OwnProcessPrefix = "KidsPc";

    /// <summary>Whether Windows or parental control needs that process, so that it must never be closed.</summary>
    /// <param name="processName">Without ".exe".</param>
    public static bool IsProtected(string processName) =>
        WindowsProcesses.Contains(processName)
        || processName.StartsWith(OwnProcessPrefix, StringComparison.OrdinalIgnoreCase);

    /// <param name="path">The program's full path on Windows.</param>
    public static bool IsBlocked(BlockedApp[] apps, string path)
    {
        var name = WithoutExe(path[(path.LastIndexOf('\\') + 1)..]);
        return !IsProtected(name) && apps.Any(app => app.Blocked
            && (app.ProcessNames.Any(n => !string.IsNullOrWhiteSpace(n)
                    && WithoutExe(n.Trim()).Equals(name, StringComparison.OrdinalIgnoreCase))
                || app.PathContains.Any(p => !string.IsNullOrWhiteSpace(p)
                    && path.Contains(p, StringComparison.OrdinalIgnoreCase))));
    }

    private static string WithoutExe(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
}
