using System.Net;

namespace KidsPc.Core;

/// <summary>Where the control page is.</summary>
public static class PageAddress
{
    public const int Port = 8443;

    /// <summary>The name of the firewall rule that lets the home network in.</summary>
    public const string RuleName = "KidsPc Control Page";

    public static string Url(IPAddress address) => $"https://{address}:{Port}";

    /// <summary>The PC's address at home, or else on a network whose router answers, or on any with a router.</summary>
    /// <param name="networks">The PC's own address on each network, and the router's MAC address if it answers.</param>
    public static IPAddress? Choose(IReadOnlyList<(IPAddress Own, string? RouterMac)> networks, string[] homeMacs) => networks
        .Where(n => !n.Own.Equals(IPAddress.Any))
        .OrderByDescending(n => HomeCheck.IsSetUp(homeMacs) && HomeCheck.AtHome(homeMacs, [n.RouterMac]))
        .ThenByDescending(n => n.RouterMac is not null)
        .Select(n => n.Own)
        .FirstOrDefault();
}
