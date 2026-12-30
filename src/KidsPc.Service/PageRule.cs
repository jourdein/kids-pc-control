using KidsPc.Core;

namespace KidsPc.Service;

/// <summary>
/// The firewall rule that lets the home network reach the control page. It is for the service's program only, so
/// that no program of the kids' can take the port and catch the PIN from a phone.
/// </summary>
internal static class PageRule
{
    private const int Inbound = 1;
    private const int Allow = 1;
    private const int Tcp = 6;
    private const int AllProfiles = 0x7FFFFFFF;

    public static void Add(string program)
    {
        Remove();
        InternetSwitch.WithPolicy(policy =>
        {
            INetFwRules rules = policy.Rules;
            INetFwRule? rule = null;
            try
            {
                rule = InternetSwitch.Create<INetFwRule>("HNetCfg.FWRule");
                rule.Name = PageAddress.RuleName;
                rule.Description = "Lets phones on the home network open the KidsPc control page.";
                rule.ApplicationName = program;
                rule.Protocol = Tcp; // Before the port, which Windows refuses without a protocol.
                rule.LocalPorts = PageAddress.Port.ToString();
                rule.RemoteAddresses = "LocalSubnet";
                rule.Direction = Inbound;
                rule.Profiles = AllProfiles;
                rule.EdgeTraversal = false;
                rule.Action = Allow;
                rule.Enabled = true;
                rules.Add(rule);
                return true;
            }
            finally
            {
                InternetSwitch.Release(rule);
                InternetSwitch.Release(rules);
            }
        });
    }

    public static void Remove()
    {
        var firewall = new InternetSwitch();
        for (int count = firewall.Rules(PageAddress.RuleName).Count; count > 0; count--)
            firewall.Remove(PageAddress.RuleName);
        if (firewall.Rules(PageAddress.RuleName).Count > 0)
            throw new InvalidOperationException($"Windows Firewall kept the rule {PageAddress.RuleName}.");
    }
}
