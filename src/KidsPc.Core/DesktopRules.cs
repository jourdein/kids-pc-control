namespace KidsPc.Core;

public enum ReleaseStep { Done, Wait, Switch }

/// <summary>
/// What the lock screen does about the desktop that is receiving input. A null name means Windows would
/// not say which one that is.
/// </summary>
public static class DesktopRules
{
    public const string LockName = "KidsPcLock";
    public const string DefaultName = "Default";
    public const string SignInName = "Winlogon"; // also hosts Ctrl+Alt+Del and UAC prompts

    /// <summary>
    /// Any program can make a desktop, under any name, so every one is covered but the sign-in desktop.
    /// One whose name cannot be read is left alone, as it may be that one; <see cref="FrontWatch"/> counts it.
    /// </summary>
    /// <param name="sessionActive">False after switching user. Then only Default is covered.</param>
    public static bool ShouldShowLock(string? active, bool sessionActive) =>
        active == DefaultName || (sessionActive && active is not (null or LockName or SignInName));

    /// <summary>The next step back to Default. The sign-in desktop must not be dismissed on the person's behalf.</summary>
    public static ReleaseStep NextRelease(string? active) => active switch
    {
        DefaultName => ReleaseStep.Done,
        SignInName => ReleaseStep.Wait,
        _ => ReleaseStep.Switch,
    };

    /// <summary>
    /// True when the lock has just appeared, or is showing without the foreground: nothing else belongs there.
    /// </summary>
    public static bool ShouldTakeKeyboard(string? active, string? previous, bool hasForeground) =>
        active == LockName && (previous != LockName || !hasForeground);

    /// <summary>True if a message box would be on the normal desktop, with no lock in front of it.</summary>
    public static bool CanShowMessage(string? own, string? active) =>
        own == DefaultName && active is not (null or LockName);
}
