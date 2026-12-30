namespace KidsPc.Core.Tests;

public class UninstallerTests
{
    private readonly FakeSetupPc _pc = FakeSetupPc.WithInstall();

    public UninstallerTests() => _pc.InternetBlocked = true;

    private static int Run(FakeSetupPc pc, FakeConsole console) => SetupCommands.Run(["uninstall"], pc, console);

    private void AssertGone()
    {
        Assert.Equal(ServiceState.Missing, _pc.ServiceNow);
        Assert.Null(_pc.Installed);
        Assert.Equal(FolderState.Missing, _pc.Folder);
        Assert.False(_pc.SafeMode);
        Assert.False(_pc.PageAllowed);
        Assert.False(_pc.InternetBlocked);
    }

    [Fact]
    public void RemovesEverything()
    {
        var console = new FakeConsole("yes");

        Assert.Equal(0, Run(_pc, console));

        AssertGone();
        Assert.Equal("StopService and close", _pc.Changes[0]);
        Assert.False(_pc.StartsServiceOnClose);
        // A lock screen that is still up would write its log into a folder that has just been deleted.
        Assert.True(_pc.Changes.IndexOf("WaitUntilUnused") < _pc.Changes.IndexOf("RemoveProgram"));
        Assert.Equal("RemoveData", _pc.Changes[^1]);
        Assert.Contains("removed", console.Shown);
    }

    [Theory]
    [InlineData]
    [InlineData("no")]
    public void AsksFirst(params string[] answers)
    {
        Assert.Equal(1, Run(_pc, new(answers)));

        Assert.Empty(_pc.Changes);
    }

    [Fact]
    public void DoingItTwiceDoesNoHarm()
    {
        Run(_pc, new("yes"));

        Assert.Equal(0, Run(_pc, new("yes")));

        AssertGone();
    }

    [Fact]
    public void RunFromItsOwnFolderTheRestGoesAtTheNextRestart()
    {
        _pc.RunsInstalledProgram = true;
        var console = new FakeConsole("yes");

        Assert.Equal(0, Run(_pc, console));

        Assert.Contains("when the PC restarts", console.Shown);
    }

    [Fact]
    public void AServiceThatDoesNotStopIsEndedBeforeTheInternetIsTurnedOn()
    {
        _pc.ServiceIgnoresStop = true;

        Run(_pc, new("yes"));

        AssertGone();
        Assert.True(_pc.Changes.IndexOf("EndService") < _pc.Changes.IndexOf("TurnInternetOn"));
    }

    [Fact]
    public void OneFailureDoesNotStopTheRestAndIsExplained()
    {
        foreach (var step in new[] { "TurnInternetOn", "RemoveService", "RemoveFromSafeMode", "DisallowPage", "RemoveProgram", "RemoveData" })
        {
            var pc = FakeSetupPc.WithInstall();
            pc.Fail = c => { if (c == step) throw new IOException("made to fail"); };
            var console = new FakeConsole("yes");

            Assert.Equal(1, Run(pc, console));

            Assert.Equal(7, pc.Changes.Count); // The stop and all others.
            Assert.Contains("made to fail", console.Shown);
            Assert.Contains("by hand", console.Shown);
        }
    }

    [Fact]
    public void AfterAPowerLossAnywhereItCanBeRunAgain()
    {
        for (var lasts = 1; lasts <= 8; lasts++)
        {
            var pc = FakeSetupPc.WithInstall();
            pc.PowerLastsFor = lasts;
            Run(pc, new("yes"));
            Assert.True(pc.PowerLost);
            pc.Restart();

            Assert.Equal(0, Run(pc, new("yes")));
            Assert.Equal(ServiceState.Missing, pc.ServiceNow);
            Assert.Null(pc.Installed);
        }
    }
}
