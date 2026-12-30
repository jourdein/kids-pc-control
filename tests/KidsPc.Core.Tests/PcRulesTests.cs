namespace KidsPc.Core.Tests;

public sealed class PcRulesTests : IDisposable
{
    private const string Home = "02:00:00:AA:BB:01";
    private const string Other = "02:00:00:AA:BB:02";

    private readonly TestPc _pc = new();
    private readonly LogFile _log;
    private readonly SettingsLoader _loader;
    private readonly FakeFirewall _firewall = new();
    private readonly Programs _programs = new();
    private readonly PcRules _rules;
    private Func<string[]> _macs = () => [Home];
    private int _probes;

    public PcRulesTests()
    {
        _log = new(Path.Combine(_pc.Folder, "test.log"));
        _loader = new(_pc.Restart, _pc.Clock, _log);
        _rules = new(_loader, _programs, _firewall, () =>
        {
            _probes++;
            return _macs();
        }, _pc.Clock, _log);
    }

    public void Dispose() => _pc.Dispose();

    private string Log => File.ReadAllText(_log.FilePath);

    private Controller Install(Func<Settings, Settings>? change = null)
    {
        _pc.Store.Save((change ?? (s => s))(TestPc.Settings), TestPc.Idle);
        _loader.Tick();
        return _loader.Controller!;
    }

    private void WatchHome(int seconds)
    {
        for (var i = 0; i < seconds; i += 10)
        {
            _rules.WatchHome();
            _pc.Clock.Advance(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public void WithoutSettingsNothingIsTouched()
    {
        File.WriteAllText(_pc.StateFile, "not settings");
        _loader.Tick();
        _firewall.All.Add((InternetRule.Name, InternetRule.Wanted));

        _rules.CloseApps();
        _rules.SwitchInternet();
        _rules.WatchHome();

        Assert.Equal(0, _programs.Calls);
        Assert.Single(_firewall.All);
        Assert.Equal(0, _firewall.Reads);
        Assert.Equal(0, _probes);
    }

    [Fact]
    public void TheSettingsDecideWhatIsBlocked()
    {
        var c = Install();
        _rules.CloseApps();
        Assert.NotEqual(0, _programs.Calls);
        _rules.SwitchInternet();
        Assert.Empty(_firewall.All);

        c.SetInternet(false);
        _rules.SwitchInternet();
        Assert.Single(_firewall.Named(InternetRule.Name));

        c.SetInternet(true);
        _rules.SwitchInternet();
        Assert.Empty(_firewall.All);
    }

    [Fact]
    public void AnotherNetworkLocksAfterFiveMinutesAndHomeUnlocks()
    {
        var c = Install(s => s with { HomeGatewayMacs = [Home] });
        WatchHome(60);
        Assert.False(c.State.AwayLocked);

        _macs = () => [Other];
        WatchHome(300);
        Assert.False(c.State.AwayLocked);
        _rules.WatchHome();
        Assert.True(c.State.AwayLocked);

        _macs = () => [Other, Home];
        _rules.WatchHome();
        Assert.False(c.State.AwayLocked);
    }

    [Fact]
    public void NoAnswerIsAway()
    {
        var c = Install(s => s with { HomeGatewayMacs = [Home] });
        _macs = () => [];

        WatchHome(310);

        Assert.True(c.State.AwayLocked);
    }

    [Fact]
    public void WithoutASavedGatewayItNeverLocksAndAnOldAwayLockEnds()
    {
        _pc.Store.Save(TestPc.Settings, TestPc.Idle with { AwayLocked = true });
        _loader.Tick();
        _macs = () => [Other];

        WatchHome(400);

        Assert.False(_loader.Controller!.State.AwayLocked);
        Assert.Equal(0, _probes);
    }

    [Fact]
    public void WhenWindowsCannotBeAskedNothingIsReported()
    {
        var c = Install(s => s with { HomeGatewayMacs = [Home] });
        _macs = () => throw new InvalidOperationException("Windows will not say.");

        for (var i = 0; i < 60; i++)
        {
            Assert.Throws<InvalidOperationException>(_rules.WatchHome);
            _pc.Clock.Advance(TimeSpan.FromSeconds(10));
        }

        Assert.False(c.State.AwayLocked);
    }

    [Fact]
    public void ASaveThatKeepsFailingStillLocksAndIsNotLoggedEveryTime()
    {
        var c = Install(s => s with { HomeGatewayMacs = [Home] });
        _macs = () => [];
        Directory.CreateDirectory(_pc.StateFile + ".tmp");
        var steps = new Steps(_log.Write);

        for (var i = 0; i < 60; i++)
        {
            steps.Run("Home", _rules.WatchHome);
            _pc.Clock.Advance(TimeSpan.FromSeconds(10));
        }

        Assert.True(c.State.AwayLocked);
        Assert.InRange(Log.Split("could not be saved").Length - 1, 1, 2);
    }

    [Fact]
    public async Task OneStuckLoopDoesNotHoldUpTheOthers()
    {
        Install(s => s with { HomeGatewayMacs = [Home], InternetOn = false });
        using var stuck = new ManualResetEventSlim();
        _macs = () =>
        {
            stuck.Wait();
            return [];
        };
        using var stop = new CancellationTokenSource();

        var running = _rules.RunAsync(stop.Token);

        Assert.True(SpinWait.SpinUntil(() => _firewall.Reads > 0 && _programs.Calls > 0, TimeSpan.FromSeconds(20)));
        await stop.CancelAsync();
        stuck.Set();
        await running.WaitAsync(TimeSpan.FromSeconds(20));
    }

    private sealed class Programs : IPrograms
    {
        internal int Calls { get; private set; }

        public IReadOnlyList<UserSession> Sessions()
        {
            Calls++;
            return [];
        }

        public IEnumerable<IRunningProgram> Running() => [];
    }
}
