using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using KidsPc.Core;
using static KidsPc.Service.NativeMethods;

namespace KidsPc.Service;

/// <summary>A router this PC is connected to.</summary>
/// <param name="Source">This PC's address on the same adapter, which picks the adapter to ask on.</param>
internal sealed record Gateway(string Adapter, IPAddress Address, IPAddress Source);

/// <summary>Finds the default gateways and their MAC addresses, which tell one network from another.</summary>
internal static class GatewayProbe
{
    private const int MacLength = 6;

    // Together with the 10 seconds between probes, well within the 30 that HomeMonitor allows.
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(8);

    /// <summary>The MAC addresses of the gateways that answer. Throws if Windows will not list the adapters.</summary>
    public static string[] CurrentMacs() => [.. Ask().Select(g => g.Mac).OfType<string>()];

    /// <summary>Every gateway, with null for one that does not answer.</summary>
    public static IReadOnlyList<(Gateway Gateway, string? Mac)> Ask() => HomeCheck.Ask(Gateways(), Mac, AnswerLimit);

    /// <summary>This PC's own address, at home if it is there. Null without a network.</summary>
    public static IPAddress? OwnAddress(string[] homeMacs) =>
        PageAddress.Choose([.. Ask().Select(g => (g.Gateway.Source, g.Mac))], homeMacs);

    private static List<Gateway> Gateways()
    {
        var gateways = new List<Gateway>();
        foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up) continue;
            IPInterfaceProperties ip = adapter.GetIPProperties();
            IPAddress source = ip.UnicastAddresses.Select(a => a.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork, IPAddress.Any);
            gateways.AddRange(ip.GatewayAddresses.Select(g => g.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any))
                .Select(a => new Gateway(adapter.Name, a, source)));
        }
        return [.. gateways.Distinct()];
    }

    /// <summary>Any error means there is no answer: what matters is whether home's gateway is there.</summary>
    private static string? Mac(Gateway gateway)
    {
        var mac = new byte[2 * sizeof(uint)]; // As SendARP asks for, though it fills only the first 6 bytes.
        uint length = MacLength;
        return SendARP(Number(gateway.Address), Number(gateway.Source), mac, ref length) == 0 && length == MacLength
            ? BitConverter.ToString(mac, 0, MacLength)
            : null;
    }

    /// <summary>The bytes as they are, which is network byte order.</summary>
    private static uint Number(IPAddress address) => BitConverter.ToUInt32(address.GetAddressBytes());
}
