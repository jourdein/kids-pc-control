namespace KidsPc.Core.Tests;

public sealed class RunningAppsTests : IDisposable
{
    private readonly TestPc _pc = new();

    public void Dispose() => _pc.Dispose();

    private sealed record Program(uint SessionId, string? File) : IRunningProgram
    {
        public string Path => File ?? throw new IOException("It has just ended.");
        public void End() => Assert.Fail("Listing must not close anything.");
        public void Dispose() { }
    }

    private sealed class Programs(params Program[] running) : IPrograms
    {
        public bool Fails { get; init; }
        public IReadOnlyList<UserSession> Sessions() => Fails ? throw new IOException("no sessions") :
        [
            new(1, FakeWindowsPc.KidSid, 10, true, false),
            new(2, FakeWindowsPc.ParentSid, 11, false, true),
        ];
        public IEnumerable<IRunningProgram> Running() => running;
    }

    private string[] Names(IPrograms programs) =>
        new RunningApps(programs, @"C:\Windows", _pc.Clock, new(Path.Combine(_pc.Folder, "test.log"))).Names([FakeWindowsPc.ParentSid]);

    [Fact]
    public void OnlyTheKidsOwnProgramsSortedAndOnce() => Assert.Equal(["chrome", "Minecraft.Windows", "RobloxPlayerBeta"], Names(new Programs(
        new(1, @"C:\Users\Kid\AppData\Local\Roblox\RobloxPlayerBeta.exe"),
        new(1, @"C:\Program Files\Google\Chrome\chrome.exe"),
        new(1, @"C:\Program Files\Google\Chrome\CHROME.EXE"),
        new(1, null),
        new(1, @"C:\Program Files\WindowsApps\Minecraft_1\Minecraft.Windows.exe"),
        new(1, @"c:\windows\System32\notepad.exe"),
        new(1, @"C:\Program Files\KidsPc\cover\KidsPc.Cover.exe"),
        new(1, @"D:\odd\explorer.exe"),
        new(2, @"C:\Parent\Secret.exe"))));

    [Fact]
    public void AFailureGivesAnEmptyList() => Assert.Empty(Names(new Programs { Fails = true }));
}
