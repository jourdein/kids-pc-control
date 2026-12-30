using System.Net;

namespace KidsPc.Core.Tests;

/// <summary>Stands in for the PC during setup. It refuses what would go wrong on a real one.</summary>
internal sealed class FakeSetupPc : ISetupPc
{
    internal const string ParentSid = "S-1-5-21-1-1-1-1002";
    internal const string NewVersion = "new";
    internal const string OldVersion = "old";

    private string? _staged;
    private string? _spare;

    /// <summary>What was changed, in order.</summary>
    internal List<string> Changes { get; } = [];
    internal List<string> Logged { get; } = [];

    /// <summary>Called with the name of a change before it is made, to throw where the test wants it.</summary>
    internal Action<string> Fail { get; set; } = _ => { };

    /// <summary>The power goes right after this many changes.</summary>
    internal int PowerLastsFor { get; set; } = int.MaxValue;
    internal bool PowerLost { get; private set; }

    internal ServiceState ServiceNow { get; set; } = ServiceState.Missing;
    internal string? Installed { get; set; }
    internal bool Copied => _staged is not null || _spare is not null;

    /// <summary>Whether the version that worked before is still on the disk somewhere.</summary>
    internal bool HasOldVersion => Installed == OldVersion || _spare == OldVersion;

    /// <summary>The PC's address was looked for, which takes seconds, while nothing controlled the PC.</summary>
    internal bool WastedTimeWhileStopped { get; private set; }
    internal Queue<SetupAccount[]> OthersSignedIn { get; } = [];
    internal FolderState Folder { get; set; } = FolderState.Missing;
    internal (Settings, ControlState)? Saved { get; set; }
    internal (Settings, ControlState)? Backup { get; set; }
    internal bool Damaged { get; set; }
    internal IPAddress? CertificateFor { get; set; }
    internal bool SafeMode { get; set; }
    internal bool PageAllowed { get; set; }
    internal bool InternetBlocked { get; set; }
    internal bool ServiceIgnoresStop { get; set; }
    internal bool? StartsServiceOnClose { get; private set; }
    internal bool Holding { get; private set; }

    public bool IsAdministrator { get; set; } = true;
    public bool IsSystem { get; set; }
    public SetupAccount Me { get; } = new("PC\\parent", ParentSid);
    internal List<SetupAccount> Admins { get; } =
        [new("PC\\Administrator", "S-1-5-21-1-1-1-500", IsDisabled: true), new("PC\\parent", ParentSid)];
    internal string? Zone { get; set; } = "Asia/Kuala_Lumpur";
    internal Func<string[]> Routers { get; set; } = () => ["AA-BB-CC-DD-EE-FF"];
    internal IPAddress? OwnAddress { get; set; } = IPAddress.Parse("192.168.1.50");
    internal string? FirewallOff { get; set; }
    public bool RunsInstalledProgram { get; set; }
    public string InstalledProgram => @"C:\Program Files\KidsPc\service\KidsPc.Service.exe";

    /// <summary>As after a finished install.</summary>
    internal static FakeSetupPc WithInstall(bool testMode = false) => new()
    {
        ServiceNow = ServiceState.Running,
        Installed = OldVersion,
        Folder = FolderState.Safe,
        Saved = (TestPc.Settings with { TestMode = testMode, ExemptSids = [ParentSid] }, TestPc.Idle with { Action = ActionKind.LockNow }),
        CertificateFor = IPAddress.Parse("192.168.1.50"),
        SafeMode = true,
        PageAllowed = true,
    };

    /// <summary>Starts the PC again after a power loss. The service starts with Windows.</summary>
    internal void Restart()
    {
        PowerLost = false;
        PowerLastsFor = int.MaxValue;
        ServiceNow = ServiceNow == ServiceState.Missing ? ServiceState.Missing
            : Installed is null ? ServiceState.Stopped : ServiceState.Running;
    }

    private void Change(string name, Action change)
    {
        Read();
        Fail(name);
        change();
        Changes.Add(name);
        if (Changes.Count >= PowerLastsFor)
        {
            PowerLost = true;
            Read();
        }
    }

    private void Read()
    {
        if (PowerLost)
            throw new InvalidOperationException("The power is off.");
    }

    private static void Must(bool condition, string what)
    {
        if (!condition)
            throw new Xunit.Sdk.XunitException(what);
    }

    public IReadOnlyList<SetupAccount> Administrators() => Admins;
    public string AccountName(string sid) => Admins.FirstOrDefault(a => a.Sid == sid)?.Name ?? sid;
    public string? TimeZone() => Zone;
    public string[] RouterMacs() => Routers();
    public IReadOnlyList<SetupAccount> SignedIn() => [Me, .. OthersSignedIn.TryDequeue(out var others) ? others : []];

    public IPAddress? Address(string[] homeMacs)
    {
        WastedTimeWhileStopped |= ServiceNow == ServiceState.Stopped;
        return OwnAddress;
    }
    public string? FirewallOffFor() => FirewallOff;

    public FolderState DataFolder()
    {
        Read();
        return Folder;
    }

    public void ReplaceDataFolder(Settings settings, ControlState state) => Change(nameof(ReplaceDataFolder), () =>
    {
        Must(ServiceNow != ServiceState.Running, "The service still uses the folder.");
        (Folder, Saved, Backup, Damaged, CertificateFor) = (FolderState.Safe, (settings, state), (settings, state), false, null);
    });

    public (Settings, ControlState)? Load()
    {
        Must(Folder is FolderState.Safe or FolderState.Open, "Read a folder that is not to be trusted.");
        return Damaged ? throw new InvalidDataException("damaged") : Saved;
    }

