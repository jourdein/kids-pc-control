namespace KidsPc.Core;

/// <param name="IsSystem">Runs as SYSTEM, so it may be a lock screen that has yet to give the desktop back.</param>
/// <param name="End">May throw.</param>
public record ProgramInUse(bool IsSystem, Action End);

/// <summary>Gets the installed files free, so that they can be replaced or deleted.</summary>
public static class FilesInUse
{
    // A lock screen without a service gives up after 2 minutes.
    private static readonly TimeSpan LockScreenLimit = TimeSpan.FromSeconds(150);
    private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Lets lock screens end by themselves, and ends everything else at once: anyone may run a program from that
    /// folder, and must not keep the PC unlocked with it. Throws if something stays.
    /// </summary>
    /// <param name="users">The programs that run from there now.</param>
    public static void WaitUntilFree(Func<IReadOnlyList<ProgramInUse>> users, TimeProvider clock, Action<TimeSpan> pause,
        Action<string> write)
    {
        var began = clock.GetTimestamp();
        long? endingSince = null;
        string? failure = null;
        while (users() is { Count: > 0 } found)
        {
            var endAll = clock.GetElapsedTime(began) >= LockScreenLimit || !found.Any(p => p.IsSystem);
            if (!endAll)
                endingSince = null;
            else if (clock.GetElapsedTime(endingSince ??= clock.GetTimestamp()) >= EndLimit)
                throw new TimeoutException("A program keeps using the installed files. Sign the kids out, or restart the PC, and try again.");

            foreach (var program in found.Where(p => endAll || !p.IsSystem))
            {
                try
                {
                    program.End();
                }
                catch (Exception e)
                {
                    if (failure != e.Message)
                        write($"A program that uses the installed files could not be ended: {e.Message}");
                    failure = e.Message;
                }
            }
            pause(CheckInterval);
        }
    }
}
