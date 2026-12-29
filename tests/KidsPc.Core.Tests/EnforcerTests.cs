namespace KidsPc.Core.Tests;

public sealed class EnforcerTests : IDisposable
{
    private readonly TestPc _pc = new();
    private readonly FakeWindowsPc _windows = new();
    private readonly LogFile _log;
    private readonly SettingsLoader _loader;
    private readonly Enforcer _enforcer;

    public EnforcerTests()
    {
        _log = new(Path.Combine(_pc.Folder, "test.log"));
        _loader = new(_pc.Restart, _pc.Clock, _log);
        _enforcer = new(_loader, _windows, _pc.Clock, _log);
    }

    public void Dispose() => _pc.Dispose();

    private Controller Install(params Break[] breaks) =>
        Install(TestPc.Settings with { Breaks = breaks, ExemptSids = [FakeWindowsPc.ParentSid] });

    private Controller Install(Settings settings)
    {
        _pc.Store.Save(settings, TestPc.Idle);
        _enforcer.Tick();
        return _loader.Controller!;
    }

    private Controller InstallLocked()
    {
        var c = Install();
        c.LockNow();
        _enforcer.Tick();
        return c;
    }

    private void Tick(int seconds = 1)
    {
        for (var i = 0; i < seconds; i++)
        {
            _pc.Clock.Advance(TimeSpan.FromSeconds(1));
            _enforcer.Tick();
        }
    }

    private void SignIn(uint id, string sid = FakeWindowsPc.KidSid, long logonId = 20, bool active = true,
        bool administrator = false) => _windows.SignedIn.Add(new(id, sid, logonId, active, administrator));

    private FakeWindowsPc.Cover LastCover => _windows.Started[^1];

    private void ExitCover(uint code = 1) => LastCover.ExitCode = code;

    private string Log => File.ReadAllText(_log.FilePath);

    [Fact]
    public void CoverRunsWhileLockedAndStopsAfterwards()
    {
        var c = Install();
        Assert.Empty(_windows.Started);

        c.LockNow();
        Tick(5);
        var cover = Assert.Single(_windows.Started);
        Assert.Equal(1u, cover.SessionId);
        Assert.Equal("Time to stop", _windows.Views[1].Title);
        Assert.Equal(0, cover.StopRequests);

        c.Unlock(15);
        Tick();
        Assert.Equal(1, cover.StopRequests);
        cover.ExitCode = 0;
        Tick(5);
        Assert.True(cover.Disposed);
        Assert.Single(_windows.Started);
    }

    [Fact]
    public void ExemptAccountIsNeitherLockedNorWarned()
    {
        SignIn(2, FakeWindowsPc.ParentSid.ToLowerInvariant());
        var c = Install();
        c.LockIn(2);
        Tick();
        Assert.Equal(1u, Assert.Single(_windows.Warnings).SessionId);

        c.LockNow();
        Tick(3);

        Assert.Equal(1u, Assert.Single(_windows.Started).SessionId);
    }

    [Fact]
    public void CoverIsOnlyStartedInAnActiveSession()
    {
        _windows.SignedIn.Clear();
        SignIn(3, active: false);
        InstallLocked();
        Assert.Empty(_windows.Started);

        _windows.SignedIn[0] = _windows.SignedIn[0] with { IsActive = true };
        Tick();

        Assert.Single(_windows.Started);
    }

    [Fact]
    public void SwitchingUserKeepsTheCoverAndUnlockingStopsItThere()
    {
        var c = InstallLocked();
        _windows.SignedIn[0] = _windows.SignedIn[0] with { IsActive = false };
        _windows.Views.Clear();
        Tick(3);
        Assert.Equal(0, LastCover.StopRequests);
        Assert.True(_windows.Views.ContainsKey(1));

        c.Unlock(15);
        Tick();

        Assert.Equal(1, LastCover.StopRequests);
    }

    [Fact]
    public void UnlockingStopsACoverWhoseSessionCannotBeSeen()
    {
        var c = InstallLocked();
        _windows.Fail = (call, _) => { if (call == nameof(IWindowsPc.Sessions)) throw new IOException("no"); };
        Tick(3);
        Assert.Equal(0, LastCover.StopRequests);

        c.Unlock(15);
        Tick();

        Assert.Equal(1, LastCover.StopRequests);
    }

    [Fact]
    public void StopIsAskedForAgainUntilTheCoverEnds()
    {
        var c = InstallLocked();
        c.Unlock(15);

        Tick(3);

        Assert.Equal(3, LastCover.StopRequests);
    }

