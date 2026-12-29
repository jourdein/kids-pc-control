using Microsoft.Extensions.Time.Testing;

namespace KidsPc.Core.Tests;

public class LeaveWatchTests
{
    private readonly FakeTimeProvider _clock = new();
    private readonly LeaveWatch _watch;

    public LeaveWatchTests() => _watch = new(_clock);

    private bool See(double seconds, string? active, bool sessionActive = true)
    {
        var mayLeave = false;
        for (var i = 0; i < seconds * 2; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(0.5));
            mayLeave = _watch.MayLeave(active, sessionActive);
        }
        return mayLeave;
    }

    [Theory]
    [InlineData("Desktop 2")]
    [InlineData(null)]
    public void LeavesSomeoneElsesDesktopAfterFiveSeconds(string? active)
    {
        Assert.False(See(4.5, active));
        Assert.True(See(0.5, active));
    }

    [Theory]
    [InlineData("KidsPcLock", true)]
    [InlineData("Winlogon", true)]
    [InlineData("Desktop 2", false)]
    [InlineData(null, false)]
    public void NeverLeavesWhereTheLockDesktopMayStillBeNeeded(string? active, bool sessionActive)
    {
        Assert.False(See(3600, active, sessionActive));

        // Leaving there may show something else for a moment, so the time starts again.
        Assert.False(See(4.5, null));
    }

    [Fact]
    public void ShortVisitsToTheSignInScreenDoNotHoldItUp()
    {
        See(4, "Desktop 2");
        Assert.False(See(1, "Winlogon"));

        Assert.True(See(2, "Desktop 2"));
    }

    [Fact]
    public void SleepingDoesNotCount()
    {
        See(1, null);
        _clock.Advance(TimeSpan.FromHours(8));

        Assert.False(_watch.MayLeave(null, sessionActive: true));
    }
}
