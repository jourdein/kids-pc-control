using System.Security.Cryptography;

namespace KidsPc.Core.Tests;

public class PinHasherTests
{
    [Fact]
    public void HashIsSaltedAndVerifies()
    {
        var first = PinHasher.Hash("123456");
        var second = PinHasher.Hash("123456");

        Assert.NotEqual(first, second);
        Assert.True(PinHasher.Verify("123456", first));
        Assert.True(PinHasher.Verify("123456", second));
        Assert.False(PinHasher.Verify("654321", first));
    }

    [Fact]
    public void HashStoresTheIterationCountAndSalt()
    {
        var parts = PinHasher.Hash("123456").Split('$');

        Assert.Equal(["pbkdf2-sha256", "600000"], parts[..2]);
        Assert.Equal(16, Convert.FromBase64String(parts[2]).Length);
        Assert.Equal(32, Convert.FromBase64String(parts[3]).Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12345a")]
    [InlineData(" 12345")]
    [InlineData("١٢٣٤٥٦")] // Arabic-Indic digits
    public void OnlySixAsciiDigitsCanBeHashed(string pin)
    {
        var error = Assert.Throws<ArgumentException>(() => PinHasher.Hash(pin));

        if (pin.Length > 0)
            Assert.DoesNotContain(pin, error.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("pbkdf2-sha256$0$AAAA$AAAA")]
    [InlineData("pbkdf2-sha256$600000$!!$!!")]
    [InlineData("pbkdf2-sha256$600000$AAAAAAAAAAAAAAAAAAAAAA==$")]
    public void DamagedHashNeverVerifies(string hash) => Assert.False(PinHasher.Verify("123456", hash));

    [Theory]
    [InlineData("abc")]
    [InlineData("1234567")]
    public void OnlySixAsciiDigitsCanVerify(string pin)
    {
        // A hash that really is of this PIN, which Hash itself would refuse to make.
        var salt = new byte[16];
        var derived = Rfc2898DeriveBytes.Pbkdf2(pin, salt, 1, HashAlgorithmName.SHA256, 32);
        var hash = $"pbkdf2-sha256$1${Convert.ToBase64String(salt)}${Convert.ToBase64String(derived)}";

        Assert.False(PinHasher.Verify(pin, hash));
    }

    [Fact]
    public void MissingPinDoesNotVerify() =>
        Assert.False(PinHasher.Verify(null!, PinHasher.Hash("123456")));
}
