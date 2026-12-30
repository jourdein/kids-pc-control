namespace KidsPc.Core;

public enum GuardedState
{
    /// <summary>Not registered, about to be removed, or not meant to start by itself.</summary>
    Gone,
    Stopped,

    /// <summary>Starting or stopping.</summary>
    Changing,
    Running,
}

/// <summary>What a second process does if setup was ended while the service was stopped, such as with its window.</summary>
public static class ServiceGuard
{
    // The service takes up to a minute to stop, and may be tried again after that.
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(250);

    // A stop that setup asked for just before its end may not show yet.
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(5);

    /// <summary>Call it once setup has ended. Returns whether the service runs in the end.</summary>
    /// <param name="otherSetup">Whether another setup is making changes, which then looks after the service.</param>
    public static bool Run(Func<GuardedState> state, Func<bool> otherSetup, Action start, TimeProvider clock,
        Action<TimeSpan> pause, Action<string> write)
    {
        var began = clock.GetTimestamp();
        long? runningSince = null;
        string? failure = null;
        while (clock.GetElapsedTime(began) < Limit)
        {
            try
            {
                if (otherSetup())
                    return false;
                var now = state();
                if (now == GuardedState.Gone)
                    return false;
                if (now != GuardedState.Running)
                    runningSince = null;
                else if (clock.GetElapsedTime(runningSince ??= clock.GetTimestamp()) >= SettleTime)
                    return true;
                if (now == GuardedState.Stopped)
                    start();
            }
            catch (Exception e)
            {
                if (failure != e.Message)
                    write($"The service does not start yet: {e.Message}");
                failure = e.Message;
            }
            pause(CheckInterval);
        }
        return false;
    }
}
