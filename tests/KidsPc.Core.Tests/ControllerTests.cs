namespace KidsPc.Core.Tests;

public sealed class ControllerTests : IDisposable
{
    private readonly TestPc _pc = new();

    public void Dispose() => _pc.Dispose();

    private static DateTimeOffset In(int minutes) => TestPc.Start.AddMinutes(minutes);

    private static Break Monday(int startHour, int endHour) =>
        new(DayOfWeek.Monday, new(startHour, 0), new(endHour, 0));

    private static void GoAway(Controller c, TestPc pc)
    {
        for (var i = 0; i <= 30; i++)
        {
            c.ObserveHome(false);
            pc.Clock.Advance(TimeSpan.FromSeconds(10));
        }
        Assert.True(c.State.AwayLocked);
    }

    private static int CountChanges(Controller c, Action action)
    {
        var count = 0;
        void Count() => count++;
        c.Changed += Count;
        action();
        c.Changed -= Count;
        return count;
    }

    [Fact]
    public void NothingSavedCannotStart() => Assert.Throws<InvalidOperationException>(_pc.Restart);

    [Fact]
    public void PauseTimerAndLockSurviveRestart()
    {
        var first = _pc.Install();
        Assert.True(first.LockIn(30));
        for (var i = 0; i < 5; i++)
            first.CheckPin(TestPc.WrongPin, "pc");

        var second = _pc.Restart();
        Assert.Equal(In(5), second.PausedUntil("pc"));
        Assert.Equal(In(30), second.State.TimerAt);

        second.LockNow();

        Assert.Equal(new Decision(true, LockReason.LockNow, null), _pc.Restart().Current);
    }

    [Fact]
    public void UnlockClearsLockNowAndPendingTimer()
    {
        var c = _pc.Install();
        Assert.True(c.LockIn(15));
        c.LockNow();
        c.Unlock(60);
        Assert.False(c.Current.Locked);

        Assert.True(c.LockIn(15));
        c.Unlock(60);

        Assert.Null(c.State.TimerAt);
        Assert.Equal(ActionKind.Unlock, c.State.Action);
        _pc.Advance(30);
        Assert.False(c.Current.Locked);
    }

    [Fact]
    public void LockNowClearsUnlockAndTimer()
    {
        var c = _pc.Install();
        c.Unlock(60);
        Assert.True(c.LockIn(15));

        c.LockNow();

        Assert.Equal(ActionKind.LockNow, c.State.Action);
        Assert.Null(c.State.UnlockUntil);
        Assert.Null(c.State.TimerAt);
        Assert.Equal(new Decision(true, LockReason.LockNow, null), c.Current);
    }

    [Fact]
    public void TimerSetDuringUnlockStillFires()
    {
        var c = _pc.Install();
        c.Unlock(60);
        Assert.True(c.LockIn(15));
        Assert.Equal(In(60), c.State.UnlockUntil);

        _pc.Advance(14);
        Assert.False(c.Current.Locked);
        _pc.Advance(1);

        Assert.Equal(new Decision(true, LockReason.Timer, null), c.Current);
    }

