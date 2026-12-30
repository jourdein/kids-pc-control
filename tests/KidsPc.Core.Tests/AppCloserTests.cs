namespace KidsPc.Core.Tests;

public sealed class AppCloserTests : IDisposable
{
    private const string Beta = @"C:\Users\kid\AppData\Local\Roblox\Versions\version-1\RobloxPlayerBeta.exe";
    private const string Store = @"C:\Program Files\WindowsApps\ROBLOXCORPORATION.ROBLOX_2.7_x64__abc\Windows10Universal.exe";
    private const string Notepad = @"C:\Windows\notepad.exe";

    private readonly TestPc _pc = new();
    private readonly LogFile _log;
    private readonly FakePrograms _windows = new();
    private readonly List<string> _told = [];
    private readonly AppCloser _closer;

    public AppCloserTests()
    {
        _log = new(Path.Combine(_pc.Folder, "test.log"));
        _closer = new(_windows, _pc.Clock, _log, _told.Add);
    }

    public void Dispose() => _pc.Dispose();

    private string Log => File.Exists(_log.FilePath) ? File.ReadAllText(_log.FilePath) : "";

    private void Tick(params BlockedApp[] apps) => _closer.Tick(apps, [FakeWindowsPc.ParentSid]);

    private static BlockedApp App(string[] names, string[] paths, bool blocked = true) => new("x", "X", names, paths, blocked);

    [Fact]
    public void ClosesBothVersionsOfRobloxAndNothingElse()
    {
        var beta = _windows.Run(1, Beta.ToUpperInvariant());
        var store = _windows.Run(1, Store.ToLowerInvariant());
        var notepad = _windows.Run(1, Notepad);

        Tick(AppRules.Roblox);

        Assert.True(beta.Ended);
        Assert.True(store.Ended);
        Assert.False(notepad.Ended);
        Assert.Equal([beta.FullPath!, store.FullPath!], _told);
        Assert.All(_windows.All, p => Assert.True(p.Disposed));
    }

    [Fact]
    public void OnlySessionsOfSignedInPeopleWhoAreNotExemptAreTouched()
    {
        _windows.SignedIn.Add(new(2, FakeWindowsPc.ParentSid.ToLowerInvariant(), 20, true, true));
        var service = _windows.Run(0, Beta);
        var parent = _windows.Run(2, Beta);
        var signInScreen = _windows.Run(3, Beta);
        var kid = _windows.Run(1, Beta);

        Tick(AppRules.Roblox);

        Assert.True(kid.Ended);
        Assert.DoesNotContain(new[] { service, parent, signInScreen }, p => p.Ended);
    }

    [Fact]
    public void SessionZeroIsNeverTouchedEvenIfListed()
    {
        _windows.SignedIn.Add(new(0, FakeWindowsPc.KidSid, 20, true, false));
        var service = _windows.Run(0, Beta);

        Tick(AppRules.Roblox);

        Assert.False(service.Ended);
    }

    [Theory]
    [InlineData(@"C:\Windows\explorer.exe")]
    [InlineData(@"C:\Windows\System32\CSRSS.EXE")]
    [InlineData(@"C:\Program Files\KidsPc\cover\KidsPc.Cover.exe")]
    public void WhatWindowsOrKidsPcNeedsIsNeverClosed(string path)
    {
        var needed = _windows.Run(1, path);

        Tick(App([Path.GetFileNameWithoutExtension(path.Split('\\')[^1])], [@"C:\"]));

        Assert.False(needed.Ended);
    }

    [Fact]
    public void BlankEntriesMatchNothing()
    {
        var notepad = _windows.Run(1, Notepad);

        Tick(App(["", " "], ["", " "]));

        Assert.False(notepad.Ended);
    }

    [Theory]
    [InlineData("roblox")]
    [InlineData("PlayerBeta")]
    public void NameMustMatchInFull(string name)
    {
        var beta = _windows.Run(1, Beta);

        Tick(App([name], []));

        Assert.False(beta.Ended);
    }

    [Fact]
    public void NameMayBeGivenWithExe()
    {
        var beta = _windows.Run(1, Beta);

        Tick(App([" robloxplayerbeta.EXE "], []));

        Assert.True(beta.Ended);
    }

    [Fact]
    public void NoScanWhenNothingIsBlocked()
    {
        Tick();
        Tick(AppRules.Roblox with { Blocked = false });
        Assert.Equal(0, _windows.Calls);

        Tick(AppRules.Roblox);
        Assert.NotEqual(0, _windows.Calls);
    }

    [Fact]
    public void AnAppThatIsNotBlockedStaysOpenWhileAnotherIsClosed()
    {
        var beta = _windows.Run(1, Beta);
        var notepad = _windows.Run(1, Notepad);

        Tick(AppRules.Roblox with { Blocked = false }, App(["notepad"], []));

        Assert.False(beta.Ended);
        Assert.True(notepad.Ended);
    }

    [Fact]
    public void OneThatCannotBeReadOrEndedDoesNotStopTheOthers()
    {
        var unreadable = _windows.Run(1, null);
        var stubborn = _windows.Run(1, Beta, canEnd: false);
        var last = _windows.Run(1, Store);

        for (var i = 0; i < 5; i++)
            Tick(AppRules.Roblox);

        Assert.True(last.Ended);
        Assert.True(unreadable.Disposed && stubborn.Disposed);
        Assert.DoesNotContain(Beta, _told);
        Assert.Equal(1, Log.Split("Could not close").Length - 1);
        Assert.Equal(1, Log.Split("could not be read").Length - 1);
    }

    [Fact]
    public void AnAppThatRestartsEverySecondIsLoggedEveryTenMinutes()
    {
        for (var i = 0; i < 601; i++)
        {
            _windows.All.Clear();
            _windows.Run(1, Beta);
            Tick(AppRules.Roblox);
            _pc.Clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(601, _told.Count);
        var lines = Log.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Contains(Beta, lines[0]);
        Assert.Contains("599 more times", lines[1]);
    }

    private sealed class FakePrograms : IPrograms
    {
        internal List<UserSession> SignedIn { get; } = [new(1, FakeWindowsPc.KidSid, 10, true, false)];
        internal List<Program> All { get; } = [];
        internal int Calls { get; private set; }

        internal Program Run(uint session, string? path, bool canEnd = true)
        {
            All.Add(new(session, path, canEnd));
            return All[^1];
        }

        public IReadOnlyList<UserSession> Sessions()
        {
            Calls++;
            return SignedIn;
        }

        public IEnumerable<IRunningProgram> Running()
        {
            Calls++;
            return All.Where(p => !p.Ended);
        }
    }

    private sealed class Program(uint session, string? path, bool canEnd) : IRunningProgram
    {
        internal string? FullPath => path;
        internal bool Ended { get; private set; }
        internal bool Disposed { get; private set; }
        public uint SessionId => session;
        string IRunningProgram.Path => path ?? throw new InvalidOperationException("No path.");
        public void End() => Ended = canEnd ? true : throw new InvalidOperationException("Access denied.");
        public void Dispose() => Disposed = true;
    }
}
