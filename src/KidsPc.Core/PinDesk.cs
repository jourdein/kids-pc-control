namespace KidsPc.Core;

/// <summary>Answers a PIN typed at the PC.</summary>
public static class PinDesk
{
    private const string Source = "pc";

    /// <param name="controller">Null if the settings are not loaded.</param>
    public static PinReply Try(Controller? controller, PinAttempt attempt, LogFile log)
    {
        var tryAgain = new PinReply(PinOutcome.TryAgain, null);
        if (controller is null || attempt.Minutes is not (null or 15 or 30 or 60))
            return tryAgain;

        PinResult result;
        try
        {
            result = controller.CheckPin(attempt.Pin, Source);
        }
        catch (Exception e)
        {
            log.Write($"The PIN could not be checked: {e}");
            return tryAgain;
        }

        if (result == PinResult.Wrong)
            log.Write("Wrong PIN at the PC.");

        // The fifth wrong try starts a pause.
        if (PausedUntil(controller) is { } until)
        {
            if (result == PinResult.Wrong)
                log.Write($"PIN entry at the PC is paused until {until:HH:mm}.");
            return new(PinOutcome.Paused, until);
        }
        if (result != PinResult.Ok)
            return new(PinOutcome.Wrong, null);

        try
        {
            controller.Unlock(attempt.Minutes);
        }
        catch (Exception e)
        {
            // An unlock that cannot be saved still applies.
            log.Write($"Unlocking at the PC gave an error: {e}");
            if (controller.Current.Locked)
                return tryAgain;
        }
        log.Write("Unlocked with the PIN at the PC.");
        return new(PinOutcome.Unlocked, null);
    }

    /// <summary>When the PC may next try a PIN, in the settings' time zone, or null if it may now.</summary>
    public static DateTimeOffset? PausedUntil(Controller controller) =>
        controller.PausedUntil(Source) is { } until ? LockTexts.InZone(controller.Settings, until) : null;
}
