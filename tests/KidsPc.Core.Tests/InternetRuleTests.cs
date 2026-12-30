namespace KidsPc.Core.Tests;

public sealed class InternetRuleTests : IDisposable
{
    private const string Name = InternetRule.Name;

    // The same addresses as Windows might give them back: another order, prefixes, a mask, full IPv6 ranges.
    private const string OtherSpelling =
        "64:FF9B:0001:0:0:0:0:0-64:ff9b:1:ffff:ffff:ffff:ffff:ffff, 64:ff9b::0.0.0.0/96,"
        + "2000::-3fff:ffff:ffff:ffff:ffff:ffff:ffff:ffff,"
        + "192.169.0.0-223.255.255.255,172.32.0.0-192.167.255.255,169.255.0.0-172.15.255.255,"
        + "128.0.0.0/255.0.0.0,129.0.0.0-169.253.255.255,11.0.0.0-126.255.255.255,"
        + "8.0.0.0/7,1.0.0.0-7.255.255.255";

    private readonly TestPc _pc = new();
    private readonly FakeFirewall _firewall = new();
    private readonly LogFile _log;
    private readonly InternetRuleKeeper _keeper;

    public InternetRuleTests()
    {
        _log = new(Path.Combine(_pc.Folder, "test.log"));
        _keeper = new(_firewall, Name, _pc.Clock, _log);
    }

    public void Dispose() => _pc.Dispose();

    private string Log => File.Exists(_log.FilePath) ? File.ReadAllText(_log.FilePath) : "";

    private void AssertOff() => Assert.Equal((Name, InternetRule.Wanted), Assert.Single(_firewall.All));

