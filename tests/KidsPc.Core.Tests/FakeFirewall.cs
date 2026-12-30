namespace KidsPc.Core.Tests;

/// <summary>Stands in for Windows Firewall, which allows several rules with one name.</summary>
internal sealed class FakeFirewall : IFirewall
{
    internal List<(string Name, FirewallRule Rule)> All { get; } = [];

    /// <summary>What was changed, in order.</summary>
    internal List<string> Changes { get; } = [];
    internal int Reads { get; private set; }

    /// <summary>How Windows spells the addresses when it gives them back.</summary>
    internal Func<string, string> Spell { get; set; } = s => s;

    /// <summary>Called with the name of the member, to throw where the test wants it.</summary>
    internal Action<string> Fail { get; set; } = _ => { };

    /// <summary>Set once the internet must stay off: every change then checks that some rule still does that.</summary>
    internal bool NoGapAllowed { get; set; }

    internal string? OffFor { get; set; }

    internal IEnumerable<FirewallRule> Named(string name) => All.Where(r => r.Name == name).Select(r => r.Rule);

    public IReadOnlyList<FirewallRule> Rules(string name)
    {
        Fail(nameof(Rules));
        Reads++;
        return [.. Named(name).Select(r => r with { RemoteAddresses = Spell(r.RemoteAddresses!) })];
    }

    public void Add(string name, FirewallRule rule)
    {
        Fail(nameof(Add));
        All.Add((name, rule));
        Note($"add {name}");
    }

    public void Rename(string name, string newName)
    {
        Fail(nameof(Rename));
        for (var i = 0; i < All.Count; i++)
            if (All[i].Name == name)
                All[i] = (newName, All[i].Rule);
        Note($"rename {name}");
    }

    public void Remove(string name)
    {
        Fail(nameof(Remove));
        if (All.FindIndex(r => r.Name == name) is >= 0 and var i)
            All.RemoveAt(i);
        Note($"remove {name}");
    }

    public string? TurnedOffFor() => OffFor;

    private void Note(string change)
    {
        Changes.Add(change);
        if (NoGapAllowed)
            Assert.Contains(All, r => r.Name.StartsWith(InternetRule.Name) && r.Rule.Enabled);
    }
}
