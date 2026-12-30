using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace KidsPc.Core;

/// <summary>Reads a firewall rule's list of addresses, which Windows may give back in another spelling.</summary>
public static class AddressRanges
{
    /// <summary>
    /// The addresses as sorted ranges that neither overlap nor touch, so that equal lists mean the same
    /// addresses. Null if any of the text is something else, such as "*" or "LocalSubnet".
    /// </summary>
    public static IReadOnlyList<(bool IPv6, UInt128 First, UInt128 Last)>? Parse(string? text)
    {
        var ranges = new List<(bool IPv6, UInt128 First, UInt128 Last)>();
        foreach (var part in (text ?? "").Split(',', StringSplitOptions.TrimEntries))
        {
            if (ParseOne(part) is not { } range)
                return null;
            ranges.Add(range);
        }
        ranges.Sort();

        var merged = new List<(bool IPv6, UInt128 First, UInt128 Last)>();
        foreach (var range in ranges)
        {
            if (merged.Count > 0 && merged[^1] is var last && last.IPv6 == range.IPv6
                && (range.First <= last.Last || range.First - last.Last == 1))
                merged[^1] = last with { Last = UInt128.Max(last.Last, range.Last) };
            else
                merged.Add(range);
        }
        return merged;
    }

    /// <summary>An address, "first-last", "address/prefix length" or "address/mask".</summary>
    private static (bool IPv6, UInt128 First, UInt128 Last)? ParseOne(string text)
    {
        if (text.Split('-') is [var from, var to])
            return Value(from) is { } first && Value(to) is { } last && first.IPv6 == last.IPv6 && first.Number <= last.Number
                ? (first.IPv6, first.Number, last.Number)
                : null;

        var parts = text.Split('/');
        if (parts.Length > 2 || Value(parts[0]) is not { } address)
            return null;
        if (parts.Length == 1)
            return (address.IPv6, address.Number, address.Number);
        return HostBits(parts[1], address.IPv6) is { } host
            ? (address.IPv6, address.Number & ~host, address.Number | host)
            : null;
    }

    /// <summary>The bits that differ within a subnet, or null if the text is no prefix length or mask.</summary>
    private static UInt128? HostBits(string text, bool ipv6)
    {
        var size = ipv6 ? 128 : 32;
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var length))
            return length > size ? null : length == 0 && ipv6 ? UInt128.MaxValue : (UInt128.One << (size - length)) - 1;
        if (ipv6 || Value(text) is not { IPv6: false } mask)
            return null;
        var host = uint.MaxValue - mask.Number;
        return (host & (host + 1)) == 0 ? host : null;
    }

    private static (bool IPv6, UInt128 Number)? Value(string text)
    {
        if (!IPAddress.TryParse(text, out var address))
            return null;
        var number = UInt128.Zero;
        foreach (var b in address.GetAddressBytes())
            number = (number << 8) | b;
        return (address.AddressFamily == AddressFamily.InterNetworkV6, number);
    }
}
