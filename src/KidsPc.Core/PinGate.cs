namespace KidsPc.Core;

public enum PinResult { Ok, Wrong, Paused }

/// <summary>
/// Counts wrong PINs for each source and pauses a source that has had too many.
/// Returns a new dictionary for every change and never alters the one it is given.
/// </summary>
internal static class PinGate
{
    private const int MaxTries = 5;
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(5);

    internal static DateTimeOffset? PausedUntil(Dictionary<string, PinFailures> failures, string source,
        DateTimeOffset now) =>
        failures.TryGetValue(source, out var f) && f.PausedUntil > now ? f.PausedUntil : null;

    /// <summary>Records a wrong try by a source that is not paused.</summary>
    internal static Dictionary<string, PinFailures> Fail(Dictionary<string, PinFailures> failures, string source,
        DateTimeOffset now)
    {
        // A pause that is over starts the count again.
        var count = failures.TryGetValue(source, out var f) && f.PausedUntil is null ? f.Count + 1 : 1;
        return new(failures)
        {
            [source] = new(count, count >= MaxTries ? now + Pause : null),
        };
    }

    /// <summary>Forgets a source's wrong tries. Returns the same dictionary if there were none.</summary>
    internal static Dictionary<string, PinFailures> Clear(Dictionary<string, PinFailures> failures, string source)
    {
        if (!failures.ContainsKey(source))
            return failures;
        var cleared = new Dictionary<string, PinFailures>(failures);
        cleared.Remove(source);
        return cleared;
    }
}
