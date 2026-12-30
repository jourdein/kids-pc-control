using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using KidsPc.Core;
using static KidsPc.Service.NativeMethods;

namespace KidsPc.Service;

/// <summary>The real PC behind the setup commands, which decide what to do.</summary>
internal sealed class SetupPc : ISetupPc
{
    // A lock screen without a service gives up after 2 minutes.
    private static readonly TimeSpan LongestUse = TimeSpan.FromSeconds(150);
    private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CloseWindowLimit = TimeSpan.FromSeconds(4); // Windows gives 5.

    private static readonly string s_installed =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "KidsPc");
    private static readonly string s_source =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..")).TrimEnd(Path.DirectorySeparatorChar);

    // Not in the data folder: that may not exist, be somebody else's, or be about to go.
    private readonly LogFile _log = new(Path.Combine(Path.GetTempPath(), "KidsPc-setup.log"));
    private readonly InstalledFiles _files = new(s_source, s_installed);
    private readonly CoverCloseRequest _closeRequest = new(ServiceFolder.Path);
    private readonly DataFolder _data;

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

    public void MakeCleanDataFolder() => _data.MakeClean();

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

    public void SwapProgram() => _files.Swap();

    public void RestoreProgram() => _files.Restore();

    public void DropSpareProgram() => _files.DropSpares();

    /// <summary>
    /// Lock screens end by themselves in time. What is left after that is ended, because anyone may run a
    /// program from that folder and keep it open.
    /// </summary>
    public void WaitUntilUnused()
    {
        Process.EnterDebugMode(); // Without it, an administrator cannot see into other people's programs.
        var programs = new AppBlocker(_log);
        long start = Stopwatch.GetTimestamp();
        while (true)
        {
            bool endThem = Stopwatch.GetElapsedTime(start) > LongestUse;
            if (!UsesInstalledFiles(programs, endThem)) return;
            if (Stopwatch.GetElapsedTime(start) > LongestUse + EndLimit)
                throw new TimeoutException("A lock screen does not close. Restart the PC and try again.");
            Thread.Sleep(500);
        }
    }

    private bool UsesInstalledFiles(AppBlocker programs, bool endThem)
    {
        bool used = false;
        foreach (IRunningProgram program in programs.Running())
        {
            using (program)
            {
                try
                {
                    if (!program.Path.StartsWith(s_installed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                    used = true;
                    if (endThem) program.End();
                }
                catch (Exception e)
                {
                    _log.WriteChanged("Looking for programs in use", e.Message);
                }
            }
        }
        return used;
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

    public void EndService() => ServiceManager.End();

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

    public IDisposable HoldOffInterruptions(bool startService) => new Hold(startService, _log);

    public void Log(string message) => _log.Write(message);

    private sealed class Hold : IDisposable
    {
        private readonly PosixSignalRegistration _windowClosed;

        public Hold(bool startService, LogFile log)
        {
            Console.CancelKeyPress += IgnoreCtrlC;
            _windowClosed = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ =>
            {
                log.Write("The window was closed before setup had finished.");
                if (startService) TryToStart(log);
            });
        }

        public void Dispose()
        {
            _windowClosed.Dispose();
            Console.CancelKeyPress -= IgnoreCtrlC;
        }

        private static void IgnoreCtrlC(object? sender, ConsoleCancelEventArgs e) => e.Cancel = true;

        /// <summary>Windows ends this process a few seconds after the window was closed, whatever it is doing.</summary>
        private static void TryToStart(LogFile log)
        {
            long start = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(start) < CloseWindowLimit)
            {
                try
                {
                    if (ServiceManager.TryStart()) return;
                }
                catch (Exception e)
                {
                    log.WriteChanged("Starting the service", e.Message);
                }
                Thread.Sleep(100);
            }
        }
    }
}
