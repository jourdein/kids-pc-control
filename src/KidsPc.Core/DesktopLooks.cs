namespace KidsPc.Core;

/// <summary>Counts which desktops a lock saw, for one line in the log. It decides nothing.</summary>
public sealed class DesktopLooks(TimeProvider clock)
{
    private readonly Dictionary<string, int> _seen = [];
    private long? _lookedAt;
    private TimeSpan _longestGap;

    /// <param name="active">The desktop that was found, or null if Windows would not say.</param>
    public void Note(string? active)
    {
        var now = clock.GetTimestamp();
        if (_lookedAt is { } last && clock.GetElapsedTime(last, now) is var gap && gap > _longestGap)
            _longestGap = gap;
        _lookedAt = now;

        var name = active ?? "unknown";
        _seen[name] = _seen.GetValueOrDefault(name) + 1;
    }

    /// <summary>The longest gap shows whether a look was held up, and so could have missed something.</summary>
    public override string ToString() => _seen.Count == 0
        ? "none"
        : FormattableString.Invariant(
            $"{string.Join(", ", _seen.Select(s => $"{s.Key} {s.Value}"))}; longest gap {_longestGap.TotalSeconds:0.0} s");
}
