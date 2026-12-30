using Microsoft.Extensions.Time.Testing;

namespace KidsPc.Core.Tests;

public class GuardTests
{
    private readonly FakeTimeProvider _clock = new(TestPc.Start);
    private readonly List<string> _written = [];
    private int _started;
    private int _looks;

    private TimeSpan Elapsed => _clock.GetUtcNow() - TestPc.Start;

    private bool Guard(Func<GuardedState> state, Func<bool>? otherSetup = null, Action? start = null) => ServiceGuard.Run(() =>
    {
        _looks++;
        return state();
    }, otherSetup ?? (() => false), () =>
    {
        _started++;
        start?.Invoke();
    }, _clock, t => _clock.Advance(t), _written.Add);

    [Fact]
    public void AServiceThatStopsAfterSetupHasGoneIsStarted()
    {
        Assert.True(Guard(() => _started > 0 ? GuardedState.Running
            : Elapsed < TimeSpan.FromSeconds(1) ? GuardedState.Running // The stop has been asked for, but not taken up.
            : Elapsed < TimeSpan.FromSeconds(40) ? GuardedState.Changing : GuardedState.Stopped));

        Assert.Equal(1, _started);
    }

    [Fact]
    public void ARunningServiceIsLeftAlone()
    {
        Assert.True(Guard(() => GuardedState.Running));

        Assert.Equal(0, _started);
        Assert.InRange(Elapsed, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void AServiceThatIsBeingRemovedIsNotStarted()
    {
        Assert.False(Guard(() => GuardedState.Gone));

        Assert.Equal(0, _started);
        Assert.Equal(1, _looks);
    }

    [Fact]
    public void AnotherSetupTakesOver()
    {
        Assert.False(Guard(() => GuardedState.Stopped, otherSetup: () => true));

        Assert.Equal(0, _started);
    }

    [Fact]
    public void AFailureIsTriedAgainButNotForEver()
    {
        Assert.True(Guard(() => _started < 3 ? GuardedState.Stopped : GuardedState.Running,
            start: () => { if (_started < 3) throw new IOException("made to fail"); }));
        Assert.Single(_written, w => w.Contains("made to fail"));

        Assert.False(Guard(() => throw new IOException("no answer")));
        Assert.InRange(Elapsed, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(6));
    }

    private readonly List<string> _ended = [];

    private void Wait(Func<IReadOnlyList<ProgramInUse>> users) =>
        FilesInUse.WaitUntilFree(users, _clock, t => _clock.Advance(t), _written.Add);

    [Fact]
    public void AKidsProgramIsEndedAtOnce()
    {
        Wait(() => _ended.Count > 0 ? [] : [new(IsSystem: false, () => _ended.Add("kid's"))]);

        Assert.True(Elapsed < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void ALockScreenGetsTimeToCloseByItself()
    {
        Wait(() => Elapsed > TimeSpan.FromMinutes(2) ? [] : [new(IsSystem: true, () => _ended.Add("lock screen"))]);

        Assert.Empty(_ended);
    }

    [Fact]
    public void ALockScreenThatHangsIsEnded()
    {
        Wait(() => _ended.Count > 0 ? [] : [new(IsSystem: true, () => _ended.Add("lock screen"))]);

        Assert.InRange(Elapsed, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(3));
    }

    [Fact]
    public void AProgramThatKeepsComingBackDoesNotHoldSetupUpForLong()
    {
        Assert.Throws<TimeoutException>(() => Wait(() => [new(IsSystem: false, () => throw new IOException("made to fail"))]));

        Assert.True(Elapsed < TimeSpan.FromSeconds(15));
        Assert.Single(_written);
    }
}
