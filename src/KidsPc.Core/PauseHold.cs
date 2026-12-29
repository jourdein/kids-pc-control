namespace KidsPc.Core;

/// <summary>
/// Remembers a pause of PIN entry until it is over, as a view sent just before the pause can arrive after it.
/// </summary>
public sealed class PauseHold(TimeProvider clock)
{
    private DateTimeOffset? _until;
    private long _heldAt;

    /// <summary>Returns the later of this pause and the one held, or null if neither is still on.</summary>
    /// <param name="until">What the service has just said.</param>
    public DateTimeOffset? Latest(DateTimeOffset? until)
    {
        if (_until is { } held)
        {
            // The last two cover a clock that was put back: no pause has more than its whole length to go.
            var left = held - clock.GetUtcNow();
            if (left <= TimeSpan.Zero || left > PinGate.Pause || clock.GetElapsedTime(_heldAt) >= PinGate.Pause)
                _until = null;
        }
        if (until is not null && (_until is null || until > _until))
        {
            _until = until;
            _heldAt = clock.GetTimestamp();
        }
        return _until;
    }
}