    private void Seconds(int seconds) => _pc.Clock.Advance(TimeSpan.FromSeconds(seconds));

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("1.0.0.0", true)]
    [InlineData("223.255.255.255", true)]
    [InlineData("172.15.255.255", true)]
    [InlineData("172.32.0.0", true)]
    [InlineData("2606:4700::1111", true)]
    [InlineData("64:ff9b::808:808", true)]
    [InlineData("64:ff9b:1::1", true)]
    [InlineData("10.1.2.3", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("169.254.1.1", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("224.0.0.251", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("ff02::fb", false)]
    [InlineData("::1", false)]
    public void BlocksPublicAddressesOnly(string address, bool blocked)
    {
        var with = AddressRanges.Parse($"{InternetRule.Wanted.RemoteAddresses},{address}")!;

        Assert.Equal(blocked, with.SequenceEqual(AddressRanges.Parse(InternetRule.Wanted.RemoteAddresses)!));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("LocalSubnet")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("1.2.3.4/33")]
    [InlineData("1.2.3.4/255.0.255.0")]
    [InlineData("9.0.0.0-1.0.0.0")]
    [InlineData("1.0.0.0-2000::")]
    [InlineData("1.0.0.0-2.0.0.0-3.0.0.0")]
    public void OtherAddressTextIsNotUnderstood(string? text) => Assert.Null(AddressRanges.Parse(text));

    [Fact]
    public void AnotherSpellingIsTheSameRule()
    {
        Assert.True(InternetRule.IsRight(InternetRule.Wanted));
        Assert.True(InternetRule.IsRight(InternetRule.Wanted with { RemoteAddresses = OtherSpelling, Profiles = 7 }));
    }

    public static TheoryData<FirewallRule> WrongRules =>
    [
        InternetRule.Wanted with { Enabled = false },
        InternetRule.Wanted with { Direction = 1 },
        InternetRule.Wanted with { Action = 1 },
        InternetRule.Wanted with { Profiles = 3 },
        InternetRule.Wanted with { Protocol = 6 },
        InternetRule.Wanted with { OnlyFor = @"C:\game.exe" },
        InternetRule.Wanted with { RemoteAddresses = "*" },
        InternetRule.Wanted with { RemoteAddresses = InternetRule.Wanted.RemoteAddresses + ",10.0.0.1" },
        InternetRule.Wanted with { RemoteAddresses = InternetRule.Wanted.RemoteAddresses!.Replace("1.0.0.0-9", "1.0.0.1-9") },
    ];

    [Theory]
    [MemberData(nameof(WrongRules))]
    public void AnAlteredRuleIsReplacedAtTheNextCheck(FirewallRule wrong)
    {
        Assert.False(InternetRule.IsRight(wrong));
        _keeper.Apply(false);
        _firewall.All[0] = (Name, wrong);

        Seconds(29);
        _keeper.Apply(false);
        Assert.Equal(wrong, _firewall.All[0].Rule);

        Seconds(1);
        Assert.True(_keeper.Apply(false));
        AssertOff();
    }

    [Fact]
    public void AChangeAppliesAtOnce()
    {
        Assert.True(_keeper.Apply(false));
        AssertOff();

        Assert.True(_keeper.Apply(true));
        Assert.Empty(_firewall.All);

        Assert.True(_keeper.Apply(false));
        AssertOff();
    }

    [Fact]
    public void ARightRuleIsReadEveryThirtySecondsAndNeverRewritten()
    {
        _firewall.Spell = _ => OtherSpelling;
        _keeper.Apply(false);
        var (changes, reads) = (_firewall.Changes.Count, _firewall.Reads);

        for (var i = 0; i < 29; i++)
        {
            Seconds(1);
            Assert.True(_keeper.Apply(false));
        }
        Assert.Equal(reads, _firewall.Reads);

        Seconds(1);
        _keeper.Apply(false);
        Assert.NotEqual(reads, _firewall.Reads);
        Assert.Equal(changes, _firewall.Changes.Count);
    }

    [Fact]
    public void AMissingRuleComesBack()
    {
        _keeper.Apply(false);
        _firewall.All.Clear();

        Seconds(30);
        _keeper.Apply(false);

        AssertOff();
    }

    [Fact]
    public void DuplicatesAndLeftoversAreReplacedWithoutAGap()
    {
        _firewall.All.AddRange([(Name, InternetRule.Wanted), (Name, InternetRule.Wanted with { Profiles = 2 }),
            ("KidsPc Internet Off (old)", InternetRule.Wanted), ("Someone else's", InternetRule.Wanted)]);
        _firewall.NoGapAllowed = true;

        Assert.True(_keeper.Apply(false));

        Assert.Equal(InternetRule.Wanted, Assert.Single(_firewall.Named(Name)));
        Assert.Equal(2, _firewall.All.Count);
        // The new rule must be there before any is removed.
        Assert.Equal(["rename " + Name, "add " + Name], _firewall.Changes.Take(2));
    }

    [Fact]
    public void ReplacesTheRuleEvenIfItCannotBeRenamed()
    {
        _firewall.All.Add((Name, InternetRule.Wanted with { Enabled = false }));
        _firewall.Fail = member =>
        {
            if (member == nameof(IFirewall.Rename)) throw new InvalidOperationException("Refused.");
        };

        Assert.True(_keeper.Apply(false));

        AssertOff();
    }

    [Fact]
    public void OnRemovesEveryRuleOfThatName()
    {
        _firewall.All.AddRange([(Name, InternetRule.Wanted), (Name, InternetRule.Wanted),
            ("KidsPc Internet Off (old)", InternetRule.Wanted), ("Someone else's", InternetRule.Wanted)]);

        Assert.True(_keeper.Apply(true));

        Assert.Equal("Someone else's", Assert.Single(_firewall.All).Name);
    }

    [Fact]
    public void ARuleThatDoesNotGoIsAnError()
    {
        _firewall.All.Add((Name, InternetRule.Wanted));
        var stuck = new InternetRuleKeeper(new Unremovable(_firewall), Name, _pc.Clock, _log);

        Assert.Throws<InvalidOperationException>(() => stuck.Apply(true));
    }

    [Fact]
    public void AFailureIsTriedAgainAtTheNextCall()
    {
        _firewall.Fail = _ => throw new InvalidOperationException("The firewall service is not running.");
        Assert.Throws<InvalidOperationException>(() => _keeper.Apply(false));
        Assert.Throws<InvalidOperationException>(() => _keeper.Apply(false));

        _firewall.Fail = _ => { };
        Assert.True(_keeper.Apply(false));
        AssertOff();
    }

    [Fact]
    public void AChangeThatFailsHalfwayDoesNotCountAsTheOldState()
    {
        _keeper.Apply(false);
        _firewall.Fail = _ =>
        {
            if (_firewall.All.Count == 0) throw new InvalidOperationException("Stopped just after the rule was removed.");
        };
        Assert.Throws<InvalidOperationException>(() => _keeper.Apply(true));
        _firewall.Fail = _ => { };

        _keeper.Apply(false);

        AssertOff();
    }

    [Fact]
    public void ARuleThatNeverReadsBackRightIsKeptAndSaidOnce()
    {
        _firewall.Spell = _ => "something new";

        Assert.False(_keeper.Apply(false));
        _firewall.NoGapAllowed = true;
        for (var i = 0; i < 300; i++)
        {
            Seconds(1);
            Assert.False(_keeper.Apply(false));
        }

        AssertOff();
        Assert.Equal(11, _firewall.Changes.Count(c => c.StartsWith("add"))); // Every 30 seconds, not every tick.
        Assert.Equal(1, Log.Split("something new").Length - 1);
        Assert.InRange(Log.Split('\n').Length, 1, 5);
    }

    [Fact]
    public void AFirewallThatIsOffIsLoggedOnce()
    {
        _firewall.OffFor = "private";
        _keeper.Apply(true);
        Assert.DoesNotContain("turned off", Log);

        for (var i = 0; i < 3; i++)
        {
            _keeper.Apply(false);
            Seconds(30);
        }

        Assert.Equal(1, Log.Split("turned off for private").Length - 1);
    }

    private sealed class Unremovable(IFirewall inner) : IFirewall
    {
        public IReadOnlyList<FirewallRule> Rules(string name) => inner.Rules(name);
        public void Add(string name, FirewallRule rule) => inner.Add(name, rule);
        public void Rename(string name, string newName) => inner.Rename(name, newName);
        public void Remove(string name) { }
        public string? TurnedOffFor() => null;
    }
}
