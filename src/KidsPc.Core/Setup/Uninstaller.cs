namespace KidsPc.Core;

/// <summary>
/// Removes everything, trying each step even if another fails. The internet comes back on before the service
/// goes, so that a power loss in between cannot leave it off with nothing to turn it on.
/// </summary>
internal sealed class Uninstaller(ISetupPc pc, ISetupConsole console)
{
    private readonly List<string> _left = [];

    public bool Run()
    {
        var questions = new SetupQuestions(pc, console);
        if (!questions.Confirm("This removes parental control from this PC, with its PIN, breaks and all other settings. Go on?")
            || !questions.KidsAreSignedOut([]))
        {
            console.Say("Stopped. Nothing was changed.");
            return false;
        }

        using var hold = pc.HoldOffInterruptions(startService: false);
        Try("Stopping parental control and closing lock screens", () =>
        {
            if (pc.Service() == ServiceState.Missing)
                return;
            try
            {
                pc.StopService(closeLockScreens: true);
            }
            catch (Exception e)
            {
                // Removed first, or Windows would start it again.
                pc.Log($"The service does not stop, so it is ended: {e}");
                pc.RemoveService();
                pc.EndService();
            }
        }, "Restart the PC, then run uninstall again.");
        Try("Turning the internet on", pc.TurnInternetOn, string.Join(Environment.NewLine,
            new[] { InternetRule.Name, InternetRule.OldName(InternetRule.Name), InternetRule.TrialName, InternetRule.OldName(InternetRule.TrialName) }
                .Select(DeleteRule)));
        Try("Removing it from Windows", () =>
        {
            if (pc.Service() != ServiceState.Missing)
                pc.RemoveService();
        }, "sc.exe delete KidsPc");
        Try("Removing it from Safe Mode", pc.RemoveFromSafeMode, """
            reg delete HKLM\SYSTEM\CurrentControlSet\Control\SafeBoot\Minimal\KidsPc /f
            reg delete HKLM\SYSTEM\CurrentControlSet\Control\SafeBoot\Network\KidsPc /f
            """);
        Try("Closing the control page's way through the firewall", pc.DisallowPage, DeleteRule(PageAddress.RuleName));

        // A lock screen that is still up writes to its log, which would bring the data folder back.
        Try("Waiting for lock screens to close (at most a few minutes)", pc.WaitUntilUnused, "Restart the PC, then run uninstall again.");
        var all = true;
        Try("Deleting the program", () => all = pc.RemoveProgram(), """
            Restart the PC, then delete the folders in C:\Program Files whose names start with KidsPc.
            """);
        Try("Deleting the settings", pc.RemoveData, """
            Restart the PC, then delete the folders in C:\ProgramData whose names start with KidsPc.
            """);

        console.Say();
        if (_left.Count > 0)
        {
            console.Say("Not everything could be removed. Run uninstall again, or do this by hand as administrator:");
            _left.ForEach(console.Say);
            return false;
        }
        console.Say("Parental control is removed. The internet is not blocked any more.");
        if (!all)
            console.Say("Some program files were in use. Windows deletes them when the PC restarts.");
        return true;
    }

    private static string DeleteRule(string name) => $"netsh advfirewall firewall delete rule name=\"{name}\"";

    private void Try(string name, Action step, string byHand)
    {
        console.Say($"  {name}...");
        try
        {
            step();
        }
        catch (Exception e)
        {
            pc.Log($"{name} failed: {e}");
            console.Say($"  This step did not work. {e.Message}");
            _left.Add($"- {name}:{Environment.NewLine}{byHand.Trim()}");
        }
    }
}
