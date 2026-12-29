using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

[assembly: InternalsVisibleTo("KidsPc.Core.Tests")]
[assembly: InternalsVisibleTo("KidsPc.Web.Tests")]

namespace KidsPc.Core;

/// <summary>
/// The only place that changes the settings and state. Calls are serialised, each change is saved
/// before <see cref="Changed"/> is raised, and a change still applies if saving it fails. Later calls
/// keep trying to save it, and throw if they cannot.
/// </summary>
public class Controller
{
    private const int LongestTimerMinutes = 720;
    private const int MaxSessions = 20;

    // Closing these would break Windows.
    private static readonly HashSet<string> WindowsProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "svchost",
        "fontdrvhost", "dwm", "explorer", "sihost", "logonui", "taskhostw", "ctfmon", "userinit", "lsaiso",
    };

    private const string OwnProcessPrefix = "KidsPc";

    // Characters Windows does not allow in a file name.
    private const string PathCharacters = "\\/:*?\"<>|";

    private readonly Lock _lock = new();
    private readonly HomeMonitor _home = new();
    private readonly StateStore _store;
    private readonly TimeProvider _clock;

    // Replaced, never altered, so that what has been handed out stays as it was.
    private Settings _settings;
    private ControlState _state;

    // Set while what is in memory may not be on disk.
    private bool _unsaved;

    // Set by a failed save, for the call that made it to report once the lock is released.
    private Exception? _saveFailure;

    /// <exception cref="InvalidOperationException">Nothing has been saved yet.</exception>
    public Controller(StateStore store, TimeProvider clock)
    {
        _store = store;
        _clock = clock;
        (_settings, _state) = store.Load()
            ?? throw new InvalidOperationException("There are no saved settings. Run the installer first.");
    }

    /// <summary>
    /// Raised outside the lock after a change. Exceptions thrown by handlers are ignored, so that one
    /// cannot replace a call's result or hide a failure to save, or stop the other handlers.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// Raised like <see cref="Changed"/> after a save fails, including when the call does not throw.
    /// </summary>
    public event Action<Exception>? SaveFailed;

    public Settings Settings
    {
        get { lock (_lock) return _settings; }
    }

    public ControlState State
    {
        get { lock (_lock) return _state; }
    }

    public Decision Current
    {
        get { lock (_lock) return RuleEngine.Evaluate(_settings, _state, Now); }
    }

    /// <summary>The time by the clock the rules use.</summary>
    public DateTimeOffset Now => _clock.GetUtcNow();

    /// <param name="source">"pc" or "web:&lt;ip&gt;".</param>
    public PinResult CheckPin(string pin, string source) => Run(() =>
    {
        var (result, state) = TryPin(pin, source);
        if (!ReferenceEquals(state, _state))
            Set(state);
        else if (_unsaved)
            TrySave();
        return result;
    }, retrySave: false);

    /// <summary>
    /// Checks a PIN and, if it is right, adds the session, in one step so that the PIN cannot change in
    /// between. A failure to save does not change the answer: the session and the count of wrong tries
    /// apply in memory, and later calls keep trying to save them.
    /// </summary>
    /// <param name="s">The session, with its token already hashed.</param>
    public PinResult SignIn(string pin, string source, Session s) => Run(() =>
    {
        var (result, state) = TryPin(pin, source);
        if (result == PinResult.Ok)
            state = state with { Sessions = With(state.Sessions, s) };

        Keep(state);
        return result;
    }, retrySave: false);

    /// <summary>The settings, the state and what they decide, all as of one moment.</summary>
    public Snapshot Snapshot()
    {
        lock (_lock)
        {
            var now = Now;
            return new(_settings, _state, RuleEngine.Evaluate(_settings, _state, now), now);
        }
    }

    public DateTimeOffset? PausedUntil(string source)
    {
        lock (_lock) return PinGate.PausedUntil(_state.PinFailures, source, Now);
    }

    public void LockNow() => Run(() =>
    {
        if (_state is not { Action: ActionKind.LockNow, UnlockUntil: null, TimerAt: null })
            Set(_state with { Action = ActionKind.LockNow, UnlockUntil = null, TimerAt = null });
    });

    /// <param name="minutes">15, 30 or 60; null lasts until the next break, or 24 hours if there is none.</param>
    public void Unlock(int? minutes) => Run(() =>
    {
        if (minutes is not (null or 15 or 30 or 60))
            throw new ArgumentException("An unlock lasts 15, 30 or 60 minutes.", nameof(minutes));

        var now = Now;
        var until = minutes is { } m
            ? now.AddMinutes(m)
            : RuleEngine.NextBreakStart(_settings, now) ?? now.AddHours(24);
        Set(_state with { Action = ActionKind.Unlock, UnlockUntil = until, TimerAt = null });
    });

    /// <summary>Locks after a delay. Returns false if the PC is already locked.</summary>
    public bool LockIn(int minutes) => Run(() =>
    {
        if (minutes is < 1 or > LongestTimerMinutes)
            throw new ArgumentException($"A timer lasts 1 to {LongestTimerMinutes} minutes.", nameof(minutes));

        var now = Now;
        if (RuleEngine.Evaluate(_settings, _state, now).Locked)
            return false;
        Set(_state with { TimerAt = now.AddMinutes(minutes) });
        return true;
    });

    /// <summary>
    /// Cancels the timer, if there is one. Returns false if it has already locked the PC, as cancelling it
    /// then would unlock the PC.
    /// </summary>
    public bool CancelTimer() => Run(() =>
    {
        if (_state.TimerAt <= Now)
            return false;
        if (_state.TimerAt is not null)
            Set(_state with { TimerAt = null });
        return true;
    });

    public void SetBreaks(Break[] breaks) => Run(() =>
    {
        ArgumentNullException.ThrowIfNull(breaks);
        if (breaks.Any(b => b is null || b.Start == b.End))
            throw new ArgumentException("A break must start and end at different times.", nameof(breaks));

        if (!_settings.Breaks.SequenceEqual(breaks))
            Set(_settings with { Breaks = [.. breaks] });
    });

    public void SetInternet(bool on) => Run(() =>
    {
        if (_settings.InternetOn != on)
            Set(_settings with { InternetOn = on });
    });

    public void SetAppBlocked(string id, bool blocked) => Run(() =>
    {
        var app = App(id);
        if (app.Blocked != blocked)
            Set(_settings with
            {
                Apps = [.. _settings.Apps.Select(a => a == app ? a with { Blocked = blocked } : a)],
            });
    });

    /// <summary>Adds an app, already blocked.</summary>
    public void AddApp(string name, string processName) => Run(() =>
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(processName);
        name = name.Trim();
        processName = processName.Trim();
        if (processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            processName = processName[..^4].TrimEnd();

        if (name.Length == 0 || processName.Length == 0)
            throw new ArgumentException("An app needs a name and a process name.");
        if (processName.Any(c => char.IsControl(c) || PathCharacters.Contains(c)))
            throw new ArgumentException("A process name is a file name, not a path.", nameof(processName));
        if (WindowsProcesses.Contains(processName)
            || processName.StartsWith(OwnProcessPrefix, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Windows or parental control needs that process.", nameof(processName));
        if (_settings.Apps.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
            || a.ProcessNames.Contains(processName, StringComparer.OrdinalIgnoreCase)))
            throw new ArgumentException("That app is already on the list.");

        var app = new BlockedApp(Guid.NewGuid().ToString("N"), name, [processName], [], true);
        Set(_settings with { Apps = [.. _settings.Apps, app] });
    });

    public void RemoveApp(string id) => Run(() =>
    {
        var app = App(id);
        Set(_settings with { Apps = [.. _settings.Apps.Where(a => a != app)] });
    });

    /// <summary>
    /// Changes the PIN and signs every session out. Returns false if the current PIN is wrong or the
    /// source is paused, even if the wrong try could not be saved.
    /// </summary>
    public bool ChangePin(string current, string next, string source) =>
        ChangePin(current, next, source, sessions: []);

    /// <summary>
    /// Changes the PIN and, in the same step, signs every session out but the caller's new one.
    /// </summary>
    /// <param name="s">The caller's session, with its token already hashed.</param>
    public bool ChangePin(string current, string next, string source, Session s) =>
        ChangePin(current, next, source, sessions: [s]);

    private bool ChangePin(string current, string next, string source, Session[] sessions) => Run(() =>
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(source);
        PinHasher.CheckFormat(next);

        var (result, state) = TryPin(current, source);
        if (result == PinResult.Ok)
            Set(_settings with { PinHash = PinHasher.Hash(next) }, state with { Sessions = sessions });
        else
            Keep(state);
        return result == PinResult.Ok;
    }, retrySave: false);

    public void ObserveHome(bool atHome) => Run(() =>
    {
        var away = _home.Observe(atHome, _state.AwayLocked, Now);
        if (away != _state.AwayLocked)
            Set(_state with { AwayLocked = away });
    });

    /// <summary>Adds a session, dropping the oldest if there would be too many.</summary>
    /// <param name="s">The session, with its token already hashed.</param>
    internal void AddSession(Session s) => Run(() =>
    {
        Set(_state with { Sessions = With(_state.Sessions, s) });
    });

    public bool HasSession(string tokenHash)
    {
        var wanted = Encoding.UTF8.GetBytes(tokenHash);
        lock (_lock)
        {
            var now = Now;
            return _state.Sessions.Any(s => s.ExpiresAt > now
                && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(s.TokenHash), wanted));
        }
    }

    /// <summary>Checks a PIN and returns the state with the try counted, for the caller to keep.</summary>
    private (PinResult, ControlState) TryPin(string pin, string source)
    {
        var now = Now;
        var failures = _state.PinFailures;
        if (PinGate.PausedUntil(failures, source, now) is not null)
            return (PinResult.Paused, _state);

        var ok = PinHasher.Verify(pin, _settings.PinHash);
        var counted = ok ? PinGate.Clear(failures, source) : PinGate.Fail(failures, source, now);
        var state = counted == failures ? _state : _state with { PinFailures = counted };
        return (ok ? PinResult.Ok : PinResult.Wrong, state);
    }

    private Session[] With(Session[] sessions, Session added)
    {
        var now = Now;
        return [.. sessions.Where(s => s.ExpiresAt > now).TakeLast(MaxSessions - 1), added];
    }

    private BlockedApp App(string id) =>
        _settings.Apps.FirstOrDefault(a => a.Id == id)
            ?? throw new KeyNotFoundException("There is no app with that id.");

    private void Set(ControlState state) => Set(_settings, state);

    private void Set(Settings settings) => Set(settings, _state);

    private void Set(Settings settings, ControlState state)
    {
        _settings = settings;
        _state = state;
        Save();
    }

    private void Save()
    {
        _unsaved = true;
        try
        {
            _store.Save(_settings, _state);
        }
        catch (Exception e)
        {
            _saveFailure = e;
            throw;
        }
        _unsaved = false;
    }

    /// <summary>Applies a state even if it cannot be saved. Later calls keep trying to save it.</summary>
    private void Keep(ControlState state)
    {
        var changed = !ReferenceEquals(state, _state);
        _state = state;
        if (changed || _unsaved)
            TrySave();
    }

    // A disk that cannot be written must not stop a parent's PIN from working.
    private void TrySave()
    {
        try
        {
            Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void Run(Action action) => Run(() =>
    {
        action();
        return true;
    });

    /// <summary>Runs one call under the lock, then reports any change once the lock is released.</summary>
    /// <param name="retrySave">Whether an earlier failed save must succeed for the call to return.</param>
    private T Run<T>(Func<T> action, bool retrySave = true)
    {
        var changed = false;
        Exception? saveFailure = null;
        try
        {
            lock (_lock)
            {
                var (settings, state) = (_settings, _state);
                try
                {
                    var result = action();
                    if (retrySave && _unsaved)
                        Save();
                    return result;
                }
                finally
                {
                    changed = !ReferenceEquals(settings, _settings) || !ReferenceEquals(state, _state);
                    (saveFailure, _saveFailure) = (_saveFailure, null);
                }
            }
        }
        finally
        {
            if (changed)
                Raise(Changed, handler => handler());
            if (saveFailure is not null)
                Raise(SaveFailed, handler => handler(saveFailure));
        }
    }

    private static void Raise<T>(T? handlers, Action<T> call) where T : Delegate
    {
        foreach (var handler in Delegate.EnumerateInvocationList(handlers))
        {
            try
            {
                call(handler);
            }
            catch (Exception)
            {
                // See Changed.
            }
        }
    }
}
