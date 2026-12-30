using Microsoft.Extensions.Time.Testing;

namespace KidsPc.Core.Tests;

public class DesktopLooksTests
{
    private readonly FakeTimeProvider _clock = new();

    [Fact]
    public void CountsEachDesktopAndTheLongestGap()
    {
        var looks = new DesktopLooks(_clock);
        foreach (var (wait, name) in new[] { (0, "Default"), (500, "KidsPcLock"), (2500, "Winlogon"), (500, "KidsPcLock"), (500, null) })
        {
            _clock.Advance(TimeSpan.FromMilliseconds(wait));
            looks.Note(name);
        }

        Assert.Equal("Default 1, KidsPcLock 2, Winlogon 1, unknown 1; longest gap 2.5 s", looks.ToString());
    }

    [Fact]
    public void NoLooksIsSaid() => Assert.Equal("none", new DesktopLooks(_clock).ToString());
}
