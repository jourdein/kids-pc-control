using Microsoft.Extensions.Time.Testing;

namespace KidsPc.Core.Tests;

public class FrontWatchTests
{
    private const string Lock = DesktopRules.LockName;
    private const string SignIn = DesktopRules.SignInName;

    private readonly FakeTimeProvider _clock = new();
    private readonly FrontWatch _watch;
    private bool _failed;

    public FrontWatchTests()
    {
        _watch = new(_clock);
        See(Lock);
    }

    /// <summary>One look at the desktop, after the time the watch asked for.</summary>
    private void See(string? active, bool covered = false, bool sessionActive = true)
    {
        _clock.Advance(_watch.NextLook);
        _failed |= _watch.Note(active, covered, sessionActive);
    }

    private void SeeFor(TimeSpan time, string? active, bool covered = false, bool sessionActive = true)
    {
        var end = _clock.GetUtcNow() + time;
        while (_clock.GetUtcNow() < end)
            See(active, covered, sessionActive);
    }

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);

    [Theory]
    [InlineData("Desktop 2")] // Switching to the lock was refused.
    [InlineData("Default")]
    [InlineData(null)]
    public void LockBehindSomethingForFiveSecondsFails(string? active)
    {
        SeeFor(Seconds(4), active);
        Assert.False(_failed);

        SeeFor(Seconds(1.5), active);

        Assert.True(_failed);
    }

    [Fact]
    public void BeingInFrontAgainStartsTheTimeAgain()
    {
        SeeFor(Seconds(4), null);
        SeeFor(Seconds(4), Lock);
        SeeFor(Seconds(4), null);

        Assert.False(_failed);
    }

    [Fact]
    public void ShortVisitsToTheLockDoNotExcuseADesktopThatCannotBeRead()
    {
        // Leaving by way of the sign-in screen is not a push, so only the time behind can tell.
        for (var i = 0; i < 3; i++)
        {
            SeeFor(Seconds(4), null);
            See("Desktop 2", covered: true);
            See(Lock);
            SeeFor(Seconds(1), SignIn);
        }

        Assert.True(_failed);
    }

    [Fact]
    public void OrdinaryUseOfTheSecureScreensIsHarmless()
    {
        for (var i = 0; i < 100; i++) // Ctrl+Alt+Del and Cancel, with a gap on the way there and back.
        {
            SeeFor(Seconds(1), Lock);
            See(SignIn);
            See(null);
            See("Default", covered: true);
        }
        for (var i = 0; i < 100; i++) // Switching user.
        {
            See(SignIn);
            SeeFor(Seconds(3), null, sessionActive: false);
            See(SignIn);
            See(null);
            See("Default", covered: true);
        }

        Assert.False(_failed);
    }

    [Fact]
    public void FifthPushWithinAMinuteFails()
    {
        for (var i = 0; i < 4; i++)
        {
            See("Default", covered: true);
            SeeFor(Seconds(10), Lock);
        }
        Assert.False(_failed);

        See("Default", covered: true);

        Assert.True(_failed);
    }

    [Fact]
    public void ProgramPushingInALoopFailsWithinASecond()
    {
        var start = _clock.GetUtcNow();
        for (var i = 0; i < 5; i++)
            See("Default", covered: true);

        Assert.True(_failed);
        Assert.InRange(_clock.GetUtcNow() - start, TimeSpan.Zero, Seconds(1));
    }

    [Fact]
    public void HidingOnADesktopThatCannotBeReadCountsAsAPush()
    {
        for (var i = 0; i < 5; i++)
        {
            SeeFor(Seconds(4), null);
            SeeFor(Seconds(5), Lock);
        }

        Assert.True(_failed);
    }

    [Fact]
    public void RarePushesAreHarmless()
    {
        for (var i = 0; i < 50; i++)
        {
            See("Default", covered: true);
            SeeFor(Seconds(20), Lock);
        }

        Assert.False(_failed);
    }

    [Fact]
    public void LooksMoreOftenForAWhileAfterAPush()
    {
        var usual = _watch.NextLook;
        See("Default", covered: true);
        Assert.True(_watch.NextLook <= usual / 5);

        SeeFor(Seconds(3), Lock);

        Assert.Equal(usual, _watch.NextLook);
    }

    [Fact]
    public void SignInScreenMayShowForHoursAndComeBackAnywhere()
    {
        for (var i = 0; i < 20; i++) // Ctrl+Alt+Del and Cancel, over and over.
        {
            See(SignIn);
            See(i % 2 == 0 ? Lock : "Default", covered: i % 2 != 0);
        }
        SeeFor(TimeSpan.FromHours(3), SignIn);
        See("Default", covered: true);
        See(Lock);

        Assert.False(_failed);
    }

    [Fact]
    public void ShortGapsWhileTheSignInScreenShowsDoNotAddUp()
    {
        for (var i = 0; i < 100; i++)
        {
            See(null);
            SeeFor(Seconds(5), SignIn);
        }

        Assert.False(_failed);
    }

    [Fact]
    public void SignInScreenDoesNotExcuseADesktopThatCannotBeRead()
    {
        for (var i = 0; i < 5; i++)
        {
            SeeFor(Seconds(4), null);
            SeeFor(Seconds(1), SignIn);
        }

        Assert.True(_failed);
    }

    [Fact]
    public void SessionThatIsSwitchedAwayDoesNotCount()
    {
        SeeFor(TimeSpan.FromHours(1), null, sessionActive: false);
        SeeFor(TimeSpan.FromHours(1), "Default", sessionActive: false);
        for (var i = 0; i < 20; i++)
        {
            See(Lock);
            See(null, sessionActive: false);
        }

        Assert.False(_failed);
    }

    [Fact]
    public void SleepingDoesNotCount()
    {
        See(null);
        _clock.Advance(TimeSpan.FromHours(8));
        See(null);
        See(Lock);

        Assert.False(_failed);
    }

    [Fact]
    public void FirstTimeInFrontIsNotAPush()
    {
        var watch = new FrontWatch(_clock);
        var usual = watch.NextLook;

        watch.Note("Default", covered: true, sessionActive: true);

        Assert.Equal(usual, watch.NextLook);
    }
}
