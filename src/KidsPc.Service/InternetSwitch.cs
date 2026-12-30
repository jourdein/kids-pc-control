using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using KidsPc.Core;

namespace KidsPc.Service;

/// <summary>The real Windows Firewall behind <see cref="InternetRuleKeeper"/>, which decides what to change.</summary>
internal sealed class InternetSwitch : IFirewall
{
    /// <summary>
    /// Turns the internet on for good, for when parental control is removed. Also removes what a trial may have
    /// left. Throws if a rule stays.
    /// </summary>
    public static void RemoveRules(LogFile log)
    {
        foreach (string name in new[] { InternetRule.Name, InternetRule.TrialName })
            new InternetRuleKeeper(new InternetSwitch(), name, TimeProvider.System, log).Apply(on: true);
    }

    public IReadOnlyList<FirewallRule> Rules(string name) => WithRules(name, found => found.Select(Read).ToList());

    public void Add(string name, FirewallRule rule) => WithPolicy(policy =>
    {
        INetFwRules rules = policy.Rules;
        INetFwRule? added = null;
        try
        {
            added = Create<INetFwRule>("HNetCfg.FWRule");
            added.Name = name;
            added.Description = "Turns the internet off. Made by KidsPc, which puts it back if it is changed.";
            added.Protocol = rule.Protocol;
            added.RemoteAddresses = rule.RemoteAddresses;
            added.Direction = rule.Direction;
            added.Profiles = rule.Profiles;
            added.Action = rule.Action;
            added.Enabled = rule.Enabled;
            rules.Add(added);
            return true;
        }
        finally
        {
            Release(added);
            Release(rules);
        }
    });

    public void Rename(string name, string newName) => WithRules(name, found =>
    {
        foreach (INetFwRule rule in found) rule.Name = newName;
        return true;
    });

    public void Remove(string name) => WithPolicy(policy =>
    {
        INetFwRules rules = policy.Rules;
        try
        {
            rules.Remove(name);
            return true;
        }
        finally
        {
            Release(rules);
        }
    });

    public string? TurnedOffFor() => WithPolicy(policy =>
    {
        int inUse = policy.CurrentProfileTypes;
        string[] off = [.. new[] { (Bit: 1, Name: "domain"), (Bit: 2, Name: "private"), (Bit: 4, Name: "public") }
            .Where(p => (inUse & p.Bit) != 0 && !policy.GetFirewallEnabled(p.Bit))
            .Select(p => p.Name)];
        return off.Length == 0 ? null : $"{string.Join(" and ", off)} networks";
    });

    private static FirewallRule Read(INetFwRule rule)
    {
        string?[] narrowed =
        [
            rule.ApplicationName,
            rule.ServiceName,
            rule.LocalAddresses is "*" ? null : rule.LocalAddresses,
            "All".Equals(rule.InterfaceTypes, StringComparison.OrdinalIgnoreCase) ? null : rule.InterfaceTypes,
            rule.Interfaces is Array { Length: > 0 } ? "some network adapters" : null,
        ];
        return new(rule.Enabled, rule.Direction, rule.Action, rule.Profiles, rule.Protocol, rule.RemoteAddresses,
            string.Join(", ", narrowed.Where(n => !string.IsNullOrEmpty(n))));
    }

    /// <summary>
    /// Gives every rule with that name. There are hundreds of others, so each is released at once and not left
    /// to the garbage collector.
    /// </summary>
    private static T WithRules<T>(string name, Func<List<INetFwRule>, T> use) => WithPolicy(policy =>
    {
        INetFwRules rules = policy.Rules;
        object? all = null;
        var found = new List<INetFwRule>();
        try
        {
            all = rules.GetNewEnum();
            var next = new object?[1];
            int result;
            while ((result = ((IEnumVARIANT)all).Next(1, next!, IntPtr.Zero)) == 0)
            {
                var rule = (INetFwRule)next[0]!;
                bool matches = false;
                try
                {
                    matches = rule.Name == name;
                    if (matches) found.Add(rule);
                }
                finally
                {
                    if (!matches) Release(rule);
                }
            }
            Marshal.ThrowExceptionForHR(result); // 1 is the normal end. A list cut short would look like a missing rule.
            return use(found);
        }
        finally
        {
            found.ForEach(Release);
            Release(all);
            Release(rules);
        }
    });

    internal static T WithPolicy<T>(Func<INetFwPolicy2, T> use)
    {
        var policy = Create<INetFwPolicy2>("HNetCfg.FwPolicy2");
        try
        {
            return use(policy);
        }
        finally
        {
            Release(policy);
        }
    }

    internal static T Create<T>(string name) =>
        (T)Activator.CreateInstance(Type.GetTypeFromProgID(name, throwOnError: true)!)!;

    internal static void Release(object? com)
    {
        if (com is not null) Marshal.ReleaseComObject(com);
    }
}
