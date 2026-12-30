namespace KidsPc.Core;

/// <summary>
/// Keeps the firewall rule <see cref="InternetRule"/> there or away. Call <see cref="Apply"/> every second, from
/// one thread.
/// </summary>
/// <param name="name">What the rule is called.</param>
public sealed class InternetRuleKeeper(IFirewall firewall, string name, TimeProvider clock, LogFile log)
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

    // For a rule that is being replaced: it stays in force under this name until the new one is there.
    private readonly string _oldName = $"{name} (old)";
    private readonly RepeatLog _changes = new(clock, log);

    private bool? _applied;
    private long _checkedAt;
    private bool _right;

    /// <summary>
    /// Applies a change at once, and otherwise checks the rule every 30 seconds. After an exception the next
    /// call tries again.
    /// </summary>
    /// <param name="on">Whether the internet is on, so that there is no rule.</param>
    /// <returns>False if Windows gives the rule back in a form that does not look right.</returns>
    public bool Apply(bool on)
    {
        if (_applied == on && clock.GetElapsedTime(_checkedAt) < CheckInterval)
            return _right;

        _applied = null;
        _right = on ? RemoveRule() : EnsureRule();
        _checkedAt = clock.GetTimestamp();
        _applied = on;
        return _right;
    }

    private bool RemoveRule()
    {
        RemoveAll(name);
        RemoveAll(_oldName);
        log.WriteChanged($"Firewall rule {name}", "none, so the internet is on");
        return true;
    }

    private bool EnsureRule()
    {
        var rules = firewall.Rules(name);
        if (!IsRight(rules))
        {
            if (rules.Count > 0)
                PutAside();
            firewall.Add(name, InternetRule.Wanted);
            _changes.Write($"Firewall rule {name}: {(rules.Count == 0 ? "added" : "replaced, because it was not as it should be")}");
            rules = firewall.Rules(name);
        }
        RemoveAll(_oldName);

        var right = IsRight(rules);
        log.WriteChanged($"Firewall rule {name}", right
            ? "in place, so the internet is off"
            : $"does not read back as written: {string.Join("; ", rules)}");
        log.WriteChanged("Windows Firewall", firewall.TurnedOffFor() is { } networks
            ? $"turned off for {networks}, so turning the internet off does nothing there"
            : "on");
        return right;
    }

    private static bool IsRight(IReadOnlyList<FirewallRule> rules) => rules is [var only] && InternetRule.IsRight(only);

    private void PutAside()
    {
        try
        {
            firewall.Rename(name, _oldName);
        }
        catch (Exception e)
        {
            // The internet is on for a moment, which is better than keeping a wrong rule.
            _changes.Write($"Firewall rule {name} could not be renamed, so it is removed first: {e.Message}");
            RemoveAll(name);
        }
    }

    private void RemoveAll(string ruleName)
    {
        var count = firewall.Rules(ruleName).Count;
        if (count == 0)
            return;
        for (var i = 0; i < count; i++)
            firewall.Remove(ruleName);
        if (firewall.Rules(ruleName).Count > 0)
            throw new InvalidOperationException($"Windows Firewall kept the rule {ruleName}.");
    }
}
