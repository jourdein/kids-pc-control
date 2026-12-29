namespace KidsPc.Core.Tests;

public sealed class SettingsLoaderTests : IDisposable
{
    private readonly TestPc _pc = new();
    private readonly LogFile _log;

    public SettingsLoaderTests() => _log = new(Path.Combine(_pc.Folder, "test.log"));

    public void Dispose() => _pc.Dispose();

    private SettingsLoader Loader() => new(_pc.Restart, _pc.Clock, _log);

    [Fact]
    public void LoadsWhatWasSaved()
    {
        _pc.Install();
        var loader = Loader();

        loader.Tick();

        Assert.NotNull(loader.Controller);
        Assert.False(loader.Damaged);
    }

    [Fact]
    public void NothingSavedIsNotDamage()
    {
        var loader = Loader();

        loader.Tick();

        Assert.Null(loader.Controller);
        Assert.False(loader.Damaged);
        Assert.Contains("no saved settings", File.ReadAllText(_log.FilePath));
    }

    [Fact]
    public void DamageIsRetriedEveryTenSeconds()
    {
        File.WriteAllText(_pc.StateFile, "not settings");
        var loader = Loader();
        loader.Tick();
        Assert.True(loader.Damaged);

        _pc.Install();
        _pc.Clock.Advance(TimeSpan.FromSeconds(9));
        loader.Tick();
        Assert.True(loader.Damaged);

        _pc.Clock.Advance(TimeSpan.FromSeconds(1));
        loader.Tick();
        Assert.False(loader.Damaged);
        Assert.NotNull(loader.Controller);
    }

    [Fact]
    public void SettingsTheRulesCannotUseAreDamaged()
    {
        _pc.Store.Save(TestPc.Settings with { TimeZoneId = "Nowhere/Nothing" }, TestPc.Idle);
        var loader = Loader();

        loader.Tick();

        Assert.True(loader.Damaged);
        Assert.Null(loader.Controller);
    }

    [Fact]
    public void FailedSavesAreLogged()
    {
        _pc.Install();
        var loader = Loader();
        loader.Tick();
        Directory.CreateDirectory(_pc.StateFile + ".tmp");

        Assert.ThrowsAny<Exception>(() => loader.Controller!.LockNow());

        Assert.Contains("could not be saved", File.ReadAllText(_log.FilePath));
    }
}
