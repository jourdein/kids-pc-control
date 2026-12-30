namespace KidsPc.Core;

/// <summary>Asks the parent. Every question gives null or false if they want to stop. Nothing here changes the PC.</summary>
internal sealed class SetupQuestions(ISetupPc pc, ISetupConsole console)
{
    /// <summary>Asks until the answer is yes or no. No more input counts as no.</summary>
    public bool Confirm(string question)
    {
        console.Say(question);
        while (console.Ask("Type YES or NO: ") is { } answer)
        {
            switch (answer.Trim().ToUpperInvariant())
            {
                case "YES":
                    return true;
                case "NO":
                    return false;
            }
        }
        return false;
    }

    public bool NoKidIsAdministrator()
    {
        console.Say("These accounts have administrator rights on this PC:");
        foreach (var account in pc.Administrators())
            console.Say($"  {account.Name}{(account.IsGroup ? " (a group: everyone in it)" : "")}"
                + $"{(account.IsDisabled ? " (turned off)" : "")}{(account.Sid == pc.Me.Sid ? " (you)" : "")}");
        console.Say("Someone with administrator rights can remove parental control, so the kids must not use any of these.");
        if (Confirm("Is it right that the kids use NONE of these accounts?"))
            return true;
        console.Say("""

            Stopped. Nothing was changed.
            First change the kids' account to a standard one: open Settings, Accounts, Other users. Choose the kids'
            account, then Change account type, then Standard User. It keeps its files and games.
            Make sure that you can sign in with an administrator account of your own before you do that.
            Then restart the PC and run this again.
            """);
        return false;
    }

    /// <summary>
    /// Asks to sign out whoever is signed in, as they could get in the way. False if the parent stops; they can
    /// also go on anyway.
    /// </summary>
    /// <param name="exemptSids">Those who may stay, besides the one running this.</param>
    public bool KidsAreSignedOut(string[] exemptSids)
    {
        while (Others(exemptSids) is { Length: > 0 } others)
        {
            console.Say($"""

                Still signed in on this PC: {string.Join(", ", others.Select(o => o.Name))}
                Please sign them out first: save their work, then in their account open Start, choose the account
                picture, then Sign out. Switching user is not enough.
                """);
            string? answer;
            do
            {
                answer = console.Ask("Type CHECK to look again, GO to go on anyway, or STOP: ")?.Trim().ToUpperInvariant();
                if (answer is null or "STOP")
                    return false;
                if (answer == "GO")
                    return true;
            }
            while (answer != "CHECK");
        }
        return true;
    }

    private SetupAccount[] Others(string[] exemptSids)
    {
        try
        {
            return [.. pc.SignedIn().Where(a => a.Sid != pc.Me.Sid && !exemptSids.Contains(a.Sid, StringComparer.OrdinalIgnoreCase))
                .DistinctBy(a => a.Sid)];
        }
        catch (Exception e)
        {
            pc.Log($"Who is signed in could not be read: {e}");
            return [];
        }
    }

    /// <summary>The settings a new install starts with.</summary>
    public Settings? NewSettings(bool testMode)
    {
        if (TimeZone() is not { } zone || HomeRouters() is not { } routers || NewPin() is not { } pinHash)
            return null;
        return new(zone, [], [AppRules.Roblox], InternetOn: true, routers, [pc.Me.Sid], pinHash, testMode);
    }

    private string? TimeZone()
    {
        const string advice = "Open Settings, Time & language, Date & time, and choose the right time zone. Then run this again.";
        console.Say();
        if (pc.TimeZone() is not { } zone || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _))
        {
            console.Say($"The PC's time zone could not be read. {advice}");
            return null;
        }
        if (Confirm($"Breaks will use this time zone: {zone}. Is that right?"))
            return zone;
        console.Say(advice);
        return null;
    }

    /// <summary>Empty if the parent goes on without them, and then the PC does not lock away from home.</summary>
    private string[]? HomeRouters()
    {
        console.Say();
        var problem = "The home network is not recorded.";
        if (Confirm("Is this PC connected to your home network now, by Wi-Fi or cable?"))
        {
            console.Say("Looking for your router...");
            string[] found = [];
            try
            {
                found = pc.RouterMacs();
            }
            catch (Exception e)
            {
                pc.Log($"The router could not be looked for: {e}");
            }
            if (HomeCheck.IsSetUp(found))
            {
                console.Say(found.Length == 1 ? "Found. This network now counts as home."
                    : $"Found {found.Length} routers. Each of their networks now counts as home.");
                return found;
            }
            problem = "No router was found.";
        }
        console.Say($"{problem} The PC will not lock when it leaves home. Everything else works.");
        return Confirm("Go on without that? (NO stops, so that you can connect the PC and run this again.)") ? [] : null;
    }

    /// <summary>The hash of a PIN typed twice.</summary>
    public string? NewPin()
    {
        console.Say();
        console.Say("Choose a parent PIN of 6 digits. You need it to unlock the PC and to open the control page.");
        while (console.AskHidden("New PIN (nothing shows as you type): ") is { } pin)
        {
            if (!PinHasher.IsPin(pin))
            {
                console.Say("A PIN must be exactly 6 digits. Try again.");
                continue;
            }
            if (console.AskHidden("The same PIN again: ") is not { } again)
                return null;
            if (again == pin)
                return PinHasher.Hash(pin);
            console.Say("Those were not the same. Try again.");
        }
        return null;
    }
}
