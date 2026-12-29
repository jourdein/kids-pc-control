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
    [InlineData(GuardResult.NeverInFront, CoverExit.Ended, CoverExit.Failed)]
    [InlineData(GuardResult.NeverInFront, CoverExit.Failed, CoverExit.Failed)]
    [InlineData(GuardResult.NeverInFront, CoverExit.NotShown, CoverExit.NotShown)]
    [InlineData(GuardResult.NeverInFront, CoverExit.Hung, CoverExit.Hung)]
    [InlineData(GuardResult.NeverInFront, 0xE0434352, CoverExit.Failed)]
    [InlineData(GuardResult.NeverInFront, null, CoverExit.Failed)]
    [InlineData(GuardResult.WasInFront, CoverExit.Ended, CoverExit.Ended)]
    [InlineData(GuardResult.WasInFront, CoverExit.Failed, CoverExit.Failed)]
    [InlineData(GuardResult.WasInFront, CoverExit.NotShown, CoverExit.NotShown)] // Ready, but never answered.
    [InlineData(GuardResult.WasInFront, CoverExit.Hung, CoverExit.Hung)]
    [InlineData(GuardResult.WasInFront, 0xE0434352, CoverExit.Failed)]
    [InlineData(GuardResult.WasInFront, null, CoverExit.Failed)]
    [InlineData(GuardResult.KeptBehind, CoverExit.Ended, CoverExit.NotInFront)]
    [InlineData(GuardResult.KeptBehind, CoverExit.Failed, CoverExit.NotInFront)]
    [InlineData(GuardResult.KeptBehind, CoverExit.NotShown, CoverExit.NotInFront)]
    [InlineData(GuardResult.KeptBehind, CoverExit.Hung, CoverExit.NotInFront)]
    [InlineData(GuardResult.KeptBehind, 0xE0434352, CoverExit.NotInFront)]
    [InlineData(GuardResult.KeptBehind, null, CoverExit.NotInFront)]
    public void ExitCodeSaysWhatWentWrong(GuardResult guarded, uint? workerExit, uint code)
    {
        Assert.Equal(code, CoverExit.From(ready: true, guarded, workerExit));

        // Without windows nothing was shown, whatever else happened.
        Assert.Equal(CoverExit.NotShown, CoverExit.From(ready: false, guarded, workerExit));
    }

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
