namespace KidsPc.Core;

/// <summary>
/// Blocks apps, switches the internet and watches the home network, as the settings say. Each has a loop of
/// its own, apart from <see cref="Enforcer"/>, because none may delay a lock. Without settings they do nothing.
/// </summary>
/// <param name="gatewayMacs">The MAC addresses of the gateways that answer now. Throws if Windows cannot be asked.</param>
public sealed class PcRules(SettingsLoader loader, IPrograms programs, IFirewall firewall, Func<string[]> gatewayMacs,
    TimeProvider clock, LogFile log)
{
    private static readonly TimeSpan AppInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan InternetInterval = TimeSpan.FromSeconds(1);

    // HomeMonitor starts counting again after 30 seconds without a report, and a probe takes time too.
    private static readonly TimeSpan HomeInterval = TimeSpan.FromSeconds(10);

    private readonly AppCloser _apps = new(programs, clock, log);
    private readonly InternetRuleKeeper _internet = new(firewall, InternetRule.Name, clock, log);

    /// <summary>
    /// Runs until stopped, and then returns without an exception. The firewall rule stays as it is, so that
    /// stopping the service does not turn the internet on.
    /// </summary>
    public Task RunAsync(CancellationToken stop) => Task.WhenAll(
        Steps.Repeat("Blocking apps", AppInterval, CloseApps, log.Write, stop),
        Steps.Repeat("Switching the internet", InternetInterval, SwitchInternet, log.Write, stop),
        Steps.Repeat("Checking for the home network", HomeInterval, WatchHome, log.Write, stop));

    internal void CloseApps()
    {
        if (loader.Controller?.Settings is { } settings)
            _apps.Tick(settings.Apps, settings.ExemptSids);
    }

    internal void SwitchInternet()
    {
        if (loader.Controller?.Settings is { } settings)
            _internet.Apply(settings.InternetOn);
    }

    internal void WatchHome()
    {
        if (loader.Controller is not { } controller)
            return;
        var home = controller.Settings.HomeGatewayMacs;
        controller.ObserveHome(!HomeCheck.IsSetUp(home) || HomeCheck.AtHome(home, gatewayMacs()));
    }
}
