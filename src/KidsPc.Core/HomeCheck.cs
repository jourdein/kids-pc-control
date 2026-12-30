namespace KidsPc.Core;

/// <summary>Tells the home network by the MAC address of its gateway, which is the router.</summary>
public static class HomeCheck
{
    private const int MacDigits = 12;

    /// <summary>Whether the home network has been recorded. Without that, no network is the wrong one.</summary>
    public static bool IsSetUp(string[] homeMacs) => homeMacs.Any(m => NormaliseMac(m) is not null);

    /// <summary>True if any gateway is one of home's, or if the check is not set up.</summary>
    /// <param name="currentMacs">The gateways that answer now. Null is one that does not.</param>
    public static bool AtHome(string[] homeMacs, IEnumerable<string?> currentMacs)
    {
        if (!IsSetUp(homeMacs))
            return true;
        var home = homeMacs.Select(NormaliseMac).ToHashSet();
        return currentMacs.Select(NormaliseMac).Any(m => m is not null && home.Contains(m));
    }

    /// <summary>The 12 digits in capitals, or null if it is not a MAC address or is all zeros.</summary>
    public static string? NormaliseMac(string? mac)
    {
        var digits = string.Concat((mac ?? "").Where(c => c is not (':' or '-' or '.') && !char.IsWhiteSpace(c)))
            .ToUpperInvariant();
        return digits.Length == MacDigits && digits.All(char.IsAsciiHexDigit) && digits.Any(c => c != '0') ? digits : null;
    }

    /// <summary>
    /// Asks all gateways at the same time, because one that is not there can take seconds. One that has not
    /// answered within the limit counts as not answering.
    /// </summary>
    public static IReadOnlyList<(T Gateway, string? Mac)> Ask<T>(IEnumerable<T> gateways, Func<T, string?> ask, TimeSpan limit)
    {
        var asked = gateways.Select(g => (Gateway: g, Answer: Task.Factory.StartNew(() => ask(g),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default))).ToList();
        Task.WaitAll([.. asked.Select(a => a.Answer)], limit);
        return [.. asked.Select(a => (a.Gateway, a.Answer.IsCompletedSuccessfully ? a.Answer.Result : null))];
    }
}
