namespace KidsPc.Core.Tests;

public class HomeMonitorTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 28, 10, 0, 0, TimeSpan.FromHours(8));

    private static DateTimeOffset At(int seconds) => Start.AddSeconds(seconds);

    /// <summary>Observes "away" every 10 seconds from one time up to but not including another.</summary>
    private static void Away(HomeMonitor monitor, int from, int to)
    {
        for (var t = from; t < to; t += 10)
            Assert.False(monitor.Observe(false, false, At(t)));
    }

    [Fact]
    public void AwayUnderFiveMinutesDoesNotLock()
    {
        var monitor = new HomeMonitor();
        Away(monitor, 0, 299);

        Assert.False(monitor.Observe(false, false, At(299)));
    }

    [Fact]
    public void AwayFiveMinutesLocks()
    {
        var monitor = new HomeMonitor();
        Away(monitor, 0, 300);

        Assert.True(monitor.Observe(false, false, At(300)));
    }

    [Fact]
    public void ReturningHomeUnlocks()
    {
        var monitor = new HomeMonitor();
        Away(monitor, 0, 300);
        Assert.True(monitor.Observe(false, false, At(300)));

        Assert.False(monitor.Observe(true, true, At(310)));
        Assert.False(monitor.Observe(false, false, At(320)));
    }

    [Fact]
    public void ExistingAwayLockStaysOnANewInstanceUntilHomeIsSeen()
    {
        var monitor = new HomeMonitor();

        Assert.True(monitor.Observe(false, true, At(0)));
        Assert.True(monitor.Observe(false, true, At(10)));
        Assert.False(monitor.Observe(true, true, At(20)));
    }

    [Fact]
    public void GapOverThirtySecondsRestartsTheFiveMinutes()
    {
        var monitor = new HomeMonitor();
        Away(monitor, 0, 290);
        Away(monitor, 311, 611); // 31 seconds after the last observation at 280

        Assert.True(monitor.Observe(false, false, At(611)));
    }

    [Fact]
    public void GapOfThirtySecondsKeepsCounting()
    {
        var monitor = new HomeMonitor();
        Away(monitor, 0, 280);

        Assert.True(monitor.Observe(false, false, At(300))); // 30 seconds after 270
    }

    [Fact]
    public void ClockMovingBackRestartsTheFiveMinutes()
    {
        var monitor = new HomeMonitor();
        Away(monitor, 1000, 1290);
        Away(monitor, 0, 300);

        Assert.True(monitor.Observe(false, false, At(300)));
    }
}
