using KidsPc.Core;
using Microsoft.Win32.SafeHandles;

namespace KidsPc.Service;

/// <summary>
/// A second process that removes the rules trial's firewall rule once the trial has ended, even if the trial was
/// killed and could not do it.
/// </summary>
internal static class RuleGuard
{
    public const string Argument = "rules-cleanup";

    /// <summary>Returns once the process is watching this one. Throws if that does not happen.</summary>
    public static GuardProcess Start(LogFile log) => GuardProcess.Start($"trial {Argument}", log);

    /// <summary>The second process: waits for the trial to end, and removes its rule.</summary>
    public static int Run(uint trialId, string readyName)
    {
        LogFile log = LockService.OpenLog();
        using SafeProcessHandle? trial = GuardProcess.Watch(trialId, readyName, log);
        if (trial is not null) log.Write("Guarding the rules trial's firewall rule.");

        bool gone = RulesTrial.CleanUpAfter(limit => trial is null || GuardProcess.HasEnded(trial, limit));
        log.Write($"Guard of the rules trial: firewall rule gone: {gone}.");
        return gone ? 0 : 1;
    }
}
