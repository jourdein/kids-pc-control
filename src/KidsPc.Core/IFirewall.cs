namespace KidsPc.Core;

/// <summary>What Windows Firewall says about a rule. The numbers are those of its own interface.</summary>
/// <param name="OnlyFor">Anything that narrows the rule, such as a program, a service or a network adapter; empty if nothing does.</param>
public record FirewallRule(bool Enabled, int Direction, int Action, int Profiles, int Protocol, string? RemoteAddresses, string OnlyFor = "");

/// <summary>What <see cref="InternetRuleKeeper"/> needs Windows Firewall to do. Any call may throw.</summary>
public interface IFirewall
{
    /// <summary>Every rule with that name: Windows allows several.</summary>
    IReadOnlyList<FirewallRule> Rules(string name);

    /// <summary>Adds a rule, next to any that has the same name.</summary>
    void Add(string name, FirewallRule rule);

    /// <summary>Renames every rule with that name. They stay in force.</summary>
    void Rename(string name, string newName);

    /// <summary>Removes one rule with that name; which one is up to Windows.</summary>
    void Remove(string name);

    /// <summary>The networks in use now for which the firewall is turned off, or null if there are none.</summary>
    string? TurnedOffFor();
}
