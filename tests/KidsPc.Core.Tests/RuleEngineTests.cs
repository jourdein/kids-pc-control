namespace KidsPc.Core.Tests;

public class RuleEngineTests
{
    // 2026-12-28 is a Monday. Kuala Lumpur is UTC+8 all year.
    private static DateTimeOffset At(int day, int hour, int minute = 0) =>
        new DateTimeOffset(2026, 12, 28, hour, minute, 0, TimeSpan.FromHours(8)).AddDays(day);

    private const int Mon = 0, Tue = 1, Sat = 5, Sun = 6;

    private static Break B(DayOfWeek day, int startHour, int endHour) =>
        new(day, new TimeOnly(startHour, 0), new TimeOnly(endHour, 0));

    private static Settings With(params Break[] breaks) =>
        new("Asia/Kuala_Lumpur", breaks, [], true, [], [], "", false);

    private static readonly Settings Monday = With(B(DayOfWeek.Monday, 13, 15), B(DayOfWeek.Monday, 16, 18));

    private static readonly ControlState Idle = new(ActionKind.None, null, null, false, [], []);

    private static ControlState UnlockedUntil(DateTimeOffset until) =>
        Idle with { Action = ActionKind.Unlock, UnlockUntil = until };

    private static readonly Decision Open = new(false, LockReason.None, null);

    private static Decision Locked(LockReason reason, DateTimeOffset? until = null) => new(true, reason, until);

    [Fact]
    public void BothBreaksLock()
    {
        Assert.Equal(Open, RuleEngine.Evaluate(Monday, Idle, At(Mon, 12, 59)));
        Assert.Equal(Locked(LockReason.Break, At(Mon, 15)), RuleEngine.Evaluate(Monday, Idle, At(Mon, 13)));
        Assert.Equal(Open, RuleEngine.Evaluate(Monday, Idle, At(Mon, 15)));
        Assert.Equal(Locked(LockReason.Break, At(Mon, 18)), RuleEngine.Evaluate(Monday, Idle, At(Mon, 16, 30)));
    }

    [Fact]
    public void OvernightBreakCrossesMidnight()
    {
        var s = With(B(DayOfWeek.Monday, 21, 7));

        Assert.Equal(Locked(LockReason.Break, At(Tue, 7)), RuleEngine.Evaluate(s, Idle, At(Tue, 6, 59)));
        Assert.Equal(Open, RuleEngine.Evaluate(s, Idle, At(Tue, 7)));
    }

    [Fact]
    public void SaturdayNightRunsIntoSunday()
    {
        var s = With(B(DayOfWeek.Saturday, 21, 7));

        Assert.Equal(Locked(LockReason.Break, At(Sun, 7)), RuleEngine.Evaluate(s, Idle, At(Sun, 3)));
    }

    [Fact]
    public void OverlappingBreaksEndAtTheLaterEnd()
    {
        var s = With(B(DayOfWeek.Monday, 13, 15), B(DayOfWeek.Monday, 14, 16));

        Assert.Equal(At(Mon, 16), RuleEngine.Evaluate(s, Idle, At(Mon, 13, 30)).Until);
    }

    [Fact]
    public void TouchingBreaksAreOneBlock()
    {
        var s = With(B(DayOfWeek.Monday, 13, 15), B(DayOfWeek.Monday, 15, 16));

        Assert.Equal(Locked(LockReason.Break, At(Mon, 16)), RuleEngine.Evaluate(s, Idle, At(Mon, 13)));
        Assert.Equal(Locked(LockReason.Break, At(Mon, 16)), RuleEngine.Evaluate(s, Idle, At(Mon, 15)));
        Assert.Equal(At(7 + Mon, 13), RuleEngine.NextBreakStart(s, At(Mon, 13, 30)));
    }

    [Fact]
    public void OverlappingBreaksReturnTheNextBlockStart()
    {
        var s = With(B(DayOfWeek.Monday, 13, 15), B(DayOfWeek.Monday, 14, 16), B(DayOfWeek.Monday, 17, 18));

        Assert.Equal(At(Mon, 17), RuleEngine.NextBreakStart(s, At(Mon, 13, 30)));
    }

    [Fact]
    public void BlocksJoinAcrossMidnight()
    {
        var s = With(B(DayOfWeek.Saturday, 21, 0), B(DayOfWeek.Sunday, 0, 7));

        Assert.Equal(Locked(LockReason.Break, At(Sun, 7)), RuleEngine.Evaluate(s, Idle, At(Sat, 22)));
        Assert.Equal(At(7 + Sat, 21), RuleEngine.NextBreakStart(s, At(Sat, 22)));
    }

