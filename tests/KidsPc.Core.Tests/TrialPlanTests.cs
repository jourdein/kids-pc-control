using Microsoft.Extensions.Time.Testing;

namespace KidsPc.Core.Tests;

public class TrialPlanTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(8);

    private readonly FakeTimeProvider _clock = new();
    private readonly List<string> _events = [];
    private readonly List<string> _log = [];

    private void Remove() => _events.Add("remove");

    private void Pause(TimeSpan time)
    {
        _events.Add("pause");
        _clock.Advance(time);
    }

    private bool CleanUp(Func<TimeSpan, bool> wait, Action remove) =>
        TrialPlan.CleanUpAfter(wait, Limit, remove, _clock, Pause, _log.Add);

    [Theory]
    [InlineData(0, true)]
    [InlineData(59, true)]
    [InlineData(60, false)]
    [InlineData(239, false)]
    [InlineData(240, true)]
    [InlineData(400, true)]
    public void TheInternetIsOffFromMinuteOneToFourAndOnlyIfGuarded(int seconds, bool on)
    {
        Assert.Equal(on, TrialPlan.InternetOn(TimeSpan.FromSeconds(seconds), guarded: true));
        Assert.True(TrialPlan.InternetOn(TimeSpan.FromSeconds(seconds), guarded: false));
    }

    [Fact]
    public void NothingIsRemovedBeforeTheTrialEndsAndThenItIsRemovedTwice()
    {
        var removed = CleanUp(limit =>
        {
            Assert.Equal(Limit, limit);
            _events.Add("wait");
            return true;
        }, Remove);

        Assert.True(removed);
        // A rule that was being added as the trial was killed may arrive after the first removal.
        Assert.Equal(["wait", "remove", "pause", "remove"], _events);
    }

    [Fact]
    public void TheRuleIsRemovedEvenIfTheTrialNeverEndsOrCannotBeWatched()
    {
        Assert.True(CleanUp(_ => false, Remove));
        Assert.Contains("remove", _events);

        _events.Clear();
        Assert.True(CleanUp(_ => throw new InvalidOperationException("No handle."), Remove));
        Assert.Contains("remove", _events);
    }

    [Fact]
    public void AFailureIsTriedAgainAndLoggedOnce()
    {
        var tries = 0;

        Assert.True(CleanUp(_ => true, () =>
        {
            if (++tries < 5) throw new InvalidOperationException("Busy.");
        }));

        Assert.Equal(6, tries);
        Assert.Single(_log, line => line.Contains("Busy."));
    }

    [Fact]
    public void ItGivesUpAfterAWhileAndSaysSo()
    {
        var start = _clock.GetTimestamp();

        Assert.False(TrialPlan.RemoveUntilGone(() => throw new InvalidOperationException("Never."),
            TimeSpan.FromSeconds(30), _clock, Pause, _log.Add));

        Assert.InRange(_clock.GetElapsedTime(start), TimeSpan.FromSeconds(28), TimeSpan.FromSeconds(32));
        Assert.Single(_log);
        Assert.False(CleanUp(_ => true, () => throw new InvalidOperationException("Never.")));
    }
}
