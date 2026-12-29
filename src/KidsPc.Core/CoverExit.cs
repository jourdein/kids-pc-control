namespace KidsPc.Core;

/// <summary>
/// The exit codes of a lock screen. Any other code means that something else ended it, such as a crash.
/// </summary>
public static class CoverExit
{
    /// <summary>The lock was shown and ended normally.</summary>
    public const uint Ended = 0;

    public const uint Failed = 1;

    /// <summary>Its windows were never ready, so the lock was never in front.</summary>
    public const uint NotShown = 10;

    /// <summary>Its windows stopped responding.</summary>
    public const uint Hung = 11;

    /// <summary>Something else keeps getting in front of it, so starting it again would not help.</summary>
    public const uint NotInFront = 12;
}
