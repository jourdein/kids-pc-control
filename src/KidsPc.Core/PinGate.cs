namespace KidsPc.Core;

public enum PinResult { Ok, Wrong, Paused }

/// <summary>
/// Counts wrong PINs for each source and pauses a source that has had too many.
/// Returns a new dictionary for every change and never alters the one it is given.
/// </summary>
internal static class PinGate
{
    private const int MaxTries = 5;
    internal static readonly TimeSpan Pause = TimeSpan.FromMinutes(5);

    // The table is limited to 256 sources, with one of those places kept for the PC itself.
    private const string Pc = "pc";
    private const int MaxOtherSources = 255;

    /// <summary>When a source may next try, or null if it may try now.</summary>
    internal static DateTimeOffset? PausedUntil(Dictionary<string, PinFailures> failures, string source,
        DateTimeOffset now)
    {
        if (failures.TryGetValue(source, out var f))
            return ActivePause(f, now);
        if (source == Pc)
            return null;

        // With no room to count its tries, a new source waits for the first pause to end.
        var others = failures.Where(e => e.Key != Pc).Select(e => ActivePause(e.Value, now)).ToList();
        return others.Count >= MaxOtherSources && others.All(until => until is not null) ? others.Min() : null;
    }

    /// <summary>Records a wrong try by a source that is not paused.</summary>
    internal static Dictionary<string, PinFailures> Fail(Dictionary<string, PinFailures> failures, string source,
        DateTimeOffset now)
    {
        // A pause that is over starts the count again.
        var count = failures.TryGetValue(source, out var f) && f.PausedUntil is null ? f.Count + 1 : 1;

        var next = failures
            .Where(e => e.Key == Pc || e.Value.PausedUntil is null || ActivePause(e.Value, now) is not null)
            .ToDictionary();

        if (source != Pc && !next.ContainsKey(source))
        {
            // Make room by forgetting unpaused sources, those with the fewest wrong tries first.
            var excess = next.Keys.Count(key => key != Pc) - MaxOtherSources + 1;
            var forget = next.Where(e => e.Key != Pc && e.Value.PausedUntil is null)
                .OrderBy(e => e.Value.Count)
                .Select(e => e.Key)
                .Take(Math.Max(excess, 0))
                .ToList();
            foreach (var key in forget)
                next.Remove(key);
        }

        next[source] = new(count, count >= MaxTries ? now + Pause : null);
        return next;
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

    // More time left than a whole pause means the clock was wrong when it was saved, or is now.
    private static DateTimeOffset? ActivePause(PinFailures f, DateTimeOffset now) =>
        f.PausedUntil is { } until && until > now && until - now <= Pause ? until : null;
}