    [Fact]
    public void LockingAgainWaitsForTheOldCoverToEnd()
    {
        var c = InstallLocked();
        c.Unlock(15);
        Tick();
        c.LockNow();
        Tick(3);
        Assert.Single(_windows.Started);

        ExitCover(0);
        Tick();

        Assert.Equal(2, _windows.Started.Count);
    }

    [Fact]
    public void CoverThatEndsIsRestartedAndTheThirdEndDisconnects()
    {
        InstallLocked();
        for (var i = 0; i < 2; i++)
        {
            ExitCover();
            Tick(5);
        }
        Assert.Equal(3, _windows.Started.Count);
        Assert.Empty(_windows.Disconnected);

        ExitCover();
        Tick(3);

        Assert.Equal(3, _windows.Started.Count);
        Assert.Equal([1u, 1u, 1u], _windows.Disconnected);
    }

    [Theory]
    [InlineData(CoverExit.Ended)]
    [InlineData(CoverExit.Failed)]
    [InlineData(0xE0434352)] // A supervisor that crashed.
    public void OtherEndsFurtherApartDoNotDisconnect(uint code)
    {
        InstallLocked();
        for (var i = 0; i < 6; i++)
        {
            ExitCover(code);
            Tick(16);
        }

        Assert.Equal(7, _windows.Started.Count);
        Assert.Empty(_windows.Disconnected);
    }

    [Theory]
    [InlineData(CoverExit.NotShown, 16)]
    [InlineData(CoverExit.NotShown, 20)]
    [InlineData(CoverExit.NotShown, 200)]
    [InlineData(CoverExit.Hung, 16)]
    [InlineData(CoverExit.Hung, 20)]
    [InlineData(CoverExit.Hung, 70)]
    public void ThreeBadStartsInARowDisconnectHoweverFarApart(uint code, int seconds)
    {
        InstallLocked();
        for (var i = 0; i < 2; i++)
        {
            Tick(seconds);
            ExitCover(code);
            Tick();
        }
        Assert.Empty(_windows.Disconnected);

        Tick(seconds);
        ExitCover(code);
        Tick();

        Assert.Equal(3, _windows.Started.Count);
        Assert.Single(_windows.Disconnected);
    }

    [Fact]
    public void NotShownAndHungCountTogether()
    {
        InstallLocked();
        foreach (var code in new[] { CoverExit.NotShown, CoverExit.Hung, CoverExit.NotShown })
        {
            Tick(20);
            ExitCover(code);
            Tick();
        }

        Assert.Single(_windows.Disconnected);
    }

    [Theory]
    [InlineData(CoverExit.Hung)]
    [InlineData(CoverExit.Failed)]
    public void CoverThatWorkedForAWhileStartsTheCountAgain(uint code)
    {
        InstallLocked();
        for (var i = 0; i < 2; i++)
        {
            Tick(20);
            ExitCover(CoverExit.NotShown);
            Tick();
        }

        Tick(120);
        ExitCover(code);
        Tick();
        Tick(20);
        ExitCover(CoverExit.NotShown);
        Tick();

        Assert.Empty(_windows.Disconnected);
        Assert.Null(LastCover.ExitCode);
    }

    [Fact]
    public void UnlockingStartsTheCountOfBadStartsAgain()
    {
        var c = InstallLocked();
        for (var i = 0; i < 2; i++)
        {
            Tick(20);
            ExitCover(CoverExit.NotShown);
            Tick();
        }
        c.Unlock(15);
        Tick();
        ExitCover(CoverExit.Ended);
        Tick();
        c.LockNow();
        Tick(20);
        ExitCover(CoverExit.NotShown);
        Tick();

        Assert.Empty(_windows.Disconnected);
    }

    [Fact]
    public void CoverThatCannotStayInFrontDisconnectsAtOnce()
    {
        var c = InstallLocked();
        Tick(300);
        ExitCover(CoverExit.NotInFront);
        Tick(2);
        Assert.Single(_windows.Started);
        Assert.Equal([1u, 1u], _windows.Disconnected);

        c.Unlock(15);
        Tick();
        c.LockNow();
        Tick();
        Assert.Equal(2, _windows.Started.Count);
        Assert.Equal(2, _windows.Disconnected.Count);
    }

    [Fact]
    public void CoverPushedAwayInAnEarlierLogonDoesNotDisconnectTheNext()
    {
        InstallLocked();
        ExitCover(CoverExit.NotInFront);
        _windows.SignedIn.Clear();
        SignIn(1, logonId: 99);

        Tick();

        Assert.Empty(_windows.Disconnected);
        Assert.Equal(2, _windows.Started.Count);
    }

