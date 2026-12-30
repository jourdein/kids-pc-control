using System.Net;

namespace KidsPc.Core;

/// <param name="Name">As Windows shows it, or the SID if it has no name.</param>
public record SetupAccount(string Name, string Sid, bool IsDisabled = false, bool IsGroup = false);

public enum ServiceState { Missing, Stopped, Running }

/// <summary>Whether what is in the data folder can be believed. A kid can create that folder before we do.</summary>
public enum FolderState
{
    Missing,

    /// <summary>It is ours and nobody else can get in.</summary>
    Safe,

    /// <summary>Everything in it is ours, but others can get in. Move the settings to a clean folder.</summary>
    Open,

    /// <summary>It is a link or somebody else's, or something in it is. Never read it.</summary>
    Unsafe,
}

/// <summary>
/// What <see cref="Installer"/> and <see cref="Uninstaller"/> need Windows to do. Any call may throw, with a
/// message a parent can read. Every change can be made again when it has already been made.
/// </summary>
public interface ISetupPc
{
    bool IsAdministrator { get; }

    /// <summary>Whether this is Windows' own SYSTEM account and not a person's.</summary>
    bool IsSystem { get; }

    SetupAccount Me { get; }

    /// <summary>The members of the local Administrators group.</summary>
    IReadOnlyList<SetupAccount> Administrators();

    string AccountName(string sid);

    /// <summary>Everyone signed in to Windows, also after switching user.</summary>
    IReadOnlyList<SetupAccount> SignedIn();

    /// <summary>The PC's time zone by its IANA name, or null if it has none.</summary>
    string? TimeZone();

    string[] RouterMacs();

    /// <summary>The PC's address on the home network, or else on the network it uses. Null if there is none.</summary>
    IPAddress? Address(string[] homeMacs);

    /// <summary>The networks for which Windows Firewall is off, or null if there are none.</summary>
    string? FirewallOffFor();

    FolderState DataFolder();

    /// <summary>
    /// Puts a folder that only SYSTEM and administrators can open in place of what is there. The settings are in
    /// it from the start, so that a power loss cannot leave an empty one.
    /// </summary>
    void ReplaceDataFolder(Settings settings, ControlState state);

    /// <summary>Like <see cref="StateStore.Load"/>. Call it only if the folder is safe or open.</summary>
    (Settings, ControlState)? Load();

    /// <summary>Like <see cref="StateStore.Save"/>. It fails if the folder is not safe.</summary>
    void Save(Settings settings, ControlState state);

    /// <summary>Makes a new certificate for the control page unless the one there is for this address.</summary>
    void EnsureCertificate(IPAddress address);

    /// <summary>The path of the program once it is installed.</summary>
    string InstalledProgram { get; }

    bool RunsInstalledProgram { get; }

    /// <summary>Copies the program next to where it will be installed.</summary>
    void StageProgram();

    /// <summary>Deletes that copy, and nothing else.</summary>
    void DropStagedProgram();

    /// <summary>
    /// Waits until no lock screen is using the installed files, and ends anything else that is. Throws if that
    /// takes too long.
    /// </summary>
    void WaitUntilUnused();

    /// <summary>Puts the copy in place and keeps the earlier version.</summary>
    void SwapProgram();

    /// <summary>Puts the earlier version back, if there was one.</summary>
    void RestoreProgram();

    /// <summary>Deletes the earlier version. Only for when the new one is known to work.</summary>
    void DropEarlierProgram();

    ServiceState Service();

    void RegisterService();

    /// <summary>Returns once the service runs, and has not ended again at once.</summary>
    void StartService();

    /// <param name="closeLockScreens">Otherwise a lock screen stays up for the next run to take over.</param>
    void StopService(bool closeLockScreens);

    void RemoveService();

    /// <summary>Ends the process of a service that does not stop.</summary>
    void EndService();

    void AddToSafeMode();

    void RemoveFromSafeMode();

    /// <summary>Lets the home network reach the control page.</summary>
    void AllowPage();

    void DisallowPage();

    /// <summary>Removes the firewall rule that turns the internet off, and that of the trial.</summary>
    void TurnInternetOn();

    /// <summary>
    /// It may be the program that is running. Returns false if Windows deletes the rest when the PC restarts.
    /// </summary>
    bool RemoveProgram();

    void RemoveData();

    /// <summary>
    /// Until disposed, Ctrl+C does nothing. If asked to, another process starts the service should this one be
    /// ended before that. It never throws.
    /// </summary>
    IDisposable HoldOffInterruptions(bool startService);

    /// <summary>For details that would mean nothing to a parent. It never throws.</summary>
    void Log(string message);
}

/// <summary>The window in which a parent answers questions.</summary>
public interface ISetupConsole
{
    /// <summary>Whether a person is typing. A PIN must never come from a file or another program.</summary>
    bool IsInteractive { get; }

    void Say(string text = "");

    /// <summary>Null if there is no more input.</summary>
    string? Ask(string question);

    /// <summary>Like <see cref="Ask"/>, but shows nothing of what is typed.</summary>
    string? AskHidden(string question);

    void ShowQr(string text);
}
