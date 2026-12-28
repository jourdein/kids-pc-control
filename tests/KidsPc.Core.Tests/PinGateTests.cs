namespace KidsPc.Core.Tests;

public sealed class PinGateTests : IDisposable
{
    private const string Phone = "web:1.2.3.4";

    private readonly TestPc _pc = new();

    public void Dispose() => _pc.Dispose();

    private static void Wrong(Controller c, int times, string source = "pc")
    {
        for (var i = 0; i < times; i++)
            Assert.Equal(PinResult.Wrong, c.CheckPin(TestPc.WrongPin, source));
    }

    [Fact]
    public void FifthWrongPinPausesThatSourceOnly()
    {
        var c = _pc.Install();

        Wrong(c, 5);

        Assert.Equal(TestPc.Start.AddMinutes(5), c.PausedUntil("pc"));
        Assert.Equal(PinResult.Paused, c.CheckPin(TestPc.Pin, "pc"));
        Assert.Null(c.PausedUntil(Phone));
        Assert.Equal(PinResult.Ok, c.CheckPin(TestPc.Pin, Phone));

        _pc.Advance(5);

        Assert.Null(c.PausedUntil("pc"));
        Assert.Equal(PinResult.Ok, c.CheckPin(TestPc.Pin, "pc"));
    }

    [Fact]
    public void CorrectPinClearsFailures()
    {
        var c = _pc.Install();

        Wrong(c, 4);
        Assert.Equal(PinResult.Ok, c.CheckPin(TestPc.Pin, "pc"));
        Wrong(c, 4);

        Assert.Null(c.PausedUntil("pc"));
    }

    [Fact]
    public void CountStartsAgainWhenThePauseEnds()
    {
        var c = _pc.Install();
        Wrong(c, 5);
        _pc.Advance(5);

        Wrong(c, 4);

        Assert.Null(c.PausedUntil("pc"));
    }

    [Fact]
    public void TriesWhilePausedDoNotExtendThePause()
    {
        var c = _pc.Install();
        Wrong(c, 5);
        _pc.Advance(4);

        Assert.Equal(PinResult.Paused, c.CheckPin(TestPc.WrongPin, "pc"));

        Assert.Equal(TestPc.Start.AddMinutes(5), c.PausedUntil("pc"));
    }

    [Fact]
    public void PauseSurvivesRestart()
    {
        Wrong(_pc.Install(), 5);

        var c = _pc.Restart();

        Assert.Equal(PinResult.Paused, c.CheckPin(TestPc.Pin, "pc"));
    }

    private static readonly DateTimeOffset Later = TestPc.Start.AddMinutes(3);

    /// <summary>Saves a table of wrong tries and starts a controller on it.</summary>
    private Controller With(IEnumerable<KeyValuePair<string, PinFailures>> failures)
    {
        _pc.Store.Save(TestPc.Settings, TestPc.Idle with { PinFailures = new(failures) });
        return _pc.Restart();
    }

    private static IEnumerable<KeyValuePair<string, PinFailures>> Sources(int count, PinFailures failures) =>
        Enumerable.Range(0, count).Select(i => KeyValuePair.Create($"web:{i}", failures));

    // Not six digits, so it counts as a try without the slow hashing.
    private const string Junk = "x";

    [Fact]
    public void PauseLongerThanFiveMinutesIsIgnored()
    {
        // As saved while the PC's clock was a year ahead.
        var c = With([KeyValuePair.Create("pc", new PinFailures(5, TestPc.Start.AddYears(1)))]);

        Assert.Null(c.PausedUntil("pc"));
        Wrong(c, 4);
        Assert.Null(c.PausedUntil("pc"));
        Assert.Equal(PinResult.Ok, c.CheckPin(TestPc.Pin, "pc"));
    }

