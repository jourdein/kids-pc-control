using Microsoft.Extensions.Time.Testing;

namespace KidsPc.Core.Tests;

public class CoverRulesTests
{
    [Theory]
    [InlineData("Default", true, true)]
    [InlineData("Default", false, true)]
    [InlineData("Desktop 2", true, true)]
    [InlineData("Screen-saver", true, true)]
    [InlineData("", true, true)]
    [InlineData("Desktop 2", false, false)]
    [InlineData("KidsPcLock", true, false)]
    [InlineData("Winlogon", true, false)]
    [InlineData(null, true, false)]
    public void EveryNamedDesktopButTheSecureOneIsCovered(string? active, bool sessionActive, bool covered) =>
        Assert.Equal(covered, DesktopRules.ShouldShowLock(active, sessionActive));

    [Theory]
    [InlineData("Default", ReleaseStep.Done)]
    [InlineData("Winlogon", ReleaseStep.Wait)]
    [InlineData("KidsPcLock", ReleaseStep.Switch)]
    [InlineData("Screen-saver", ReleaseStep.Switch)]
    [InlineData(null, ReleaseStep.Switch)]
    public void ReleaseNeverDismissesTheSignInScreen(string? active, ReleaseStep step) =>
        Assert.Equal(step, DesktopRules.NextRelease(active));

    [Theory]
    [InlineData("KidsPcLock", "Default", true, true)]
    [InlineData("KidsPcLock", null, true, true)]
    [InlineData("KidsPcLock", "KidsPcLock", true, false)]
    [InlineData("KidsPcLock", "KidsPcLock", false, true)]
    [InlineData("Winlogon", "KidsPcLock", false, false)]
    [InlineData("Default", null, false, false)]
    public void KeyboardIsTakenWhenTheLockAppearsOrLosesIt(string? active, string? previous, bool hasForeground,
        bool taken) => Assert.Equal(taken, DesktopRules.ShouldTakeKeyboard(active, previous, hasForeground));

    [Theory]
    [InlineData("Default", "Default", true)]
    [InlineData("Default", "Winlogon", true)]
    [InlineData("Default", "KidsPcLock", false)]
    [InlineData("Default", null, false)]
    [InlineData("KidsPcLock", "KidsPcLock", false)]
    public void MessagesOnlyShowOnTheNormalDesktop(string? own, string? active, bool shown) =>
        Assert.Equal(shown, DesktopRules.CanShowMessage(own, active));

    [Fact]
    public void SilenceEndsAfterTheLimit()
    {
        var clock = new FakeTimeProvider();
        var silence = new SilenceLimit(clock, TimeSpan.FromMinutes(2));

        Assert.False(Watch(silence, clock, seconds: 119));
        silence.Heard();
        Assert.False(Watch(silence, clock, seconds: 119));
        Assert.True(Watch(silence, clock, seconds: 1));
    }

    [Fact]
    public void SleepingIsNotSilence()
    {
        var clock = new FakeTimeProvider();
        var silence = new SilenceLimit(clock, TimeSpan.FromMinutes(2));
        silence.IsOver();

        clock.Advance(TimeSpan.FromHours(8));

        Assert.False(silence.IsOver());
    }

    private static bool Watch(SilenceLimit silence, FakeTimeProvider clock, int seconds)
    {
        var over = false;
        for (var i = 0; i < seconds; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            over = silence.IsOver();
        }
        return over;
    }
}
