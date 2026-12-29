namespace KidsPc.Core;

/// <summary>Someone signed in to Windows, whether or not their session is the one on screen.</summary>
/// <param name="LogonId">Differs each time someone signs in, even if the session number is used again.</param>
/// <param name="IsActive">False after switching user.</param>
/// <param name="IsAdministrator">In the local Administrators group, elevated or not.</param>
public record UserSession(uint Id, string Sid, long LogonId, bool IsActive, bool IsAdministrator);

/// <summary>A running lock screen. Disposing it does not stop it.</summary>
public interface ICover : IDisposable
{
    uint SessionId { get; }

    /// <summary>Null while it is running.</summary>
    uint? ExitCode { get; }

    /// <summary>
    /// Asks it to give the normal desktop back and end. Returns false if it could not be told yet, which
    /// is normal just after it has started.
    /// </summary>
    bool RequestStop();
}

/// <summary>What the <see cref="Enforcer"/> needs Windows to do. Any call may throw.</summary>
public interface IWindowsPc
{
    IReadOnlyList<UserSession> Sessions();

    /// <summary>Lock screens running now, including any started before this service was.</summary>
    IReadOnlyList<ICover> RunningCovers();

    ICover StartCover(uint sessionId);

    /// <summary>Gives the lock screen in that session, if there is one, its current text.</summary>
    void ShowOnCover(uint sessionId, CoverView view);

    void ShowWarning(uint sessionId, Warning warning);

    /// <summary>Goes to the Windows sign-in screen. Programs keep running.</summary>
    void Disconnect(uint sessionId);
}
