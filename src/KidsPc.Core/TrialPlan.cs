namespace KidsPc.Core;

/// <summary>When the rules trial turns the internet off, and how it is made sure that it comes back on.</summary>
public static class TrialPlan
{
    public static readonly TimeSpan Length = TimeSpan.FromMinutes(6);
    public static readonly TimeSpan OffFrom = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan OffUntil = TimeSpan.FromMinutes(4);

    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CleanUpTime = TimeSpan.FromMinutes(2);

    // Longer than Windows can take over a change that the trial had asked for just before it was killed.
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(5);

    /// <param name="guarded">Whether another process is ready to remove the firewall rule if this one is killed.</param>
    public static bool InternetOn(TimeSpan elapsed, bool guarded) => !guarded || elapsed < OffFrom || elapsed >= OffUntil;

    /// <summary>Tries again until it works or the time is up. Returns whether it worked.</summary>
    /// <param name="remove">Throws if the rule is still there.</param>
    public static bool RemoveUntilGone(Action remove, TimeSpan tryFor, TimeProvider clock, Action<TimeSpan> pause, Action<string> write)
    {
        var start = clock.GetTimestamp();
        string? failure = null;
        while (true)
        {
            try
            {
                remove();
                return true;
            }
            catch (Exception e)
            {
                if (failure != e.Message)
                    write($"The trial's firewall rule could not be removed yet: {e}");
                failure = e.Message;
            }
            if (clock.GetElapsedTime(start) >= tryFor)
                return false;
            pause(RetryInterval);
        }
    }

    /// <summary>What the guarding process does. Returns whether the rule is gone.</summary>
    /// <param name="waitForEnd">Waits for the trial's process to end. False if it has not by then.</param>
    public static bool CleanUpAfter(Func<TimeSpan, bool> waitForEnd, TimeSpan limit, Action remove, TimeProvider clock,
        Action<TimeSpan> pause, Action<string> write)
    {
        try
        {
            write(waitForEnd(limit) ? "The rules trial's process has ended." : "The rules trial's process is still there after its time.");
        }
        catch (Exception e)
        {
            write($"The rules trial's process cannot be watched, so its firewall rule is removed now: {e}");
        }

        if (!RemoveUntilGone(remove, CleanUpTime, clock, pause, write))
            return false;
        pause(SettleTime);
        return RemoveUntilGone(remove, CleanUpTime, clock, pause, write);
    }
}