    public void Save(Settings settings, ControlState state) => Change(nameof(Save), () =>
    {
        Must(ServiceNow != ServiceState.Running, "The service would overwrite this.");
        Must(Folder == FolderState.Safe, "Saved to a folder that is not safe.");
        Backup = Damaged ? Backup : Saved;
        Saved = (settings, state);
        Damaged = false;
    });

    public void EnsureCertificate(IPAddress address) => Change(nameof(EnsureCertificate), () =>
    {
        Must(Folder == FolderState.Safe, "Saved to a folder that is not safe.");
        CertificateFor = address;
    });

    public void StageProgram() => Change(nameof(StageProgram), () =>
    {
        Must(!RunsInstalledProgram, "Copied onto itself.");
        if (Installed is null && _spare is not null)
            Installed = _spare;
        _staged = NewVersion;
    });

    public void DropStagedProgram() => Change(nameof(DropStagedProgram), () => _staged = null);

    public void WaitUntilUnused() => Change(nameof(WaitUntilUnused), () => { });

    public void SwapProgram() => Change(nameof(SwapProgram), () =>
    {
        Must(ServiceNow != ServiceState.Running, "The service is using the files.");
        (_spare, Installed) = (_spare ?? Installed, null);
        Fail("SwapProgram, half done");
        (Installed, _staged) = (_staged, null);
    });

    public void RestoreProgram() => Change(nameof(RestoreProgram), () =>
    {
        Must(ServiceNow != ServiceState.Running, "The service is using the files.");
        if (_staged is null)
            (Installed, _staged) = (null, Installed);
        if (Installed is null)
            (Installed, _spare) = (_spare, null);
    });

    public void DropEarlierProgram() => Change(nameof(DropEarlierProgram), () =>
    {
        Must(Installed is not null && ServiceNow == ServiceState.Running, "Deleted the last version that works.");
        _spare = null;
    });

    public ServiceState Service()
    {
        Read();
        return ServiceNow;
    }

    public void RegisterService() => Change(nameof(RegisterService), () =>
    {
        if (ServiceNow == ServiceState.Missing)
            ServiceNow = ServiceState.Stopped;
    });

    public void StartService() => Change(nameof(StartService), () =>
    {
        Must(ServiceNow != ServiceState.Missing, "There is no service to start.");
        if (Installed is null)
            throw new InvalidOperationException("The program is missing.");
        ServiceNow = ServiceState.Running;
    });

    public void StopService(bool closeLockScreens) => Change($"{nameof(StopService)} {(closeLockScreens ? "and close" : "only")}", () =>
    {
        if (ServiceIgnoresStop && ServiceNow == ServiceState.Running)
            throw new TimeoutException("It does not stop.");
        if (ServiceNow == ServiceState.Running)
            ServiceNow = ServiceState.Stopped;
    });

    public void RemoveService() => Change(nameof(RemoveService), () =>
    {
        // Windows keeps a running service until it ends.
        if (ServiceNow == ServiceState.Stopped)
            ServiceNow = ServiceState.Missing;
    });

    public void EndService() => Change(nameof(EndService), () => ServiceNow = ServiceState.Missing);

    public void AddToSafeMode() => Change(nameof(AddToSafeMode), () => SafeMode = true);
    public void RemoveFromSafeMode() => Change(nameof(RemoveFromSafeMode), () => SafeMode = false);
    public void AllowPage() => Change(nameof(AllowPage), () => PageAllowed = true);
    public void DisallowPage() => Change(nameof(DisallowPage), () => PageAllowed = false);

    public void TurnInternetOn() => Change(nameof(TurnInternetOn), () =>
    {
        Must(ServiceNow != ServiceState.Running, "The service would turn it off again.");
        InternetBlocked = false;
    });

    public bool RemoveProgram()
    {
        Change(nameof(RemoveProgram), () => (Installed, _staged, _spare) = (null, null, null));
        return !RunsInstalledProgram;
    }

    public void RemoveData() => Change(nameof(RemoveData), () =>
        (Folder, Saved, Backup, Damaged, CertificateFor) = (FolderState.Missing, null, null, false, null));

    public IDisposable HoldOffInterruptions(bool startService)
    {
        Holding = true;
        StartsServiceOnClose = startService;
        return new Release(() => Holding = false);
    }

    public void Log(string message) => Logged.Add(message);

    private sealed class Release(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
}

/// <summary>Answers with what the test gives, and then has no more input.</summary>
internal sealed class FakeConsole(params string[] answers) : ISetupConsole
{
    /// <summary>The window goes away when this is said.</summary>
    internal string? GoneAt { get; init; }
    private bool _gone;

    private readonly Queue<string> _answers = new(answers);

    /// <summary>All that was shown, with "[hidden]" where something was typed unseen.</summary>
    internal string Shown { get; private set; } = "";
    internal string? Qr { get; private set; }
    internal int Unused => _answers.Count;
    public bool IsInteractive { get; init; } = true;

    public void Say(string text = "")
    {
        _gone |= GoneAt is not null && text.Contains(GoneAt);
        if (_gone)
            throw new IOException("The window is gone.");
        Shown += text + "\n";
    }

    public string? Ask(string question)
    {
        var answer = _answers.TryDequeue(out var a) ? a : null;
        Shown += $"{question}{answer}\n";
        return answer;
    }

    public string? AskHidden(string question)
    {
        Shown += $"{question}[hidden]\n";
        return _answers.TryDequeue(out var a) ? a : null;
    }

    public void ShowQr(string text)
    {
        Qr = text;
        Shown += $"[QR code: {text}]\n";
    }
}
