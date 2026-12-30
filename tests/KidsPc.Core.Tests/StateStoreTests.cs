using System.Text.Json.Nodes;

namespace KidsPc.Core.Tests;

public sealed class StateStoreTests : IDisposable
{
    private readonly TestPc _pc = new();

    public void Dispose() => _pc.Dispose();

    private void Save(bool internetOn) => _pc.Store.Save(TestPc.Settings with { InternetOn = internetOn }, TestPc.Idle);

    private bool LoadedInternetOn() => _pc.Store.Load()!.Value.Item1.InternetOn;

    private void Truncate(string file) => File.WriteAllText(file, File.ReadAllText(file)[..20]);

    [Fact]
    public void NothingSavedLoadsAsNull() => Assert.Null(_pc.Store.Load());

    [Fact]
    public void SavedValuesComeBack()
    {
        var settings = TestPc.Settings with { Breaks = [new(DayOfWeek.Monday, new(13, 0), new(15, 0))] };
        var state = TestPc.Idle with
        {
            Action = ActionKind.Unlock,
            UnlockUntil = TestPc.Start,
            PinFailures = new() { ["pc"] = new(2, null) },
            Sessions = [new("abc", TestPc.Start)],
        };

        _pc.Store.Save(settings, state);
        var (loadedSettings, loadedState) = _pc.Store.Load()!.Value;

        Assert.Equal(settings.Breaks, loadedSettings.Breaks);
        Assert.Equal(settings.Apps[0].ProcessNames, loadedSettings.Apps[0].ProcessNames);
        Assert.Equal(settings.PinHash, loadedSettings.PinHash);
        Assert.Equal(ActionKind.Unlock, loadedState.Action);
        Assert.Equal(TestPc.Start, loadedState.UnlockUntil);
        Assert.Equal(new PinFailures(2, null), loadedState.PinFailures["pc"]);
        Assert.Equal(state.Sessions, loadedState.Sessions);
    }

    [Fact]
    public void DamagedFileUsesBackup()
    {
        Save(internetOn: false);
        Save(internetOn: true);
        Truncate(_pc.StateFile);

        Assert.False(LoadedInternetOn());
    }

    [Fact]
    public void MissingFileUsesBackup()
    {
        Save(internetOn: false);
        Save(internetOn: true);
        File.Delete(_pc.StateFile);

        Assert.False(LoadedInternetOn());
    }

    [Fact]
    public void BothFilesDamagedThrows()
    {
        Save(internetOn: false);
        Save(internetOn: true);
        Truncate(_pc.StateFile);
        Truncate(_pc.BackupFile);

        Assert.Throws<InvalidDataException>(() => _pc.Store.Load());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    public void JsonWithoutTheFieldsIsUnreadable(string json)
    {
        File.WriteAllText(_pc.StateFile, json);

        Assert.Throws<InvalidDataException>(() => _pc.Store.Load());
    }

    [Theory]
    [InlineData("Settings", "PinHash", true)]
    [InlineData("Settings", "Breaks", false)]
    [InlineData("State", "AwayLocked", true)]
    [InlineData("State", "Sessions", false)]
    public void MissingOrNullFieldIsUnreadable(string section, string field, bool remove)
    {
        Save(internetOn: false);
        Save(internetOn: true);
        var json = JsonNode.Parse(File.ReadAllText(_pc.StateFile))!;
        if (remove)
            Assert.True(json[section]!.AsObject().Remove(field));
        else
            json[section]![field] = null;
        File.WriteAllText(_pc.StateFile, json.ToJsonString());

        Assert.False(LoadedInternetOn());
    }

    [Fact]
    public void DamagedFileNeverReplacesAGoodBackup()
    {
        Save(internetOn: false);
        Save(internetOn: true);
        Truncate(_pc.StateFile);

        Save(internetOn: true);
        Truncate(_pc.StateFile);

        Assert.False(LoadedInternetOn());
    }

    [Fact]
    public void LeftoverTemporaryFileIsIgnored()
    {
        File.WriteAllText(_pc.StateFile + ".tmp", "half written");

        Assert.Null(_pc.Store.Load());
        Save(internetOn: false);
        Assert.False(LoadedInternetOn());
    }

    private FileStream Lock() => new(_pc.StateFile, FileMode.Open, FileAccess.Read, FileShare.None);

    [Fact]
    public async Task BrieflyLockedFileIsReadAgain()
    {
        Save(internetOn: false);
        Save(internetOn: true);
        var held = Lock();
        // On a thread of its own, as other tests can keep the shared ones busy for longer than the retries last.
        var release = Task.Factory.StartNew(() =>
        {
            Thread.Sleep(300);
            held.Dispose();
        }, TaskCreationOptions.LongRunning);

        Assert.True(LoadedInternetOn());
        await release;
    }

    [Fact]
    public void FileThatStaysLockedUsesBackup()
    {
        Save(internetOn: false);
        Save(internetOn: true);
        using var held = Lock();

        Assert.False(LoadedInternetOn());
    }
}
