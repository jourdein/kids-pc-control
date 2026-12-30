using System.Net;

namespace KidsPc.Core.Tests;

public class InstallerTests
{
    // No kids among the administrators, the time zone is right, at home, the PIN twice, go.
    private static readonly string[] Fresh = ["yes", "yes", "yes", TestPc.Pin, TestPc.Pin, "yes"];
    private static readonly string[] Update = ["yes", "yes"];

    private readonly FakeSetupPc _new = new();

    private static int Run(FakeSetupPc pc, FakeConsole console, params string[] command)
    {
        var code = SetupCommands.Run(command, pc, console);
        Assert.False(pc.Holding);
        Assert.DoesNotContain(TestPc.Pin, console.Shown);
        Assert.DoesNotContain(pc.Logged, l => l.Contains(TestPc.Pin));
        return code;
    }

    private static void AssertWorks(FakeSetupPc pc, string version = FakeSetupPc.NewVersion)
    {
        Assert.Equal(ServiceState.Running, pc.ServiceNow);
        Assert.Equal(version, pc.Installed);
        Assert.Equal(FolderState.Safe, pc.Folder);
        Assert.True(pc.SafeMode);
        Assert.True(pc.PageAllowed);
        Assert.True(PinHasher.Verify(TestPc.Pin, pc.Saved!.Value.Item1.PinHash));
    }

    private static void AssertNothingLeft(FakeSetupPc pc)
    {
        Assert.Equal(ServiceState.Missing, pc.ServiceNow);
        Assert.Null(pc.Installed);
        Assert.False(pc.Copied);
        Assert.Equal(FolderState.Missing, pc.Folder);
        Assert.False(pc.SafeMode);
        Assert.False(pc.PageAllowed);
    }

    [Fact]
    public void AFreshInstallSavesTheAnswersAndRuns()
    {
        var console = new FakeConsole(Fresh);

        Assert.Equal(0, Run(_new, console, "install"));

        AssertWorks(_new);
        Assert.False(_new.Copied);
        var (settings, state) = _new.Saved!.Value;
        Assert.Equal("Asia/Kuala_Lumpur", settings.TimeZoneId);
        Assert.Equal(["AA-BB-CC-DD-EE-FF"], settings.HomeGatewayMacs);
        Assert.Equal([FakeSetupPc.ParentSid], settings.ExemptSids);
        Assert.Equal([AppRules.Roblox], settings.Apps);
        Assert.True(settings.InternetOn);
        Assert.Empty(settings.Breaks);
        Assert.False(settings.TestMode);
        Assert.Equal(ActionKind.None, state.Action);
        Assert.Equal(0, console.Unused);
        Assert.Equal("https://192.168.1.50:8443", console.Qr);
        Assert.Equal(_new.OwnAddress, _new.CertificateFor);
    }

    [Fact]
    public void TheEndTellsWhatAParentNeeds()
    {
        var console = new FakeConsole(Fresh);

        Run(_new, console, "install", "--test");

        Assert.True(_new.Saved!.Value.Item1.TestMode);
        Assert.Contains("Test mode is ON", console.Shown);
        Assert.Contains("\"C:\\Program Files\\KidsPc\\service\\KidsPc.Service.exe\" uninstall", console.Shown);
        Assert.Contains("router", console.Shown);
        Assert.Contains("BIOS", console.Shown);
        Assert.Contains("Roblox is blocked", console.Shown);
        Assert.Contains("PC\\Administrator (turned off)", console.Shown);
    }

    [Fact]
    public void AFirewallThatIsOffIsPointedOut()
    {
        _new.FirewallOff = "private networks";
        var console = new FakeConsole(Fresh);

        Run(_new, console, "install");

        Assert.Contains("Windows Firewall is off for private networks", console.Shown);
    }

    [Theory]
    [InlineData("install")]
    [InlineData("uninstall")]
    [InlineData("address")]
    [InlineData("reset-pin")]
    [InlineData("repair")]
    public void EveryCommandNeedsAnAdministrator(string command)
    {
        var pc = FakeSetupPc.WithInstall();
        pc.IsAdministrator = false;
        var console = new FakeConsole();

        Assert.Equal(1, Run(pc, console, command));

        Assert.Empty(pc.Changes);
        Assert.Contains("Run as administrator", console.Shown);
    }

