namespace KidsPc.Core;

/// <summary>A weekly break. An End earlier than Start means it ends the next day.</summary>
public record Break(DayOfWeek Day, TimeOnly Start, TimeOnly End);

public record BlockedApp(string Id, string Name, string[] ProcessNames, string[] PathContains, bool Blocked);

public record Settings(string TimeZoneId, Break[] Breaks, BlockedApp[] Apps, bool InternetOn,
    string[] HomeGatewayMacs, string[] ExemptSids, string PinHash, bool TestMode);

public enum ActionKind { None, LockNow, Unlock }

public record PinFailures(int Count, DateTimeOffset? PausedUntil);

public record Session(string TokenHash, DateTimeOffset ExpiresAt);

public record ControlState(ActionKind Action, DateTimeOffset? UnlockUntil, DateTimeOffset? TimerAt,
    bool AwayLocked, Dictionary<string, PinFailures> PinFailures, Session[] Sessions);

public enum LockReason { None, LockNow, Break, Timer, Away }

public record Decision(bool Locked, LockReason Reason, DateTimeOffset? Until);
