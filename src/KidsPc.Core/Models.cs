namespace KidsPc.Core;

/// <summary>A weekly break. An End earlier than Start means it ends the next day.</summary>
public record Break(DayOfWeek Day, TimeOnly Start, TimeOnly End);

public record BlockedApp(string Id, string Name, string[] ProcessNames, string[] PathContains, bool Blocked);

public record Settings(string TimeZoneId, Break[] Breaks, BlockedApp[] Apps, bool InternetOn,
    string[] HomeGatewayMacs, string[] ExemptSids, string PinHash, bool TestMode)
{
    /// <summary>Leaves out the values, so that the PIN hash cannot end up in a log.</summary>
    public override string ToString() => nameof(Settings);
}

public enum ActionKind { None, LockNow, Unlock }

public record PinFailures(int Count, DateTimeOffset? PausedUntil);

public record Session(string TokenHash, DateTimeOffset ExpiresAt)
{
    /// <summary>Leaves out the token hash, so that it cannot end up in a log.</summary>
    public override string ToString() => $"Session {{ ExpiresAt = {ExpiresAt:O} }}";
}

public record ControlState(ActionKind Action, DateTimeOffset? UnlockUntil, DateTimeOffset? TimerAt,
    bool AwayLocked, Dictionary<string, PinFailures> PinFailures, Session[] Sessions);

public enum LockReason { None, LockNow, Break, Timer, Away }

public record Decision(bool Locked, LockReason Reason, DateTimeOffset? Until);

/// <summary>Everything there is to show, as it was at one moment.</summary>
public record Snapshot(Settings Settings, ControlState State, Decision Decision, DateTimeOffset Now);
