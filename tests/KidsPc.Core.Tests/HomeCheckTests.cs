using System.Diagnostics;

namespace KidsPc.Core.Tests;

public class HomeCheckTests
{
    private const string Home = "02:00:00:AA:BB:01";
    private const string Other = "02:00:00:AA:BB:02";

    [Theory]
    [InlineData("02:00:00:aa:bb:01")]
    [InlineData("02-00-00-AA-BB-01")]
    [InlineData("0200.00aa.bb01")]
    [InlineData(" 020000AAbb01 ")]
    public void MacsMatchHoweverTheyAreWritten(string written)
    {
        Assert.Equal("020000AABB01", HomeCheck.NormaliseMac(written));
        Assert.True(HomeCheck.AtHome([written], [Home]));
        Assert.True(HomeCheck.AtHome([Home], [written]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("02:00:00:AA:BB")]
    [InlineData("02:00:00:AA:BB:01:02")]
    [InlineData("02:00:00:AA:BB:0G")]
    [InlineData("00:00:00:00:00:00")]
    public void OtherTextIsNoMac(string? text) => Assert.Null(HomeCheck.NormaliseMac(text));

    [Fact]
    public void AnyMatchIsHome()
    {
        Assert.True(HomeCheck.AtHome([Other, Home], [null, "junk", Home]));
        Assert.False(HomeCheck.AtHome([Home], [Other]));
        Assert.False(HomeCheck.AtHome([Home], [null]));
        Assert.False(HomeCheck.AtHome([Home], []));
        Assert.False(HomeCheck.AtHome([Home, "junk"], ["junk"]));
    }

    [Fact]
    public void WithoutASavedGatewayItIsAlwaysHome()
    {
        foreach (var saved in new string[][] { [], [""], ["junk"] })
        {
            Assert.False(HomeCheck.IsSetUp(saved));
            Assert.True(HomeCheck.AtHome(saved, [Other]));
        }
        Assert.True(HomeCheck.IsSetUp(["junk", Home]));
    }

    [Fact]
    public void GatewaysAreAskedAtTheSameTime()
    {
        using var all = new Barrier(5);

        var answers = HomeCheck.Ask(Enumerable.Range(0, 5), i => all.SignalAndWait(TimeSpan.FromSeconds(20)) ? $"{i}" : null,
            TimeSpan.FromSeconds(30));

        Assert.Equal(Enumerable.Range(0, 5).Select(i => (i, (string?)$"{i}")), answers);
    }

    [Fact]
    public void OneThatNeverAnswersIsLeftBehind()
    {
        using var never = new ManualResetEventSlim();
        var start = Stopwatch.GetTimestamp();

        var answers = HomeCheck.Ask([1, 2], i =>
        {
            if (i == 1) never.Wait();
            return Home;
        }, TimeSpan.FromSeconds(1));

        Assert.Equal([(1, null), (2, Home)], answers);
        Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(15));
        never.Set();
    }

    [Fact]
    public void NoGatewaysIsNoAnswer() => Assert.Empty(HomeCheck.Ask(Array.Empty<int>(), _ => Home, TimeSpan.FromSeconds(1)));
}
