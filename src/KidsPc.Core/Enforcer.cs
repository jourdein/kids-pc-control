namespace KidsPc.Core;

/// <summary>
/// Makes Windows match what the rules decide. Call <see cref="Tick"/> every second, never twice at once.
/// A failure in one session or step is logged and does not stop the others.
/// </summary>
public sealed class Enforcer(SettingsLoader loader, IWindowsPc windows, TimeProvider clock, LogFile log)
{
    /// <summary>The exit code of a process that Windows ends when someone signs out (DBG_TERMINATE_PROCESS).</summary>
    public const uint EndedBySignOut = 0x40010004;

    private const int MostExits = 3;
    private const int MostBadStarts = 3;
    private static readonly TimeSpan ExitWindow = TimeSpan.FromSeconds(30);

    // Longer than a cover can take to start and then be found hung, so it must have worked in between.
    private static readonly TimeSpan HealthyTime = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan TestModeLimit = TimeSpan.FromMinutes(2);

    private readonly Dictionary<uint, SessionStatus> _sessions = [];
    private readonly Dictionary<string, string> _failures = [];
    private Orders _orders = new(null, _ => false);
    private Warning? _warning;
    private long? _lockedSince;
    private bool _adopted;

    /// <param name="Lock">What the lock screen shows, or null if the PC is not locked.</param>
    private sealed record Orders(CoverView? Lock, Func<UserSession, bool> IsExempt);

    /// <summary>What has happened in one session.</summary>
    private sealed class SessionStatus
    {
        public long LogonId { get; set; }
        public ICover? Cover { get; set; }
        public long CoverSince { get; set; }
        public bool StopRequested { get; set; }

        /// <summary>When the cover ended without being asked to, or could not start.</summary>
        public List<long> Exits { get; } = [];

        /// <summary>
        /// How often in a row the cover was never shown or hung. On a slow PC that can take too long for
        /// <see cref="Exits"/>.
        /// </summary>
        public int BadStarts { get; set; }

        /// <summary>The cover does not stay up, so the session is disconnected until the lock ends.</summary>
        public bool Disconnecting { get; set; }

        /// <summary>The lock times this person has been warned about.</summary>
        public HashSet<DateTimeOffset> Warned { get; } = [];
    }

    /// <summary>Works out the warning due now.</summary>
    internal Func<Snapshot, Warning?> WarningFor { get; init; } = LockTexts.WarningFor;

    public void Tick()
    {
        Step("Loading the settings", loader.Tick);
        Step("Unlocking in test mode", UnlockInTestMode);
        Step("Applying the rules", () => _orders = Decide()); // On failure the last orders stand.
        _warning = null;
        Step("Working out the warning", () => _warning = loader.Controller is { } c ? WarningFor(c.Snapshot()) : null);
        if (!_adopted)
            Step("Looking for running lock screens", Adopt);

        IReadOnlyList<UserSession>? sessions = null;
        Step("Listing the sessions", () => sessions = windows.Sessions());

        foreach (var session in sessions ?? [])
            Step($"Session {session.Id}", () => Enforce(session));
        foreach (var id in _sessions.Keys.Except((sessions ?? []).Select(s => s.Id)).ToList())
            Step($"Session {id}", () => EnforceUnlisted(id, signedOut: sessions is not null));
    }

    /// <summary>
    /// Asks every lock screen to end, whatever the rules say. Returns true once they all have. Call it
    /// again until then, instead of <see cref="Tick"/>.
    /// </summary>
    public bool StopCovers()
    {
        var running = false;
        foreach (var (id, status) in _sessions)
            Step($"Session {id}", () =>
            {
                if (status.Cover is not { ExitCode: null })
                    return;
                running = true;
                RequestStop(status);
            });
        return !running;
    }

    private void UnlockInTestMode()
    {
        if (loader.Controller is not { } controller || !controller.Current.Locked)
        {
            _lockedSince = null;
            return;
        }

        _lockedSince ??= clock.GetTimestamp();
        if (controller.Settings.TestMode && clock.GetElapsedTime(_lockedSince.Value) >= TestModeLimit)
        {
            _lockedSince = null;
            log.Write("Test mode: unlocking after 2 minutes.");
            controller.Unlock(null); // Applies even if it throws because it cannot be saved.
        }
    }

