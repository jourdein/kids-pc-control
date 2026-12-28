namespace KidsPc.Core;

/// <summary>Tracks how long the PC has been continuously off the home network.</summary>
public class HomeMonitor
{
    private static readonly TimeSpan AwayLimit = TimeSpan.FromMinutes(5);

    // A longer silence means the PC slept, so the time away was not watched.
    private static readonly TimeSpan LongestGap = TimeSpan.FromSeconds(30);

    private DateTimeOffset? _awaySince;
    private DateTimeOffset _lastSeen;

    /// <summary>Returns the new AwayLocked value.</summary>
    public bool Observe(bool atHome, bool awayLocked, DateTimeOffset now)
    {
        if (atHome)
        {
            _awaySince = null;
            return false;
        }

        if (_awaySince is null || now < _lastSeen || now - _lastSeen > LongestGap)
            _awaySince = now;
        _lastSeen = now;

        return awayLocked || now - _awaySince >= AwayLimit;
    }
}
