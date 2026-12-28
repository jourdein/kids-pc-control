namespace KidsPc.Core;

/// <summary>Decides from the saved settings and state whether the PC is locked. Never reads the clock.</summary>
public static class RuleEngine
{
    public static Decision Evaluate(Settings s, ControlState c, DateTimeOffset now)
    {
        if (c.TimerAt is { } timer && now >= timer)
            return new(true, LockReason.Timer, null);
        if (c.Action == ActionKind.Unlock && c.UnlockUntil is { } until && now < until)
            return new(false, LockReason.None, null);
        if (c.Action == ActionKind.LockNow)
            return new(true, LockReason.LockNow, null);
        foreach (var block in BreakSchedule.Blocks(s, now))
            if (block.Start <= now && now < block.End)
            {
                // No end time to show if the PC will still be locked when the break is over.
                var staysLocked = BreakSchedule.NeverEnds(block, now) || c.AwayLocked || c.TimerAt <= block.End;
                return new(true, LockReason.Break, staysLocked ? null : block.End);
            }
        return c.AwayLocked
            ? new(true, LockReason.Away, null)
            : new(false, LockReason.None, null);
    }

    /// <summary>The start of the next block of breaks strictly after now.</summary>
    public static DateTimeOffset? NextBreakStart(Settings s, DateTimeOffset now)
    {
        foreach (var block in BreakSchedule.Blocks(s, now))
            if (block.Start > now)
                return block.Start;
        return null;
    }

    /// <summary>When an unlocked PC will lock, if that is no later than now + window.</summary>
    public static DateTimeOffset? LockWithin(Settings s, ControlState c, DateTimeOffset now, TimeSpan window)
    {
        if (Evaluate(s, c, now).Locked)
            return null;

        var candidates = BreakSchedule.Blocks(s, now).Select(b => (DateTimeOffset?)b.Start)
            .Append(c.TimerAt)
            .Append(c.UnlockUntil);

        return candidates
            .Where(t => t > now && t - now <= window && Evaluate(s, c, t.Value).Locked)
            .Min();
    }
}