    private Orders Decide()
    {
        if (loader.Controller is not { } controller)
            return new(loader.Damaged ? LockTexts.Damaged : null, s => s.IsAdministrator);

        var now = controller.Snapshot();
        return new(
            now.Decision.Locked
                ? LockTexts.ForLock(now.Settings, now.Decision, PinDesk.PausedUntil(controller))
                : null,
            s => now.Settings.ExemptSids.Contains(s.Sid, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Takes over lock screens that an earlier run of the service, or a failed start, left behind.</summary>
    private void Adopt()
    {
        foreach (var cover in windows.RunningCovers())
        {
            var status = Status(cover.SessionId);
            if (status.Cover is not null)
            {
                cover.Dispose();
                continue;
            }
            status.Cover = cover;
            status.CoverSince = clock.GetTimestamp();
            status.StopRequested = false;
            log.Write($"Session {cover.SessionId}: took over a running lock screen.");
        }
        _adopted = true;
    }

    private SessionStatus Status(uint id)
    {
        if (!_sessions.TryGetValue(id, out var status))
            _sessions[id] = status = new();
        return status;
    }

    private void Enforce(UserSession session)
    {
        var status = Status(session.Id);
        if (status.LogonId != session.LogonId)
        {
            // Someone else, so what happened before they signed in does not count.
            NoteExit(session.Id, status);
            ForgetFailures(status);
            status.Warned.Clear();
            status.LogonId = session.LogonId;
        }
        NoteExit(session.Id, status);

        var exempt = _orders.IsExempt(session);
        if (_orders.Lock is { } view && !exempt)
        {
            Lock(session, status, view);
            return;
        }

        ForgetFailures(status);
        if (status.Cover is not null)
            RequestStop(status);
        if (_warning is { } warning && session.IsActive && !exempt)
            Warn(session, status, warning);
    }

    private void Lock(UserSession session, SessionStatus status, CoverView view)
    {
        windows.ShowOnCover(session.Id, view);

        status.Exits.RemoveAll(exit => clock.GetElapsedTime(exit) > ExitWindow);
        if (!status.Disconnecting && (status.Exits.Count >= MostExits || status.BadStarts >= MostBadStarts))
        {
            status.Disconnecting = true;
            log.Write($"Session {session.Id}: the lock screen does not stay up; disconnecting instead.");
        }

        if (status.Disconnecting)
        {
            if (session.IsActive)
                windows.Disconnect(session.Id);
        }
        else if (status.Cover is null && session.IsActive)
        {
            StartCover(session.Id, status);
        }
    }

    private void StartCover(uint id, SessionStatus status)
    {
        // There must never be two in one session.
        Step("Looking for running lock screens", Adopt);
        if (status.Cover is not null)
            return;
        try
        {
            status.StopRequested = false;
            status.Cover = windows.StartCover(id);
            status.CoverSince = clock.GetTimestamp();
            log.Write($"Session {id}: lock screen started.");
        }
        catch
        {
            status.Exits.Add(clock.GetTimestamp());
            throw;
        }
    }

    private void Warn(UserSession session, SessionStatus status, Warning warning)
    {
        if (status.Warned.Contains(warning.At))
            return;
        windows.ShowWarning(session.Id, warning);
        status.Warned.Add(warning.At);
        log.Write($"Session {session.Id}: warned. {warning.Text}");
    }

    /// <summary>A session with nobody signed in, or any session while Windows will not list them.</summary>
    private void EnforceUnlisted(uint id, bool signedOut)
    {
        var status = _sessions[id];
        if (status.Cover is { ExitCode: null })
        {
            if (_orders.Lock is { } view)
                windows.ShowOnCover(id, view);
            else
                RequestStop(status);
        }
        else if (signedOut)
        {
            status.Cover?.Dispose();
            _sessions.Remove(id);
        }
    }

    private static void RequestStop(SessionStatus status) => status.StopRequested |= status.Cover!.RequestStop();

    /// <summary>Forgets a cover that has ended, counting it if nobody asked for that.</summary>
    private void NoteExit(uint id, SessionStatus status)
    {
        if (status.Cover is not { ExitCode: { } code } cover)
            return;
        if (!status.StopRequested && code != EndedBySignOut)
            CountExit(id, status, code);
        log.Write($"Session {id}: lock screen ended with code 0x{code:X}{(status.StopRequested ? ", as asked" : "")}.");
        status.Cover = null;
        status.StopRequested = false;
        cover.Dispose();
    }

    private void CountExit(uint id, SessionStatus status, uint code)
    {
        if (code != CoverExit.NotShown && clock.GetElapsedTime(status.CoverSince) >= HealthyTime)
            status.BadStarts = 0;
        switch (code)
        {
            case CoverExit.NotShown or CoverExit.Hung:
                status.BadStarts++;
                break;
            case CoverExit.NotInFront:
                status.Disconnecting = true;
                log.Write($"Session {id}: the lock screen does not stay in front; disconnecting instead.");
                break;
            default:
                status.Exits.Add(clock.GetTimestamp());
                break;
        }
    }

    private static void ForgetFailures(SessionStatus status)
    {
        status.Exits.Clear();
        status.BadStarts = 0;
        status.Disconnecting = false;
    }

    /// <summary>Runs one step, logging a failure once however often it repeats.</summary>
    private void Step(string name, Action action)
    {
        try
        {
            action();
            if (_failures.Remove(name))
                log.Write($"{name}: works again.");
        }
        catch (Exception e)
        {
            var failure = e.ToString();
            if (_failures.TryGetValue(name, out var last) && last == failure)
                return;
            _failures[name] = failure;
            log.Write($"{name} failed: {failure}");
        }
    }
}
