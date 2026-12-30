using System.Diagnostics;
using System.Security.Principal;
using KidsPc.Core;
using KidsPc.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;

if (args is ["trial"] or ["trial", "rules"])
{
    if (IsSystemInSessionZero()) return await (args.Length == 1 ? ServiceTrial.RunAsync() : RulesTrial.RunAsync());
    Console.Error.WriteLine($"The trial must run as SYSTEM, without -i. From an administrator prompt: psexec -s \"{Environment.ProcessPath}\" {string.Join(' ', args)}");
    return 1;
}

// Started by the rules trial, not by a person.
if (args is ["trial", RuleGuard.Argument, var trial, var ready] && uint.TryParse(trial, out uint trialId))
    return IsSystemInSessionZero() ? RuleGuard.Run(trialId, ready) : 1;

if (args is not [] || !WindowsServiceHelpers.IsWindowsService())
{
    Console.Error.WriteLine("KidsPc.Service runs as a Windows service. To try the lock screen, use: trial. To try the other rules: trial rules");
    return 1;
}

HostApplicationBuilder builder = Host.CreateApplicationBuilder();
builder.Services.AddWindowsService(options => options.ServiceName = "KidsPc");
builder.Services.AddHostedService(_ => new LockService(ServiceFolder.Path, LockService.OpenLog()));
await builder.Build().RunAsync();
return 0;

// The lock screen only trusts a service in session 0.
static bool IsSystemInSessionZero()
{
    using WindowsIdentity identity = WindowsIdentity.GetCurrent();
    using Process self = Process.GetCurrentProcess();
    return identity.IsSystem && self.SessionId == 0;
}