    [Theory]
    [InlineData("install")]
    [InlineData("repair")]
    public void SystemCannotBeTheExemptParent(string command)
    {
        _new.IsSystem = true;

        Assert.Equal(1, Run(_new, new(Fresh), command));

        Assert.Empty(_new.Changes);
    }

    [Theory]
    [InlineData("install")]
    [InlineData("uninstall")]
    [InlineData("reset-pin")]
    [InlineData("repair")]
    public void AnswersMustBeTyped(string command)
    {
        var pc = FakeSetupPc.WithInstall();

        Assert.Equal(1, Run(pc, new("yes", TestPc.Pin, TestPc.Pin, "yes") { IsInteractive = false }, command));

        Assert.Empty(pc.Changes);
    }

    [Theory]
    [InlineData]
    [InlineData("instal")]
    [InlineData("install", "--tset")]
    [InlineData("uninstall", "now")]
    public void AnythingElseListsTheCommands(params string[] args)
    {
        var console = new FakeConsole();

        Assert.Equal(1, Run(_new, console, args));

        Assert.Empty(_new.Changes);
        foreach (var command in new[] { "install", "install --test", "uninstall", "address", "reset-pin", "repair" })
            Assert.Contains(command, console.Shown);
    }

    [Fact]
    public void StoppingAtAnyQuestionChangesNothing()
    {
        for (var answered = 0; answered < Fresh.Length; answered++)
        {
            Assert.Equal(1, Run(_new, new(Fresh[..answered]), "install"));
            if (Fresh[answered] == "yes")
                Assert.Equal(1, Run(_new, new([.. Fresh[..answered], "no", "no"]), "install"));
        }

        Assert.Empty(_new.Changes);
    }

    [Fact]
    public void AKidWhoIsAnAdministratorStopsTheInstallAndSaysWhatToDo()
    {
        var console = new FakeConsole("no");

        Run(_new, console, "install");

        Assert.Contains("Change account type", console.Shown);
        Assert.Contains("Standard User", console.Shown);
    }

