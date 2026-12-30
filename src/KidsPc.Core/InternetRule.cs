namespace KidsPc.Core;

/// <summary>The firewall rule that turns the internet off and leaves the home network reachable.</summary>
public static class InternetRule
{
    public const string Name = "KidsPc Internet Off";
    public const string TrialName = "KidsPc Trial Internet Off";

    /// <summary>What a rule is called while it is being replaced, so that it stays in force until the new one is there.</summary>
    public static string OldName(string name) => $"{name} (old)";

    private const int Outbound = 2;
    private const int Block = 0;
    private const int AnyProtocol = 256;
    private const int AllProfiles = 0x7FFFFFFF;

    // Domain, private and public. Windows may give back only these bits.
    private const int KnownProfiles = 7;

    // Every public address. The last two lead to IPv4 addresses on networks that only have IPv6 (NAT64).
    private const string PublicAddresses =
        "1.0.0.0-9.255.255.255,11.0.0.0-126.255.255.255,128.0.0.0-169.253.255.255,"
        + "169.255.0.0-172.15.255.255,172.32.0.0-192.167.255.255,192.169.0.0-223.255.255.255,"
        + "2000::/3,64:ff9b::/96,64:ff9b:1::/48";

    public static readonly FirewallRule Wanted = new(true, Outbound, Block, AllProfiles, AnyProtocol, PublicAddresses);

    private static readonly IReadOnlyList<(bool, UInt128, UInt128)> WantedAddresses = AddressRanges.Parse(PublicAddresses)!;

    /// <summary>Whether a rule does the same as <see cref="Wanted"/>, however Windows spells it.</summary>
    public static bool IsRight(FirewallRule rule) =>
        rule is { Enabled: true, Direction: Outbound, Action: Block, Protocol: AnyProtocol, OnlyFor: "" }
        && (rule.Profiles & KnownProfiles) == KnownProfiles
        && AddressRanges.Parse(rule.RemoteAddresses) is { } addresses
        && addresses.SequenceEqual(WantedAddresses);
}