    [Fact]
    public void WarningThatCannotBeWorkedOutDoesNotStopALock()
    {
        var enforcer = new Enforcer(_loader, _windows, _pc.Clock, _log)
        {
            WarningFor = _ => throw new InvalidOperationException("no warning"),
        };
        _pc.Store.Save(TestPc.Settings, TestPc.Idle);
        enforcer.Tick();
        _loader.Controller!.LockNow();

        enforcer.Tick();

        Assert.Single(_windows.Started);
        Assert.Contains("no warning", Log);
    }

    [Fact]
    public void CoverThatCannotStartAlsoLeadsToDisconnecting()
    {
        _windows.Fail = (call, _) => { if (call == nameof(IWindowsPc.StartCover)) throw new IOException("no"); };
        InstallLocked();
        Tick(2);
        Assert.Empty(_windows.Disconnected);

        Tick();

        Assert.Single(_windows.Disconnected);
    }

    [Fact]
    public void DisconnectingLeavesADisconnectedSessionAloneAndEndsWithTheLock()
    {
        var c = InstallLocked();
        for (var i = 0; i < 3; i++)
        {
            ExitCover();
            Tick();
        }
        Assert.Single(_windows.Disconnected);
        _windows.SignedIn[0] = _windows.SignedIn[0] with { IsActive = false };
        Tick(3);
        Assert.Single(_windows.Disconnected);

        _windows.SignedIn[0] = _windows.SignedIn[0] with { IsActive = true };
        c.Unlock(15);
        Tick(3);
        Assert.Single(_windows.Disconnected);

        c.LockNow();
        Tick();
        Assert.Equal(4, _windows.Started.Count);
    }

    [Fact]
    public void AnEndWeAskedForDoesNotCount()
    {
        var c = InstallLocked();
        c.Unlock(15);
        Tick();
        c.LockNow();
        Tick();

        // The first of these is the end that was asked for.
        for (var i = 0; i < 3; i++)
        {
            ExitCover();
            Tick();
        }

        Assert.Empty(_windows.Disconnected);
        Assert.Null(LastCover.ExitCode);
    }

    [Fact]
    public void StopThatDidNotArriveDoesNotExcuseALaterEnd()
    {
        var c = InstallLocked();
        LastCover.CanBeStopped = false;
        c.Unlock(15);
        Tick();
        c.LockNow();
        for (var i = 0; i < 3; i++)
        {
            ExitCover();
            Tick();
        }

        Assert.Single(_windows.Disconnected);
    }

    [Fact]
    public void SigningOutDoesNotCount()
    {
        InstallLocked();
        for (var logon = 100; logon < 105; logon++)
        {
            // Windows ends the cover first, and may use the same session number for the next person.
            ExitCover();
            Tick();
            _windows.SignedIn.Clear();
            ExitCover();
            SignIn(1, logonId: logon);
            Tick();
        }

        Assert.Empty(_windows.Disconnected);
        Assert.Null(LastCover.ExitCode);
    }

    [Fact]
    public void CoverEndedByWindowsSigningOutDoesNotCount()
    {
        InstallLocked();
        for (var i = 0; i < 5; i++)
        {
            ExitCover(Enforcer.EndedBySignOut);
            Tick();
        }

        Assert.Empty(_windows.Disconnected);
    }

    [Fact]
    public void RestartedServiceAdoptsARunningCover()
    {
        var left = new FakeWindowsPc.Cover(1);
        _windows.LeftRunning.Add(left);
        _pc.Store.Save(TestPc.Settings, TestPc.Idle with { Action = ActionKind.LockNow });

        Tick(3);
        Assert.Empty(_windows.Started);
        Assert.Equal("Time to stop", _windows.Views[1].Title);
        Assert.Equal(0, left.StopRequests);

        _loader.Controller!.Unlock(15);
        Tick();
        Assert.Equal(1, left.StopRequests);
    }

    [Fact]
    public void RestartedServiceStopsACoverThatIsNoLongerNeeded()
    {
        var left = new FakeWindowsPc.Cover(7);
        _windows.LeftRunning.Add(left);

        Install();

        Assert.Equal(1, left.StopRequests);
    }

    [Fact]
    public void FailingToLookForRunningCoversStillLocks()
    {
        _windows.Fail = (call, _) => { if (call == nameof(IWindowsPc.RunningCovers)) throw new IOException("no"); };

        InstallLocked();

        Assert.Single(_windows.Started);
    }