    [Fact]
    public void WrongAnswersAreAskedAgain()
    {
        var console = new FakeConsole("maybe", "", "YES", "yes", "yes",
            "12345", "1234567", "12345a", TestPc.Pin, TestPc.WrongPin, TestPc.Pin, TestPc.Pin, " Yes ");

        Assert.Equal(0, Run(_new, console, "install"));

        Assert.Contains("exactly 6 digits", console.Shown);
        Assert.Contains("not the same", console.Shown);
        Assert.DoesNotContain("12345", console.Shown);
        AssertWorks(_new);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutARouterTheParentIsToldAndCanGoOn(bool fails)
    {
        _new.Routers = () => fails ? throw new IOException("no adapters") : [];
        var console = new FakeConsole("yes", "yes", "yes", "yes", TestPc.Pin, TestPc.Pin, "yes");

        Assert.Equal(0, Run(_new, console, "install"));

        Assert.Empty(_new.Saved!.Value.Item1.HomeGatewayMacs);
        Assert.Contains("will not lock when it leaves home", console.Shown);
    }

    [Fact]
    public void ANetworkThatIsNotHomeIsNotRecorded()
    {
        Assert.Equal(0, Run(_new, new("yes", "yes", "no", "yes", TestPc.Pin, TestPc.Pin, "yes"), "install"));

        Assert.Empty(_new.Saved!.Value.Item1.HomeGatewayMacs);
    }

    [Fact]
    public void AnUnknownTimeZoneStopsTheInstall()
    {
        _new.Zone = null;

        Assert.Equal(1, Run(_new, new(Fresh), "install"));

        Assert.Empty(_new.Changes);
    }

    [Fact]
    public void WithoutAnAddressTheInstallWorksAndSaysHowToGetIt()
    {
        _new.OwnAddress = null;
        var console = new FakeConsole(Fresh);

        Assert.Equal(0, Run(_new, console, "install"));

        AssertWorks(_new);
        Assert.Null(console.Qr);
        Assert.Contains("\" address", console.Shown);
    }

    [Fact]
    public void AFolderSomeoneElseMadeIsReplacedAndNeverRead()
    {
        _new.Folder = FolderState.Unsafe;
        _new.Saved = (TestPc.Settings with { PinHash = "planted" }, TestPc.Idle);

        Assert.Equal(0, Run(_new, new(Fresh), "install"));

        AssertWorks(_new);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnUpdateKeepsEverythingButTestMode(bool before, bool after)
    {
        var pc = FakeSetupPc.WithInstall(testMode: before);
        var (settings, state) = pc.Saved!.Value;
        var console = new FakeConsole(Update);

        Assert.Equal(0, Run(pc, console, after ? ["install", "--test"] : ["install"]));

        AssertWorks(pc);
        Assert.Equal((settings with { TestMode = after }, state), pc.Saved);
        Assert.Equal(pc.Saved, pc.Backup);
        Assert.Contains("StopService and close", pc.Changes);
        Assert.DoesNotContain("[hidden]", console.Shown);
        Assert.True(pc.StartsServiceOnClose);
    }

    [Fact]
    public void RunFromItsOwnFolderAnUpdateOnlyChangesTestMode()
    {
        var pc = FakeSetupPc.WithInstall(testMode: true);
        pc.RunsInstalledProgram = true;

        Assert.Equal(0, Run(pc, new(Update), "install"));

        AssertWorks(pc, FakeSetupPc.OldVersion);
        Assert.False(pc.Saved!.Value.Item1.TestMode);
    }

    [Fact]
    public void AnUpdateMovesSettingsOutOfAFolderThatOthersCanOpen()
    {
        var pc = FakeSetupPc.WithInstall();
        pc.Folder = FolderState.Open;

        Assert.Equal(0, Run(pc, new(Update), "install"));

        AssertWorks(pc);
        Assert.Equal(ActionKind.LockNow, pc.Saved!.Value.Item2.Action);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DamagedSettingsPointToRepair(bool unreadable)
    {
        var pc = FakeSetupPc.WithInstall();
        pc.Damaged = unreadable;
        pc.Saved = (pc.Saved!.Value.Item1 with { TimeZoneId = "Nowhere/Nothing" }, pc.Saved!.Value.Item2);
        var console = new FakeConsole(Fresh);

        Assert.Equal(1, Run(pc, console, "install"));

        Assert.Empty(pc.Changes);
        Assert.Contains("repair", console.Shown);
    }

    /// <summary>The changes a run without failures makes.</summary>
    private static List<string> ChangesOf(Func<FakeSetupPc> pc, string[] answers, params string[] command)
    {
        var good = pc();
        Assert.Equal(0, Run(good, new(answers), command));
        return good.Changes;
    }

    [Fact]
    public void AFailedStepOfAFreshInstallLeavesNothing()
    {
        foreach (var step in ChangesOf(() => new(), Fresh, "install").Except(["DropEarlierProgram", "EnsureCertificate"]))
        {
            var pc = new FakeSetupPc { Fail = c => { if (c == step) throw new IOException("made to fail"); } };
            var console = new FakeConsole(Fresh);

            Assert.True(Run(pc, console, "install") == 1, step);

            Assert.Contains("made to fail", console.Shown);
            AssertNothingLeft(pc);
        }
    }

    [Fact]
    public void AFailedStepOfAnUpdateLeavesTheOldVersionRunning()
    {
        foreach (var step in ChangesOf(() => FakeSetupPc.WithInstall(true), Update, "install").Distinct()
            .Except(["DropEarlierProgram", "EnsureCertificate"]))
        {
            // Only the first time, as the same step may be needed to go back.
            var pc = FakeSetupPc.WithInstall(true);
            var before = pc.Saved;
            var failed = false;
            pc.Fail = c =>
            {
                if (c != step || failed)
                    return;
                failed = true;
                throw new IOException("made to fail");
            };

            Assert.True(Run(pc, new(Update), "install") == 1, step);

            AssertWorks(pc, FakeSetupPc.OldVersion);
            Assert.Equal(before, pc.Saved);
            Assert.False(pc.Copied, step);
        }
    }

    [Fact]
    public void AServiceThatDoesNotStopIsLeftRunning()
    {
        var pc = FakeSetupPc.WithInstall();
        pc.ServiceIgnoresStop = true;

        Assert.Equal(1, Run(pc, new(Update), "install"));

        AssertWorks(pc, FakeSetupPc.OldVersion);
    }

    [Fact]
    public void IfNothingStartsAgainTheParentIsTold()
    {
        var pc = FakeSetupPc.WithInstall();
        pc.Fail = c => { if (c == "StartService") throw new IOException("made to fail"); };
        var console = new FakeConsole(Update);

        Assert.Equal(1, Run(pc, console, "install"));

        Assert.Contains("NOT controlled now", console.Shown);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterAPowerLossAnywhereInstallCanBeRunAgain(bool update)
    {
        FakeSetupPc Pc() => update ? FakeSetupPc.WithInstall() : new();
        var steps = ChangesOf(Pc, update ? Update : Fresh, "install").Count;
        for (var lasts = 1; lasts <= steps; lasts++)
        {
            var pc = Pc();
            pc.PowerLastsFor = lasts;
            try
            {
                Run(pc, new(update ? Update : Fresh), "install");
            }
            catch (InvalidOperationException) when (pc.PowerLost)
            {
            }
            Assert.True(pc.PowerLost);
            pc.Restart();

            // It controls the PC with settings the parent knows, or not at all.
            if (update)
                Assert.Equal(ServiceState.Running, pc.ServiceNow);
            if (pc.ServiceNow != ServiceState.Missing)
                Assert.True(PinHasher.Verify(TestPc.Pin, pc.Saved!.Value.Item1.PinHash));

            Assert.Equal(0, Run(pc, new(pc.Saved is null ? Fresh : Update), "install"));
            AssertWorks(pc);
            Assert.False(pc.Copied);
        }
    }

    [Fact]
    public void AddressShowsItAndMakesACertificateForIt()
    {
        var pc = FakeSetupPc.WithInstall();
        pc.OwnAddress = IPAddress.Parse("192.168.1.77");
        var console = new FakeConsole();

        Assert.Equal(0, Run(pc, console, "address"));

        Assert.Equal("https://192.168.1.77:8443", console.Qr);
        Assert.Contains("https://192.168.1.77:8443", console.Shown);
        Assert.Contains("warning", console.Shown);
        Assert.Equal(["EnsureCertificate"], pc.Changes);
        Assert.Equal(pc.OwnAddress, pc.CertificateFor);
    }

    [Fact]
    public void AddressNeedsANetwork()
    {
        var pc = FakeSetupPc.WithInstall();
        pc.OwnAddress = null;

        Assert.Equal(1, Run(pc, new(), "address"));

        Assert.Empty(pc.Changes);
    }

    [Fact]
    public void AddressStillShowsItWhenTheCertificateFails()
    {
        var pc = FakeSetupPc.WithInstall();
        pc.Fail = _ => throw new IOException("made to fail");
        var console = new FakeConsole();

        Assert.Equal(1, Run(pc, console, "address"));

        Assert.NotNull(console.Qr);
        Assert.Contains("made to fail", console.Shown);
    }

    [Theory]
    [InlineData("address")]
    [InlineData("reset-pin")]
    public void WithoutAnInstallThereIsNothingToChange(string command)
    {
        var console = new FakeConsole("654321", "654321");

        Assert.Equal(1, Run(_new, console, command));

        Assert.Empty(_new.Changes);
        Assert.Contains("not installed", console.Shown);
    }

    [Fact]
    public void ResetPinSignsEveryoneOutAndKeepsTheRest()
    {
        var pc = FakeSetupPc.WithInstall();
        var (settings, state) = pc.Saved!.Value;
        pc.Saved = (settings, state with { PinFailures = new() { ["pc"] = new(5, TestPc.Start) }, Sessions = [new("abc", TestPc.Start)] });

        Assert.Equal(0, Run(pc, new("654321", "654321"), "reset-pin"));

        var (now, stateNow) = pc.Saved!.Value;
        Assert.True(PinHasher.Verify("654321", now.PinHash));
        Assert.Equal(settings with { PinHash = now.PinHash }, now);
        Assert.Empty(stateNow.PinFailures);
        Assert.Empty(stateNow.Sessions);
        Assert.Equal(ActionKind.LockNow, stateNow.Action);
        Assert.Equal(pc.Saved, pc.Backup);
        Assert.Equal(["StopService only", "Save", "Save", "StartService"], pc.Changes);
    }

    [Theory]
    [InlineData("StopService only")]
    [InlineData("Save")]
    public void AFailedPinChangeStillStartsTheService(string step)
    {
        var pc = FakeSetupPc.WithInstall();
        pc.Fail = c => { if (c == step) throw new IOException("made to fail"); };

        Assert.Equal(1, Run(pc, new("654321", "654321"), "reset-pin"));

        AssertWorks(pc, FakeSetupPc.OldVersion);
    }

    [Fact]
    public void ResetPinPointsToRepairWhenTheSettingsAreDamaged()
    {
        var pc = FakeSetupPc.WithInstall();
        pc.Damaged = true;
        var console = new FakeConsole("654321", "654321");

        Assert.Equal(1, Run(pc, console, "reset-pin"));

        Assert.Empty(pc.Changes);
        Assert.Contains("repair", console.Shown);
    }

    [Fact]
    public void RepairReplacesDamagedSettings()
    {
        var pc = FakeSetupPc.WithInstall();
        pc.Damaged = true;

        Assert.Equal(0, Run(pc, new(Fresh), "repair"));

        AssertWorks(pc, FakeSetupPc.OldVersion);
        Assert.Equal(ActionKind.None, pc.Saved!.Value.Item2.Action);
        Assert.Equal(pc.Saved, pc.Backup);
    }

    [Fact]
    public void RepairAsksBeforeReplacingGoodSettings()
    {
        var pc = FakeSetupPc.WithInstall(testMode: true);
        var before = pc.Saved;

        Assert.Equal(1, Run(pc, new("no"), "repair"));
        Assert.Equal(before, pc.Saved);
        Assert.Empty(pc.Changes);

        Assert.Equal(0, Run(pc, new(["yes", .. Fresh]), "repair"));
        Assert.Equal(ActionKind.None, pc.Saved!.Value.Item2.Action);
        Assert.True(pc.Saved!.Value.Item1.TestMode);
    }

    [Fact]
    public void RepairWithoutAServiceSaysToInstall()
    {
        _new.Folder = FolderState.Safe;
        _new.Damaged = true;
        var console = new FakeConsole(Fresh);

        Assert.Equal(0, Run(_new, console, "repair"));

        Assert.NotNull(_new.Saved);
        Assert.Contains("install", console.Shown);
        Assert.Equal(0, Run(_new, new(Update), "install"));
        AssertWorks(_new);
    }

    [Fact]
    public void AStepThatKeepsFailingNeverLosesTheOldVersionOrLiesAboutIt()
    {
        var steps = ChangesOf(() => FakeSetupPc.WithInstall(), Update, "install").Append("SwapProgram, half done").Distinct()
            .Except(["DropEarlierProgram", "EnsureCertificate"]).ToList();
        foreach (var step in steps)
        foreach (var alsoRestore in new[] { false, true })
        {
            var pc = FakeSetupPc.WithInstall();
            pc.Fail = c =>
            {
                if (c == step || (alsoRestore && c == "RestoreProgram"))
                    throw new IOException("made to fail");
            };
            var console = new FakeConsole(Update);

            Assert.True(Run(pc, console, "install") == 1, step);

            Assert.True(pc.HasOldVersion, step);
            var works = pc is { ServiceNow: ServiceState.Running, Installed: FakeSetupPc.OldVersion };
            if (!works)
                Assert.DoesNotContain("The version you had is running again", console.Shown);
            if (pc.ServiceNow != ServiceState.Running)
                Assert.Contains("NOT controlled now", console.Shown);

            pc.Fail = _ => { };
            Assert.Equal(0, Run(pc, new(Update), "install"));
            AssertWorks(pc);
        }
    }

    [Theory]
    [InlineData("Stopping")]
    [InlineData("Saving")]
    [InlineData("Putting the program")]
    [InlineData("Starting")]
    public void AWindowThatHasGoneDoesNotLeaveThePcUncontrolled(string when)
    {
        var pc = FakeSetupPc.WithInstall();

        SetupCommands.Run(["install"], pc, new FakeConsole(Update) { GoneAt = when });

        Assert.Equal(ServiceState.Running, pc.ServiceNow);
        Assert.False(pc.Holding);
        Assert.True(pc.Installed is not null && pc.Folder == FolderState.Safe);
    }

    [Theory]
    [InlineData("Stopping")]
    [InlineData("Saving")]
    public void AWindowThatGoesDuringAPinChangeDoesNotEither(string when)
    {
        var pc = FakeSetupPc.WithInstall();

        SetupCommands.Run(["reset-pin"], pc, new FakeConsole("654321", "654321") { GoneAt = when });

        AssertWorksWithAnyPin(pc);
    }

    private static void AssertWorksWithAnyPin(FakeSetupPc pc)
    {
        Assert.Equal(ServiceState.Running, pc.ServiceNow);
        Assert.NotNull(pc.Saved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheAddressIsFoundBeforeTheServiceStops(bool settingsWereLost)
    {
        var pc = FakeSetupPc.WithInstall();
        if (settingsWereLost)
            pc.Saved = null;

        Assert.Equal(0, Run(pc, new(settingsWereLost ? Fresh : Update), "install"));

        Assert.False(pc.WastedTimeWhileStopped);
        Assert.NotNull(pc.CertificateFor);
    }

    [Theory]
    [InlineData(FolderState.Safe)]
    [InlineData(FolderState.Unsafe)]
    public void WithoutUsableSettingsAFailureDoesNotClaimThatThePcIsControlled(FolderState folder)
    {
        var pc = FakeSetupPc.WithInstall();
        (pc.Saved, pc.Folder) = (null, folder);
        pc.Fail = c => { if (c == "RegisterService") throw new IOException("made to fail"); };
        var console = new FakeConsole(Fresh);

        Assert.Equal(1, Run(pc, console, "install"));

        Assert.DoesNotContain("running again", console.Shown);
        Assert.Contains("NOT controlled now", console.Shown);
        Assert.Contains("Run install again", console.Shown);
    }

    [Fact]
    public void APowerLossNeverLosesSettingsFromAFolderThatOthersCanOpen()
    {
        FakeSetupPc Open()
        {
            var pc = FakeSetupPc.WithInstall();
            pc.Folder = FolderState.Open;
            return pc;
        }

        for (var lasts = 1; lasts <= ChangesOf(Open, Update, "install").Count; lasts++)
        {
            var pc = Open();
            pc.PowerLastsFor = lasts;
            Run(pc, new(Update), "install");
            Assert.True(pc.PowerLost);
            pc.Restart();

            Assert.Equal(ActionKind.LockNow, pc.Saved!.Value.Item2.Action);
        }
    }

    [Theory]
    [InlineData("install")]
    [InlineData("repair")]
    [InlineData("uninstall")]
    public void KidsWhoAreSignedInAreNamedBeforeAnythingChanges(string command)
    {
        var pc = FakeSetupPc.WithInstall();
        SetupAccount kids = new("PC\\kids", FakeWindowsPc.KidSid);
        pc.OthersSignedIn.Enqueue([kids]);
        pc.OthersSignedIn.Enqueue([kids]);
        string[] before = command switch { "install" => ["yes"], "repair" => ["yes", .. Fresh[..^1]], _ => ["yes"] };
        var stopped = new FakeConsole([.. before, "stop"]);

        Assert.Equal(1, Run(pc, stopped, command));
        Assert.Empty(pc.Changes);
        Assert.Contains("PC\\kids", stopped.Shown);

        string[] after = command == "uninstall" ? [] : ["yes"];
        var checkedAgain = new FakeConsole([.. before, "what", "check", .. after]);
        Assert.Equal(0, Run(pc, checkedAgain, command)); // Signed out by the second look.
        Assert.Equal(0, checkedAgain.Unused);
    }

    [Fact]
    public void AnUpdateCanGoOnWithKidsSignedIn()
    {
        var pc = FakeSetupPc.WithInstall();
        pc.OthersSignedIn.Enqueue([new("PC\\kids", FakeWindowsPc.KidSid)]);

        Assert.Equal(0, Run(pc, new("yes", "go", "yes"), "install"));

        AssertWorks(pc);
    }
}
