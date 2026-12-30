namespace KidsPc.Core;

/// <summary>Loads the saved settings, trying again every 10 seconds until it works.</summary>
/// <param name="load">Creates the controller.</param>
public sealed class SettingsLoader(Func<Controller> load, TimeProvider clock, LogFile log)
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(10);

    // The home check alone tries to save again every 10 seconds.
    private readonly RepeatLog _saveFailures = new(clock, log);

    private volatile Controller? _controller;
    private long? _triedAt;

    /// <summary>Null until the settings are loaded. Safe from any thread.</summary>
    public Controller? Controller => _controller;

    /// <summary>There are settings but they cannot be used, so the PC must lock.</summary>
    public bool Damaged { get; private set; }

    public void Tick()
    {
        if (_controller is not null || (_triedAt is { } last && clock.GetElapsedTime(last) < RetryInterval))
            return;
        _triedAt = clock.GetTimestamp();

        try
        {
            var controller = load();
            controller.SaveFailed += e => _saveFailures.Write($"A change could not be saved: {e}");
            _ = controller.Current; // Settings that load may still be unusable, such as an unknown time zone.
            _controller = controller;
            Damaged = false;
            log.WriteChanged("Settings", "loaded");
        }
        catch (InvalidOperationException)
        {
            Damaged = false;
            log.WriteChanged("Settings", "no saved settings, so nothing is locked");
        }
        catch (Exception e)
        {
            Damaged = true;
            log.WriteChanged("Settings", $"damaged, so the PC is locked: {e}");
        }
    }
}
