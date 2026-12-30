using KidsPc.Core;
using Microsoft.Win32.SafeHandles;

namespace KidsPc.Service;

/// <summary>
/// Held while setup makes changes. Ctrl+C does nothing then, and if setup is ended all the same, such as with its
/// window, a second process starts the service again. <see cref="Run"/> is what that process does.
/// </summary>
internal sealed class SetupHold : IDisposable
{
    public const string Argument = "setup-guard";
    private const int SharingViolation = unchecked((int)0x80070020);

    // Only administrators can make files there, so nobody else can pretend that a setup is running.
    private static readonly string s_runningFile =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "KidsPc.setup-running");

    private readonly LogFile _log;
    private readonly FileStream? _running;
    private readonly GuardProcess? _guard;

    /// <summary>What does not work is logged, as setup can do without.</summary>
    public SetupHold(bool startService, LogFile log)
    {
        _log = log;
        Console.CancelKeyPress += IgnoreCtrlC;
        // Windows deletes the file however this process ends.
        _running = Try("Marking setup as running", () =>
            new FileStream(s_runningFile, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose));
        if (startService) _guard = Try("Starting the guard of the service", () => GuardProcess.Start(Argument, log));
    }

    public void Dispose()
    {
        // Setup has already done what it could about the service.
        Try("Ending the guard of the service", () =>
        {
            _guard?.End();
            return _guard;
        });
        _guard?.Dispose();
        _running?.Dispose();
        Console.CancelKeyPress -= IgnoreCtrlC;
    }

    /// <summary>The second process: once setup has ended, starts the service if it should run but does not.</summary>
    public static int Run(uint setupId, string readyName, LogFile log)
    {
        using (SafeProcessHandle? setup = GuardProcess.Watch(setupId, readyName, log))
        {
            if (setup is null) return 1; // It gave up waiting for this one, and may be busy.
            while (!GuardProcess.HasEnded(setup, TimeSpan.FromMinutes(1)))
            {
            }
        }
        log.Write("Setup was ended before it had finished.");
        bool runs = ServiceGuard.Run(ServiceManager.GuardedState, IsSetupRunning, () => ServiceManager.TryStart(),
            TimeProvider.System, Thread.Sleep, log.Write);
        log.Write($"Guard of the service: it runs: {runs}.");
        return runs ? 0 : 1;
    }

    private static bool IsSetupRunning()
    {
        try
        {
            using FileStream _ = File.Open(s_runningFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return false; // Left behind, or another program is looking at it.
        }
        catch (IOException e)
        {
            return e.HResult == SharingViolation;
        }
        catch (UnauthorizedAccessException)
        {
            return false; // It is just being deleted.
        }
    }

    private static void IgnoreCtrlC(object? sender, ConsoleCancelEventArgs e) => e.Cancel = true;

    private T? Try<T>(string name, Func<T?> action) where T : class
    {
        try
        {
            return action();
        }
        catch (Exception e)
        {
            _log.Write($"{name} failed: {e}");
            return null;
        }
    }
}
