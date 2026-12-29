using System.Globalization;

namespace KidsPc.Core;

/// <summary>A message shown before the PC locks.</summary>
/// <param name="At">The moment it locks.</param>
/// <param name="BackAt">When a break ends, if that is known.</param>
public record Warning(DateTimeOffset At, string Text, string? BackAt);

/// <summary>Every text on the lock screen and in the warnings.</summary>
public static class LockTexts
{
    private static readonly TimeSpan WarningTime = TimeSpan.FromMinutes(5);

    public static readonly CoverView Damaged =
        new("Settings damaged. Sign in as the parent to repair.", null, null, CanEnterPin: false);

    /// <summary>Shown until the service has said why the PC is locked.</summary>
    public static readonly CoverView Unexplained = new("Time to stop", "Ask a parent to unlock", null);

    /// <param name="decision">The decision that locked the PC.</param>
    public static CoverView ForLock(Settings s, Decision decision, DateTimeOffset? pinPausedUntil)
    {
        var (title, below) = decision.Reason switch
        {
            LockReason.Break => ("Break time", decision.Until is { } end ? BackAt(s, end) : Unexplained.BackAt),
            LockReason.Away => ("Not on home Wi-Fi", "Reconnect to unlock"),
            _ => (Unexplained.Title, Unexplained.BackAt),
        };
        return new(title, below, pinPausedUntil is { } until ? InZone(s, until) : null);
    }

    /// <summary>The warning to give now, or null if the PC does not lock within 5 minutes.</summary>
    public static Warning? WarningFor(Snapshot now)
    {
        var (s, c, _, time) = now;
        if (RuleEngine.LockWithin(s, c, time, WarningTime) is not { } at)
            return null;

        var minutes = (int)Math.Ceiling((at - time).TotalMinutes);
        var left = minutes == 1 ? "1 minute" : string.Create(CultureInfo.InvariantCulture, $"{minutes} minutes");
        var decision = RuleEngine.Evaluate(s, c, at);
        return decision.Reason == LockReason.Break
            ? new(at, $"Break time in {left}. Save your game.", decision.Until is { } end ? BackAt(s, end) : null)
            : new(at, $"Locking in {left}. Save your game.", null);
    }

    public static string ForReply(PinReply reply) => reply switch
    {
        { Outcome: PinOutcome.Unlocked } => "",
        { Outcome: PinOutcome.Wrong } => "Wrong PIN",
        { Outcome: PinOutcome.Paused, PausedUntil: { } until } => PausedUntil(until),
        _ => "Try again",
    };

    /// <param name="until">In the time zone to show it in.</param>
    public static string PausedUntil(DateTimeOffset until) => $"Try again at {Clock(until)}";

    internal static DateTimeOffset InZone(Settings s, DateTimeOffset time) =>
        TimeZoneInfo.ConvertTime(time, TimeZoneInfo.FindSystemTimeZoneById(s.TimeZoneId));

    private static string BackAt(Settings s, DateTimeOffset end) => $"Back at {Clock(InZone(s, end))}";

    private static string Clock(DateTimeOffset time) =>
        time.ToString("h:mmtt", CultureInfo.InvariantCulture).ToLowerInvariant();
}
