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
}
