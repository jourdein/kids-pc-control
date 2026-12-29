namespace KidsPc.Core;

/// <summary>
/// Notices when the lock desktop does not stay in front: when it has been behind something else for 5
/// seconds, or has been pushed away 5 times within a minute. Time in front, or on the sign-in screen, wears
/// the 5 seconds down instead of clearing them, or a program could hide between short visits there.
/// </summary>
public sealed class FrontWatch(TimeProvider clock)
{
    private const int MostPushes = 5;
    private static readonly TimeSpan PushWindow = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LongestBehind = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan UsualInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan FastInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan FastFor = TimeSpan.FromSeconds(2);

    // A longer gap between two looks means the PC slept, which says nothing about the lock.
    private static readonly TimeSpan LongestStep = TimeSpan.FromSeconds(1);

    private readonly List<long> _pushes = [];
    private long _lookedAt = clock.GetTimestamp();
    private TimeSpan _behind;
    private bool _wasInFront;

    /// <summary>How long to wait before looking again: shorter just after the lock was pushed away.</summary>
    public TimeSpan NextLook =>
        _pushes.Count > 0 && clock.GetElapsedTime(_pushes[^1]) < FastFor ? FastInterval : UsualInterval;

    /// <summary>Takes in one look at the desktop. Returns true if the lock does not stay in front.</summary>
    /// <param name="active">The desktop that was found.</param>
    /// <param name="covered">Whether the lock has been put in front of it since.</param>
    /// <param name="sessionActive">False after switching user, when it does not matter what is in front.</param>
    public bool Note(string? active, bool covered, bool sessionActive)
    {
        var now = clock.GetTimestamp();
        var step = clock.GetElapsedTime(_lookedAt, now);
        if (step > LongestStep)
            step = LongestStep;
        _lookedAt = now;

        if (active is DesktopRules.LockName or DesktopRules.SignInName)
        {
            _behind = _behind > step ? _behind - step : TimeSpan.Zero;
            _wasInFront = active == DesktopRules.LockName;
            return false;
        }
        if (!sessionActive)
        {
            _behind = TimeSpan.Zero;
            _wasInFront = false;
            return false;
        }

        if (_wasInFront)
            _pushes.Add(now);
        _pushes.RemoveAll(push => clock.GetElapsedTime(push, now) > PushWindow);
        if (!covered)
            _behind += step;
        _wasInFront = covered;
        return _behind >= LongestBehind || _pushes.Count >= MostPushes;
    }
}
