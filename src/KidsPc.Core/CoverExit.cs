namespace KidsPc.Core;

/// <summary>What became of a lock whose windows were ready.</summary>
public enum GuardResult { NeverInFront, WasInFront, KeptBehind }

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

    /// <summary>The code for the whole lock screen, given how each part of it went.</summary>
    /// <param name="ready">Whether the windows were ready to be shown.</param>
    /// <param name="workerExit">The code of the process with the windows; null if there was none or it was killed.</param>
    public static uint From(bool ready, GuardResult guarded, uint? workerExit) => (ready, guarded, workerExit) switch
    {
        (false, _, _) => NotShown,
        (_, GuardResult.KeptBehind, _) => NotInFront,
        (_, _, Hung) => Hung,
        (_, _, NotShown) => NotShown, // The windows were made but never came to life.
        (_, GuardResult.WasInFront, Ended) => Ended,
        _ => Failed,
    };
}
