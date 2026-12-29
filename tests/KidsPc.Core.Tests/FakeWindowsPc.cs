namespace KidsPc.Core.Tests;

/// <summary>Stands in for Windows: the test decides who is signed in and what fails.</summary>
internal sealed class FakeWindowsPc : IWindowsPc
{
    internal const string KidSid = "S-1-5-21-1-1-1-1001";
    internal const string ParentSid = "S-1-5-21-1-1-1-1002";

    internal sealed class Cover(uint sessionId) : ICover
    {
        public uint SessionId => sessionId;
        public uint? ExitCode { get; set; }
        internal bool CanBeStopped { get; set; } = true;
        internal int StopRequests { get; private set; }
        internal bool Disposed { get; private set; }

        public bool RequestStop()
        {
            StopRequests++;
            return CanBeStopped;
        }

        public void Dispose() => Disposed = true;
    }

    internal List<UserSession> SignedIn { get; } = [new(1, KidSid, LogonId: 10, IsActive: true, IsAdministrator: false)];

    /// <summary>Every cover ever started, oldest first.</summary>
    internal List<Cover> Started { get; } = [];
    internal List<Cover> LeftRunning { get; } = [];
    internal Dictionary<uint, CoverView> Views { get; } = [];
    internal List<(uint SessionId, Warning Warning)> Warnings { get; } = [];
    internal List<uint> Disconnected { get; } = [];

    /// <summary>Called with the name of the member and the session, to throw where the test wants it.</summary>
    internal Action<string, uint> Fail { get; set; } = (_, _) => { };

    public IReadOnlyList<UserSession> Sessions()
    {
        Fail(nameof(Sessions), 0);
        return [.. SignedIn];
    }

    public IReadOnlyList<ICover> RunningCovers()
    {
        Fail(nameof(RunningCovers), 0);
        return [.. LeftRunning];
    }

    public ICover StartCover(uint sessionId)
    {
        Fail(nameof(StartCover), sessionId);
        Assert.DoesNotContain(Started, c => c.SessionId == sessionId && c.ExitCode is null);
        Started.Add(new(sessionId));
        return Started[^1];
    }

    public void ShowOnCover(uint sessionId, CoverView view) => Views[sessionId] = view;

    public void ShowWarning(uint sessionId, Warning warning)
    {
        Fail(nameof(ShowWarning), sessionId);
        Warnings.Add((sessionId, warning));
    }

    public void Disconnect(uint sessionId)
    {
        Fail(nameof(Disconnect), sessionId);
        Disconnected.Add(sessionId);
    }
}
