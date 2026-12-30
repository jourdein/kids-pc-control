using System.Security.Cryptography;

namespace KidsPc.Core;

/// <summary>Salted, deliberately slow hashes of the parent PIN, as "pbkdf2-sha256$iterations$salt$hash".</summary>
public static class PinHasher
{
    private const string Scheme = "pbkdf2-sha256";
    private const int Iterations = 600_000;
    private const int SaltLength = 16;
    private const int HashLength = 32;

    public static string Hash(string pin)
    {
        CheckFormat(pin);
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var hash = Derive(pin, salt, Iterations);
        return $"{Scheme}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string pin, string hash)
    {
        if (!IsPin(pin))
            return false;

        var parts = hash.Split('$');
        if (parts.Length != 4 || parts[0] != Scheme || !int.TryParse(parts[1], out var iterations) || iterations < 1)
            return false;

        byte[] salt, expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        return expected.Length == HashLength
            && CryptographicOperations.FixedTimeEquals(Derive(pin, salt, iterations), expected);
    }

    /// <summary>Throws unless the PIN is exactly 6 ASCII digits. The message never contains the PIN.</summary>
    internal static void CheckFormat(string pin)
    {
        if (!IsPin(pin))
            throw new ArgumentException("A PIN must be exactly 6 digits.", nameof(pin));
    }

    internal static bool IsPin(string? pin) => pin is { Length: 6 } && pin.All(char.IsAsciiDigit);

    private static byte[] Derive(string pin, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, salt, iterations, HashAlgorithmName.SHA256, HashLength);
}
