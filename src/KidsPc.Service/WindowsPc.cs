using KidsPc.Core;

namespace KidsPc.Service;

/// <summary>The real Windows behind the <see cref="Enforcer"/>.</summary>
internal sealed class WindowsPc(CoverPipe pipe, LogFile log) : IWindowsPc
{
    IReadOnlyList<UserSession> IWindowsPc.Sessions() => Sessions.List(log);

    public IReadOnlyList<ICover> RunningCovers() => CoverProcess.Running(log);

    public ICover StartCover(uint sessionId) => SessionLauncher.StartCover(sessionId);

    public void ShowOnCover(uint sessionId, CoverView view) => pipe.Show(sessionId, view);

    public void ShowWarning(uint sessionId, Warning warning) => SessionLauncher.ShowWarning(sessionId, warning);

    public void Disconnect(uint sessionId) => Sessions.Disconnect(sessionId);
}
