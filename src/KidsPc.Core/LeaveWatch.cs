namespace KidsPc.Core;

/// <summary>
/// Decides when a lock that is over may stop waiting for the Default desktop. A program can keep some other
/// desktop in front, and waiting for ever would keep the next lock from starting.
/// </summary>
public sealed class LeaveWatch(TimeProvider clock)
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    // A longer gap between two looks means the PC slept.
    private static readonly TimeSpan LongestStep = TimeSpan.FromSeconds(1);

    private long _lookedAt = clock.GetTimestamp();
    private TimeSpan _elsewhere;

    /// <summary>
    /// True after 5 seconds in a row on a desktop that is neither the lock, nor the sign-in desktop, which can
    /// return to the lock. While the session is switched away nobody can tell which one will show.
    /// </summary>
    public bool MayLeave(string? active, bool sessionActive)
    {
        var now = clock.GetTimestamp();
        var step = clock.GetElapsedTime(_lookedAt, now);
        _lookedAt = now;
        if (!sessionActive || active is DesktopRules.LockName or DesktopRules.SignInName)
            _elsewhere = TimeSpan.Zero;
        else
            _elsewhere += step < LongestStep ? step : LongestStep;
        return _elsewhere >= LongestWait;
    }
}
