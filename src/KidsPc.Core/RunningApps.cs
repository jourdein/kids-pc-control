namespace KidsPc.Core;

/// <summary>Finds what the kids have open, for the control page to offer when adding an app to block.</summary>
/// <param name="windowsFolder">What lives there belongs to Windows, and would only clutter the list.</param>
public sealed class RunningApps(IPrograms windows, string windowsFolder, TimeProvider clock, LogFile log)
{
    private readonly RepeatLog _log = new(clock, log);
    private readonly string _windowsPrefix = windowsFolder.TrimEnd('\\') + "\\";

    /// <summary>Names without ".exe", sorted. Never throws: the parent can always type a name.</summary>
    public string[] Names(string[] exemptSids)
    {
        try
        {
            var sessions = AppRules.SessionsWithRules(windows.Sessions(), exemptSids);
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var program in windows.Running())
            {
                using (program)
                {
                    if (Name(program, sessions) is { } name)
                        names.Add(name);
                }
            }
            return [.. names];
        }
        catch (Exception e)
        {
            _log.Write($"The running programs could not be listed: {e.Message}");
            return [];
        }
    }

    private string? Name(IRunningProgram program, HashSet<uint> sessions)
    {
        try
        {
            if (!sessions.Contains(program.SessionId))
                return null;
            var path = program.Path;
            var name = AppRules.ProgramName(path);
            return AppRules.IsProtected(name) || path.StartsWith(_windowsPrefix, StringComparison.OrdinalIgnoreCase)
                ? null : name;
        }
        catch (Exception)
        {
            return null; // It has probably just ended.
        }
    }
}
