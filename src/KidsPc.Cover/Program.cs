using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using KidsPc.Core;
using static KidsPc.Cover.NativeMethods;

namespace KidsPc.Cover;

internal static class Program
{
    private const string WarnArgument = "--warn";

    private static int Main(string[] args)
    {
        switch (args)
        {
            case [WarnArgument, var text]:
                return WarningWindow.Run(text, null);
            case [WarnArgument, var text, var backAt]:
                return WarningWindow.Run(text, backAt);
            case [ServiceLock.SupervisorArgument]:
                return RunForService(ServiceLock.Supervise);
            case [ServiceLock.WorkerArgument]:
                return RunForService(ServiceLock.RunWorker);
            case ["--trial"]:
                return RunTrial(Trial.Supervise);
            case [Trial.WorkerArgument, var start] when long.TryParse(start, out long trialStart):
                return RunTrial(() => Trial.RunWorker(trialStart));
            default:
                return Refuse("The KidsPc service starts this program when it is needed. Use --trial for the 60-second lock screen trial.");
        }
    }

    /// <summary>Never shows a message box: nobody may be there to close it.</summary>
    private static int RunForService(Func<int> run)
    {
        if (!IsSystem() || SessionId() == 0) return 1;
        CoverLog.UseServiceFolder();
        try
        {
            return run();
        }
        catch (Exception ex)
        {
            CoverLog.Write($"Failed: {ex}");
            return (int)CoverExit.NotShown;
        }
    }

    private static int RunTrial(Func<int> run)
    {
        if (!IsSystem())
            return Refuse($"The trial must run as SYSTEM. From an administrator prompt: psexec -s -i \"{Environment.ProcessPath}\" --trial");
        if (SessionId() == 0)
            return Refuse("The trial must run in the signed-in session, not session 0. Add -i to the psexec command.");

        // By the time Supervise returns, Default is back, so a message box cannot hold up the release.
        int exitCode = run();
        if (exitCode != 0) ShowMessage($"The lock screen trial did not work as expected. Details are in:\n{CoverLog.FilePath}");
        return exitCode;
    }

    private static int Refuse(string message)
    {
        CoverLog.Write(message);
        if (AttachConsole(ATTACH_PARENT_PROCESS))
            Console.Error.WriteLine(message);
        ShowMessage($"{message}\n\nLog: {CoverLog.FilePath}");
        return 1;
    }

    private static void ShowMessage(string message)
    {
        // Nobody could see or close a box in session 0, or behind a lock.
        if (SessionId() == 0
            || !DesktopRules.CanShowMessage(InputDesktop.GetName(GetThreadDesktop(GetCurrentThreadId())), InputDesktop.GetName())) return;
        if (MessageBox(IntPtr.Zero, message, "KidsPc.Cover", MB_ICONINFORMATION | MB_SETFOREGROUND) == 0)
            CoverLog.Write($"MessageBox failed, error {Marshal.GetLastPInvokeError()}.");
    }

    private static bool IsSystem()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return identity.IsSystem;
    }

    private static int SessionId()
    {
        using Process current = Process.GetCurrentProcess();
        return current.SessionId;
    }
}