    [Fact]
    public void BreaksCoveringTheWholeWeekHaveNoEnd()
    {
        var s = With(Enum.GetValues<DayOfWeek>()
            .SelectMany(d => new[] { B(d, 0, 12), B(d, 12, 0) })
            .ToArray());

        Assert.Equal(Locked(LockReason.Break), RuleEngine.Evaluate(s, Idle, At(Mon, 13)));
        Assert.Null(RuleEngine.NextBreakStart(s, At(Mon, 13)));
        Assert.Null(RuleEngine.LockWithin(s, Idle, At(Mon, 13), TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public void BreakWithEqualStartAndEndIsEmpty()
    {
        var s = With(B(DayOfWeek.Monday, 13, 13));

        Assert.Equal(Open, RuleEngine.Evaluate(s, Idle, At(Mon, 13)));
        Assert.Null(RuleEngine.NextBreakStart(s, At(Mon, 12)));
    }

    [Fact]
    public void ScheduleUsesTheSettingsTimeZone()
    {
        var utc = At(Mon, 13).ToUniversalTime();

        Assert.Equal(Locked(LockReason.Break, At(Mon, 15)), RuleEngine.Evaluate(Monday, Idle, utc));
        Assert.Equal(TimeSpan.FromHours(8), RuleEngine.Evaluate(Monday, Idle, utc).Until!.Value.Offset);
    }

    [Fact]
    public void LockNowHasNoEnd()
    {
        var c = Idle with { Action = ActionKind.LockNow };

        Assert.Equal(Locked(LockReason.LockNow), RuleEngine.Evaluate(Monday, c, At(Mon, 10)));
        Assert.Equal(Locked(LockReason.LockNow), RuleEngine.Evaluate(Monday, c, At(Mon, 13, 30)));
    }

    [Fact]
    public void UnlockBeatsBreakThenBreakResumes()
    {
        var c = UnlockedUntil(At(Mon, 13, 10).AddMinutes(30));

        Assert.Equal(Open, RuleEngine.Evaluate(Monday, c, At(Mon, 13, 39)));
        Assert.Equal(Locked(LockReason.Break, At(Mon, 15)), RuleEngine.Evaluate(Monday, c, At(Mon, 13, 40)));
    }

    [Fact]
    public void UnlockBeatsAwayLock()
    {
        var c = UnlockedUntil(At(Mon, 11)) with { AwayLocked = true };

        Assert.Equal(Open, RuleEngine.Evaluate(Monday, c, At(Mon, 10, 59)));
        Assert.Equal(Locked(LockReason.Away), RuleEngine.Evaluate(Monday, c, At(Mon, 11)));
    }

    [Fact]
    public void BreakWhileAwayHasNoEnd() =>
        Assert.Equal(Locked(LockReason.Break),
            RuleEngine.Evaluate(Monday, Idle with { AwayLocked = true }, At(Mon, 13, 30)));

    [Fact]
    public void BreakWithATimerDueByItsEndHasNoEnd()
    {
        Assert.Equal(Locked(LockReason.Break),
            RuleEngine.Evaluate(Monday, Idle with { TimerAt = At(Mon, 14) }, At(Mon, 13, 30)));
        Assert.Equal(Locked(LockReason.Break),
            RuleEngine.Evaluate(Monday, Idle with { TimerAt = At(Mon, 15) }, At(Mon, 13, 30)));
        Assert.Equal(Locked(LockReason.Break, At(Mon, 15)),
            RuleEngine.Evaluate(Monday, Idle with { TimerAt = At(Mon, 15, 1) }, At(Mon, 13, 30)));
    }

    [Fact]
    public void UnlockNeedsTheUnlockActionAndAnEnd()
    {
        var lockNow = UnlockedUntil(At(Mon, 14)) with { Action = ActionKind.LockNow };
        var noEnd = Idle with { Action = ActionKind.Unlock };

        Assert.True(RuleEngine.Evaluate(Monday, lockNow, At(Mon, 13)).Locked);
        Assert.True(RuleEngine.Evaluate(Monday, noEnd, At(Mon, 13)).Locked);
    }

    [Fact]
    public void TimerLocksWithNoEnd()
    {
        var c = Idle with { TimerAt = At(Mon, 10) };

        Assert.Equal(Open, RuleEngine.Evaluate(Monday, c, At(Mon, 9, 59)));
        Assert.Equal(Locked(LockReason.Timer), RuleEngine.Evaluate(Monday, c, At(Mon, 10)));
        Assert.Equal(Locked(LockReason.Timer), RuleEngine.Evaluate(Monday, c, At(Mon, 13, 30)));
    }

    [Fact]
    public void TimerBeatsAnActiveUnlock()
    {
        var c = UnlockedUntil(At(Mon, 11)) with { TimerAt = At(Mon, 10) };

        Assert.Equal(Locked(LockReason.Timer), RuleEngine.Evaluate(Monday, c, At(Mon, 10)));
    }

    [Fact]
    public void NextBreakFromInsideABreak() =>
        Assert.Equal(At(Mon, 16), RuleEngine.NextBreakStart(Monday, At(Mon, 13, 30)));

    [Fact]
    public void NextBreakIsStrictlyAfterNow() =>
        Assert.Equal(At(Mon, 16), RuleEngine.NextBreakStart(Monday, At(Mon, 13)));

    [Fact]
    public void NextBreakCanBeAWeekAway() =>
        Assert.Equal(At(7 + Mon, 13), RuleEngine.NextBreakStart(Monday, At(Mon, 16)));

    [Fact]
    public void NextBreakWithNoBreaks() =>
        Assert.Null(RuleEngine.NextBreakStart(With(), At(Mon, 13)));

    private static DateTimeOffset? Within5(ControlState c, DateTimeOffset now) =>
        RuleEngine.LockWithin(Monday, c, now, TimeSpan.FromMinutes(5));

    [Fact]
    public void WarnsFiveMinutesBeforeBreak()
    {
        Assert.Equal(At(Mon, 13), Within5(Idle, At(Mon, 12, 55)));
        Assert.Null(Within5(Idle, At(Mon, 12, 54)));
    }

    [Fact]
    public void NoWarningWhenUnlockCoversTheBreak()
    {
        var c = UnlockedUntil(At(Mon, 13, 30));

        Assert.Null(Within5(c, At(Mon, 12, 56)));
        Assert.Equal(At(Mon, 13, 30), Within5(c, At(Mon, 13, 26)));
    }

    [Fact]
    public void WarnsBeforeAnUnlockEndsWhileAway() =>
        Assert.Equal(At(Mon, 11),
            Within5(UnlockedUntil(At(Mon, 11)) with { AwayLocked = true }, At(Mon, 10, 56)));

    [Fact]
    public void NoWarningWhenUnlockEndsOutsideABreak() =>
        Assert.Null(Within5(UnlockedUntil(At(Mon, 15, 30)), At(Mon, 15, 26)));

    [Fact]
    public void WarnsBeforeTheTimer() =>
        Assert.Equal(At(Mon, 10), Within5(Idle with { TimerAt = At(Mon, 10) }, At(Mon, 9, 56)));

    [Fact]
    public void WarnsOfTheEarliestLock() =>
        Assert.Equal(At(Mon, 12, 58), Within5(Idle with { TimerAt = At(Mon, 12, 58) }, At(Mon, 12, 56)));

    [Fact]
    public void NoWarningWhenAlreadyLocked() =>
        Assert.Null(Within5(Idle with { TimerAt = At(Mon, 13, 4) }, At(Mon, 13, 1)));

    // New York skips 02:00-03:00 on 2027-03-14 and repeats 01:00-02:00 on 2027-11-07, both Sundays.
    private static Settings NewYork(TimeOnly start, TimeOnly end) =>
        With(new Break(DayOfWeek.Sunday, start, end)) with { TimeZoneId = "America/New_York" };

    private static DateTimeOffset Spring(int hour, int minute, int offset) =>
        new(2027, 3, 14, hour, minute, 0, TimeSpan.FromHours(offset));

    private static DateTimeOffset Autumn(int hour, int minute, int offset) =>
        new(2027, 11, 7, hour, minute, 0, TimeSpan.FromHours(offset));

    [Fact]
    public void SkippedStartTimeBeginsWhenTheClockJumps()
    {
        var s = NewYork(new(2, 30), new(4, 0));

        Assert.Equal(Spring(3, 0, -4), RuleEngine.NextBreakStart(s, Spring(1, 0, -5)));
        Assert.Equal(Locked(LockReason.Break, Spring(4, 0, -4)), RuleEngine.Evaluate(s, Idle, Spring(3, 0, -4)));
    }

    [Fact]
    public void SkippedEndTimeEndsWhenTheClockJumps()
    {
        var s = NewYork(new(1, 0), new(2, 30));

        Assert.Equal(Locked(LockReason.Break, Spring(3, 0, -4)), RuleEngine.Evaluate(s, Idle, Spring(1, 30, -5)));
        Assert.Equal(Open, RuleEngine.Evaluate(s, Idle, Spring(3, 0, -4)));
    }

    [Fact]
    public void BreakInsideTheSkippedHourDoesNotLock()
    {
        var s = NewYork(new(2, 0), new(2, 30));

        Assert.Equal(Open, RuleEngine.Evaluate(s, Idle, Spring(3, 0, -4)));
        Assert.Equal(Spring(2, 0, -4).AddDays(7), RuleEngine.NextBreakStart(s, Spring(1, 0, -5)));
    }

    [Fact]
    public void RepeatedTimesLockFromTheFirstStartToTheLastEnd()
    {
        var s = NewYork(new(1, 15), new(1, 45));

        Assert.Equal(Autumn(1, 15, -4), RuleEngine.NextBreakStart(s, Autumn(0, 0, -4)));
        Assert.Equal(Locked(LockReason.Break, Autumn(1, 45, -5)), RuleEngine.Evaluate(s, Idle, Autumn(1, 30, -4)));
        Assert.Equal(Locked(LockReason.Break, Autumn(1, 45, -5)), RuleEngine.Evaluate(s, Idle, Autumn(1, 0, -5)));
        Assert.Equal(Open, RuleEngine.Evaluate(s, Idle, Autumn(1, 45, -5)));
    }
}
