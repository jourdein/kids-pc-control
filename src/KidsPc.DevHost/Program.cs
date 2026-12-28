using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using KidsPc.Core;
using KidsPc.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// Runs the control page on the Mac, over made-up settings, to try it in a browser. Never shipped.
const string pin = "123456";
// Other ports may be given, to run a second copy: KidsPc.DevHost 9443 9444
var httpsPort = args.Length > 0 ? int.Parse(args[0]) : 8443;
var httpPort = args.Length > 1 ? int.Parse(args[1]) : 8444;

var folder = Directory.CreateTempSubdirectory("kidspc-devhost-").FullName;
try
{
    new StateStore(folder).Save(
        new Settings("Asia/Kuala_Lumpur",
            [new(DayOfWeek.Monday, new(13, 0), new(15, 0)), new(DayOfWeek.Monday, new(16, 0), new(18, 0))],
            [new("roblox", "Roblox", ["RobloxPlayerBeta"], ["\\Roblox\\"], true)],
            true, [], [], PinHasher.Hash(pin), false),
        new ControlState(ActionKind.None, null, null, false, [], []));

    using var certificate = SelfSigned();
    var builder = WebApplication.CreateBuilder();
    builder.Logging.SetMinimumLevel(LogLevel.Warning);
    builder.WebHost.ConfigureKestrel(kestrel =>
    {
        kestrel.ListenLocalhost(httpsPort, listen => listen.UseHttps(certificate));
        // For browsers that refuse the certificate. They treat localhost as secure, so the cookie works.
        kestrel.ListenLocalhost(httpPort);
    });

    await using var app = builder.Build();
    string[] running = ["chrome", "Discord", "Minecraft.Windows", "RobloxPlayerBeta", "Cats & <b>Dogs</b>"];
    WebApp.Map(app, new Controller(new StateStore(folder), TimeProvider.System), () => running);

    await app.StartAsync();
    Console.WriteLine($"""
        Control page:  https://localhost:{httpsPort}  (self-signed certificate)
                       http://localhost:{httpPort}
        Test PIN:      {pin}
        Folder:        {folder}
        Press Ctrl+C to stop.
        """);
    await app.WaitForShutdownAsync();
}
finally
{
    Directory.Delete(folder, recursive: true);
}

// Made in memory for each run, so nothing is added to the keychain.
static X509Certificate2 SelfSigned()
{
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256);
    var names = new SubjectAlternativeNameBuilder();
    names.AddDnsName("localhost");
    names.AddIpAddress(IPAddress.Loopback);
    names.AddIpAddress(IPAddress.IPv6Loopback);
    request.CertificateExtensions.Add(names.Build());
    var now = DateTimeOffset.UtcNow;
    return request.CreateSelfSigned(now.AddDays(-1), now.AddDays(30));
}
