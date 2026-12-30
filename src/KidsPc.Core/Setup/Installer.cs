using System.Net;

namespace KidsPc.Core;

/// <summary>
/// Installs, updates and repairs. Everything is asked before anything is changed. Wherever the power goes, the
/// PC either works as before or can be set up by running the same command again: the settings are saved before
/// the service that needs them exists, and the service starts with Windows.
/// </summary>
internal sealed class Installer(ISetupPc pc, ISetupConsole console)
{
    private readonly SetupQuestions _questions = new(pc, console);

    private enum SavedKind { None, Good, Damaged }

    public bool Install(bool testMode)
    {
        var folder = pc.DataFolder();
        var (kind, saved) = ReadSaved(folder);
        if (kind == SavedKind.Damaged)
        {
            SayDamaged();
            return false;
        }

        var update = kind == SavedKind.Good;
        console.Say(update
            ? "Parental control is already set up on this PC. This updates it. Your settings and PIN are kept."
            : "This sets up parental control on this PC. A few questions first; nothing is changed until the end.");
        if (folder == FolderState.Unsafe)
            console.Say("(The folder for its settings was made by someone else. It will be replaced by an empty one.)");
        console.Say();
        console.Say($"Never locked: {(update ? string.Join(", ", saved.Settings.ExemptSids.Select(pc.AccountName)) : $"{pc.Me.Name} (you)")}. Every other account is.");
        if (!_questions.NoKidIsAdministrator())
            return false;

        var state = NewState;
        if (!update)
        {
            if (_questions.NewSettings(testMode) is not { } settings)
                return Stopped();
            saved = (settings, state);
        }
        console.Say();
        console.Say(testMode
            ? "Test mode will be ON: every lock ends by itself after 2 minutes."
            : "Test mode will be OFF: a lock lasts until it ends or a parent unlocks it.");
        if (!_questions.KidsAreSignedOut(saved.Settings.ExemptSids) || !_questions.Confirm(update ? "Update now?" : "Install now?"))
            return Stopped();

        console.Say();
        if (!MakeChanges(update, testMode, saved.Settings, saved.State))
            return false;

        console.Say(update ? "Done. Parental control is updated and running." : "Done. Parental control is running.");
        if (!update)
            console.Say("Roblox is blocked from the start. You can allow it on the control page.");
        ShowAddress(saved.Settings);
        SayReminders(testMode);
        return true;
    }

    private bool MakeChanges(bool update, bool testMode, Settings settings, ControlState state)
    {
        var hadService = pc.Service() != ServiceState.Missing;
        IPAddress? address = null; // Found first, as it can take seconds, and the PC is open while the service is stopped.
        BestEffort("Finding the PC's address", () => address = pc.Address(settings.HomeGatewayMacs));

        var changes = new Changes(pc, console);
        using var hold = pc.HoldOffInterruptions(startService: true);
        try
        {
            if (!pc.RunsInstalledProgram)
                changes.Make("Copying the program", pc.StageProgram,
                    () => BestEffort("Deleting the copy", pc.DropStagedProgram)); // The next run deletes it too.
            if (hadService)
                changes.Make("Stopping parental control for a moment", () => pc.StopService(closeLockScreens: true));

            if (update)
            {
                // Read again: until it stopped, the service could still change them.
                var before = (Settings: settings, State: state);
                changes.Make("Saving the settings", () =>
                {
                    before = pc.Load() ?? before;
                    Save(before.Settings with { TestMode = testMode }, before.State);
                }, () => Save(before.Settings, before.State));
            }
            else
            {
                changes.Make("Saving the settings", () => pc.ReplaceDataFolder(settings, state), pc.RemoveData);
            }

            // Before the service starts, so that both do not make one at the same time. It can do without.
            if (address is not null)
                BestEffort("Making the certificate", () => pc.EnsureCertificate(address));

            if (!pc.RunsInstalledProgram)
            {
                if (hadService)
                    changes.Make("Waiting for lock screens to close", pc.WaitUntilUnused);
                changes.Make("Putting the program in place", pc.SwapProgram, pc.RestoreProgram);
            }
            changes.Make("Letting your phone reach the control page", pc.AllowPage, hadService ? null : pc.DisallowPage);
            changes.Make("Registering it for Safe Mode", pc.AddToSafeMode, hadService ? null : pc.RemoveFromSafeMode);
            changes.Make("Registering it with Windows", pc.RegisterService, hadService ? null : pc.RemoveService);
            changes.Make("Starting parental control", pc.StartService, () => pc.StopService(closeLockScreens: true));
        }
        catch (Exception e) // Whatever it is, the PC must not stay without control.
        {
            if (e is not Changes.StepFailed)
                pc.Log($"Setup failed: {e}");
            var undone = changes.Undo();
            var runs = hadService && StartAgain();
            console.Say(AfterFailure(hadService, hadSettings: update, undone, runs));
            return false;
        }

        BestEffort("Deleting the earlier version", pc.DropEarlierProgram); // The next update tries again.
        return true;
    }

