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
}