    [Fact]
    public void RecordingAFailureDropsEndedAndInvalidPauses()
    {
        var c = With([
            KeyValuePair.Create("web:ended", new PinFailures(5, TestPc.Start)),
            KeyValuePair.Create("web:invalid", new PinFailures(5, TestPc.Start.AddMinutes(6))),
            KeyValuePair.Create("web:paused", new PinFailures(5, Later)),
            KeyValuePair.Create("web:counting", new PinFailures(1, null)),
        ]);

        c.CheckPin(Junk, "web:new");

        Assert.Equal(["web:counting", "web:new", "web:paused"], c.State.PinFailures.Keys.Order());
    }

    [Fact]
    public void FullTableDropsTheUnpausedSourceWithTheFewestFailures()
    {
        var c = With([
            KeyValuePair.Create("pc", new PinFailures(1, null)),
            .. Sources(253, new(5, Later)),
            KeyValuePair.Create("web:three", new PinFailures(3, null)),
            KeyValuePair.Create("web:two", new PinFailures(2, null)),
        ]);
        Assert.Equal(256, c.State.PinFailures.Count);

        Assert.Equal(PinResult.Wrong, c.CheckPin(Junk, "web:new"));

        var kept = c.State.PinFailures;
        Assert.Equal(256, kept.Count);
        Assert.False(kept.ContainsKey("web:two"));
        Assert.True(kept.ContainsKey("web:three"));
        Assert.True(kept.ContainsKey("pc"));
        Assert.True(kept.ContainsKey("web:new"));
    }

    [Fact]
    public void FullTableOfPausesRefusesNewSourcesOnly()
    {
        var c = With([
            .. Sources(254, new(5, Later)),
            KeyValuePair.Create("web:soonest", new PinFailures(5, TestPc.Start.AddMinutes(1))),
        ]);

        Assert.Equal(PinResult.Paused, c.CheckPin(TestPc.Pin, "web:new"));
        Assert.Equal(TestPc.Start.AddMinutes(1), c.PausedUntil("web:new"));
        Assert.Equal(255, c.State.PinFailures.Count);

        Assert.Null(c.PausedUntil("pc"));
        Assert.Equal(PinResult.Wrong, c.CheckPin(Junk, "pc"));
        Assert.Equal(256, c.State.PinFailures.Count);
        Assert.Equal(PinResult.Ok, c.CheckPin(TestPc.Pin, "pc"));

        _pc.Advance(1);

        Assert.Null(c.PausedUntil("web:new"));
        Assert.Equal(PinResult.Wrong, c.CheckPin(Junk, "web:new"));
        Assert.Equal(255, c.State.PinFailures.Count);
    }

    [Fact]
    public void ExistingSourceStillWorksWhenTheTableIsFull()
    {
        var c = With([
            .. Sources(254, new(5, Later)),
            KeyValuePair.Create("web:known", new PinFailures(1, null)),
        ]);

        Assert.Equal(PinResult.Wrong, c.CheckPin(Junk, "web:known"));
        Assert.Equal(PinResult.Ok, c.CheckPin(TestPc.Pin, "web:known"));
    }

    [Fact]
    public void WrongCurrentPinsPauseChangingThePin()
    {
        var c = _pc.Install();
        for (var i = 0; i < 5; i++)
            Assert.False(c.ChangePin(TestPc.WrongPin, "222222", "pc"));

        Assert.Equal(TestPc.Start.AddMinutes(5), c.PausedUntil("pc"));
        Assert.False(c.ChangePin(TestPc.Pin, "222222", "pc"));

        _pc.Advance(5);
        Assert.Equal(PinResult.Ok, c.CheckPin(TestPc.Pin, "pc"));
    }

    [Fact]
    public async Task ConcurrentTriesAreNeverCheckedMoreThanFiveTimes()
    {
        var c = _pc.Install();

        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Task.Run(() => c.CheckPin(TestPc.WrongPin, "pc"))));

        Assert.Equal(5, results.Count(r => r == PinResult.Wrong));
        Assert.Equal(15, results.Count(r => r == PinResult.Paused));
    }
}
