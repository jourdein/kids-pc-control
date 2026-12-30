using System.Net;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Time.Testing;

namespace KidsPc.Core.Tests;

public sealed class PageTests : IDisposable
{
    private static readonly IPAddress Address = IPAddress.Parse("192.168.1.50");
    private static readonly IPAddress Other = IPAddress.Parse("192.168.1.51");
    private readonly string _folder = Directory.CreateTempSubdirectory("kidspc-page-").FullName;
    private readonly FakeTimeProvider _clock = new(TestPc.Start);
    private readonly LogFile _log;

    public PageTests() => _log = new(Path.Combine(_folder, "test.log"));

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private CertificateFile File_() => new(_folder, _clock, _log);
    private string Pfx => Path.Combine(_folder, "page.pfx");

    [Fact]
    public void TheCertificateIsOneThatPhonesAccept()
    {
        using var certificate = PageCertificate.Create(Address, TestPc.Start);

        var valid = certificate.NotAfter - certificate.NotBefore;
        Assert.InRange(valid.TotalDays, 799, 801); // Apple's limit is 825.
        Assert.True(certificate.NotBefore < TestPc.Start.LocalDateTime);
        Assert.True(certificate.HasPrivateKey);
        Assert.Equal("1.2.840.10045.4.3.2", certificate.SignatureAlgorithm.Value); // ECDSA with SHA-256.
        var use = Assert.Single(certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>());
        Assert.Equal("1.3.6.1.5.5.7.3.1", Assert.Single(use.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>()).Value);
        var names = Assert.Single(certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>());
        Assert.Equal([Address], names.EnumerateIPAddresses());
        Assert.True(PageCertificate.IsFor(certificate, Address));
        Assert.False(PageCertificate.IsFor(certificate, Other));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(768, false)]
    [InlineData(770, true)]
    [InlineData(900, true)]
    public void ANewOneIsNeededInTheLast30Days(int days, bool needed)
    {
        using var certificate = PageCertificate.Create(Address, TestPc.Start);

        Assert.Equal(needed, PageCertificate.NeedsNew(certificate, TestPc.Start.AddDays(days)));
    }

    [Fact]
    public void ACertificateIsMadeOnceAndReadBack()
    {
        using var first = File_();
        first.Refresh(() => Address);
        using var second = File_();
        second.Refresh(() => throw new InvalidOperationException("No new one is needed."));

        Assert.True(second.Current!.HasPrivateKey);
        Assert.Equal(first.Current!.Thumbprint, second.Current.Thumbprint);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a certificate")]
    public void AnUnreadableFileIsReplaced(string content)
    {
        File.WriteAllText(Pfx, content);
        using var file = File_();

        file.Refresh(() => Address);

        Assert.True(PageCertificate.IsFor(file.Current!, Address));
    }

    [Fact]
    public void AnOldOneIsRenewedWhileRunning()
    {
        using var file = File_();
        file.Refresh(() => Address);
        var old = file.Current!.Thumbprint;
        _clock.Advance(TimeSpan.FromDays(780));

        file.Refresh(() => null); // Not on a network, so the old one stays.
        Assert.Equal(old, file.Current!.Thumbprint);
        file.Refresh(() => Address);

        Assert.NotEqual(old, file.Current!.Thumbprint);
        Assert.False(PageCertificate.NeedsNew(file.Current, _clock.GetUtcNow()));
    }

    [Fact]
    public void ANewFileFromTheAddressCommandIsPickedUp()
    {
        using var service = File_();
        service.Refresh(() => Address);
        using (var command = File_())
        {
            command.EnsureFor(Address);
            Assert.Equal(service.Current!.Thumbprint, command.Current!.Thumbprint);
            command.EnsureFor(Other);
        }
        File.SetLastWriteTimeUtc(Pfx, DateTime.UtcNow.AddSeconds(5)); // Some disks keep whole seconds.

        service.Refresh(() => Address);

        Assert.True(PageCertificate.IsFor(service.Current!, Other));
    }

    [Fact]
    public void AFullDiskDoesNotKeepThePageAway()
    {
        Directory.CreateDirectory(Pfx + ".tmp");
        using var file = File_();

        file.Refresh(() => Address);
        var made = file.Current!.Thumbprint;
        file.Refresh(() => Address);

        Assert.Equal(made, file.Current!.Thumbprint);
        using var command = File_();
        Assert.ThrowsAny<Exception>(() => command.EnsureFor(Address));
    }

    [Fact]
    public void TheHomeNetworkIsPreferredForTheAddress()
    {
        (IPAddress, string?)[] networks = [(IPAddress.Any, "AA-AA-AA-AA-AA-AA"), (Other, null), (IPAddress.Parse("10.0.0.2"), "11-22-33-44-55-66"), (Address, "AA-BB-CC-DD-EE-FF")];

        Assert.Equal(Address, PageAddress.Choose(networks, ["aa:bb:cc:dd:ee:ff"]));
        Assert.Equal(IPAddress.Parse("10.0.0.2"), PageAddress.Choose(networks, []));
        Assert.Equal(Other, PageAddress.Choose(networks[..2], []));
        Assert.Null(PageAddress.Choose([], []));
        Assert.Equal("https://192.168.1.50:8443", PageAddress.Url(Address));
    }

    [Theory]
    [InlineData("Singapore Standard Time", "MY", "Asia/Kuala_Lumpur")]
    [InlineData("Singapore Standard Time", "", "Asia/Singapore")]
    [InlineData("Singapore Standard Time", "SG", "Asia/Singapore")]
    [InlineData("Asia/Kuala_Lumpur", "MY", "Asia/Kuala_Lumpur")]
    [InlineData("No Such Time", "MY", null)]
    public void TheTimeZoneIsSavedByItsIanaName(string id, string region, string? expected) =>
        Assert.Equal(expected, TimeZones.ToIana(id, region));

    [Fact]
    public void ARequestToCloseTheLockScreensLastsUntilItIsCleared()
    {
        var request = new CoverCloseRequest(_folder);
        Assert.False(request.IsMade);
        request.Clear();

        request.Make();
        request.Make();
        Assert.True(new CoverCloseRequest(_folder).IsMade);

        request.Clear();
        Assert.False(request.IsMade);
    }
}
