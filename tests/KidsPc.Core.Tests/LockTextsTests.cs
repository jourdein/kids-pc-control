using System.Globalization;

namespace KidsPc.Core.Tests;

public class LockTextsTests
{
    private static readonly Break Afternoon = new(DayOfWeek.Monday, new(13, 0), new(15, 0));

    private static DateTimeOffset At(int hour, int minute = 0) =>
        new(2026, 12, 28, hour, minute, 0, TimeSpan.FromHours(8));

    // In UTC, as the service's clock gives it.
    private static CoverView View(Decision decision, DateTimeOffset? pausedUntil = null) =>
        LockTexts.ForLock(TestPc.Settings, decision, pausedUntil?.ToUniversalTime());

    [Fact]
    public void BreakShowsWhenItEnds() =>
        Assert.Equal(new CoverView("Break time", "Back at 3:00pm", null),
            View(new(true, LockReason.Break, At(15).ToUniversalTime())));

    [Fact]
    public void BreakWithNoEndAsksForAParent() =>
        Assert.Equal(new CoverView("Break time", "Ask a parent to unlock", null),
            View(new(true, LockReason.Break, null)));

    [Theory]
    [InlineData(LockReason.LockNow)]
    [InlineData(LockReason.Timer)]
    public void LockNowAndTimerAskForAParent(LockReason reason) =>
        Assert.Equal(new CoverView("Time to stop", "Ask a parent to unlock", null), View(new(true, reason, null)));

    [Fact]
    public void AwaySaysHowToUnlock() =>
        Assert.Equal(new CoverView("Not on home Wi-Fi", "Reconnect to unlock", null),
            View(new(true, LockReason.Away, null)));

    [Fact]
    public void PauseIsGivenInTheSettingsTimeZone()
    {
        var paused = View(new(true, LockReason.LockNow, null), At(15, 5)).PinPausedUntil;

        Assert.Equal("Try again at 3:05pm", LockTexts.PausedUntil(paused!.Value));
    }

    [Fact]
    public void DamagedSettingsShowNoPinBox() =>
        Assert.Equal(
            new CoverView("Settings damaged. Sign in as the parent to repair.", null, null, CanEnterPin: false),
            LockTexts.Damaged);

    [Theory]
    [InlineData(PinOutcome.Unlocked, "")]
    [InlineData(PinOutcome.Wrong, "Wrong PIN")]
    [InlineData(PinOutcome.TryAgain, "Try again")]
    public void RepliesHaveATextEach(PinOutcome outcome, string text) =>
        Assert.Equal(text, LockTexts.ForReply(new(outcome, null)));

    [Fact]
    public void PausedReplySaysUntilWhen() =>
        Assert.Equal("Try again at 3:05pm", LockTexts.ForReply(new(PinOutcome.Paused, At(15, 5))));

    [Theory]
    [InlineData(0, 5, "12:05am")]
    [InlineData(12, 0, "12:00pm")]
    [InlineData(9, 30, "9:30am")]
    public void TimesLookTheSameInEveryLanguage(int hour, int minute, string text)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            foreach (var language in new[] { "ar-SA", "ms-MY", "zh-CN", "fi-FI" })
            {
                CultureInfo.CurrentCulture = new(language);
                Assert.Equal($"Try again at {text}", LockTexts.PausedUntil(At(hour, minute)));
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void NoWarningMoreThanFiveMinutesAhead() =>
        Assert.Null(Warning(At(12, 54), TestPc.Settings with { Breaks = [Afternoon] }, TestPc.Idle));

    [Fact]
    public void BreakWarningSaysWhenItEnds()
    {
        var warning = Warning(At(12, 55), TestPc.Settings with { Breaks = [Afternoon] }, TestPc.Idle);

        Assert.Equal(new(At(13), "Break time in 5 minutes. Save your game.", "Back at 3:00pm"), warning);
    }

    [Fact]
    public void WarningForABreakWithNoEndSaysNothingMore()
    {
        var warning = Warning(At(12, 55), TestPc.Settings with { Breaks = [Afternoon] },
            TestPc.Idle with { TimerAt = At(14) });

        Assert.Equal("Break time in 5 minutes. Save your game.", warning!.Text);
        Assert.Null(warning.BackAt);
    }

    [Theory]
    [InlineData(300, "5 minutes")]
    [InlineData(241, "5 minutes")]
    [InlineData(120, "2 minutes")]
    [InlineData(61, "2 minutes")]
    [InlineData(60, "1 minute")]
    [InlineData(1, "1 minute")]
    public void WarningRoundsTheMinutesLeftUp(int seconds, string text)
    {
        var warning = Warning(At(10), TestPc.Settings, TestPc.Idle with { TimerAt = At(10).AddSeconds(seconds) });

        Assert.Equal(new(At(10).AddSeconds(seconds), $"Locking in {text}. Save your game.", null), warning);
    }

    private static Warning? Warning(DateTimeOffset now, Settings s, ControlState c) =>
        LockTexts.WarningFor(new(s, c, RuleEngine.Evaluate(s, c, now), now));
}
