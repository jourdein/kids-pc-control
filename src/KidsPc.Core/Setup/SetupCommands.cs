namespace KidsPc.Core;

/// <summary>What a parent can ask the program to do, from an administrator Command Prompt.</summary>
public static class SetupCommands
{
    /// <summary>Returns the exit code: 0 if it was done.</summary>
    public static int Run(string[] args, ISetupPc pc, ISetupConsole window)
    {
        var console = new QuietConsole(window);
        Func<bool>? command = args switch
        {
            ["install"] => () => new Installer(pc, console).Install(testMode: false),
            ["install", "--test"] => () => new Installer(pc, console).Install(testMode: true),
            ["address"] => () => new Installer(pc, console).ShowAddress(),
            ["reset-pin"] => () => new Installer(pc, console).ResetPin(),
            ["repair"] => () => new Installer(pc, console).Repair(),
            ["uninstall"] => () => new Uninstaller(pc, console).Run(),
            _ => null,
        };
        if (command is null)
        {
            console.Say("""
                KidsPc.Service.exe: parental control for this PC. Use one of these:
                  install          Set it up, or update it. Your settings and PIN are kept.
                  install --test   The same, but every lock ends by itself after 2 minutes.
                  address          Show the control page's address and QR code again.
                  reset-pin        Choose a new parent PIN.
                  repair           Set it up again if the saved settings are damaged.
                  uninstall        Remove it from this PC.
                """);
            return 1;
        }

        var (allowed, refusal) = Check(args[0], pc, console);
        if (!allowed)
        {
            console.Say(refusal);
            return 1;
        }
        try
        {
            return command() ? 0 : 1;
        }
        catch (Exception e)
        {
            pc.Log($"{args[0]} failed: {e}");
            console.Say($"This did not work: {e.Message}");
            return 1;
        }
    }

    private static (bool, string) Check(string command, ISetupPc pc, ISetupConsole console)
    {
        if (!pc.IsAdministrator)
            return (false, """
                This needs administrator rights. Nothing was changed.
                Open Start, type cmd, right-click Command Prompt and choose Run as administrator. Then try again.
                """);
        if (pc.IsSystem && command is ("install" or "repair"))
            return (false, """
                This was started by Windows' own SYSTEM account (for example with PsExec). Nothing was changed.
                Run it from a normal administrator Command Prompt, signed in as the parent.
                """);
        if (command != "address" && !console.IsInteractive)
            return (false, "The answers must be typed in this window, not come from a file or another program. Nothing was changed.");
        return (true, "");
    }
}
