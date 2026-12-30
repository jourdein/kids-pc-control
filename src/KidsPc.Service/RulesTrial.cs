using System.Diagnostics;
using KidsPc.Core;

namespace KidsPc.Service;

/// <summary>
/// A run of app blocking, the internet switch and the home check for a person to watch. It locks nothing, uses
/// no settings, and has a firewall rule of its own. The trial removes it, and <see cref="RuleGuard"/> does if the
/// trial is killed, as PsExec does on Ctrl+C.
/// </summary>
internal static class RulesTrial
{
    private static readonly TimeSpan Overrun = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LastTry = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan GuardLimit = TrialPlan.Length + TimeSpan.FromMinutes(2); // Past the watchdog.
    private static readonly string RemoveCommands = string.Join(Environment.NewLine,
        new[] { InternetRule.TrialName, InternetRule.OldName(InternetRule.TrialName) }
            .Select(name => $"  netsh advfirewall firewall delete rule name=\"{name}\""));

    private static readonly long s_start = Stopwatch.GetTimestamp();
    private static readonly LogFile s_log = LockService.OpenLog();

    public static async Task<int> RunAsync()
    {
        s_log.Write("Rules trial start.");
        new Thread(Watchdog) { IsBackground = true, Name = "Watchdog" }.Start();

        var stop = new CancellationTokenSource(TrialPlan.Length); // Not disposed, as a signal may still come.
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true; // If the signal gets here, the trial can remove the rule itself.
            stop.Cancel();
        };

        bool removed;
        try
        {
            Say($"""
                This trial lasts {TrialPlan.Length.TotalMinutes:0} minutes. It locks nothing.
                  All the time       Roblox is closed whenever it starts, for everyone signed in.
                  Minute {TrialPlan.OffFrom.TotalMinutes:0} to {TrialPlan.OffUntil.TotalMinutes:0}      The internet is off. The home network still works.
                Let it run to the end. Ctrl+C or closing this window may end it at once, without a message here. A second
                program then removes the firewall rule, normally within a few seconds.
                If the internet stays off afterwards, run these as administrator:
                {RemoveCommands}
                """);
            using GuardProcess? guard = StartGuard();
            await Task.WhenAll(
                Steps.Repeat("Blocking Roblox", TimeSpan.FromSeconds(1), RobloxStep(), Problem, stop.Token),
                Steps.Repeat("Switching the internet", TimeSpan.FromSeconds(1), InternetStep(guard), Problem, stop.Token),
                Steps.Repeat("Looking for the router", TimeSpan.FromSeconds(10), HomeStep(), Problem, stop.Token)).ConfigureAwait(false);
        }
        finally
        {
            removed = RemoveRule();
        }
        Say(removed ? "The trial has ended. Its firewall rule is gone." : $"The trial has ended, but its firewall rule may still be there. Run these as administrator:{Environment.NewLine}{RemoveCommands}");
        s_log.Write($"Rules trial end. Firewall rule gone: {removed}.");
        return removed ? 0 : 1;
    }

    private static Action RobloxStep()
    {
        var closer = new AppCloser(new AppBlocker(s_log), TimeProvider.System, s_log,
            path => Say($"Closed {Path.GetFileNameWithoutExtension(path)}: {path}"));
        return () => closer.Tick([AppRules.Roblox], exemptSids: []);
    }

    /// <summary>Null if there is none, and then the internet stays on.</summary>
    private static GuardProcess? StartGuard()
    {
        try
        {
            return RuleGuard.Start(s_log);
        }
        catch (Exception e)
        {
            Problem($"The program that would remove the firewall rule is not ready: {e}");
            Say("So the internet stays ON in this trial. Everything else goes on.");
            return null;
        }
    }

    private static Action InternetStep(GuardProcess? guard)
    {
        var firewall = new InternetSwitch();
        var keeper = Keeper();
        bool? was = null;
        return () =>
        {
            bool on = TrialPlan.InternetOn(Stopwatch.GetElapsedTime(s_start), guarded: guard is { IsRunning: true });
            bool right = keeper.Apply(on); // The first call removes what an earlier trial left behind.
            if (on == was) return;
            was = on;
            Say(on ? "Internet ON: there is no firewall rule." : "Internet OFF: the firewall rule is in place.");
            if (!right) Say($"  But Windows describes the rule in an unexpected way. Send back {s_log.FilePath}");
            if (!on && firewall.TurnedOffFor() is { } networks)
                Say($"  But Windows Firewall is turned off for {networks}, so the rule does nothing.");
        };
    }

    private static Action HomeStep()
    {
        string[] home = [];
        string? before = null;
        bool? was = null;
        return () =>
        {
            var gateways = GatewayProbe.Ask();
            string found = gateways.Count == 0
                ? "No router found: this PC is not connected."
                : string.Join(Environment.NewLine, gateways.Select(g =>
                    $"Router on {g.Gateway.Adapter}: {g.Gateway.Address}, MAC address {g.Mac ?? "unknown, as it does not answer"}"));
            if (found != before) Say(found);
            before = found;

            string[] macs = [.. gateways.Select(g => g.Mac).OfType<string>()];
            if (home.Length == 0)
            {
                if (macs.Length == 0) return;
                home = macs;
                Say("This network counts as home for the trial.");
            }
            bool atHome = HomeCheck.AtHome(home, macs);
            if (atHome != was) Say(atHome ? "HOME" : "AWAY: this would lock the PC after 5 minutes.");
            was = atHome;
        };
    }

    private static InternetRuleKeeper Keeper() => new(new InternetSwitch(), InternetRule.TrialName, TimeProvider.System, s_log);

    private static bool RemoveRule() =>
        TrialPlan.RemoveUntilGone(TurnInternetOn, TimeSpan.FromSeconds(5), TimeProvider.System, Thread.Sleep, s_log.Write);

    /// <summary>With a new keeper each time, as one that has just done it does not look again.</summary>
    private static void TurnInternetOn() => Keeper().Apply(on: true);

    /// <summary>For <see cref="RuleGuard"/>, in its own process.</summary>
    public static bool CleanUpAfter(Func<TimeSpan, bool> waitForEnd) =>
        TrialPlan.CleanUpAfter(waitForEnd, GuardLimit, TurnInternetOn, TimeProvider.System, Thread.Sleep, s_log.Write);

    /// <summary>If the rest hangs, this removes the rule and ends the process.</summary>
    private static void Watchdog()
    {
        Thread.Sleep(TrialPlan.Length + Overrun);
        s_log.Write("Rules trial: overran, so the watchdog ends it.");
        var remove = new Thread(() => RemoveRule()) { IsBackground = true };
        remove.Start();
        remove.Join(LastTry);
        Process.GetCurrentProcess().Kill();
    }

    private static void Problem(string message)
    {
        s_log.Write(message);
        Say(message.Split('\n')[0].TrimEnd());
    }

    /// <summary>A console that has gone must not end a loop or keep the rule from being removed.</summary>
    private static void Say(string text)
    {
        try
        {
            Console.WriteLine($"[{Stopwatch.GetElapsedTime(s_start):m\\:ss}] {text}");
        }
        catch (IOException)
        {
        }
    }
}