    private static string AfterFailure(bool hadService, bool hadSettings, bool undone, bool runs) =>
        (hadService, hadSettings, undone, runs) switch
        {
            (false, _, true, _) => "Parental control is not installed.",
            (false, _, false, _) => "Parental control is not installed, but parts of it are left. Run install again, or uninstall.",
            (true, _, _, false) => NotRunning,
            (true, false, _, true) => """

                This PC is NOT controlled now: the settings it had were missing or could not be used, so nothing is
                locked or blocked. Run install again.
                """,
            (true, true, true, true) => "The version you had is running again.",
            (true, true, false, true) => """
                Parental control is running, but it may not be the version or the settings you had: see above.
                Run install again.
                """,
        };

    private void BestEffort(string name, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            pc.Log($"{name} failed: {e}");
        }
    }

    public bool ShowAddress()
    {
        var (kind, saved) = ReadSaved(pc.DataFolder());
        if (kind == SavedKind.None)
            return NotInstalled();
        return ShowAddress(kind == SavedKind.Good ? saved.Settings : null);
    }

    private bool ShowAddress(Settings? settings)
    {
        console.Say();
        if (pc.Address(settings?.HomeGatewayMacs ?? []) is not { } address)
        {
            console.Say($"""
                This PC is not connected to a network, so the control page has no address yet.
                Connect it, then run this:  "{pc.InstalledProgram}" address
                """);
            return false;
        }

        // Without this the page still opens, with a warning that also names the wrong address.
        var certified = true;
        try
        {
            pc.EnsureCertificate(address);
        }
        catch (Exception e)
        {
            certified = false;
            pc.Log($"The certificate could not be made: {e}");
            console.Say($"The certificate for this address could not be saved: {e.Message}");
        }

        var url = PageAddress.Url(address);
        console.Say($"Control page:  {url}");
        console.Say();
        console.ShowQr(url);
        console.Say("""

            Scan the code with your phone, on the home Wi-Fi, or type the address in a browser.
            The first time, each phone or computer shows a certificate warning. For this address that is expected:
            choose Advanced or Show Details, then go on to the page.
            In your router's settings, reserve this address for this PC, so that it never changes.
            """);
        if (pc.FirewallOffFor() is { } networks)
            console.Say($"""

                Windows Firewall is off for {networks}. Until you turn it on (Windows Security, Firewall & network
                protection), the control page's internet switch does nothing.
                """);
        if (pc.Service() != ServiceState.Running)
        {
            console.Say(NotRunning);
            return false;
        }
        return certified;
    }

    private void SayReminders(bool testMode)
    {
        console.Say($"""

            {(testMode ? "Test mode is ON: every lock ends by itself after 2 minutes. To turn it off, run install without --test."
                : "Test mode is OFF.")}
            To remove parental control:  "{pc.InstalledProgram}" uninstall
            If you forget the PIN:       "{pc.InstalledProgram}" reset-pin
            Optional: set a BIOS password, so that nobody can start the PC from a USB stick.
            """);
    }

    public bool ResetPin()
    {
        var kind = ReadSaved(pc.DataFolder()).Kind;
        if (kind == SavedKind.None)
            return NotInstalled();
        if (kind == SavedKind.Damaged)
        {
            SayDamaged();
            return false;
        }
        if (_questions.NewPin() is not { } pinHash)
            return Stopped();

        if (!WithServiceStopped("Saving the new PIN", () =>
        {
            var (settings, state) = pc.Load() ?? throw new InvalidDataException("The saved settings have gone.");
            Save(settings with { PinHash = pinHash }, state with { PinFailures = [], Sessions = [] });
        }))
            return false;
        console.Say("Done. The new PIN works now. Every phone and computer must sign in again.");
        return true;
    }

    public bool Repair()
    {
        var (kind, saved) = ReadSaved(pc.DataFolder());
        if (kind == SavedKind.Good && !_questions.Confirm("""
            The saved settings are fine, so there is nothing to repair.
            Setting up again clears your PIN, breaks and app list. Do you want to do that?
            """))
            return Stopped();
        console.Say(kind == SavedKind.Good ? "" : "The saved settings cannot be used. Answer a few questions to set them up again.");

        var testMode = kind == SavedKind.Good && saved.Settings.TestMode;
        console.Say($"Never locked: {pc.Me.Name} (you). Every other account is.");
        if (!_questions.NoKidIsAdministrator())
            return false;
        if (_questions.NewSettings(testMode) is not { } settings || !_questions.KidsAreSignedOut([])
            || !_questions.Confirm("Save these settings now?"))
            return Stopped();

        if (!WithServiceStopped("Saving the settings", () => Save(settings, NewState)))
            return false;
        if (pc.Service() == ServiceState.Missing)
        {
            console.Say("The settings are saved, but parental control is not installed. Run install now.");
            return true;
        }
        console.Say($"Done. Set your breaks and apps again on the control page. Test mode is {(testMode ? "ON" : "OFF")}.");
        return true;
    }

    /// <summary>The running service holds the settings in memory and would overwrite them.</summary>
    private bool WithServiceStopped(string name, Action action)
    {
        var hadService = pc.Service() != ServiceState.Missing;
        var changes = new Changes(pc, console);
        var done = false;
        using var hold = pc.HoldOffInterruptions(startService: hadService);
        try
        {
            if (hadService)
                changes.Make("Stopping parental control for a moment", () => pc.StopService(closeLockScreens: false));
            changes.Make(name, action);
            done = true;
        }
        catch (Exception e)
        {
            if (e is not Changes.StepFailed)
                pc.Log($"{name} failed: {e}");
        }
        if (hadService && !StartAgain())
        {
            console.Say(NotRunning);
            return false;
        }
        return done;
    }

    private bool StartAgain()
    {
        try
        {
            pc.StartService();
            return true;
        }
        catch (Exception e)
        {
            pc.Log($"The service does not start again: {e}");
            return false;
        }
    }

    /// <summary>Twice, so that the backup is not an old PIN or an old test mode.</summary>
    private void Save(Settings settings, ControlState state)
    {
        if (pc.DataFolder() != FolderState.Safe)
        {
            pc.ReplaceDataFolder(settings, state);
            return;
        }
        pc.Save(settings, state);
        pc.Save(settings, state);
    }

    private (SavedKind Kind, (Settings Settings, ControlState State) Saved) ReadSaved(FolderState folder)
    {
        if (folder is not (FolderState.Safe or FolderState.Open))
            return default;
        try
        {
            if (pc.Load() is not { } saved)
                return default;
            _ = TimeZoneInfo.FindSystemTimeZoneById(saved.Item1.TimeZoneId);
            _ = RuleEngine.Evaluate(saved.Item1, saved.Item2, DateTimeOffset.UtcNow);
            return (SavedKind.Good, saved);
        }
        catch (Exception e)
        {
            pc.Log($"The saved settings cannot be used: {e}");
            return (SavedKind.Damaged, default);
        }
    }

    private static ControlState NewState => new(ActionKind.None, null, null, AwayLocked: false, [], []);

    private void SayDamaged() => console.Say("""
        The saved settings are damaged. Nothing was changed.
        Run the same program with repair instead of what you typed. It asks the setup questions again.
        """);

    private bool NotInstalled()
    {
        console.Say("Parental control is not installed on this PC. Run install first.");
        return false;
    }

    private bool Stopped()
    {
        console.Say("Stopped. Nothing was changed.");
        return false;
    }

    private const string NotRunning = """

        This PC is NOT controlled now: parental control is not running, so nothing is locked or blocked.
        Run install again. If that does not work, restart the PC and run it once more.
        """;
}
