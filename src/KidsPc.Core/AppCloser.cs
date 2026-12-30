namespace KidsPc.Core;

/// <summary>Closes blocked apps that are running. Call <see cref="Tick"/> every second, from one thread.</summary>
/// <param name="onClosed">Told the path of every program closed, however often that is.</param>
public sealed class AppCloser(IPrograms windows, TimeProvider clock, LogFile log, Action<string>? onClosed = null)
{
    private readonly RepeatLog _log = new(clock, log);

    public void Tick(BlockedApp[] apps, string[] exemptSids)
    {
        if (!apps.Any(a => a.Blocked))
            return;

        // Session 0 is Windows' own services.
        var sessions = windows.Sessions()
            .Where(s => s.Id != 0 && !exemptSids.Contains(s.Sid, StringComparer.OrdinalIgnoreCase))
            .Select(s => s.Id)
            .ToHashSet();
        if (sessions.Count == 0)
            return;

        foreach (var program in windows.Running())
        {
            using (program)
                Close(program, sessions, apps);
        }
    }

    /// <summary>A failure here must not keep the other programs open.</summary>
    private void Close(IRunningProgram program, HashSet<uint> sessions, BlockedApp[] apps)
    {
        string path;
        try
        {
            if (!sessions.Contains(program.SessionId))
                return;
            path = program.Path;
        }
        catch (Exception e)
        {
            _log.Write($"A running program could not be read: {e.Message}");
            return;
        }

        if (!AppRules.IsBlocked(apps, path))
            return;
        try
        {
            program.End();
        }
        catch (Exception e)
        {
            _log.Write($"Could not close {path}: {e.Message}");
            return;
        }
        _log.Write($"Closed a blocked app: {path}");
        onClosed?.Invoke(path);
    }
}
