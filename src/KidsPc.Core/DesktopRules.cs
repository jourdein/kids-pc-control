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

    /// <summary>Only Default is replaced. The sign-in desktop, and anything unknown, is left alone.</summary>
    public static bool ShouldShowLock(string? active) => active == DefaultName;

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
