namespace KidsPc.Core;

public static class TimeZones
{
    /// <summary>
    /// The IANA name of a time zone, which the control page needs. One Windows name covers several countries, so
    /// the region picks among them. Null if there is none.
    /// </summary>
    /// <param name="region">Two letters, such as MY, or empty.</param>
    public static string? ToIana(string id, string region)
    {
        if (region.Length > 0 && TimeZoneInfo.TryConvertWindowsIdToIanaId(id, region, out var local))
            return local;
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana))
            return iana;
        return TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out _) ? id : null;
    }
}
