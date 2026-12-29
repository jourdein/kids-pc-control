namespace KidsPc.Core;

/// <summary>Tells when nothing has been heard for too long. Safe from any thread.</summary>
public sealed class SilenceLimit(TimeProvider clock, TimeSpan limit)
{
    // A longer gap between checks means the PC slept, which says nothing about the other side.
    private static readonly TimeSpan LongestStep = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private long _checkedAt = clock.GetTimestamp();
    private TimeSpan _silence;

    public void Heard()
    {
        lock (_lock)
            _silence = TimeSpan.Zero;
    }

    /// <summary>Call this every second or so: only time between calls that are close together counts.</summary>
    public bool IsOver()
    {
        lock (_lock)
        {
            var now = clock.GetTimestamp();
            var step = clock.GetElapsedTime(_checkedAt, now);
            _checkedAt = now;
            _silence += step < LongestStep ? step : LongestStep;
            return _silence >= limit;
        }
    }
}
