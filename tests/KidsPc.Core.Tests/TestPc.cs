using Microsoft.Extensions.Time.Testing;

namespace KidsPc.Core.Tests;

/// <summary>A temporary folder holding saved settings, and a clock the test moves.</summary>
internal sealed class TestPc : IDisposable
{
    internal const string Pin = "123456";
    internal const string WrongPin = "000000";

    // Hashing is slow by design, so every test shares one.
    private static readonly string PinHash = PinHasher.Hash(Pin);

    // 2026-12-28 10:00 is a Monday morning in Kuala Lumpur, which is UTC+8 all year.
    internal static readonly DateTimeOffset Start = new(2026, 12, 28, 10, 0, 0, TimeSpan.FromHours(8));

    internal static readonly Settings Settings = new("Asia/Kuala_Lumpur", [],
        [new("roblox", "Roblox", ["RobloxPlayerBeta"], ["\\Roblox\\"], true)], true, [], [], PinHash, false);

    internal static readonly ControlState Idle = new(ActionKind.None, null, null, false, [], []);

    internal string Folder { get; } = Directory.CreateTempSubdirectory("kidspc-test-").FullName;
    internal string StateFile => Path.Combine(Folder, "state.json");
    internal string BackupFile => Path.Combine(Folder, "state.json.bak");
    internal FakeTimeProvider Clock { get; } = new(Start);
    internal StateStore Store => new(Folder);

    /// <summary>Saves the first settings, as the installer does, and starts a controller on them.</summary>
    internal Controller Install(params Break[] breaks)
    {
        Store.Save(Settings with { Breaks = breaks }, Idle);
        return Restart();
    }

    internal Controller Restart() => new(Store, Clock);

    internal void Advance(int minutes) => Clock.Advance(TimeSpan.FromMinutes(minutes));

    public void Dispose() => Directory.Delete(Folder, recursive: true);
}