    [Fact]
    public void FailureInOneSessionDoesNotStopTheOthers()
    {
        SignIn(2);
        _windows.Fail = (call, id) => { if (id == 1) throw new IOException($"{call} failed"); };
        InstallLocked();
        Tick(20);

        Assert.Equal(2u, Assert.Single(_windows.Started).SessionId);
        Assert.Contains("StartCover failed", Log);
    }

    [Fact]
    public void RepeatedFailureIsLoggedOnce()
    {
        _windows.Fail = (call, _) => { if (call == nameof(IWindowsPc.Sessions)) throw new IOException("no list"); };
        InstallLocked();
        Tick(20);

        Assert.Equal(2, Log.Split("no list").Length);
    }

    [Fact]
    public void WarningIsShownOnceForEachLockTime()
    {
        var c = Install(new Break(DayOfWeek.Monday, new(10, 10), new(11, 0)));
        Tick(4 * 60);
        Assert.Empty(_windows.Warnings);

        Tick(4 * 60);
        Assert.Equal((1u, new(TestPc.Start.AddMinutes(10), "Break time in 5 minutes. Save your game.", "Back at 11:00am")),
            Assert.Single(_windows.Warnings));

        c.LockIn(1);
        Tick(10);
        Assert.Equal("Locking in 1 minute. Save your game.", _windows.Warnings[1].Warning.Text);

        // Back to the first lock time, which has had its warning.
        c.CancelTimer();
        Tick(10);
        Assert.Equal(2, _windows.Warnings.Count);
    }

    [Fact]
    public void WarningThatFailedIsTriedAgain()
    {
        var c = Install();
        _windows.Fail = (call, _) => { if (call == nameof(IWindowsPc.ShowWarning)) throw new IOException("no"); };
        c.LockIn(3);
        Tick(3);
        _windows.Fail = (_, _) => { };

        Tick(3);

        Assert.Single(_windows.Warnings);
    }

    [Fact]
    public void SomeoneSigningInLaterIsWarnedToo()
    {
        var c = Install();
        c.LockIn(5);
        Tick(60);
        SignIn(2);
        Tick(60);

        Assert.Equal([1u, 2u], _windows.Warnings.Select(w => w.SessionId));
        Assert.StartsWith("Locking in 4 minutes.", _windows.Warnings[1].Warning.Text);
    }

    [Fact]
    public void DamagedSettingsLockEveryoneButAdministrators()
    {
        SignIn(2, FakeWindowsPc.ParentSid, administrator: true);
        File.WriteAllText(_pc.StateFile, "not settings");

        Tick();
        Assert.Equal(1u, Assert.Single(_windows.Started).SessionId);
        Assert.Equal(LockTexts.Damaged, _windows.Views[1]);

        _pc.Install();
        Tick(10);
        Assert.Equal(1, LastCover.StopRequests);
    }

    [Fact]
    public void NoSettingsLocksNothing()
    {
        Tick(30);

        Assert.Empty(_windows.Started);
        Assert.Empty(_windows.Warnings);
    }

    [Fact]
    public void TestModeUnlocksTwoMinutesIntoALock()
    {
        var c = Install(TestPc.Settings with { TestMode = true });
        for (var i = 0; i < 2; i++)
        {
            c.LockNow();
            Tick();
            Tick(119);
            Assert.True(c.Current.Locked);

            Tick();
            Assert.False(c.Current.Locked);
            Tick(300);
        }
    }

    [Fact]
    public void WithoutTestModeALockStays()
    {
        var c = InstallLocked();

        Tick(600);

        Assert.True(c.Current.Locked);
    }

    [Fact]
    public void PauseIsShownOnTheCover()
    {
        var c = InstallLocked();
        for (var i = 0; i < 5; i++)
            c.CheckPin(TestPc.WrongPin, "pc");

        Tick();

        Assert.Equal(TestPc.Start.AddMinutes(5), _windows.Views[1].PinPausedUntil);
    }

    [Fact]
    public void EndingStopsEveryCoverAndSaysWhenTheyAreGone()
    {
        SignIn(2);
        InstallLocked();
        _windows.SignedIn.RemoveAt(1);

        Assert.False(_enforcer.StopCovers());
        Assert.All(_windows.Started, cover => Assert.Equal(1, cover.StopRequests));

        _windows.Started.ForEach(cover => cover.ExitCode = 0);
        Assert.True(_enforcer.StopCovers());
    }
}
