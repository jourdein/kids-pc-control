namespace KidsPc.Core.Tests;

public class PauseHoldTests
{
    private readonly AdjustableClock _clock = new();
    private readonly PauseHold _hold;
    private readonly DateTimeOffset _until = TestPc.Start.AddMinutes(5);

    public PauseHoldTests() => _hold = new(_clock);

    [Fact]
    public void OlderViewDoesNotEndAPause()
    {
        Assert.Null(_hold.Latest(null));

        Assert.Equal(_until, _hold.Latest(_until));
        Assert.Equal(_until, _hold.Latest(null));
        Assert.Equal(_until, _hold.Latest(_until.AddMinutes(-1)));

        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(_hold.Latest(null));
    }

    [Fact]
    public void LaterPauseReplacesIt()
    {
        _hold.Latest(_until);
        _clock.Advance(TimeSpan.FromMinutes(4));

        Assert.Equal(_until.AddMinutes(3), _hold.Latest(_until.AddMinutes(3)));
        Assert.Equal(_until.AddMinutes(3), _hold.Latest(null));
    }

    [Fact]
    public void ClockPutBackDoesNotHoldTheBoxShut()
    {
        _hold.Latest(_until);

        _clock.Now = TestPc.Start.AddDays(-1);

        Assert.Null(_hold.Latest(null));
    }

    [Fact]
    public void ClockPutBackALittleStillEndsWithinAPause()
    {
        _clock.Advance(TimeSpan.FromMinutes(3));
        _hold.Latest(_until);
        _clock.Now = TestPc.Start;
        _clock.Advance(TimeSpan.FromMinutes(4.9));
        Assert.Equal(_until, _hold.Latest(null));

        // Put back again and again, but the time that really passes counts too.
        _clock.Now = TestPc.Start;
        _clock.Advance(TimeSpan.FromMinutes(0.2));

        Assert.Null(_hold.Latest(null));
    }

    /// <summary>As on a real PC, setting the time does not change how much time has passed.</summary>
    private sealed class AdjustableClock : TimeProvider
    {
        private TimeSpan _passed;

        internal DateTimeOffset Now { get; set; } = TestPc.Start;

        internal void Advance(TimeSpan time)
        {
            Now += time;
            _passed += time;
        }

        public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _passed.Ticks;
    }
}
