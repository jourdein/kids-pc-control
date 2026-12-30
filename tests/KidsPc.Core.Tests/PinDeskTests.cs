namespace KidsPc.Core.Tests;

public sealed class PinDeskTests : IDisposable
{
    private readonly TestPc _pc = new();
    private readonly LogFile _log;

    public PinDeskTests() => _log = new(Path.Combine(_pc.Folder, "test.log"));

    public void Dispose() => _pc.Dispose();

    private PinReply Try(Controller? c, string pin, int? minutes = 15) =>
        PinDesk.Try(c, new(pin, minutes), _log);

    private Controller Locked()
    {
        var c = _pc.Install();
        c.LockNow();
        return c;
    }

    /// <summary>A folder in the way of the temporary file makes every save fail.</summary>
    private void BreakSaving() => Directory.CreateDirectory(_pc.StateFile + ".tmp");

    private string Log => File.Exists(_log.FilePath) ? File.ReadAllText(_log.FilePath) : "";

    [Theory]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(60)]
    public void RightPinUnlocksForThatLong(int minutes)
    {
        var c = Locked();

        Assert.Equal(new(PinOutcome.Unlocked, null), Try(c, TestPc.Pin, minutes));

        Assert.False(c.Current.Locked);
        Assert.Equal(TestPc.Start.AddMinutes(minutes), c.State.UnlockUntil);
    }

    [Fact]
    public void NoMinutesUnlocksUntilTheNextBreak()
    {
        var c = _pc.Install(new Break(DayOfWeek.Monday, new(9, 0), new(11, 0)),
            new Break(DayOfWeek.Monday, new(13, 0), new(15, 0)));

        Assert.Equal(PinOutcome.Unlocked, Try(c, TestPc.Pin, null).Outcome);

        Assert.Equal(TestPc.Start.AddHours(3), c.State.UnlockUntil);
    }

    [Fact]
    public void WrongPinStaysLockedAndTheFifthPauses()
    {
        var c = Locked();
        for (var i = 0; i < 4; i++)
            Assert.Equal(new(PinOutcome.Wrong, null), Try(c, TestPc.WrongPin));

        var paused = new PinReply(PinOutcome.Paused, TestPc.Start.AddMinutes(5));
        Assert.Equal(paused, Try(c, TestPc.WrongPin));
        Assert.Equal(paused, Try(c, TestPc.Pin));
        Assert.Equal(TimeSpan.FromHours(8), Try(c, TestPc.Pin).PausedUntil!.Value.Offset);
        Assert.True(c.Current.Locked);
    }

    [Fact]
    public void WrongPinsAndThePauseAreLoggedWithoutThePin()
    {
        var c = Locked();
        Try(c, TestPc.WrongPin);
        Assert.Contains("Wrong PIN at the PC", Log);
        Assert.DoesNotContain("paused", Log);

        for (var i = 0; i < 6; i++) // The fifth starts the pause. Tries during it are not logged.
            Try(c, TestPc.WrongPin);

        Assert.Equal(5, Log.Split("Wrong PIN at the PC").Length - 1);
        Assert.Equal(1, Log.Split("paused until 10:05").Length - 1);
        Assert.DoesNotContain(TestPc.WrongPin, Log);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-15)]
    [InlineData(45)]
    [InlineData(1440)]
    public void OtherLengthsAreRefusedBeforeThePinIsChecked(int minutes)
    {
        var c = Locked();

        Assert.Equal(PinOutcome.TryAgain, Try(c, TestPc.WrongPin, minutes).Outcome);

        Assert.Empty(c.State.PinFailures);
        Assert.True(c.Current.Locked);
    }

    [Fact]
    public void FailureToCheckIsNotAWrongPin()
    {
        var c = Locked();
        BreakSaving();

        Assert.Equal(new(PinOutcome.TryAgain, null), Try(c, TestPc.WrongPin));
    }

    [Fact]
    public void RightPinUnlocksEvenIfItCannotBeSaved()
    {
        var c = Locked();
        BreakSaving();

        Assert.Equal(PinOutcome.Unlocked, Try(c, TestPc.Pin).Outcome);

        Assert.False(c.Current.Locked);
        Assert.Contains("unlock", Log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(TestPc.Pin, Log);
    }

    [Fact]
    public void NoSettingsMeansTryAgain() => Assert.Equal(PinOutcome.TryAgain, Try(null, TestPc.Pin).Outcome);

    [Fact]
    public void EveryFailedSaveIsReported()
    {
        var c = Locked();
        var failures = new List<Exception>();
        c.SaveFailed += failures.Add;
        c.SaveFailed += _ => throw new InvalidOperationException("A handler must not break the call.");
        BreakSaving();

        Assert.ThrowsAny<Exception>(() => c.Unlock(15));
        Assert.Single(failures);

        // This one is swallowed by the controller, so the event is the only sign of it.
        Assert.Equal(PinResult.Ok, c.CheckPin(TestPc.Pin, "pc"));
        Assert.Equal(2, failures.Count);
    }
}
