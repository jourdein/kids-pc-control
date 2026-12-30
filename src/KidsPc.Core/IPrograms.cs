namespace KidsPc.Core;

/// <summary>A running program, held open so that its process id cannot come to mean another one.</summary>
public interface IRunningProgram : IDisposable
{
    uint SessionId { get; }

    /// <summary>The full path of its file.</summary>
    string Path { get; }

    void End();
}

/// <summary>What <see cref="AppCloser"/> needs Windows to do. Any call may throw.</summary>
public interface IPrograms
{
    IReadOnlyList<UserSession> Sessions();

    /// <summary>The programs running now, each opened only when it is reached. The caller disposes them.</summary>
    IEnumerable<IRunningProgram> Running();
}
