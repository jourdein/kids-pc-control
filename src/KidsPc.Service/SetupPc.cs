using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Security.Principal;
using KidsPc.Core;
using static KidsPc.Service.NativeMethods;

namespace KidsPc.Service;

/// <summary>The real PC behind the setup commands, which decide what to do.</summary>
internal sealed class SetupPc : ISetupPc
{
    private static readonly string s_installed =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "KidsPc");
    private static readonly string s_source =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..")).TrimEnd(Path.DirectorySeparatorChar);

    // Not in the data folder: that may not exist, be somebody else's, or be about to go.
    private readonly LogFile _log = OpenLog();
    private readonly InstalledFiles _files = new(s_source, s_installed);
    private readonly CoverCloseRequest _closeRequest = new(ServiceFolder.Path);
    private readonly DataFolder _data;

    public static LogFile OpenLog() => new(Path.Combine(Path.GetTempPath(), "KidsPc-setup.log"));

    public SetupPc()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier me = identity.User ?? throw new InvalidOperationException("This account has no SID.");
        IsAdministrator = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator); // False without elevation.
        IsSystem = identity.IsSystem;
        Me = new(identity.Name, me.Value);
        _data = new(ServiceFolder.Path, me, _log);
    }

    public bool IsAdministrator { get; }

    public bool IsSystem { get; }

    public SetupAccount Me { get; }

    public IReadOnlyList<SetupAccount> Administrators() => LocalAdministrators.List();

    public string AccountName(string sid) => LocalAdministrators.NameOf(sid);

    public IReadOnlyList<SetupAccount> SignedIn() => Sessions.Accounts();

    public string? TimeZone()
    {
        string region;
        try
        {
            region = RegionInfo.CurrentRegion.TwoLetterISORegionName;
        }
        catch (ArgumentException)
        {
            region = "";
        }
        return TimeZones.ToIana(TimeZoneInfo.Local.Id, region);
    }

    public string[] RouterMacs() => GatewayProbe.CurrentMacs();

    public IPAddress? Address(string[] homeMacs) => GatewayProbe.OwnAddress(homeMacs);

    public string? FirewallOffFor()
    {
        try
        {
            return new InternetSwitch().TurnedOffFor();
        }
        catch (Exception e)
        {
            Log($"The firewall could not be asked: {e}");
            return null;
        }
    }

    public FolderState DataFolder() => _data.State();

    public void ReplaceDataFolder(Settings settings, ControlState state) => _data.Replace(settings, state);

    public (Settings, ControlState)? Load() => new StateStore(ServiceFolder.Path).Load();

    public void Save(Settings settings, ControlState state)
    {
        MustBeSafe();
        new StateStore(ServiceFolder.Path).Save(settings, state);
    }

    public void EnsureCertificate(IPAddress address)
    {
        MustBeSafe();
        using var file = new CertificateFile(ServiceFolder.Path, TimeProvider.System, _log);
        file.EnsureFor(address);
    }

    private void MustBeSafe()
    {
        if (_data.State() != FolderState.Safe)
            throw new IOException($"Others can open the folder {ServiceFolder.Path}. Run install again, which mends that.");
    }

    public string InstalledProgram { get; } = Path.Combine(s_installed, "service", "KidsPc.Service.exe");

    public bool RunsInstalledProgram { get; } = s_source.Equals(s_installed, StringComparison.OrdinalIgnoreCase);

    public void StageProgram() => _files.Stage();

    public void DropStagedProgram() => _files.DropStaged();

    public void SwapProgram() => _files.Swap();

    public void RestoreProgram() => _files.Restore();

    public void DropEarlierProgram() => _files.DropEarlier();

    public void WaitUntilUnused()
    {
        SeeOtherPeoplesPrograms();
        var programs = new AppBlocker(_log);
        var open = new List<IDisposable>();
        try
        {
            FilesInUse.WaitUntilFree(() =>
            {
                open.ForEach(p => p.Dispose());
                open.Clear();
                var users = new List<ProgramInUse>();
                foreach (AppBlocker.RunningProgram program in programs.Running())
                {
                    open.Add(program);
                    if (UsesInstalledFiles(program)) users.Add(new(MayBeLockScreen(program), program.End));
                }
                return users;
            }, TimeProvider.System, Thread.Sleep, _log.Write);
        }
        finally
        {
            open.ForEach(p => p.Dispose());
        }
    }

    private bool UsesInstalledFiles(AppBlocker.RunningProgram program)
    {
        try
        {
            return program.Id != Environment.ProcessId // Uninstall may run from there itself.
                && program.Path.StartsWith(s_installed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e)
        {
            _log.WriteChanged("Looking for programs in use", e.Message); // It may just have ended.
            return false;
        }
    }

    /// <summary>If in doubt, yes: ending a real one could leave a kid's screen black.</summary>
    private bool MayBeLockScreen(AppBlocker.RunningProgram program)
    {
        try
        {
            return new SecurityIdentifier(program.UserSid).IsWellKnown(WellKnownSidType.LocalSystemSid);
        }
        catch (Exception e)
        {
            _log.WriteChanged("Looking whose program it is", e.Message);
            return true;
        }
    }

    /// <summary>Without this right, which administrators have but must turn on, they are closed to an administrator.</summary>
    private void SeeOtherPeoplesPrograms()
    {
        try
        {
            Process.EnterDebugMode();
        }
        catch (Exception e)
        {
            Log($"The right to open other people's programs could not be turned on: {e.Message}");
        }
    }

    public ServiceState Service() => ServiceManager.State();

    public void RegisterService() => ServiceManager.Register(InstalledProgram);

    public void StartService() => ServiceManager.Start();

    public void StopService(bool closeLockScreens)
    {
        if (!closeLockScreens || _data.State() is not (FolderState.Safe or FolderState.Open))
        {
            ServiceManager.Stop(); // Lock screens then close by themselves after 2 minutes, unless it starts again.
            return;
        }
        _closeRequest.Make();
        try
        {
            ServiceManager.Stop();
        }
        finally
        {
            _closeRequest.Clear();
        }
    }

    public void RemoveService() => ServiceManager.Remove();

    public void EndService()
    {
        SeeOtherPeoplesPrograms(); // The service runs as SYSTEM.
        ServiceManager.End();
    }

    public void AddToSafeMode() => ServiceManager.AddToSafeMode();

    public void RemoveFromSafeMode() => ServiceManager.RemoveFromSafeMode();

    public void AllowPage() => PageRule.Add(InstalledProgram);

    public void DisallowPage() => PageRule.Remove();

    public void TurnInternetOn() => InternetSwitch.RemoveRules(_log);

    public bool RemoveProgram()
    {
        if (RunsInstalledProgram) LoadAllParts();
        Environment.CurrentDirectory = Environment.SystemDirectory; // Windows keeps a folder that is some program's current one.
        return _files.Remove(path =>
        {
            if (!MoveFileEx(path, null, MOVEFILE_DELAY_UNTIL_REBOOT)) throw LastError("MoveFileEx");
        });
    }

    /// <summary>.NET reads the parts of a program when they are first used, and soon they will not be there.</summary>
    private static void LoadAllParts()
    {
        foreach (string file in Directory.GetFiles(AppContext.BaseDirectory, "*.dll"))
        {
            try
            {
                Assembly.LoadFrom(file);
            }
            catch (Exception e) when (e is BadImageFormatException or FileLoadException)
            {
                // Not a .NET file, or not one that can be loaded, so nothing here uses it.
            }
        }
    }

    public void RemoveData() => _data.Remove();

    public IDisposable HoldOffInterruptions(bool startService) => new SetupHold(startService, _log);

    public void Log(string message) => _log.Write(message);
}