    [Fact]
    public void LockInWhileLockedIsRefused()
    {
        var c = _pc.Install(Monday(9, 11));
        var before = c.State;

        var changes = CountChanges(c, () => Assert.False(c.LockIn(15)));

        Assert.Same(before, c.State);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void CancelTimerStopsTheTimer()
    {
        var c = _pc.Install();
        c.LockIn(15);

        c.CancelTimer();
        _pc.Advance(20);

        Assert.False(c.Current.Locked);
        Assert.Null(_pc.Restart().State.TimerAt);
    }

    [Fact]
    public void CancellingATimerThatIsDueDoesNotUnlock()
    {
        var c = _pc.Install();
        c.LockIn(15);
        _pc.Advance(15);
        var before = c.State;

        Assert.False(c.CancelTimer());

        Assert.Same(before, c.State);
        Assert.Equal(new Decision(true, LockReason.Timer, null), c.Current);
        c.Unlock(15);
        Assert.True(c.CancelTimer());
        Assert.False(c.Current.Locked);
    }

    [Fact]
    public void UnlockToNextBreakWithNoBreaksLasts24Hours()
    {
        var c = _pc.Install();
        c.LockNow();

        c.Unlock(null);

        Assert.Equal(In(24 * 60), c.State.UnlockUntil);
        Assert.False(c.Current.Locked);

        GoAway(c, _pc);
        c.Unlock(null);

        Assert.Equal(_pc.Clock.GetUtcNow().AddHours(24), c.State.UnlockUntil);
        Assert.False(c.Current.Locked);
    }

    [Fact]
    public void UnlockToNextBreakStopsAtItsStart()
    {
        var c = _pc.Install(Monday(9, 11), Monday(13, 15));

        c.Unlock(null);

        Assert.Equal(In(3 * 60), c.State.UnlockUntil);
    }

    [Fact]
    public void RejectsBadInput()
    {
        var c = _pc.Install();

        var changes = CountChanges(c, () =>
        {
            Assert.Throws<ArgumentException>(() => c.SetBreaks([Monday(13, 13)]));
            Assert.Throws<ArgumentException>(() => c.ChangePin(TestPc.Pin, "12345", "pc"));
            Assert.Throws<ArgumentException>(() => c.ChangePin(TestPc.Pin, "abcdef", "pc"));
            Assert.Throws<ArgumentException>(() => c.Unlock(20));
            Assert.Throws<ArgumentException>(() => c.LockIn(0));
            Assert.Throws<ArgumentException>(() => c.LockIn(721));
        });

        Assert.Equal(0, changes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(720)]
    public void LockInAcceptsTheLimits(int minutes)
    {
        var c = _pc.Install();

        Assert.True(c.LockIn(minutes));

        Assert.Equal(In(minutes), c.State.TimerAt);
    }

    [Fact]
    public void SetBreaksAndInternetAreSavedAndReportedOnce()
    {
        var c = _pc.Install();
        Break[] breaks = [Monday(9, 11)];

        Assert.Equal(1, CountChanges(c, () => c.SetBreaks(breaks)));
        Assert.Equal(0, CountChanges(c, () => c.SetBreaks([Monday(9, 11)])));
        Assert.Equal(1, CountChanges(c, () => c.SetInternet(false)));
        Assert.Equal(0, CountChanges(c, () => c.SetInternet(false)));

        breaks[0] = Monday(20, 21);
        Assert.Equal([Monday(9, 11)], c.Settings.Breaks);
        Assert.True(c.Current.Locked);
        var saved = _pc.Restart().Settings;
        Assert.Equal([Monday(9, 11)], saved.Breaks);
        Assert.False(saved.InternetOn);
    }

    [Fact]
    public void AppsCanBeAddedBlockedAndRemoved()
    {
        var c = _pc.Install();

        c.AddApp("  Minecraft ", " Minecraft.Windows.EXE ");
        var added = c.Settings.Apps[1];
        Assert.Equal("Minecraft", added.Name);
        Assert.Equal(["Minecraft.Windows"], added.ProcessNames);
        Assert.Empty(added.PathContains);
        Assert.True(added.Blocked);
        Assert.NotEqual("roblox", added.Id);

        c.SetAppBlocked(added.Id, false);
        Assert.False(_pc.Restart().Settings.Apps[1].Blocked);
        Assert.Equal(0, CountChanges(c, () => c.SetAppBlocked(added.Id, false)));

        c.RemoveApp(added.Id);
        Assert.Equal("roblox", Assert.Single(_pc.Restart().Settings.Apps).Id);
    }

    [Theory]
    [InlineData("", "game")]
    [InlineData("Game", "  ")]
    [InlineData("Game", ".exe")]
    [InlineData("Game", "C:\\game")]
    [InlineData("Game", "games/game")]
    [InlineData("Game", "ga*me")]
    [InlineData("roblox", "other")]
    [InlineData("Other", "robloxplayerbeta.exe")]
    public void BadAppIsRefused(string name, string processName)
    {
        var c = _pc.Install();

        Assert.Throws<ArgumentException>(() => c.AddApp(name, processName));

        Assert.Single(c.Settings.Apps);
    }

    [Theory]
    [InlineData("system"), InlineData("Registry"), InlineData("smss"), InlineData("csrss")]
    [InlineData("wininit"), InlineData("winlogon"), InlineData("services"), InlineData("lsass")]
    [InlineData("svchost"), InlineData("fontdrvhost"), InlineData("dwm"), InlineData(" Explorer.exe ")]
    [InlineData("sihost"), InlineData("LogonUI"), InlineData("taskhostw"), InlineData("ctfmon")]
    [InlineData("userinit"), InlineData("LsaIso.exe")]
    [InlineData("KidsPc.Service"), InlineData("kidspccover.exe")]
    public void WindowsAndOwnProcessesCannotBeBlocked(string processName)
    {
        var c = _pc.Install();

        Assert.Throws<ArgumentException>(() => c.AddApp("Game", processName));
    }

    [Fact]
    public void UnknownAppIdThrows()
    {
        var c = _pc.Install();

        Assert.Throws<KeyNotFoundException>(() => c.SetAppBlocked("nope", true));
        Assert.Throws<KeyNotFoundException>(() => c.RemoveApp("nope"));
    }

    [Fact]
    public void ChangingPinEndsSessions()
    {
        var c = _pc.Install();
        c.AddSession(new("token-hash", In(60)));

        Assert.False(c.ChangePin(TestPc.WrongPin, "222222", "pc"));
        Assert.True(c.HasSession("token-hash"));

        Assert.True(c.ChangePin(TestPc.Pin, "222222", "pc"));

        Assert.False(c.HasSession("token-hash"));
        Assert.Empty(c.State.Sessions);
        Assert.Empty(c.State.PinFailures);
        var restarted = _pc.Restart();
        Assert.Equal(PinResult.Ok, restarted.CheckPin("222222", "pc"));
        Assert.Equal(PinResult.Wrong, restarted.CheckPin(TestPc.Pin, "pc"));
    }

    [Fact]
    public void ExpiredSessionsAreIgnoredAndPruned()
    {
        var c = _pc.Install();
        c.AddSession(new("old", In(10)));
        Assert.True(_pc.Restart().HasSession("old"));
        Assert.False(c.HasSession("other"));

        _pc.Advance(10);
        Assert.False(c.HasSession("old"));
        c.AddSession(new("new", In(60)));

        Assert.Equal("new", Assert.Single(c.State.Sessions).TokenHash);
    }

    [Fact]
    public void KeepsTheNewestTwentySessions()
    {
        var c = _pc.Install();
        for (var i = 1; i <= 21; i++)
            c.AddSession(new($"token-{i}", In(60)));

        Assert.Equal(Enumerable.Range(2, 20).Select(i => $"token-{i}"), c.State.Sessions.Select(s => s.TokenHash));
    }

    [Fact]
    public void SignInAddsTheSessionOnlyForTheRightPin()
    {
        var c = _pc.Install();

        Assert.Equal(PinResult.Wrong, c.SignIn(TestPc.WrongPin, "web:a", new("wrong", In(60))));
        Assert.Empty(c.State.Sessions);
        Assert.Equal(PinResult.Ok, c.SignIn(TestPc.Pin, "web:a", new("right", In(60))));

        Assert.True(_pc.Restart().HasSession("right"));
        Assert.Empty(c.State.PinFailures);
    }

    [Fact]
    public void SignInStillAnswersWhenSavingFailsAndTheSaveIsRetried()
    {
        var c = _pc.Install();
        BreakSaving();

        Assert.Equal(PinResult.Wrong, c.SignIn(TestPc.WrongPin, "web:a", new("wrong", In(60))));
        Assert.Equal(1, c.State.PinFailures["web:a"].Count);
        Assert.Equal(PinResult.Ok, c.SignIn(TestPc.Pin, "web:a", new("right", In(60))));
        Assert.True(c.HasSession("right"));

        RepairSaving();
        c.CancelTimer();
        Assert.True(_pc.Restart().HasSession("right"));
    }

    [Fact]
    public void ChangingPinCanKeepTheCallerSignedIn()
    {
        var c = _pc.Install();
        c.AddSession(new("other", In(60)));

        Assert.False(c.ChangePin(TestPc.WrongPin, "222222", "pc", new("caller", In(60))));
        Assert.False(c.HasSession("caller"));
        Assert.True(c.ChangePin(TestPc.Pin, "222222", "pc", new("caller", In(60))));

        Assert.Equal("caller", Assert.Single(_pc.Restart().State.Sessions).TokenHash);
    }

    [Fact]
    public void SnapshotIsTakenWhileNothingCanChange()
    {
        _pc.Install();
        var clock = new HookedClock();
        var c = new Controller(_pc.Store, clock);
        Thread? change = null;
        clock.OnRead = () =>
        {
            clock.OnRead = null;
            change = new(() => c.SetInternet(false));
            change.Start();
            Assert.False(change.Join(TimeSpan.FromMilliseconds(200)));
        };

        var snapshot = c.Snapshot();

        Assert.NotNull(change);
        change.Join();
        Assert.True(snapshot.Settings.InternetOn);
        Assert.Equal(TestPc.Start, snapshot.Now);
        Assert.False(snapshot.Decision.Locked);
        Assert.Equal(ActionKind.None, snapshot.State.Action);
    }

    private sealed class HookedClock : TimeProvider
    {
        public Action? OnRead;

        public override DateTimeOffset GetUtcNow()
        {
            OnRead?.Invoke();
            return TestPc.Start;
        }
    }

    [Fact]
    public void ObserveHomeSavesOnlyWhenAwayLockedChanges()
    {
        var c = _pc.Install();
        File.Delete(_pc.StateFile);

        Assert.Equal(0, CountChanges(c, () => c.ObserveHome(true)));
        Assert.Equal(0, CountChanges(c, () => c.ObserveHome(false)));
        Assert.False(File.Exists(_pc.StateFile));

        Assert.Equal(1, CountChanges(c, () => GoAway(c, _pc)));
        Assert.True(_pc.Restart().State.AwayLocked);
        Assert.Equal(1, CountChanges(c, () => c.ObserveHome(true)));
        Assert.False(_pc.Restart().State.AwayLocked);
    }

    [Fact]
    public void ActionTakesEffectWhenSavingFails()
    {
        var c = _pc.Install();
        Directory.CreateDirectory(_pc.StateFile + ".tmp"); // the temporary file cannot be created
        var changes = 0;
        c.Changed += () => changes++;

        Assert.ThrowsAny<Exception>(c.LockNow);
        Assert.ThrowsAny<Exception>(() => c.CheckPin(TestPc.WrongPin, "pc"));

        Assert.True(c.Current.Locked);
        Assert.Equal(1, c.State.PinFailures["pc"].Count);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void ChangedIsRaisedOutsideTheLock()
    {
        var c = _pc.Install();
        var readFromAnotherThread = false;
        c.Changed += () => readFromAnotherThread = Task.Run(() => c.Current).Wait(TimeSpan.FromSeconds(5));

        c.LockNow();

        Assert.True(readFromAnotherThread);
    }

    // A folder where the temporary file should go makes every save fail.
    private void BreakSaving() => Directory.CreateDirectory(_pc.StateFile + ".tmp");

    private void RepairSaving() => Directory.Delete(_pc.StateFile + ".tmp");

    [Fact]
    public void RepeatingAnActionSavesWhatFailedToSave()
    {
        var c = _pc.Install();
        BreakSaving();
        Assert.ThrowsAny<Exception>(c.LockNow);
        Assert.ThrowsAny<Exception>(c.LockNow);

        RepairSaving();
        var changes = CountChanges(c, c.LockNow);

        Assert.Equal(0, changes);
        Assert.Equal(ActionKind.LockNow, _pc.Restart().State.Action);
    }

    [Fact]
    public void CallsThatChangeNothingStillRetryAFailedSave()
    {
        var c = _pc.Install();
        BreakSaving();
        Assert.ThrowsAny<Exception>(() => c.SetInternet(false));

        Assert.ThrowsAny<Exception>(() => c.SetInternet(false));
        Assert.ThrowsAny<Exception>(() => { c.CancelTimer(); });
        Assert.ThrowsAny<Exception>(() => c.SetBreaks([]));
        Assert.ThrowsAny<Exception>(() => c.SetAppBlocked("roblox", true));
        Assert.ThrowsAny<Exception>(() => c.ObserveHome(true));

        RepairSaving();
        c.ObserveHome(true);

        Assert.False(_pc.Restart().Settings.InternetOn);
    }

    [Fact]
    public void RightPinStillWorksWhileSavingFails()
    {
        var c = _pc.Install();
        BreakSaving();
        Assert.ThrowsAny<Exception>(c.LockNow);

        Assert.Equal(PinResult.Ok, c.CheckPin(TestPc.Pin, "pc"));

        RepairSaving();
        Assert.Equal(PinResult.Ok, c.CheckPin(TestPc.Pin, "pc"));
        Assert.Equal(ActionKind.LockNow, _pc.Restart().State.Action);
    }

    [Fact]
    public void MissingPinCountsAsAWrongTry()
    {
        var c = _pc.Install();

        Assert.Equal(PinResult.Wrong, c.CheckPin(null!, "pc"));

        Assert.Equal(1, c.State.PinFailures["pc"].Count);
    }

    [Fact]
    public void NullArgumentsAreRefused()
    {
        var c = _pc.Install();

        var changes = CountChanges(c, () =>
        {
            Assert.ThrowsAny<ArgumentException>(() => c.AddApp(null!, "game"));
            Assert.ThrowsAny<ArgumentException>(() => c.AddApp("Game", null!));
            Assert.ThrowsAny<ArgumentException>(() => c.SetBreaks(null!));
            Assert.ThrowsAny<ArgumentException>(() => c.SetBreaks([null!]));
            Assert.ThrowsAny<ArgumentException>(() => c.ChangePin(null!, "222222", "pc"));
            Assert.ThrowsAny<ArgumentException>(() => c.ChangePin(TestPc.Pin, null!, "pc"));
            Assert.ThrowsAny<ArgumentException>(() => c.ChangePin(TestPc.Pin, "222222", null!));
        });

        Assert.Equal(0, changes);
    }

    [Fact]
    public void SecretsAreNotPrinted()
    {
        var settings = TestPc.Settings;
        var session = new Session("secret-token-hash", In(1));

        Assert.DoesNotContain(settings.PinHash, settings.ToString());
        Assert.DoesNotContain(settings.PinHash.Split('$')[3], $"{settings}");
        Assert.DoesNotContain("secret-token-hash", session.ToString());
        Assert.DoesNotContain("secret-token-hash", $"{TestPc.Idle with { Sessions = [session] }}");
    }

    [Fact]
    public void FailingChangedHandlerIsIgnored()
    {
        var c = _pc.Install();
        var laterHandlerRan = false;
        c.Changed += () => throw new InvalidOperationException("handler");
        c.Changed += () => laterHandlerRan = true;

        Assert.True(c.LockIn(15));
        Assert.True(laterHandlerRan);

        BreakSaving();
        var error = Record.Exception(c.LockNow);
        Assert.True(error is IOException or UnauthorizedAccessException, $"{error?.GetType()}");
    }
}
